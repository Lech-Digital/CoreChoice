using CoreChoice.Server.Data;
using Microsoft.EntityFrameworkCore;

namespace CoreChoice.Server.Services;

internal interface ICoinStore
{
    Task<int> GetBalanceAsync(Guid deviceId, CancellationToken ct = default);

    /// <summary>Seeds the device on first contact and returns the balance. Safe to call repeatedly.</summary>
    Task<int> EnsureDeviceAsync(Guid deviceId, int initialCoins, CancellationToken ct = default);

    /// <summary>Atomically deducts <paramref name="amount"/>. False when the balance cannot cover it.</summary>
    Task<bool> TrySpendAsync(Guid deviceId, int amount, CancellationToken ct = default);

    /// <summary>Returns coins after a paid operation failed.</summary>
    Task RefundAsync(Guid deviceId, int amount, CancellationToken ct = default);

    /// <summary>Adds coins, creating the row if needed. Returns the new balance.</summary>
    Task<int> GrantAsync(Guid deviceId, int amount, CancellationToken ct = default);
}

internal sealed class SqliteCoinStore(IDbContextFactory<ServerDbContext> factory) : ICoinStore
{
    public async Task<int> GetBalanceAsync(Guid deviceId, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var row = await db.Coins.AsNoTracking().FirstOrDefaultAsync(x => x.DeviceId == deviceId, ct);
        return row?.Balance ?? 0;
    }

    public async Task<int> EnsureDeviceAsync(Guid deviceId, int initialCoins, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var existing = await db.Coins.AsNoTracking().FirstOrDefaultAsync(x => x.DeviceId == deviceId, ct);
        if (existing is not null) return existing.Balance;

        var now = DateTimeOffset.UtcNow;
        db.Coins.Add(new DeviceCoins
        {
            DeviceId = deviceId,
            Balance = initialCoins,
            CreatedAt = now,
            UpdatedAt = now,
        });

        try
        {
            await db.SaveChangesAsync(ct);
            return initialCoins;
        }
        catch (DbUpdateException)
        {
            // A concurrent first contact already seeded this device. Return what was persisted
            // rather than failing: both callers asked the same question and deserve the answer.
            return await GetBalanceAsync(deviceId, ct);
        }
    }

    public async Task<bool> TrySpendAsync(Guid deviceId, int amount, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);

        // One statement, evaluated by the database. A read-then-write here loses the double-tap
        // race, which is the realistic way a person spends a coin they do not have.
        // Raw SQL bypasses EF's value converters entirely, so UpdatedAt is written as UTC ticks
        // (a long) explicitly here, matching the HasConversion(Ticks.To, Ticks.From) that
        // OnModelCreating applies to every tracked write of this column — otherwise this statement
        // would leave the column mixing two different on-disk representations.
        var affected = await db.Database.ExecuteSqlRawAsync(
            """
            UPDATE "Coins" SET "Balance" = "Balance" - {0}, "UpdatedAt" = {1}
            WHERE "DeviceId" = {2} AND "Balance" >= {0}
            """,
            [amount, DateTimeOffset.UtcNow.UtcTicks, deviceId], ct);

        return affected > 0;
    }

    public async Task RefundAsync(Guid deviceId, int amount, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        // Same reasoning as TrySpendAsync above: written as ticks, not DateTimeOffset, to agree
        // with the column's value conversion.
        await db.Database.ExecuteSqlRawAsync(
            """
            UPDATE "Coins" SET "Balance" = "Balance" + {0}, "UpdatedAt" = {1}
            WHERE "DeviceId" = {2}
            """,
            [amount, DateTimeOffset.UtcNow.UtcTicks, deviceId], ct);
    }

    public async Task<int> GrantAsync(Guid deviceId, int amount, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);

        // One statement, evaluated by the database, same reasoning as TrySpendAsync above: a
        // read-then-write here loses one side of two concurrent grants to the same device, and the
        // loss is invisible to whoever caused it — the PurchaseRedemptions marker row already
        // committed saying the coins were granted. SQLite's UPSERT creates the row on first
        // contact and increments it otherwise; RETURNING reads back the resulting balance from the
        // same statement, so there is no separate SELECT for a concurrent writer to race against.
        // Same ticks-not-DateTimeOffset reasoning as TrySpendAsync/RefundAsync above.
        var now = DateTimeOffset.UtcNow.UtcTicks;
        var balances = await db.Database.SqlQueryRaw<int>(
            """
            INSERT INTO "Coins" ("DeviceId", "Balance", "CreatedAt", "UpdatedAt")
            VALUES ({0}, {1}, {2}, {2})
            ON CONFLICT("DeviceId") DO UPDATE SET
                "Balance" = "Balance" + {1},
                "UpdatedAt" = {2}
            RETURNING "Balance"
            """,
            deviceId, amount, now).ToListAsync(ct);

        return balances[0];
    }
}
