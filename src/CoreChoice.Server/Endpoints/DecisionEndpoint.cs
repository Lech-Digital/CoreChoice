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
        var redemption = request.FramingId is { } framingId
            ? await receipts.TryRedeemAsync(framingId, request.DeviceId, ct)
            : ReceiptRedemption.Refused;
        var prepaid = redemption.Redeemed;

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
            // FollowUpAnswered no longer feeds the ceiling: it is a client-supplied value, and a
            // client-supplied value must never be able to raise a confidence ceiling by itself. It
            // stays on the wire contract for the app to keep sending — removing it there is a
            // separate change — but ConfidenceCeiling.For(Dilemma) has nothing left to buy with it.
            // TEMPORARY BRIDGE: This is replaced by the real classification in Task 5.
            //
            // Assemble derives the PROMPT ceiling internally from the context passed here. The
            // receipt alone is all there is to state that context with pre-call, since the model's
            // own report does not exist yet at this point. The CLAMP ceiling (below, after the
            // call) is a separate, later derivation from the combined signal — it must not be
            // confused with this one.
            var assembled = PromptAssembler.Assemble(
                prompt.Template, profile, weight, dilemma,
                redemption.Interpersonal ? RelationshipContext.DeepEntanglement : RelationshipContext.None);

            var result = await gemini.AnalyseAsync(
                assembled.SystemPrompt, assembled.UserBlock, assembled.Personalized, ct);

            await LogUsageAsync(dbFactory, deviceHash, persona, prompt.Version, weight,
                assembled.Personalized, result.Usage, success: true, ct);

            var balance = await coins.GetBalanceAsync(request.DeviceId, ct);

            // The prompt states the ceiling, but the ceiling is not left to the model to honour.
            // Interpersonal is re-derived here, not trusted from the model alone: a framing receipt
            // classifies interpersonal server-side, at issue time, from the same description the
            // person actually typed, and that classification can only ADD caution on top of the
            // model's own report — never remove it. A model that returns `interpersonal: false` on
            // a receipt that says otherwise still gets clamped.
            //
            // The typed path — options written by hand, no framing receipt presented — has no
            // server-side classification of its own, so the model's own self-report is the only
            // signal available there. That signal still drives the clamp: the whole point of a
            // ceiling the model cannot decline is that its word is enough to trigger one, even
            // though it is not enough to lift one a receipt already imposed. Deriving the clamp
            // ceiling from the receipt alone — as the prompt ceiling above must, for lack of
            // anything else at that point — would leave that path unclamped no matter what the
            // model reports, so the clamp ceiling is derived here, post-call, from the combined
            // signal instead.
            //
            // TEMPORARY BRIDGE: the receipt and the wire response still carry the old bool, and the
            // analysis now reports the real six-value classification; RelationshipContext.
            // DeepEntanglement-or-graver stands in for the old `true`. Task 5 replaces this bridge
            // with MoreSerious(receipt, analysis) and the support-path short-circuit.
            var analysisInterpersonal = result.Analysis.RelationshipContext >= RelationshipContext.DeepEntanglement;
            var interpersonal = redemption.Interpersonal || analysisInterpersonal;
            var clampCeiling = ConfidenceCeiling.For(
                interpersonal ? RelationshipContext.DeepEntanglement : RelationshipContext.None);
            var confidence = clampCeiling is { } cap
                ? Math.Min(result.Analysis.Confidence, cap)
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
                analysisInterpersonal,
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
            // Conditional on prepaid, inside CompensateAsync below: a prepaid analysis has no coin
            // of its own to give back — the framing call already spent it. The receipt IS the coin
            // here, so the symmetric compensating action is to restore the receipt (so the retry is
            // free) rather than refund a coin the person never spent at this call. Refunding here
            // anyway would mint a coin the person never paid for.
            await CompensateAsync(prepaid, request.FramingId, request.DeviceId, deviceHash, price,
                receipts, coins, logger);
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
            await CompensateAsync(prepaid, request.FramingId, request.DeviceId, deviceHash, price,
                receipts, coins, logger);
            await TryLogUsageAsync(dbFactory, deviceHash, persona, prompt.Version, weight,
                profile.IsPresent, TokenUsage.Empty, success: false, logger);

            return Results.Json(new { error = "The advisor is temporarily unavailable. Please try again." },
                statusCode: StatusCodes.Status503ServiceUnavailable);
        }
        catch
        {
            // Nothing is allowed to keep the coin. An unexpected failure is still our failure, and
            // a cancelled `ct` must not be the reason the refund silently never happens.
            await CompensateAsync(prepaid, request.FramingId, request.DeviceId, deviceHash, price,
                receipts, coins, logger);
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
    /// Refunds the coin (or, for a prepaid analysis, restores the framing receipt instead — see the
    /// call sites) via the shared <see cref="CompensationGuard"/>, which is what actually swallows a
    /// failure to compensate rather than letting it change the response — see that type for the
    /// full reasoning, and <see cref="FramingEndpoint"/> for the other caller. Conditional on
    /// prepaid: a prepaid analysis has no coin of its own to give back — the framing call already
    /// spent it — so the symmetric compensating action is to restore the receipt (so the retry is
    /// free) rather than refund a coin the person never spent at this call. Refunding here anyway
    /// would mint a coin the person never paid for.
    /// </summary>
    private static Task CompensateAsync(
        bool prepaid,
        Guid? framingId,
        Guid deviceId,
        string deviceHash,
        int price,
        IFramingReceiptStore receipts,
        ICoinStore coins,
        ILogger logger) =>
        CompensationGuard.RunAsync(
            () => prepaid
                ? receipts.RestoreAsync(framingId!.Value, deviceId, CancellationToken.None)
                : coins.RefundAsync(deviceId, price, CancellationToken.None),
            deviceHash, logger, $"prepaid={prepaid}");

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
