using CoreChoice.Application;
using CoreChoice.Presentation;
using CoreChoice.Services;
using Microsoft.Extensions.DependencyInjection;

namespace CoreChoice;

public partial class App : Microsoft.Maui.Controls.Application
{
    private readonly IServiceProvider _services;

    public App(IServiceProvider services)
    {
        InitializeComponent();
        _services = services;

        // Appearance must be applied here, not from MauiProgram: builder.Build() does not
        // construct App, so Application.Current is still null there and both Apply() and
        // ThemeService's RequestedThemeChanged subscription would silently no-op, leaving
        // every DynamicResource token unresolved. The base Application constructor has
        // already set Application.Current by the time this body runs.
        services.GetRequiredService<ThemeService>().Apply();
    }

    // First launch lands on OnboardingShell, a Shell with no tab bar of its own holding just the
    // injected OnboardingPage; every later launch goes straight to the ordinary tabbed AppShell.
    // Both are DI-constructed, the same way this class's own previous, always-AppShell body was.
    protected override Window CreateWindow(IActivationState? activationState)
    {
        var onboardingStore = _services.GetRequiredService<IOnboardingStore>();

        if (!onboardingStore.HasSeenOnboarding)
        {
            var onboardingShell = _services.GetRequiredService<OnboardingShell>();
            onboardingShell.Completed += OnOnboardingCompleted;
            return new Window(onboardingShell);
        }

        return new Window(CreateAppShell());
    }

    /// <summary>
    /// First launch only: once onboarding finishes or is skipped, the window's root page is
    /// replaced with the ordinary tabbed <see cref="AppShell"/> — a root swap, not a modal
    /// dismiss, since <see cref="OnboardingShell"/> is the window's entire root at this point and
    /// there is nothing underneath it to reveal. Re-entry from <see cref="SettingsPage"/> never
    /// reaches this handler at all: that path pushes a separate <see cref="OnboardingPage"/>
    /// modally over an already-running <see cref="AppShell"/> and pops it back off itself — see
    /// that page's own doc comment.
    /// </summary>
    private void OnOnboardingCompleted(object? sender, EventArgs e)
    {
        if (sender is OnboardingShell shell)
            shell.Completed -= OnOnboardingCompleted;

        if (Windows.Count > 0)
            Windows[0].Page = CreateAppShell();
    }

    // The five tab-root pages are resolved from the container (rather than left for AppShell.xaml's
    // own ShellContent/DataTemplate to construct) so each is guaranteed to receive its view model
    // by constructor injection.
    private AppShell CreateAppShell() => new(
        _services.GetRequiredService<TestIntroPage>(),
        _services.GetRequiredService<DilemmaPage>(),
        _services.GetRequiredService<AnswersPage>(),
        _services.GetRequiredService<CoinsPage>(),
        _services.GetRequiredService<SettingsPage>(),
        _services.GetRequiredService<ICoinLedgerClient>());
}
