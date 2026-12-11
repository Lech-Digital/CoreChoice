using CoreChoice.Services;
using Microsoft.Maui.ApplicationModel;

namespace CoreChoice.Presentation;

/// <summary>
/// "Appearance" (artboard 9) — the only screen in the app where a palette or light/dark/system
/// choice can be made. Its own bottom tab (Settings), rather than a small affordance tucked into
/// another screen; it is never offered during onboarding, so someone who came here because choice
/// exhausts them is not asked a six-way appearance question before they have used the app once.
/// </summary>
public partial class SettingsPage : ContentPage
{
    private readonly SettingsViewModel _viewModel;
    private readonly Func<OnboardingPage> _onboardingPageFactory;

    public SettingsPage(SettingsViewModel viewModel, Func<OnboardingPage> onboardingPageFactory)
    {
        InitializeComponent();
        _viewModel = viewModel;
        _onboardingPageFactory = onboardingPageFactory;
        BindingContext = viewModel;

        // Read from the csproj-generated manifest, not a literal here, so this can't drift from
        // ApplicationDisplayVersion — see SettingsCopy.AboutVersionLabel's own doc.
        VersionLabel.Text = SettingsCopy.AboutVersionLabel(AppInfo.Current.VersionString);
        AboutHeadlineLabel.Text = SettingsCopy.AboutHeadline;
        AboutBodyLabel.Text = SettingsCopy.AboutBody;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await _viewModel.LoadAsync();
    }

    /// <summary>
    /// Re-entry into onboarding: a fresh <see cref="OnboardingPage"/> (a new instance every tap,
    /// so it always starts at screen one) pushed MODALLY over the already-running
    /// <c>AppShell</c> rather than a root-page swap back to <c>OnboardingShell</c> — a root swap
    /// could strand someone outside the tab bar if anything went wrong getting back to
    /// <c>AppShell</c>. Popping the modal on <see cref="OnboardingPage.Completed"/> always returns
    /// here first, to the tab this was opened from, and never touches
    /// <c>IOnboardingStore.HasSeenOnboarding</c> itself — <see cref="OnboardingViewModel.Skip"/>/
    /// <see cref="OnboardingViewModel.Finish"/> already did, and this page has no reason to. From
    /// here, <see cref="OnboardingCompletionRouting.ShouldOpenTest"/> decides whether that is the
    /// end of it (skipped) or the person should be handed straight on to <c>TestIntroPage</c>
    /// (finished) — the row that opened this only ever promised "Take the test" / "Resume" /
    /// "Retake the test", and popping back to Settings without ever opening the test was the
    /// reported defect.
    ///
    /// <see cref="_wasRetakeEntry"/> is captured here, before the modal opens, from
    /// <see cref="SettingsViewModel.HasCompletedProfile"/> — the same condition that put "Retake
    /// the test" on the row in the first place. When that hand-off happens, it rides along as the
    /// "Retake" navigation parameter, so <c>TestIntroPage</c> knows this visit means "start over",
    /// not "show me what I already have" — see <c>TestIntroViewModel.RetakeRequested</c>'s own doc.
    /// Without it, a completed profile made <c>TestIntroPage</c> show — or auto-navigate to —
    /// <c>ProfilePage</c> instead of ever reopening the test, which was the second half of the
    /// reported defect: the retake mechanism this row promises was unreachable from here.
    /// </summary>
    private bool _wasRetakeEntry;

    private async void OnOnboardingEntryTapped(object? sender, EventArgs e)
    {
        _wasRetakeEntry = _viewModel.HasCompletedProfile;

        var page = _onboardingPageFactory();
        page.Completed += OnOnboardingPageCompleted;
        await Navigation.PushModalAsync(page);
    }

    private async void OnOnboardingPageCompleted(object? sender, OnboardingOutcome outcome)
    {
        if (sender is OnboardingPage page)
            page.Completed -= OnOnboardingPageCompleted;

        await Navigation.PopModalAsync();

        if (!OnboardingCompletionRouting.ShouldOpenTest(outcome))
            return;

        if (_wasRetakeEntry)
        {
            await Shell.Current.GoToAsync($"//{nameof(TestIntroPage)}", new Dictionary<string, object>
            {
                ["Retake"] = true,
            });
        }
        else
        {
            await Shell.Current.GoToAsync($"//{nameof(TestIntroPage)}");
        }
    }

    private void OnDarkTapped(object? sender, EventArgs e) => _viewModel.Select(ThemeMode.Dark);

    private void OnLightTapped(object? sender, EventArgs e) => _viewModel.Select(ThemeMode.Light);

    private void OnSystemTapped(object? sender, EventArgs e) => _viewModel.Select(ThemeMode.System);

    private void OnConsideredTapped(object? sender, EventArgs e) => _viewModel.Select(Palette.Considered);

    private void OnComposedTapped(object? sender, EventArgs e) => _viewModel.Select(Palette.Composed);

    private void OnStillTapped(object? sender, EventArgs e) => _viewModel.Select(Palette.Still);

    private void OnLanguageSystemTapped(object? sender, EventArgs e) => _viewModel.SelectLanguage(string.Empty);

    private void OnLanguageEnglishTapped(object? sender, EventArgs e) => _viewModel.SelectLanguage("en");

    private void OnLanguagePolishTapped(object? sender, EventArgs e) => _viewModel.SelectLanguage("pl");
}
