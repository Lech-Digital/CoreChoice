using CoreChoice.Presentation;

namespace CoreChoice;

/// <summary>
/// The root shown on first launch, before <see cref="AppShell"/> and its tab bar exist at all:
/// no flyout, no tab bar, one <see cref="ShellContent"/> holding the single injected
/// <see cref="OnboardingPage"/> — constructed from DI exactly as <see cref="AppShell"/> constructs
/// its five tab roots, so <see cref="OnboardingViewModel"/> arrives by constructor injection
/// rather than an ambiguous Activator.CreateInstance path.
///
/// This class does not itself decide what replaces it: it only forwards the page's own
/// <see cref="OnboardingPage.Completed"/> as its own <see cref="Completed"/>, leaving the actual
/// root-page swap to <c>App</c> — the composition root, and the one place that already knows how
/// to build a fresh <see cref="AppShell"/> from the container.
/// </summary>
public partial class OnboardingShell : Shell
{
    public OnboardingShell(OnboardingPage page)
    {
        InitializeComponent();

        Items.Add(new ShellContent { Content = page });

        // The outcome is forwarded, not dropped. It used to be discarded here on the grounds that
        // both outcomes swap the root to AppShell identically — true, but it meant the last
        // screen's "Take the test" button landed a brand-new person on the Ask tab with the test
        // never opened. That is the same defect OnboardingCompletionRouting was written to fix for
        // Settings' re-entry; first launch simply never got it. App.OnOnboardingCompleted now asks
        // that same helper what to do.
        page.Completed += (_, outcome) => Completed?.Invoke(this, outcome);
    }

    public event EventHandler<OnboardingOutcome>? Completed;
}
