namespace CoreChoice.Presentation;

/// <summary>
/// The four-screen onboarding carousel shown on first launch, and re-entered modally from
/// <see cref="SettingsPage"/>. This class only decides what happens to <em>this page</em> — advance,
/// skip, or finish; <see cref="Completed"/> is how it tells whoever hosts it (
/// <c>OnboardingShell</c> on first launch, <c>SettingsPage</c> on re-entry) that either has
/// happened, so each host can react its own way: the shell swaps the app's root page over to
/// <c>AppShell</c>, while a modal re-entry simply pops itself back off, landing exactly where it
/// was. Neither path is decided here — this page has no idea which of the two it is inside.
/// </summary>
public partial class OnboardingPage : ContentPage
{
    private readonly OnboardingViewModel _viewModel;

    public OnboardingPage(OnboardingViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        BindingContext = viewModel;
    }

    /// <summary>Raised once, the moment onboarding ends — by skipping from any screen or
    /// finishing from the last one. Both paths already mark <c>IOnboardingStore.HasSeenOnboarding</c>
    /// via <see cref="OnboardingViewModel.Skip"/>/<see cref="OnboardingViewModel.Finish"/> before
    /// this fires, so a handler reacting to it never needs to touch the store itself.</summary>
    public event EventHandler? Completed;

    private void OnPrimaryClicked(object? sender, EventArgs e)
    {
        if (_viewModel.IsLastScreen)
        {
            _viewModel.Finish();
            Completed?.Invoke(this, EventArgs.Empty);
        }
        else
        {
            _viewModel.Advance();
        }
    }

    private void OnSkipTapped(object? sender, EventArgs e)
    {
        _viewModel.Skip();
        Completed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Placeholder entrance for a newly realised screen's content — replaced with the
    /// staggered fade/translate entrance once motion lands (see this file's own future revision);
    /// for now every element is simply shown at full opacity in its resting position.</summary>
    private void OnScreenContentLoaded(object? sender, EventArgs e)
    {
    }
}
