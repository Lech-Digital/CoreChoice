namespace CoreChoice.App.Tests;

/// <summary>
/// A fixed, non-UTC offset for the UTC-timestamp-rendering tests (see <c>PastDecisionRowTests</c>,
/// <c>AnswerDetailViewModelTests</c>, <c>DilemmaViewModelTests</c>). Deliberately NOT
/// <see cref="TimeZoneInfo.Local"/>: a test that converts a known UTC instant and compares it
/// against a hardcoded string, or against <c>TimeZoneInfo.Local</c> itself, passes just as well
/// against the old (un-converted) code whenever the machine running it happens to already sit in
/// UTC — exactly the environment most CI runners default to. Using an explicit +02:00 zone (CEST,
/// the exact offset in the bug report's own repro) makes the conversion the thing under test,
/// independent of whatever zone the host machine is actually in.
/// </summary>
internal static class TestTimeZones
{
    public static readonly TimeZoneInfo Cest =
        TimeZoneInfo.CreateCustomTimeZone("Test/CEST+2", TimeSpan.FromHours(2), "Test CEST", "Test CEST");
}
