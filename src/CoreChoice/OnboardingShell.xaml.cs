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

        // Both outcomes swap the root over to AppShell identically — see App.OnOnboardingCompleted
        // — so the outcome OnboardingPage.Completed now carries is dropped here on purpose.
        page.Completed += (_, _) => Completed?.Invoke(this, EventArgs.Empty);
    }

    public event EventHandler? Completed;
}
