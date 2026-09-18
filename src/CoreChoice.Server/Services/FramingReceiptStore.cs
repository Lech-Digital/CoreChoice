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
}
