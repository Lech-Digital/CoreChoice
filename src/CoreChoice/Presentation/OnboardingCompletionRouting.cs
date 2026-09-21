namespace CoreChoice.Presentation;

/// <summary>What <see cref="OnboardingPage.Completed"/> is telling its host actually happened —
/// skipped from any screen, or finished from the last one. See that event's own doc for why the
/// page itself does not decide what happens next; a handler reacting to this is what does.</summary>
public enum OnboardingOutcome
{
    Skipped,
    Finished,
}

/// <summary>
/// The pure decision behind <see cref="SettingsPage"/>'s re-entry into onboarding: once the modal
/// <see cref="OnboardingPage"/> it pushed reports <see cref="OnboardingPage.Completed"/>, should the
/// person be handed on to the test itself?
///
/// Only when they actually finished it — "Take the test" tapped from the last screen. Skipping
/// must leave them exactly back on Settings, the screen they asked to retake the test from, never
/// pushed into the test they just declined. Before this existed, <c>SettingsPage</c> only ever
/// popped the modal, so "Retake the test" → three intro screens → "Take the test" landed back on
/// Settings with the test never opened at all — the reported defect.
///
/// Kept free of any Microsoft.Maui.* type, the same discipline as <see cref="BackNavigation"/>, so
/// it can be unit tested directly; <c>SettingsPage.OnOnboardingPageCompleted</c> is only the thin
/// adapter that pops the modal and asks this what to do next.
/// </summary>
public static class OnboardingCompletionRouting
{
    /// <summary>True when finishing the modal should be followed by a hand-off to
    /// <c>TestIntroPage</c> — false (skipped) leaves the person exactly where popping the modal
    /// already put them.</summary>
    public static bool ShouldOpenTest(OnboardingOutcome outcome) => outcome == OnboardingOutcome.Finished;
}
