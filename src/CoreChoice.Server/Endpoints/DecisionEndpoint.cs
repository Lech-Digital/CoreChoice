using CoreChoice.Ai;
using CoreChoice.Application;
using CoreChoice.Domain;
using CoreChoice.Server.Data;
using CoreChoice.Server.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CoreChoice.Server.Endpoints;

internal static class DecisionEndpoint
{
    public static async Task<IResult> Generate(
        GenerateDecisionRequest request,
        ICoinStore coins,
        IPromptStore prompts,
        IGeminiClient gemini,
        IClientIpHasher hasher,
        IFramingReceiptStore receipts,
        IDbContextFactory<ServerDbContext> dbFactory,
        IOptions<CoinOptions> coinOptions,
        ILogger<Program> logger,
        CancellationToken ct)
    {
        var price = coinOptions.Value.AnalysisPrice;

        // ---- 1. Validate before spending anything -------------------------------------------
        if (request.DeviceId == Guid.Empty)
            return Results.BadRequest(new { error = "deviceId is required." });

        if (!PersonaId.TryFrom(request.Persona, out var persona))
            return Results.BadRequest(new { error = "persona is not a valid identifier." });

        Dilemma dilemma;
        DecisionWeight weight;
        OceanProfile profile;
        try
        {
            dilemma = Dilemma.Create(request.Options, request.Context);
            weight = DecisionWeight.From(request.Weight);
            profile = MapProfile(request.Profile);
        }
        catch (Exception ex) when (ex is ArgumentException or ArgumentOutOfRangeException)
        {
            return Results.BadRequest(new { error = ex.Message });
        }

        // The persona must exist before the coin goes: an unknown persona is the caller's mistake,
        // and charging for it would be charging for our own 400.
        var prompt = await prompts.GetActivePromptAsync(persona, ct);
        if (prompt is null)
            return Results.BadRequest(new { error = $"Unknown persona '{persona.Value}'." });

        // Computed above the spend, not after it: nothing here may sit between the spend and the
        // try block that refunds on failure, or it inherits a window nothing refunds.
        var deviceHash = hasher.HashDevice(request.DeviceId);

        // ---- 2. Spend, unless a framing receipt already paid for this decision ----------------
        var prepaid = request.FramingId is { } framingId
            && await receipts.TryRedeemAsync(framingId, request.DeviceId, ct);

        if (!prepaid && !await coins.TrySpendAsync(request.DeviceId, price, ct))
        {
            var balance = await coins.GetBalanceAsync(request.DeviceId, ct);
            return Results.Json(
                new { error = "Not enough coins.", required = price, balance },
                statusCode: StatusCodes.Status402PaymentRequired);
        }

        // ---- 3. Everything from here refunds on failure --------------------------------------
        try
        {
            var ceiling = ConfidenceCeiling.For(dilemma, request.FollowUpAnswered);

            var assembled = PromptAssembler.Assemble(
                prompt.Template, profile, weight, dilemma, ceiling);

            var result = await gemini.AnalyseAsync(
                assembled.SystemPrompt, assembled.UserBlock, assembled.Personalized, ct);

            await LogUsageAsync(dbFactory, deviceHash, persona, prompt.Version, weight,
                assembled.Personalized, result.Usage, success: true, ct);

            var balance = await coins.GetBalanceAsync(request.DeviceId, ct);

            // The prompt states the ceiling, but the ceiling is not left to the model to honour.
            var confidence = result.Analysis.Interpersonal
                ? Math.Min(result.Analysis.Confidence, ceiling)
                : result.Analysis.Confidence;

            return Results.Ok(new DecisionResponse(
                result.Analysis.Recommendation,
                confidence,
                result.Analysis.Reasoning,
                [.. result.Analysis.Options.Select(o =>
                    new OptionAssessmentDto(o.Option, o.Strengths, o.Risks))],
                result.Analysis.PersonalityNote,
                result.Analysis.IsPersonalized,
                result.Analysis.LimitsNote,
                result.Analysis.Interpersonal,
                balance));
        }
        catch (MalformedAdvisorResponseException ex)
        {
            // A compensating action must never be cancellable by the failure that triggered it: if
            // the caller has already disconnected, `ct` is cancelled here, and awaiting the refund
            // with it would return without touching the database — the coin is gone and nothing
            // throws to say so. CancellationToken.None guarantees the refund and its failure-path
            // log land regardless of what the request's own token is doing.
            //
            // Conditional on prepaid: a prepaid analysis has no coin of its own to give back — the
            // framing call already spent it. The receipt IS the coin here, so the symmetric
            // compensating action is to restore the receipt (so the retry is free) rather than
            // refund a coin the person never spent at this call. Refunding here anyway would mint a
            // coin the person never paid for.
            if (prepaid)
                await receipts.RestoreAsync(request.FramingId!.Value, request.DeviceId, CancellationToken.None);
            else
                await coins.RefundAsync(request.DeviceId, price, CancellationToken.None);
            await TryLogUsageAsync(dbFactory, deviceHash, persona, prompt.Version, weight,
                profile.IsPresent, TokenUsage.Empty, success: false, logger);

            // Logged with the prompt version on purpose: an unparseable response is the shape a
            // successful injection takes, and the version is the first thing to check.
            logger.LogWarning(ex, "Malformed advisor response for persona {Persona} prompt v{Version}.",
                persona.Value, prompt.Version);

            return Results.Json(new { error = "The advisor returned an unusable response." },
                statusCode: StatusCodes.Status502BadGateway);
        }
        catch (Exception ex) when (ex is DecisionUnavailableException or OperationCanceledException or HttpRequestException)
        {
            // Same principle as above: this branch is reached BECAUSE the request was cancelled, so
            // `ct` is exactly the token that must not be used to guard the compensating action.
            // Conditional on prepaid for the same reason as the 502 branch above: restore the
            // receipt instead of refunding a coin that was never spent at this call.
            if (prepaid)
                await receipts.RestoreAsync(request.FramingId!.Value, request.DeviceId, CancellationToken.None);
            else
                await coins.RefundAsync(request.DeviceId, price, CancellationToken.None);
            await TryLogUsageAsync(dbFactory, deviceHash, persona, prompt.Version, weight,
                profile.IsPresent, TokenUsage.Empty, success: false, logger);

            return Results.Json(new { error = "The advisor is temporarily unavailable. Please try again." },
                statusCode: StatusCodes.Status503ServiceUnavailable);
        }
        catch
        {
            // Nothing is allowed to keep the coin. An unexpected failure is still our failure, and
            // a cancelled `ct` must not be the reason the refund silently never happens. Conditional
            // on prepaid for the same reason as the two typed catch blocks above: a prepaid analysis
            // has no coin of its own to give back, so the receipt — the coin, here — is restored
            // instead.
            if (prepaid)
                await receipts.RestoreAsync(request.FramingId!.Value, request.DeviceId, CancellationToken.None);
            else
                await coins.RefundAsync(request.DeviceId, price, CancellationToken.None);
            throw;
        }
    }

