namespace CoreChoice.Server.Endpoints;

/// <summary>
/// Shared execution guard for compensating actions (coin refunds, receipt restores) that must
/// never let their own failure change the response they are protecting. A compensating action is
/// not itself allowed to turn a handled 502/503 into a bare 500 — that would make the failure
/// worse than the one it was trying to recover from, on top of already needing the same recovery.
/// Logged at Error, not Warning, unlike a usage-log write's guard: this failure means a coin or
/// receipt genuinely was NOT returned, and nothing else will ever notice on its own — a real, if
/// rare, amount now owed rather than a merely missed log line.
///
/// Callers pass the compensating action itself already bound to <see cref="CancellationToken.None"/>
/// — a compensating action must never be cancellable by the failure that triggered it, or it
/// inherits the exact window it exists to close.
/// </summary>
internal static class CompensationGuard
{
    public static async Task RunAsync(
        Func<Task> compensate, string deviceHash, ILogger logger, string? detail = null)
    {
        try
        {
            await compensate();
        }
        catch (Exception ex)
        {
            logger.LogError(ex,
                "Failed to compensate device {DeviceHash}{Detail}; the coin or receipt was NOT " +
                "returned and needs a manual fix.", deviceHash, detail is null ? "" : $" ({detail})");
        }
    }
}
