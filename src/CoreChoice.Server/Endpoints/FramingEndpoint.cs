using CoreChoice.Application;
using CoreChoice.Domain;
using CoreChoice.Server.Services;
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
    public static async Task<IResult> Frame(
        FrameDilemmaRequest request,
        ICoinStore coins,
        IFramingAdvisor advisor,
        IFramingReceiptStore receipts,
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

        // ---- 2. Spend ------------------------------------------------------------------------
        if (!await coins.TrySpendAsync(request.DeviceId, price, ct))
        {
            var balance = await coins.GetBalanceAsync(request.DeviceId, ct);
            return Results.Json(
                new { error = "Not enough coins.", required = price, balance },
                statusCode: StatusCodes.Status402PaymentRequired);
        }

        // ---- 3. Everything from here refunds on failure --------------------------------------
        try
        {
            var framed = await advisor.FrameAsync(description, ct);

            // Balance read before the receipt is issued: if this throws, the catch-all's refund is
            // the only compensating action needed. Issuing the receipt first and then having the
            // balance read throw would refund the coin while a valid, unredeemed receipt still
            // existed — the same coin paid for twice.
            var balance = await coins.GetBalanceAsync(request.DeviceId, ct);

            var framingId = await receipts.IssueAsync(request.DeviceId, ct);

            return Results.Ok(new FrameDilemmaResponse(
                framingId, framed.Options, framed.Interpersonal,
                framed.ContextThin, framed.ContextPrompt, balance));
        }
        catch (MalformedAdvisorResponseException ex)
        {
            // CancellationToken.None for the same reason DecisionEndpoint uses it: a compensating
            // action must not be cancellable by the failure that triggered it.
            await coins.RefundAsync(request.DeviceId, price, CancellationToken.None);
            logger.LogWarning(ex, "Malformed framing response.");
            return Results.Json(new { error = "The advisor returned an unusable response." },
                statusCode: StatusCodes.Status502BadGateway);
        }
        catch (Exception ex) when (ex is DecisionUnavailableException or OperationCanceledException or HttpRequestException)
        {
            await coins.RefundAsync(request.DeviceId, price, CancellationToken.None);
            return Results.Json(new { error = "The advisor is temporarily unavailable. Please try again." },
                statusCode: StatusCodes.Status503ServiceUnavailable);
        }
        catch
        {
            await coins.RefundAsync(request.DeviceId, price, CancellationToken.None);
            throw;
        }
    }
}