    private static OceanProfile MapProfile(OceanProfileDto? dto) =>
        dto is null
            ? OceanProfile.None
            : new OceanProfile(
                TraitScore.From(dto.Openness),
                TraitScore.From(dto.Conscientiousness),
                TraitScore.From(dto.Extraversion),
                TraitScore.From(dto.Agreeableness),
                TraitScore.From(dto.Neuroticism));

    /// <summary>
    /// Runs the failure-path usage log write, but never lets it change the response: the refund has
    /// already happened by the time this is called, so no money is at risk, but an unguarded
    /// exception here would fall through to the catch-all and turn a specific 502/503 into a bare
    /// 500 — the log write failing is not the caller's problem to see.
    /// </summary>
    private static async Task TryLogUsageAsync(
        IDbContextFactory<ServerDbContext> dbFactory,
        string deviceHash,
        PersonaId persona,
        int promptVersion,
        DecisionWeight weight,
        bool personalized,
        TokenUsage usage,
        bool success,
        ILogger logger)
    {
        try
        {
            await LogUsageAsync(dbFactory, deviceHash, persona, promptVersion, weight,
                personalized, usage, success, CancellationToken.None);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to record the failure-path usage log for persona {Persona}.",
                persona.Value);
        }
    }

    private static async Task LogUsageAsync(
        IDbContextFactory<ServerDbContext> dbFactory,
        string deviceHash,
        PersonaId persona,
        int promptVersion,
        DecisionWeight weight,
        bool personalized,
        TokenUsage usage,
        bool success,
        CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        db.UsageLogs.Add(new UsageLog
        {
            DeviceHash = deviceHash,
            PersonaId = persona.Value,
            PromptVersion = promptVersion,
            Weight = weight.Value,
            Personalized = personalized,
            PromptTokens = usage.PromptTokens,
            OutputTokens = usage.OutputTokens,
            TotalTokens = usage.TotalTokens,
            Success = success,
            At = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync(ct);
    }
}
