using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace CoreChoice.Server.Tests;

/// <summary>
/// Cancels a caller-supplied <see cref="CancellationTokenSource"/> right after a matching command
/// finishes executing, standing in for a client disconnect landing exactly between an atomic
/// UPDATE committing and whatever runs next — the money-bug window
/// <c>SqliteFramingReceiptStore.TryRedeemAsync</c>'s follow-up read used to inherit. Hooked on the
/// non-query callback because <c>ExecuteUpdateAsync</c>'s UPDATE goes through
/// <see cref="DbCommandInterceptor.NonQueryExecutedAsync"/>, unlike an INSERT (see
/// <see cref="ThrowOnUsageLogInsertInterceptor"/>'s header comment for why those two differ).
/// </summary>
internal sealed class CancelAfterNonQueryInterceptor(string commandTextFragment, CancellationTokenSource cts)
    : DbCommandInterceptor
{
    public override int NonQueryExecuted(DbCommand command, CommandExecutedEventData eventData, int result)
    {
        if (command.CommandText.Contains(commandTextFragment, StringComparison.Ordinal))
            cts.Cancel();

        return base.NonQueryExecuted(command, eventData, result);
    }

    public override async ValueTask<int> NonQueryExecutedAsync(
        DbCommand command, CommandExecutedEventData eventData, int result,
        CancellationToken cancellationToken = default)
    {
        if (command.CommandText.Contains(commandTextFragment, StringComparison.Ordinal))
            cts.Cancel();

        return await base.NonQueryExecutedAsync(command, eventData, result, cancellationToken);
    }
}
