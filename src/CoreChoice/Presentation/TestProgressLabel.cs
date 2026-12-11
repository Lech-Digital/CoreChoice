using CoreChoice.Localization;

namespace CoreChoice.Presentation;

/// <summary>
/// The label for an entry point into the personality test that has to speak to three different
/// states — never started, partway through, already finished — from the same three numbers
/// <see cref="TestIntroViewModel"/> already derives (<c>AnsweredCount</c>, <c>TotalCount</c>,
/// <c>HasExistingProfile</c>). <see cref="SettingsViewModel"/>'s onboarding row and
/// <see cref="DilemmaViewModel"/>'s post-skip strip both need exactly this label, so the three-way
/// choice is written once here instead of twice more.
///
/// MAUI-free by design, like every other composer in this file's neighbourhood, so it is linked
/// into <c>CoreChoice.App.Tests</c> and asserted on by exact string.
/// </summary>
public static class TestProgressLabel
{
    /// <summary>
    /// "Take the test" with nothing answered yet, "Resume · N of Total" partway through, and
    /// "Retake the test" once a profile has actually been scored from a finished run. A finished
    /// but not-yet-scored test (every item answered, no profile saved) is deliberately treated as
    /// not yet resuming-or-done from this label's point of view — the same edge
    /// <see cref="TestIntroViewModel.ShouldShowProfile"/> guards elsewhere never reaches either
    /// caller of this method before the profile is saved.
    /// </summary>
    public static string For(int answeredCount, int totalCount, bool hasProfile)
    {
        if (hasProfile)
            return Lang.Pick("Retake the test", "Powtórz test");

        if (answeredCount > 0 && answeredCount < totalCount)
            return Lang.Pick($"Resume · {answeredCount} of {totalCount}", $"Wznów · {answeredCount} z {totalCount}");

        return OnboardingCopy.StartTestAction;
    }
}
