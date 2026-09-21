using CoreChoice.Application;
using CoreChoice.Server.Data;
using Microsoft.EntityFrameworkCore;

namespace CoreChoice.Server.Services;

internal enum BillingOutcome
{
    Granted,
    AlreadyRedeemedElsewhere,
    PurchaseNotFound,
    PurchaseCancelled,
    PurchasePending,
    PurchaseAlreadyConsumed,
    UnknownProduct,
    ValidationUnavailable,
}

internal sealed record BillingRedemption(BillingOutcome Outcome, int CoinsGranted, int Balance);

internal interface IBillingStore
{
    Task<BillingRedemption> RedeemAsync(
        Guid deviceId, string productId, string purchaseToken, CancellationToken ct = default);
}

internal sealed class SqliteBillingStore(
    IDbContextFactory<ServerDbContext> factory,
    ICoinStore coins,
    IPlayPurchaseValidator validator,
    ILogger<SqliteBillingStore>? logger = null) : IBillingStore
{
    public async Task<BillingRedemption> RedeemAsync(
        Guid deviceId, string productId, string purchaseToken, CancellationToken ct = default)
    {
        // How many analyses a pack contains is decided here, from the catalog both the app and this
        // server read. The count the client sent is not consulted — it arrived over the wire.
        var pack = AnalysisPackCatalog.Entries.FirstOrDefault(e => e.ProductId == productId);
        if (pack.ProductId is null)
            return await RefusedAsync(BillingOutcome.UnknownProduct, deviceId, ct);

        await using var db = await factory.CreateDbContextAsync(ct);

        var existing = await db.PurchaseRedemptions.AsNoTracking()
            .FirstOrDefaultAsync(x => x.PurchaseToken == purchaseToken, ct);
        if (existing is not null)
            return await ReplayAsync(existing, deviceId, ct);

        var validation = await validator.ValidateAsync(productId, purchaseToken, ct);
        if (validation.Verdict != PurchaseVerdict.Valid)
            return await RefusedAsync(Map(validation.Verdict), deviceId, ct);

        db.PurchaseRedemptions.Add(new PurchaseRedemption
        {
            PurchaseToken = purchaseToken,
            DeviceId = deviceId,
            ProductId = productId,
            OrderId = validation.OrderId!,
            CoinsGranted = pack.Analyses,
            RedeemedAt = DateTimeOffset.UtcNow,
        });

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // Lost the race to redeem this token. Whoever won it wrote the row; re-read it and
            // answer on the same terms a sequential replay would get.
            await using var reread = await factory.CreateDbContextAsync(ct);
            var winner = await reread.PurchaseRedemptions.AsNoTracking()
                .FirstOrDefaultAsync(x => x.PurchaseToken == purchaseToken, ct);
            return winner is null
                ? await RefusedAsync(BillingOutcome.ValidationUnavailable, deviceId, ct)
                : await ReplayAsync(winner, deviceId, ct);
        }

        // The marker row above is committed. If this grant were cancelled by the caller's token,
        // the token would be recorded as redeemed while the coins never arrived, and every retry
        // would find the row and return success forever — the record and the grant would have
        // diverged. CancellationToken.None, matching DeviceSeed, ProfileGrant and PromoRedemption.
        var balance = await coins.GrantAsync(deviceId, pack.Analyses, CancellationToken.None);

        // Consuming acknowledges the purchase and stops Google's three-day auto-refund clock. Done
        // here rather than on the client so that an app killed between the grant and the consume
        // cannot leave a refunded purchase whose coins were kept. A failure is logged, never
        // surfaced: the person paid and holds what they paid for.
        try
        {
            await validator.ConsumeAsync(productId, purchaseToken, CancellationToken.None);
        }
        catch (Exception ex)
        {
            logger?.LogError(ex,
                "Coins granted but the Play purchase could not be consumed. Order {OrderId}, " +
                "product {ProductId}. The product cannot be repurchased until this resolves.",
                validation.OrderId, productId);
        }

        return new BillingRedemption(BillingOutcome.Granted, pack.Analyses, balance);
    }

    private async Task<BillingRedemption> ReplayAsync(
        PurchaseRedemption row, Guid deviceId, CancellationToken ct) =>
        row.DeviceId == deviceId
            ? new BillingRedemption(
                BillingOutcome.Granted, row.CoinsGranted, await coins.GetBalanceAsync(deviceId, ct))
            : await RefusedAsync(BillingOutcome.AlreadyRedeemedElsewhere, deviceId, ct);

    private async Task<BillingRedemption> RefusedAsync(
        BillingOutcome outcome, Guid deviceId, CancellationToken ct) =>
        new(outcome, 0, await coins.GetBalanceAsync(deviceId, ct));

    private static BillingOutcome Map(PurchaseVerdict verdict) => verdict switch
    {
        PurchaseVerdict.Cancelled => BillingOutcome.PurchaseCancelled,
        PurchaseVerdict.Pending => BillingOutcome.PurchasePending,
        PurchaseVerdict.AlreadyConsumed => BillingOutcome.PurchaseAlreadyConsumed,
        PurchaseVerdict.Unavailable => BillingOutcome.ValidationUnavailable,
        _ => BillingOutcome.PurchaseNotFound,
    };
}
