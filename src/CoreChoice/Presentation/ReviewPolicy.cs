namespace CoreChoice.Presentation;

/// <summary>
/// When to ask for a Google Play review. MAUI-free by design, like <see cref="BackNavigation"/>,
/// so <c>CoreChoice.App.Tests</c> links it by source.
///
/// The caller only ever asks at a moment that went right: the person said "That settles it" on an
/// answer, or came back to a saved answer. Never at launch, never while an analysis is being
/// written, never on an error, a refusal or the support screen. This rule adds the rest: only once
/// the person has received a few answers, at most once per app version, and never twice within
/// <see cref="BetweenAsks"/>. Play itself limits how often its dialog really shows, and nobody is
/// filtered by what they might rate.
/// </summary>
public static class ReviewPolicy
{
    /// <summary>The second answer is the first sign the app is worth coming back to.</summary>
    public const int MinimumAnswers = 2;

    public static readonly TimeSpan BetweenAsks = TimeSpan.FromDays(90);

    public static bool ShouldAsk(
        int answersReceived, DateTimeOffset now, DateTimeOffset? lastAskedAt, string? lastAskedVersion, string currentVersion) =>
        answersReceived >= MinimumAnswers
        && lastAskedVersion != currentVersion
        && (lastAskedAt is not { } last || now - last >= BetweenAsks);
}
