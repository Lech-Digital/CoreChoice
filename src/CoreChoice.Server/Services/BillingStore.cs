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
        catch (DbUpdateException ex)
        {
            // Lost the race to redeem this token. Whoever won it wrote the row; re-read it and
            // answer on the same terms a sequential replay would get.
            await using var reread = await factory.CreateDbContextAsync(ct);
            var winner = await reread.PurchaseRedemptions.AsNoTracking()
                .FirstOrDefaultAsync(x => x.PurchaseToken == purchaseToken, ct);
            if (winner is not null)
                return await ReplayAsync(winner, deviceId, ct);

            // Not a duplicate token after all — the insert failed for some other reason (a disk
            // error, a constraint this table doesn't expect) and no competing row exists to explain
            // it. ValidationUnavailable tells the caller "as if Google were unreachable", which is
            // the right retry behaviour, but that label would otherwise hide a payment-path failure
            // that has nothing to do with Google from whoever reads the logs.
            logger?.LogError(ex,
                "Purchase redemption insert failed for product {ProductId}, and re-reading found no " +
                "competing row — not a duplicate-token race.", productId);
            return await RefusedAsync(BillingOutcome.ValidationUnavailable, deviceId, ct);
        }

        // The marker row above is committed. If this grant were cancelled by the caller's token,
        // the token would be recorded as redeemed while the coins never arrived, and every retry
        // would find the row and return success forever — the record and the grant would have
        // diverged. CancellationToken.None, matching DeviceSeed, ProfileGrant and PromoRedemption.
        int balance;
        try
        {
            balance = await coins.GrantAsync(deviceId, pack.Analyses, CancellationToken.None);
        }
        catch (Exception ex)
        {
            // A throw here is the same stranding risk as a cancellation, but worse: unlike a
            // cancelled grant (guaranteed to still land, see the comment above), a thrown grant
            // definitely did not deliver the coins, and every retry would take ReplayAsync above
            // and report "granted: true" against a balance that never included them — permanently.
            // Deleting the marker row is only safe because GrantAsync is now a single atomic UPSERT
            // (see CoinStore.GrantAsync): a throw from it means nothing committed, so there is no
            // partial grant this delete could double up on retry. Against the old read-modify-write
            // implementation an exception raised after a successful SaveChangesAsync commit would
            // make this delete unsafe — do not restore this pattern without that guarantee.
            //
            // The realistic reason GrantAsync throws at all is "the database is unavailable" —
            // exactly the condition under which the delete below is also likely to fail. So: log
            // first, before attempting the delete, so the diagnostic record (order id, device id)
            // exists no matter what happens next; guard the delete in its own try/catch so its
            // failure cannot replace the grant's exception or stop it propagating; and rethrow the
            // original exception either way, never the delete's.
            logger?.LogError(ex,
                "Coin grant failed for order {OrderId}, device {DeviceId}, product {ProductId} after " +
                "the purchase redemption marker row had already committed. Deleting the marker row so " +
                "a retry redeems for real instead of replaying a grant that never happened.",
                validation.OrderId, deviceId, productId);

            try
            {
                await using var cleanup = await factory.CreateDbContextAsync(CancellationToken.None);
                cleanup.PurchaseRedemptions.Remove(new PurchaseRedemption { PurchaseToken = purchaseToken });
                await cleanup.SaveChangesAsync(CancellationToken.None);
            }
            catch (Exception cleanupEx)
            {
                // The marker row survives. This purchase is now stranded — every retry will find
                // the row and replay "granted: true" against coins that were never added — and
                // needs manual attention. This is logged separately, never in place of the original
                // grant failure above.
                logger?.LogError(cleanupEx,
                    "Could not delete the purchase redemption marker row for token {PurchaseToken} " +
                    "after the coin grant for it failed. This purchase is now stranded and needs " +
                    "manual attention.", purchaseToken);
            }

            throw;
        }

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

    // A same-device replay can land in the window between the winning request's marker row
    // committing and that request's own CancellationToken.None grant landing (see RedeemAsync
    // above) — GetBalanceAsync here can then read a balance that does not yet include this
    // purchase's coins, even though this method reports Granted. That is not a bug to "fix" by
    // moving the grant earlier: the grant is guaranteed to land (that guarantee is the whole point
    // of CancellationToken.None), so the balance is momentarily stale, not wrong, and the next read
    // — including the replay a retried request would perform — self-heals.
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
