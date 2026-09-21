namespace CoreChoice.Server.Services;

internal enum PurchaseVerdict
{
    /// <summary>Google confirms a purchased, unconsumed order. The only verdict that earns coins.</summary>
    Valid,
    /// <summary>Google does not recognise the token, or it carries no order id.</summary>
    NotFound,
    Cancelled,
    Pending,
    AlreadyConsumed,
    /// <summary>Google could not be asked. Not a refusal — the caller must let the person retry.</summary>
    Unavailable,
}

internal sealed record PurchaseValidation(PurchaseVerdict Verdict, string? OrderId);

internal interface IPlayPurchaseValidator
{
    Task<PurchaseValidation> ValidateAsync(string productId, string purchaseToken, CancellationToken ct = default);
    Task ConsumeAsync(string productId, string purchaseToken, CancellationToken ct = default);
}

/// <summary>
/// Decides which Google purchase states earn coins. Coins are granted only for a purchase Google
/// confirms is <b>Purchased</b>, <b>not yet consumed</b>, and carrying an order id.
/// </summary>
internal sealed class PlayPurchaseValidator(
    IPlayPurchaseLookup lookup,
    ILogger<PlayPurchaseValidator>? logger = null) : IPlayPurchaseValidator
{
    private const int Purchased = 0;
    private const int NotConsumed = 0;

    public async Task<PurchaseValidation> ValidateAsync(
        string productId, string purchaseToken, CancellationToken ct = default)
    {
        PlayPurchase? purchase;
        try
        {
            purchase = await lookup.GetProductPurchaseAsync(productId, purchaseToken, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            // Distinct from a refusal on purpose. No coins are granted either way, but the caller
            // turns this into 502 so the client leaves the ticket un-consumed and retries, rather
            // than telling someone who paid that their purchase was rejected.
            logger?.LogError(ex, "Play validation could not be completed for {ProductId}.", productId);
            return new PurchaseValidation(PurchaseVerdict.Unavailable, null);
        }

        if (purchase is null || string.IsNullOrWhiteSpace(purchase.OrderId))
            return new PurchaseValidation(PurchaseVerdict.NotFound, null);

        if (purchase.PurchaseState != Purchased)
            return new PurchaseValidation(
                purchase.PurchaseState == 2 ? PurchaseVerdict.Pending : PurchaseVerdict.Cancelled, null);

        if (purchase.ConsumptionState != NotConsumed)
            return new PurchaseValidation(PurchaseVerdict.AlreadyConsumed, null);

        return new PurchaseValidation(PurchaseVerdict.Valid, purchase.OrderId);
    }

    public Task ConsumeAsync(string productId, string purchaseToken, CancellationToken ct = default) =>
        lookup.ConsumeAsync(productId, purchaseToken, ct);
}

/// <summary>
/// Local-development validator, used only where <see cref="PlayValidatorSelection"/> permits it —
/// never in Production, which refuses to start rather than select this. Treats any non-empty token
/// as a real purchase so the redeem flow can be exercised without Google credentials.
/// </summary>
internal sealed class DevPlayPurchaseValidator : IPlayPurchaseValidator
{
    public Task<PurchaseValidation> ValidateAsync(
        string productId, string purchaseToken, CancellationToken ct = default) =>
        Task.FromResult(string.IsNullOrWhiteSpace(purchaseToken)
            ? new PurchaseValidation(PurchaseVerdict.NotFound, null)
            : new PurchaseValidation(PurchaseVerdict.Valid, $"DEV-{purchaseToken}"));

    public Task ConsumeAsync(string productId, string purchaseToken, CancellationToken ct = default) =>
        Task.CompletedTask;
}
