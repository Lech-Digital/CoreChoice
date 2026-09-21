using CoreChoice.Server.Services;

namespace CoreChoice.Server.Endpoints;

/// <summary>
/// Turns a paid Google Play purchase into analyses.
///
/// <para><b>Every expected refusal answers 200 with <c>granted: false</c>.</b> The app calls this
/// through <c>CoreChoiceApiClient.SendAsync</c>, which throws on any non-2xx, and
/// <c>CoinsViewModel.BuyAsync</c> reads a thrown exception as "nothing completed, leave the ticket
/// un-consumed for Google to refund" but a <c>granted: false</c> reply as "refused, show why".
/// Returning 4xx for a refusal would swap those two meanings, and with them the decision about
/// whether someone's paid ticket is thrown away.</para>
/// </summary>
internal static class BillingEndpoint
{
    public static async Task<IResult> Redeem(
        RedeemPurchaseRequest request, IBillingStore billing, CancellationToken ct)
    {
        if (request.DeviceId == Guid.Empty
            || string.IsNullOrWhiteSpace(request.ProductId)
            || string.IsNullOrWhiteSpace(request.PurchaseToken))
        {
            return Results.BadRequest(new { error = "deviceId, productId and purchaseToken are required." });
        }

        var result = await billing.RedeemAsync(request.DeviceId, request.ProductId, request.PurchaseToken, ct);

        // The one refusal that is NOT the person's fault and NOT final. 502 keeps the ticket
        // un-consumed so they can try again once Google is reachable.
        if (result.Outcome == BillingOutcome.ValidationUnavailable)
            return Results.StatusCode(StatusCodes.Status502BadGateway);

        var granted = result.Outcome == BillingOutcome.Granted;
        return Results.Ok(new GrantResponse(
            request.DeviceId, result.Balance, granted, granted ? null : Reason(result.Outcome)));
    }

    private static string Reason(BillingOutcome outcome) => outcome switch
    {
        BillingOutcome.PurchaseNotFound => "purchase-not-found",
        BillingOutcome.PurchaseCancelled => "purchase-cancelled",
        BillingOutcome.PurchasePending => "purchase-pending",
        BillingOutcome.PurchaseAlreadyConsumed => "purchase-already-consumed",
        BillingOutcome.AlreadyRedeemedElsewhere => "already-redeemed",
        BillingOutcome.UnknownProduct => "unknown-product",
        // A new BillingOutcome member must be given a reason here deliberately. Falling through to
        // some existing string would report a wrong "why" to a person who paid, silently.
        _ => throw new ArgumentOutOfRangeException(
            nameof(outcome), outcome, "No wire reason is mapped for this BillingOutcome."),
    };
}
