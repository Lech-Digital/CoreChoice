using CoreChoice.Server.Data;
using Microsoft.EntityFrameworkCore;

namespace CoreChoice.Server.Services;

internal interface IFramingReceiptStore
{
    /// <summary>Records that a framing was paid for. Returns the receipt id.</summary>
    Task<Guid> IssueAsync(Guid deviceId, CancellationToken ct = default);

    /// <summary>
    /// Consumes a receipt. True exactly once per receipt, and only for the device that paid for
    /// it — a receipt is worth a coin, so it must not be spendable twice or by anyone else.
    /// </summary>
    Task<bool> TryRedeemAsync(Guid framingId, Guid deviceId, CancellationToken ct = default);

    /// <summary>
    /// Un-redeems a receipt: the compensating action for a prepaid analysis that failed after
    /// redemption. The receipt is the coin here, so restoring it — rather than minting a fresh
    /// coin — is what keeps the refund invariant intact for the prepaid path. Idempotent (calling
    /// it twice is harmless) and, like <see cref="TryRedeemAsync"/>, a single conditional UPDATE
    /// rather than read-then-write, safe under concurrency.
    /// </summary>
    Task RestoreAsync(Guid framingId, Guid deviceId, CancellationToken ct = default);
}

internal sealed class SqliteFramingReceiptStore(
    IDbContextFactory<ServerDbContext> factory, IClientIpHasher hasher) : IFramingReceiptStore
{
    public async Task<Guid> IssueAsync(Guid deviceId, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);

        var receipt = new FramingReceipt
        {
            Id = Guid.NewGuid(),
            DeviceHash = hasher.HashDevice(deviceId),
            Redeemed = false,
            IssuedAt = DateTimeOffset.UtcNow,
        };

        db.FramingReceipts.Add(receipt);
        await db.SaveChangesAsync(ct);
        return receipt.Id;
    }

    public async Task<bool> TryRedeemAsync(Guid framingId, Guid deviceId, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);

        var hash = hasher.HashDevice(deviceId);

        // Single conditional UPDATE rather than read-then-write: two analyses racing on one receipt
        // must not both see Redeemed == false and both go free.
        var rows = await db.FramingReceipts
            .Where(r => r.Id == framingId && r.DeviceHash == hash && !r.Redeemed)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.Redeemed, true), ct);

        return rows == 1;
    }

    public async Task RestoreAsync(Guid framingId, Guid deviceId, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);

        var hash = hasher.HashDevice(deviceId);

        // Same shape as TryRedeemAsync, mirrored: a single conditional UPDATE, not read-then-write,
        // so it is safe under concurrency and idempotent if called twice (the second call simply
        // matches zero rows because Redeemed is already false).
        await db.FramingReceipts
            .Where(r => r.Id == framingId && r.DeviceHash == hash && r.Redeemed)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.Redeemed, false), ct);
    }
}
