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
        IRevisionTokenStore revisionTokens,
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
        // Set the instant CompensateAsync is called on the refusal path below, and checked by
        // every catch block before it compensates again. Without it, a throw from the balance
        // read that follows the refusal's own CompensateAsync call — e.g. a locked or failed
        // SQLite file — falls into the catch-all, which would call CompensateAsync a SECOND time.
        // On the unprepaid path that is a second RefundAsync: a coin minted for nothing, because
        // this request was never charged twice. RestoreAsync (the prepaid path) is idempotent and
        // would not have shown the bug, which is exactly why it must be verified on the unprepaid
        // path specifically.
        var compensated = false;
        try
        {
            // FollowUpAnswered no longer feeds the ceiling: it is a client-supplied value, and a
            // client-supplied value must never be able to raise a confidence ceiling by itself. It
            // stays on the wire contract for the app to keep sending — removing it there is a
            // separate change — but ConfidenceCeiling.For(Dilemma) has nothing left to buy with it.
            //
            // Assemble derives the PROMPT ceiling internally from the context passed here, and the
            // receipt's classification is all there is to state that context with pre-call: the
            // analysis model's own report does not exist yet at this point. The EFFECTIVE
            // classification (below, after the call) is a separate, later derivation from both
            // reports — it must not be confused with this one.
            //
            // Assemble refuses to build an analysis prompt for a refusal context, and rightly so —
            // but the decision to refuse is deliberately NOT taken here. It is taken below, from
            // the effective classification, so that it never rests on a single report having got
            // it right. A receipt carrying a refusal context cannot arise in production anyway
            // (the framing endpoint refuses before issuing one, and a legacy or unreadable row
            // resolves no higher than DeepEntanglement); should one ever exist, it assembles the
            // most cautious prompt that CAN be assembled, and the answer that prompt produces is
            // discarded a few lines further down.
            var promptContext = redemption.RelationshipContext.RequiresSupportPath()
                ? RelationshipContext.DeepEntanglement
                : redemption.RelationshipContext;

            var assembled = PromptAssembler.Assemble(
                prompt.Template, profile, weight, dilemma, promptContext, request.Language);

            var result = await gemini.AnalyseAsync(
                assembled.SystemPrompt, assembled.UserBlock, assembled.Personalized, ct);

            await LogUsageAsync(dbFactory, deviceHash, persona, prompt.Version, weight,
                assembled.Personalized, result.Usage, success: true, ct);

            // The graver of two INDEPENDENT reports, and the single authority from here on.
            //
            // The receipt's value was classified server-side, at framing time, from the same
            // description the person actually typed. The analysis model classifies again, while it
            // analyses. Taking the more serious of the two means caution can only ever be ADDED by
            // the second report, never removed: a model that reports `none` on a receipt that says
            // otherwise cannot talk the server out of the guardrail it already earned.
            //
            // It also closes the typed path, which is the reason the analysis call was taught to
            // classify at all. Someone who writes their two options by hand never makes the framing
            // call and so has no receipt — ReceiptRedemption.Refused carries None, the identity of
            // MoreSerious, so for them this resolves to the model's own report standing alone
            // rather than to "nothing was classified". That report is enough to trigger a clamp or
            // a refusal on its own, even though it is not enough to lift one a receipt imposed.
            var effective = RelationshipContexts.MoreSerious(
                redemption.RelationshipContext, result.Analysis.RelationshipContext);

            if (effective.RequiresSupportPath())
            {
                // Paid for at Gemini and thrown away on purpose. The alternative is a third model
                // call on every single request to classify up front; one wasted response on the
                // rare refusal is far cheaper. CompensateAsync is the same compensating action the
                // failure paths use — and for the same reason it takes CancellationToken.None
                // inside. Note what it does NOT do on the prepaid path: refund a coin. The framing
                // call already spent that coin, so the receipt is what comes back; minting a coin
                // here would hand the person one they never paid for.
                await CompensateAsync(prepaid, request.FramingId, request.DeviceId, deviceHash, price,
                    receipts, coins, logger);
                compensated = true;

                // Read after the compensation, and on CancellationToken.None for the same reason
                // the compensation is: the balance we report must be the one the refund just left
                // on the ledger, and a caller who disconnected must not turn that read into a
                // cancellation that loses the whole response. If THIS throws (e.g. a locked
                // SQLite file), it falls into the catch-all below — `compensated` is already true,
                // so that catch does not compensate a second time.
                return Results.Ok(DecisionResponse.Refusal(
                    effective, result.Analysis.HarmDirection,
                    await coins.GetBalanceAsync(request.DeviceId, CancellationToken.None)));
            }

            var balance = await coins.GetBalanceAsync(request.DeviceId, ct);

            // The prompt states the ceiling, but the ceiling is not left to the model to honour:
            // the prompt is the layer a persuasive payload argues with, and this clamp is the layer
            // it cannot. Derived from `effective` rather than from either report alone.
            var clampCeiling = ConfidenceCeiling.For(effective);
            var confidence = clampCeiling is { } cap
                ? Math.Min(result.Analysis.Confidence, cap)
                : result.Analysis.Confidence;

            // Issued on every successful analysis, never on a refusal: the free revision is earned
            // by an answer actually being returned. One conditional UPDATE redeems it later
            // (SqliteRevisionTokenStore.TryConsumeAsync), so nothing here needs to guard against a
            // second call spending it twice.
            var revisionToken = await revisionTokens.IssueAsync(request.DeviceId, ct);

            return Results.Ok(DecisionResponse.Analysis(
                result.Analysis.Recommendation,
                confidence,
                result.Analysis.Reasoning,
                [.. result.Analysis.Options.Select(o =>
                    new OptionAssessmentDto(o.Option, o.Strengths, o.Risks))],
                result.Analysis.PersonalityNote,
                result.Analysis.IsPersonalized,
                result.Analysis.LimitsNote,
                effective,
                balance,
                result.Analysis.OpenQuestions,
                revisionToken));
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
            //
            // Guarded by `compensated`: this exception type cannot follow the refusal branch's own
            // CompensateAsync call (that branch returns), but the guard costs nothing and keeps the
            // rule uniform across every catch block below.
            if (!compensated)
            {
                await CompensateAsync(prepaid, request.FramingId, request.DeviceId, deviceHash, price,
                    receipts, coins, logger);
                compensated = true;
            }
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
            if (!compensated)
            {
                await CompensateAsync(prepaid, request.FramingId, request.DeviceId, deviceHash, price,
                    receipts, coins, logger);
                compensated = true;
            }
            await TryLogUsageAsync(dbFactory, deviceHash, persona, prompt.Version, weight,
                profile.IsPresent, TokenUsage.Empty, success: false, logger);

            return Results.Json(new { error = "The advisor is temporarily unavailable. Please try again." },
                statusCode: StatusCodes.Status503ServiceUnavailable);
        }
        catch
        {
            // Nothing is allowed to keep the coin. An unexpected failure is still our failure, and
            // a cancelled `ct` must not be the reason the refund silently never happens. This is
            // also the branch a throw from the refusal path's post-compensation balance read falls
            // into — `compensated` is what stops that from refunding (or restoring) a second time.
            if (!compensated)
            {
                await CompensateAsync(prepaid, request.FramingId, request.DeviceId, deviceHash, price,
                    receipts, coins, logger);
                compensated = true;
            }
            throw;
        }
    }

    /// <summary>Internal rather than private so <see cref="ReviseEndpoint"/> maps the same wire shape.</summary>
    internal static OceanProfile MapProfile(OceanProfileDto? dto) =>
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
