using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace CoreChoice.Server.Tests;

/// <summary>
/// Throws when a command deletes from "PurchaseRedemptions", simulating the compensating delete in
/// <c>SqliteBillingStore.RedeemAsync</c>'s coin-grant <c>catch</c> block also failing — the
/// realistic case, since the reason <c>GrantAsync</c> throws at all is usually "the database is
/// unavailable", which the delete shares. Proves the original grant exception still surfaces
/// (never the delete's) and that the failed delete is logged as its own, separate event. Overrides
/// both the reader and non-query hook points because unlike an INSERT (see
/// <see cref="ThrowOnPurchaseRedemptionInsertInterceptor"/>), which command shape a DELETE takes in
/// EF Core's SQLite provider is not worth relying on.
/// </summary>
internal sealed class ThrowOnPurchaseRedemptionDeleteInterceptor : DbCommandInterceptor
{
    public override InterceptionResult<DbDataReader> ReaderExecuting(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
    {
        ThrowIfDelete(command);
        return base.ReaderExecuting(command, eventData, result);
    }

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
        CancellationToken cancellationToken = default)
    {
        ThrowIfDelete(command);
        return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
    }

    public override InterceptionResult<int> NonQueryExecuting(
        DbCommand command, CommandEventData eventData, InterceptionResult<int> result)
    {
        ThrowIfDelete(command);
        return base.NonQueryExecuting(command, eventData, result);
    }

    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        ThrowIfDelete(command);
        return base.NonQueryExecutingAsync(command, eventData, result, cancellationToken);
    }

    private static void ThrowIfDelete(DbCommand command)
    {
        if (command.CommandText.Contains("DELETE FROM \"PurchaseRedemptions\"", StringComparison.Ordinal))
            throw new InvalidOperationException("Simulated disk failure deleting the purchase redemption marker row.");
    }
}
