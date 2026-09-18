using CoreChoice.Server.Data;
using Microsoft.EntityFrameworkCore;

namespace CoreChoice.Server.Services;

/// <summary>
/// The result of a redemption attempt. <see cref="Interpersonal"/> is only meaningful when
/// <see cref="Redeemed"/> is true — it is the framing advisor's own classification, carried back
/// so the analysis endpoint can fold it into its clamp decision without a second read of the row.
/// </summary>
internal sealed record ReceiptRedemption(bool Redeemed, bool Interpersonal)
{
    public static readonly ReceiptRedemption Refused = new(false, false);
}

internal interface IFramingReceiptStore
{
    /// <summary>
    /// Records that a framing was paid for. Returns the receipt id. <paramref name="interpersonal"/>
    /// is the framing advisor's classification at issue time — never user text — carried so the
    /// analysis endpoint can later re-derive the clamp instead of trusting the model's report alone.
    /// </summary>
    Task<Guid> IssueAsync(Guid deviceId, bool interpersonal, CancellationToken ct = default);

    /// <summary>
    /// Consumes a receipt. Succeeds exactly once per receipt, and only for the device that paid for
    /// it — a receipt is worth a coin, so it must not be spendable twice or by anyone else.
    /// </summary>
    Task<ReceiptRedemption> TryRedeemAsync(Guid framingId, Guid deviceId, CancellationToken ct = default);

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
    public async Task<Guid> IssueAsync(Guid deviceId, bool interpersonal, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);

        var receipt = new FramingReceipt
        {
            Id = Guid.NewGuid(),
            DeviceHash = hasher.HashDevice(deviceId),
            Redeemed = false,
            Interpersonal = interpersonal,
            IssuedAt = DateTimeOffset.UtcNow,
        };

        db.FramingReceipts.Add(receipt);
        await db.SaveChangesAsync(ct);
        return receipt.Id;
    }

    public async Task<ReceiptRedemption> TryRedeemAsync(Guid framingId, Guid deviceId, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);

        var hash = hasher.HashDevice(deviceId);

        // Single conditional UPDATE rather than read-then-write: two analyses racing on one receipt
        // must not both see Redeemed == false and both go free. This is still the entire security
        // decision — nothing below it can turn a refused redemption into a successful one.
        var rows = await db.FramingReceipts
            .Where(r => r.Id == framingId && r.DeviceHash == hash && !r.Redeemed)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.Redeemed, true), ct);

        if (rows != 1) return ReceiptRedemption.Refused;

        // Interpersonal is set once, at IssueAsync, and never changes afterwards, so reading it
        // here — after the atomic UPDATE above has already decided success — carries no race: this
        // read cannot affect whether the redemption succeeded, only what we report about a
        // redemption that already has.
        //
        // CancellationToken.None on purpose, unlike the UPDATE above: this read sits between the
        // spend committing and DecisionEndpoint.Generate's try block, so nothing here may be
        // cancellable by the request's own token or it inherits a window nothing refunds — a
        // disconnect here would otherwise leave the receipt spent but the flag never reported,
        // with no compensating action able to run. Same rule as every other compensating read in
        // this codebase.
        var interpersonal = await db.FramingReceipts.AsNoTracking()
            .Where(r => r.Id == framingId)
            .Select(r => r.Interpersonal)
            .SingleAsync(CancellationToken.None);

        return new ReceiptRedemption(true, interpersonal);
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
