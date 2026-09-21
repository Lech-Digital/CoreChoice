using System.Data.Common;
using CoreChoice.Server.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace CoreChoice.Server.Tests;

/// <summary>
/// Inserts a competing <see cref="PurchaseRedemption"/> row, through a second connection, the
/// instant the store's own pre-check SELECT against "PurchaseRedemptions" finishes executing —
/// then does nothing on every later command. This is how BillingStoreTests drives the store's
/// <c>catch (DbUpdateException)</c> branch deterministically.
///
/// Two real, independently-scheduled tasks are not a substitute here: a shared in-memory
/// connection gives two simultaneous writers a connection-state error rather than the primary-key
/// conflict the branch exists to handle, and even a file-backed database only gives a genuine race
/// a chance to interleave the "right" way — it is not guaranteed to, so a test built on one would
/// exercise the branch on some runs and silently skip it on others. This interceptor removes the
/// chance element: the competing row is committed synchronously, before the store's own SELECT
/// callback returns, so the store's own later INSERT is guaranteed to collide with it. Requires a
/// file-backed database (not "Filename=:memory:") so the competing connection can see and commit
/// against the same data the store's connection reads.
///
/// Hooked on the reader-executed callback, not the non-query one: EF Core's SQLite provider always
/// opens a reader for a SELECT, so <see cref="DbCommandInterceptor"/>'s NonQuery overrides would
/// never fire for this command — the same reasoning as <see cref="CancelAfterFirstWriteInterceptor"/>.
/// </summary>
internal sealed class InsertCompetingPurchaseRedemptionInterceptor(
    string connectionString, PurchaseRedemption competingRow) : DbCommandInterceptor
{
    private int _fired;

    public override async ValueTask<DbDataReader> ReaderExecutedAsync(
        DbCommand command, CommandExecutedEventData eventData, DbDataReader result,
        CancellationToken cancellationToken = default)
    {
        if (command.CommandText.Contains("FROM \"PurchaseRedemptions\"", StringComparison.Ordinal)
            && Interlocked.Exchange(ref _fired, 1) == 0)
        {
            var options = new DbContextOptionsBuilder<ServerDbContext>().UseSqlite(connectionString).Options;
            await using var db = new ServerDbContext(options);
            db.PurchaseRedemptions.Add(competingRow);
            await db.SaveChangesAsync(CancellationToken.None);
        }

        return await base.ReaderExecutedAsync(command, eventData, result, cancellationToken);
    }
}
