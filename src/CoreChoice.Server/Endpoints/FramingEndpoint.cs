using CoreChoice.Application;
using CoreChoice.Domain;
using CoreChoice.Server.Data;
using CoreChoice.Server.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CoreChoice.Server.Endpoints;

/// <summary>
/// Drafts the options a person is weighing from the way they described their situation, and
/// charges the coin for the decision here rather than at the analysis.
///
/// Charging at framing is what keeps the two paths even: describe-then-confirm costs one coin and
/// the analysis it leads to is free; typing the options yourself costs one coin at the analysis.
/// It also means this endpoint is not a way for a script to spend the maintainer's money on model
/// calls, which a free endpoint would have been.
/// </summary>
internal static class FramingEndpoint
{
    /// <summary>
    /// Sentinel <see cref="UsageLog.PersonaId"/> for a framing call. Framing has no persona, prompt
    /// version or weight of its own — those belong to the analysis it may or may not lead to — and
    /// UsageLog's columns are fixed by UsageLogPrivacyTests' allowlist, so framing is recorded in
    /// the same table with placeholder values here rather than growing a new column for a request
    /// shape the log was never meant to distinguish.
    /// </summary>
    private const string FramingPersonaId = "framing";

    public static async Task<IResult> Frame(
        FrameDilemmaRequest request,
        ICoinStore coins,
        IFramingAdvisor advisor,
        IFramingReceiptStore receipts,
        IClientIpHasher hasher,
        IDbContextFactory<ServerDbContext> dbFactory,
        IOptions<CoinOptions> coinOptions,
        ILogger<Program> logger,
        CancellationToken ct)
    {
        var price = coinOptions.Value.AnalysisPrice;

        // ---- 1. Validate before spending anything -------------------------------------------
        if (request.DeviceId == Guid.Empty)
            return Results.BadRequest(new { error = "deviceId is required." });

        var description = request.Description?.Trim();
        if (string.IsNullOrWhiteSpace(description))
            return Results.BadRequest(new { error = "description is required." });
        if (description.Length > Dilemma.MaxContextLength)
            return Results.BadRequest(new
            {
                error = $"description may be at most {Dilemma.MaxContextLength} characters.",
            });

        // Computed above the spend, same reasoning as DecisionEndpoint: nothing between the spend
        // and the try block that refunds on failure may sit outside the window it refunds.
        var deviceHash = hasher.HashDevice(request.DeviceId);

        // ---- 2. Spend ------------------------------------------------------------------------
        if (!await coins.TrySpendAsync(request.DeviceId, price, ct))
        {
            var balance = await coins.GetBalanceAsync(request.DeviceId, ct);
            return Results.Json(
                new { error = "Not enough coins.", required = price, balance },
                statusCode: StatusCodes.Status402PaymentRequired);
        }

        // ---- 3. Everything from here refunds on failure --------------------------------------
        // Set the instant the refusal branch below refunds, and checked by every catch block
        // before it refunds again. Without it, a throw from the balance read that follows that
        // refund — e.g. a locked or failed SQLite file — falls into the catch-all, which would
        // call RefundAsync a SECOND time and mint a coin never paid for.
        var compensated = false;
        try
        {
            var framed = await advisor.FrameAsync(description, request.Language, ct);

            // Logged before the branch below: the advisor call really happened and really cost
            // tokens, whichever way it goes. Refusing to return the draft is a product decision;
            // dropping the row would quietly corrupt cost accounting instead.
            await TryLogUsageAsync(dbFactory, deviceHash, framed.Usage, success: true, logger);

            // The earliest place violence can be caught, and by far the cheapest: the person has
            // not picked a persona, has not reached the analysis call, and no receipt exists yet
            // to be redeemed. Catching it here means the analysis-time check (DecisionEndpoint) is
            // only ever the backstop for the typed path.
            if (framed.RelationshipContext.RequiresSupportPath())
            {
                // Guarded and on CancellationToken.None for exactly the reasons the catch blocks
                // below are: a compensating action must not be cancellable by what triggered it,
                // and a refund that itself throws must not change the response.
                await CompensationGuard.RunAsync(
                    () => coins.RefundAsync(request.DeviceId, price, CancellationToken.None),
                    deviceHash, logger);
                compensated = true;

                // NO receipt. A receipt is worth a coin — issuing one here would both charge the
                // person and refuse them, and would hand them a token redeemable for the very
                // analysis this refusal exists to prevent.
                //
                // The balance below is read AFTER the refund and on CancellationToken.None. If
                // THIS throws (e.g. a locked SQLite file), it falls into the catch-all further
                // down — `compensated` is already true, so that catch does not refund a second
                // time and mint a coin never paid for.
                return Results.Ok(FrameDilemmaResponse.Refusal(
                    framed.RelationshipContext, framed.HarmDirection,
                    await coins.GetBalanceAsync(request.DeviceId, CancellationToken.None)));
            }

            // Balance read before the receipt is issued: if this throws, the catch-all's refund is
            // the only compensating action needed. Issuing the receipt first and then having the
            // balance read throw would refund the coin while a valid, unredeemed receipt still
            // existed — the same coin paid for twice.
            var balance = await coins.GetBalanceAsync(request.DeviceId, ct);

            // The advisor's own classification travels onto the receipt — never the description —
            // so the analysis endpoint can later fold it into the effective classification instead
            // of trusting the analysis model's self-report alone.
            var framingId = await receipts.IssueAsync(request.DeviceId, framed.RelationshipContext, ct);

            return Results.Ok(FrameDilemmaResponse.Framing(
                framingId, framed.Options, framed.RelationshipContext,
                framed.ContextThin, framed.ContextPrompt, balance));
        }
        catch (MalformedAdvisorResponseException ex)
        {
            // Guarded through the shared CompensationGuard — see DecisionEndpoint.CompensateAsync
            // (the other caller) and CompensationGuard's own header comment: an unguarded refund
            // that itself throws would turn this handled 502 into a bare 500 AND keep the user's
            // coin. CancellationToken.None for the same reason DecisionEndpoint uses it: a
            // compensating action must not be cancellable by the failure that triggered it.
            if (!compensated)
            {
                await CompensationGuard.RunAsync(
                    () => coins.RefundAsync(request.DeviceId, price, CancellationToken.None), deviceHash, logger);
                compensated = true;
            }
            await TryLogUsageAsync(dbFactory, deviceHash, TokenUsage.Empty, success: false, logger);
            logger.LogWarning(ex, "Malformed framing response.");
            return Results.Json(new { error = "The advisor returned an unusable response." },
                statusCode: StatusCodes.Status502BadGateway);
        }
        catch (Exception ex) when (ex is DecisionUnavailableException or OperationCanceledException or HttpRequestException)
        {
            if (!compensated)
            {
                await CompensationGuard.RunAsync(
                    () => coins.RefundAsync(request.DeviceId, price, CancellationToken.None), deviceHash, logger);
                compensated = true;
            }
            await TryLogUsageAsync(dbFactory, deviceHash, TokenUsage.Empty, success: false, logger);
            // Matches the 502 branch above: this path was previously silent, which meant a framing
            // outage left no trace anywhere — no row (fixed above) and no log line either.
            logger.LogWarning(ex, "The framing advisor is temporarily unavailable.");
            return Results.Json(new { error = "The advisor is temporarily unavailable. Please try again." },
                statusCode: StatusCodes.Status503ServiceUnavailable);
        }
        catch
        {
            // Also the branch a throw from the refusal path's post-refund balance read falls
            // into — `compensated` is what stops that from refunding a second time.
            if (!compensated)
            {
                await CompensationGuard.RunAsync(
                    () => coins.RefundAsync(request.DeviceId, price, CancellationToken.None), deviceHash, logger);
                compensated = true;
            }
            throw;
        }
    }

    /// <summary>
    /// Same non-essential-write guard as DecisionEndpoint's TryLogUsageAsync: a usage log write
    /// must never change the response. Its own failure is caught and logged rather than left to
    /// fall through and turn a specific 502/503 into a bare 500 — no money is at risk either way,
    /// since the refund (or lack of one, on success) has already happened by the time this runs.
    /// </summary>
    private static async Task TryLogUsageAsync(
        IDbContextFactory<ServerDbContext> dbFactory,
        string deviceHash,
        TokenUsage usage,
        bool success,
        ILogger logger)
    {
        try
        {
            await using var db = await dbFactory.CreateDbContextAsync(CancellationToken.None);
            db.UsageLogs.Add(new UsageLog
            {
                DeviceHash = deviceHash,
                PersonaId = FramingPersonaId,
                PromptVersion = 0,
                Weight = 0,
                Personalized = false,
                PromptTokens = usage.PromptTokens,
                OutputTokens = usage.OutputTokens,
                TotalTokens = usage.TotalTokens,
                Success = success,
                At = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync(CancellationToken.None);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to record the usage log for a framing request.");
        }
    }
}
