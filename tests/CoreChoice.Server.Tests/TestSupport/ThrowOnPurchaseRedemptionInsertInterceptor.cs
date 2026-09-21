using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace CoreChoice.Server.Tests;

/// <summary>
/// Throws when a command inserts into "PurchaseRedemptions", simulating a failure that is NOT a
/// duplicate-token race (a disk error, a constraint this table doesn't expect) — the branch in
/// <c>SqliteBillingStore.RedeemAsync</c>'s <c>catch (DbUpdateException)</c> that re-reads for a
/// competing row, finds none, and answers <see cref="CoreChoice.Server.Services.BillingOutcome.ValidationUnavailable"/>
/// rather than treating every insert failure as a lost race. Same reasoning and hook point as
/// <see cref="ThrowOnUsageLogInsertInterceptor"/>: EF Core's SQLite provider always opens a reader
/// for an INSERT, so <see cref="DbCommandInterceptor"/>'s NonQuery overrides never fire for it.
/// </summary>
internal sealed class ThrowOnPurchaseRedemptionInsertInterceptor : DbCommandInterceptor
{
    public override InterceptionResult<DbDataReader> ReaderExecuting(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
    {
        if (command.CommandText.Contains("INSERT INTO \"PurchaseRedemptions\"", StringComparison.Ordinal))
            throw new InvalidOperationException("Simulated disk failure writing the purchase redemption.");

        return base.ReaderExecuting(command, eventData, result);
    }

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
        CancellationToken cancellationToken = default)
    {
        if (command.CommandText.Contains("INSERT INTO \"PurchaseRedemptions\"", StringComparison.Ordinal))
            throw new InvalidOperationException("Simulated disk failure writing the purchase redemption.");

        return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
    }
}
