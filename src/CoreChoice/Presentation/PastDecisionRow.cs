using CoreChoice.Application;
using CoreChoice.Services;
using CoreChoice.Localization;

namespace CoreChoice.Presentation;

/// <summary>
/// One row on the Answers tab. Carries only what a row needs to be recognised — both options,
/// when it was asked, and the verdict label — never the raw confidence number: this app's rule
/// that a percentage never reaches a screen (see <see cref="VerdictLabel"/>'s own doc) applies to
/// every screen that shows a past decision, not only the one it was first answered on.
/// </summary>
/// <summary><paramref name="OptionsSummary"/> joins every option in the dilemma (two or three),
/// so a three-option decision's row never silently drops the one that does not fit
/// <paramref name="OptionA"/>/<paramref name="OptionB"/>'s fixed pair. Those two are kept for
/// whatever else still reads them, but <c>AnswersPage.xaml</c>'s row uses the summary.</summary>
public sealed record PastDecisionRow(
    long Id, string OptionA, string OptionB, string OptionsSummary, string AskedAtDisplay, string Verdict,
    bool IsRevised = false)
{

    public static PastDecisionRow From(PastDecision decision) => From(decision, TimeZoneInfo.Local);

    /// <summary>Test-only seam: asserting against <see cref="TimeZoneInfo.Local"/> would make a
    /// test as blind to a wrong-timezone bug as the code it exists to catch, on any test runner
    /// that happens to sit in UTC. This overload takes the zone explicitly instead.</summary>
    internal static PastDecisionRow From(PastDecision decision, TimeZoneInfo timeZone) => new(
        decision.Id,
        decision.Dilemma.Options[0],
        decision.Dilemma.Options[1],
        DateLabels.JoinOptions(decision.Dilemma.Options),
        FormatAskedAt(decision.AskedAt, timeZone),
        VerdictLabel.For(decision.Analysis.Confidence),
        decision.IsRevised);

    /// <summary>
    /// Converts to the person's own local time before formatting. Every <see cref="PastDecision.AskedAt"/>
    /// this app stores is <c>DateTimeOffset.UtcNow</c> (see <c>SqliteDecisionHistory.RecordAsync</c>) —
    /// formatting it directly, as this used to, showed the UTC clock time labelled as though it
    /// were local: an answer asked at 16:45 CEST read back on the Answers list as "2:45 PM", two
    /// hours in the past for anyone east of UTC.
    /// </summary>
    private static string FormatAskedAt(DateTimeOffset askedAt, TimeZoneInfo timeZone) =>
        DateLabels.Format(askedAt, timeZone, withYear: true);
}

/// <summary>
/// When something was asked or saved, and the "A vs B" line, in the language in effect. English
/// keeps its fixed US-style pattern ("Sep 17, 2026 at 1:46 PM") on the invariant culture, exactly
/// as before; Polish uses Polish month names and a 24-hour clock ("17 wrz 2026 o 13:46").
/// </summary>
public static class DateLabels
{
    public static string Format(DateTimeOffset at, TimeZoneInfo timeZone, bool withYear)
    {
        var local = TimeZoneInfo.ConvertTime(at, timeZone);
        return Lang.IsPolish
            ? local.ToString(withYear ? "d MMM yyyy 'o' HH:mm" : "d MMM 'o' HH:mm", Lang.Culture)
            : local.ToString(withYear ? "MMM d, yyyy 'at' h:mm tt" : "MMM d 'at' h:mm tt",
                System.Globalization.CultureInfo.InvariantCulture);
    }

    public static string JoinOptions(IEnumerable<string> options) =>
        string.Join(Lang.Pick(" vs ", " czy "), options);
}
