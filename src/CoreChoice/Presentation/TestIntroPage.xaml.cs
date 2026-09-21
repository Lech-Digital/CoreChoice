namespace CoreChoice.Presentation;

/// <summary>
/// The screen shown before the test starts ("Before the test" in the design), and the root
/// content of the bottom tab bar's Profile tab. Tells a first-timer apart from someone resuming a
/// partly answered test or retaking a finished one, and points the primary button at the right
/// next screen for each: <see cref="TestPage"/> for a fresh start or a resume, straight to
/// <see cref="ProfilePage"/> for a finished test — there is no reason to walk someone back through
/// fifty already-answered items.
///
/// As the Profile tab's root, this page must never let the tab land on <see cref="ProfilePage"/>
/// speculatively (see that page's view model's own doc on why): <see cref="OnAppearing"/> only
/// auto-navigates there once <see cref="TestIntroViewModel.ShouldShowProfile"/> says it is safe,
/// and only the first time this appearance happens per launch — <see cref="_autoNavigatedToProfile"/>
/// stops it from re-firing every time the person backs out of the profile screen to this one.
///
/// <see cref="ApplyQueryAttributes"/> receives one more signal: whether this particular visit was
/// reached from Settings' "Retake the test" row (<c>SettingsPage.OnOnboardingPageCompleted</c>
/// passes it once the re-entered onboarding finishes). With a completed profile already on the
/// phone, <see cref="TestIntroViewModel.ShouldShowProfile"/> would otherwise be true and this page
/// would show — or auto-navigate to — the very profile the person just said they want to redo.
/// <see cref="TestIntroViewModel.RetakeRequested"/> suppresses that for exactly this visit, and
/// <see cref="OnStartClicked"/> confirms (the same themed <see cref="Controls.ConfirmationDialog"/>
/// <see cref="ProfilePage"/> uses, never <c>DisplayAlertAsync</c>) and clears the old answers
/// before opening <see cref="TestPage"/> — otherwise it would resume a "finished" test at
/// question fifty with nothing left to answer.
/// </summary>
public partial class TestIntroPage : ContentPage, IQueryAttributable
{
    private readonly TestIntroViewModel _viewModel;
    private bool _autoNavigatedToProfile;

    public TestIntroPage(TestIntroViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        BindingContext = viewModel;
    }

    /// <summary>Reads the "Retake" intent Settings' onboarding re-entry passes along. Reset on
    /// every navigation into this page (not just when the key is present) so the flag never
    /// bleeds into a later, ordinary visit that carries no such intent — e.g. the Profile tab's
    /// own root navigation, which never sets it.</summary>
    public void ApplyQueryAttributes(IDictionary<string, object> query) =>
        _viewModel.RetakeRequested = query.TryGetValue("Retake", out var value) && value is true;

    protected override async void OnAppearing()
    {
        base.OnAppearing();

        await _viewModel.LoadAsync();

        StartButton.Text = _viewModel switch
        {
            { RetakeRequested: true } => "Retake the test",
            { ShouldShowProfile: true } => "View your profile",
            { IsResuming: true } => $"Resume · {_viewModel.AnsweredCount} of {_viewModel.TotalCount}",
            _ => "Begin",
        };

        if (_viewModel.ShouldShowProfile && !_autoNavigatedToProfile)
        {
            _autoNavigatedToProfile = true;
            await Shell.Current.GoToAsync(nameof(ProfilePage));
        }
    }

    private async void OnStartClicked(object? sender, EventArgs e)
    {
        if (_viewModel.RetakeRequested)
        {
            var confirmed = await RetakeConfirmation.ShowAsync(
                "Retake the test?",
                "This clears your fifty answers — about ten minutes of work — so you can start over. Your current profile stays exactly as it is until you finish the new one.",
                "Keep this profile",
                "Retake");

            if (!confirmed)
                return;

            await _viewModel.RetakeAsync();
            await Shell.Current.GoToAsync(nameof(TestPage));
            return;
        }

        await Shell.Current.GoToAsync(_viewModel.ShouldShowProfile ? nameof(ProfilePage) : nameof(TestPage));
    }

    private async void OnAskAQuestionTapped(object? sender, EventArgs e) =>
        await Shell.Current.GoToAsync($"//{nameof(DilemmaPage)}");
}
