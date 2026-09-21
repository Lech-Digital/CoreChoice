using CoreChoice.Server.Data;
using Microsoft.EntityFrameworkCore;

namespace CoreChoice.Server.Services;

/// <summary>
/// Issues and redeems the single-use token that guards one free revision per analysis. Mirrors
/// <see cref="IFramingReceiptStore"/> deliberately — same shape, same reasoning.
/// </summary>
internal interface IRevisionTokenStore
{
    /// <summary>Records that an analysis was returned, and its free revision is available. Returns the token.</summary>
    Task<Guid> IssueAsync(Guid deviceId, CancellationToken ct = default);

    /// <summary>
    /// Consumes a token. Succeeds exactly once per token, and only for the device it was issued to —
    /// the free revision is worth a Gemini call, so it must not be spendable twice or by anyone else.
    /// </summary>
    Task<bool> TryConsumeAsync(Guid token, Guid deviceId, CancellationToken ct = default);
}

internal sealed class SqliteRevisionTokenStore(IDbContextFactory<ServerDbContext> factory)
    : IRevisionTokenStore
{
    public async Task<Guid> IssueAsync(Guid deviceId, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var token = Guid.NewGuid();
        db.RevisionTokens.Add(new RevisionToken
        {
            Token = token,
            DeviceId = deviceId,
            Consumed = false,
            IssuedAt = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync(ct);
        return token;
    }

    // One conditional UPDATE: a read-then-write here would let two concurrent revisions of the
    // same analysis both pass the check and both spend a Gemini call the person was promised once.
    public async Task<bool> TryConsumeAsync(Guid token, Guid deviceId, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var affected = await db.Database.ExecuteSqlInterpolatedAsync(
            $"""UPDATE "RevisionTokens" SET "Consumed" = 1 WHERE "Token" = {token} AND "DeviceId" = {deviceId} AND "Consumed" = 0""",
            ct);
        return affected == 1;
    }
}
