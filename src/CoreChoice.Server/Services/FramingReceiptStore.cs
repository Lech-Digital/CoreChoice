using CoreChoice.Domain;
using CoreChoice.Server.Data;
using Microsoft.EntityFrameworkCore;

namespace CoreChoice.Server.Services;

/// <summary>
/// The result of a redemption attempt. <see cref="RelationshipContext"/> is the framing advisor's
/// own classification, carried back so the analysis endpoint can fold it into its decision without
/// a second read of the row.
///
/// <see cref="Refused"/> carries <see cref="RelationshipContext.None"/>, and that is deliberate
/// rather than incidental: None is the identity of <see cref="RelationshipContexts.MoreSerious"/>,
/// so a request with no receipt at all — the typed path, where the person wrote their own options
/// and never made a framing call — resolves to the analysis model's own classification standing
/// alone, NOT to "nothing was classified". That is the whole reason the analysis call was taught
/// to classify.
/// </summary>
internal sealed record ReceiptRedemption(bool Redeemed, RelationshipContext RelationshipContext)
{
    public static readonly ReceiptRedemption Refused = new(false, RelationshipContext.None);
}

internal interface IFramingReceiptStore
{
    /// <summary>
    /// Records that a framing was paid for. Returns the receipt id. <paramref name="context"/> is
    /// the framing advisor's classification at issue time — never user text — carried so the
    /// analysis endpoint can later re-derive the situation instead of trusting the analysis model's
    /// report alone.
    /// </summary>
    Task<Guid> IssueAsync(Guid deviceId, RelationshipContext context, CancellationToken ct = default);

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
    public async Task<Guid> IssueAsync(Guid deviceId, RelationshipContext context, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);

        var receipt = new FramingReceipt
        {
            Id = Guid.NewGuid(),
            DeviceHash = hasher.HashDevice(deviceId),
            Redeemed = false,
            // Both columns, deliberately. RelationshipContext is the authority from here on, but
            // the superseded bool is kept in step so a rollback to the previously deployed build
            // can still read a receipt this build issued — the migration is additive in both
            // directions, not only forwards.
            Interpersonal = context >= RelationshipContext.DeepEntanglement,
            RelationshipContext = context.ToWire(),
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

        // The classification is set once, at IssueAsync, and never changes afterwards, so reading
        // it here — after the atomic UPDATE above has already decided success — carries no race:
        // this read cannot affect whether the redemption succeeded, only what we report about a
        // redemption that already has.
        //
        // CancellationToken.None on purpose, unlike the UPDATE above: this read sits between the
        // spend committing and DecisionEndpoint.Generate's try block, so nothing here may be
        // cancellable by the request's own token or it inherits a window nothing refunds — a
        // disconnect here would otherwise leave the receipt spent but the flag never reported,
        // with no compensating action able to run. Same rule as every other compensating read in
        // this codebase.
        var row = await db.FramingReceipts.AsNoTracking()
            .Where(r => r.Id == framingId)
            .Select(r => new { r.RelationshipContext, r.Interpersonal })
            .SingleAsync(CancellationToken.None);

        return new ReceiptRedemption(true, Classify(row.RelationshipContext, row.Interpersonal));
    }

    /// <summary>
    /// Reads a receipt's classification, from whichever column actually carries it.
    ///
    /// An empty RelationshipContext means the row was written before that column existed — the
    /// additive migration gives every pre-deploy row that default. For such a row the old bool is
    /// a COMPLETE classification, not an unknown: it meant exactly "interpersonal / not", so
    /// true reads as DeepEntanglement (the cautious reading of what it used to mean, which keeps
    /// the ceiling that receipt earned) and false reads as None. Treating false as anything
    /// graver would clamp every pre-deploy receipt for no reason.
    ///
    /// A NON-empty value this build does not recognise is a different thing entirely — a future
    /// rename, a corrupted row, a successful injection — and <see cref="RelationshipContexts.Parse"/>
    /// resolves it to DeepEntanglement rather than letting it switch the guardrail off.
    /// </summary>
    private static RelationshipContext Classify(string storedContext, bool legacyInterpersonal) =>
        string.IsNullOrEmpty(storedContext)
            ? (legacyInterpersonal ? RelationshipContext.DeepEntanglement : RelationshipContext.None)
            : RelationshipContexts.Parse(storedContext);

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
