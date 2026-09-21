using System.ComponentModel;
using CoreChoice.Domain;

namespace CoreChoice.Presentation;

/// <summary>
/// The fifty-item test, three statements at a time ("The 50 items" in the design). Every tap
/// persists immediately through <see cref="TestViewModel.AnswerAsync"/>; this page never batches
/// answers, so nothing is lost if the person is interrupted mid-page.
/// </summary>
public partial class TestPage : ContentPage
{
    private readonly TestViewModel _viewModel;

    public TestPage(TestViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        BindingContext = viewModel;
        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await _viewModel.LoadAsync();
        UpdateProgress();
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(TestViewModel.DisplayPosition))
            UpdateProgress();
    }

    /// <summary>
    /// Sizes the two-column progress track by star-weighting its columns with
    /// <see cref="TestViewModel.DisplayPosition"/> and the remaining count, so the accent segment
    /// always covers exactly DisplayPosition/TotalCount of the full width regardless of device size
    /// — the XAML equivalent of the artboard's percentage width, without hard-coding a pixel value
    /// that would only be right at 390px. Driven by DisplayPosition rather than AnsweredCount for
    /// the same reason the header counter is — see DisplayPosition's own doc: this hairline used to
    /// visibly disagree with the header once BackAsync could show an earlier page, since AnsweredCount
    /// does not move just because an earlier page came back on screen.
    /// </summary>
    private void UpdateProgress()
    {
        var position = _viewModel.DisplayPosition;
        var total = _viewModel.TotalCount;

        FillColumn.Width = new GridLength(position, GridUnitType.Star);
        RestColumn.Width = new GridLength(Math.Max(total - position, 0.0001), GridUnitType.Star);
    }

    private async void OnLikertClicked(object? sender, EventArgs e)
    {
        if (sender is not Button { BindingContext: TestItem item } button) return;
        if (!int.TryParse((string?)button.CommandParameter, out var response)) return;

        await _viewModel.AnswerAsync(item.Number, response);
    }

    private async void OnAdvanceClicked(object? sender, EventArgs e)
    {
        var complete = await _viewModel.AdvanceAsync();

        // Never reach ProfilePage speculatively: only once every one of the fifty items carries
        // an answer does AdvanceAsync return true, which is ProfileViewModel.LoadAsync's
        // documented precondition (it throws IncompleteProfileException otherwise).
        if (complete)
            await Shell.Current.GoToAsync(nameof(ProfilePage));
    }

    private async void OnBackTapped(object? sender, EventArgs e) =>
        await _viewModel.BackAsync();

    private async void OnPauseTapped(object? sender, EventArgs e)
    {
        // Nothing to save here: every answer already persisted the moment it was tapped, so
        // leaving is simply a navigation, not a checkpoint.
        await Shell.Current.GoToAsync("..");
    }

    /// <summary>
    /// "How to answer" — one help affordance about the test in general, deliberately not fifty
    /// per-item explainers. IPIP-50's validity depends on people answering each statement as
    /// worded, on instinct; explaining what an item "really means" would bias the response, which
    /// is exactly what the intro screen's own "answer quickly" guidance exists to avoid. This modal
    /// only ever talks about how to use the 1-5 scale, never about what any specific item means.
    ///
    /// Rendered through <see cref="Controls.InfoDialog"/>, this app's own themed overlay — not
    /// <c>DisplayAlertAsync</c>, which renders Android's stock Material dialog in the middle of an
    /// otherwise carefully themed dark app. See <c>ProfilePage</c>'s retake confirmation for the
    /// same discipline applied to a confirm/cancel dialog.
    /// </summary>
    private async void OnHelpTapped(object? sender, EventArgs e) =>
        await HelpDialog.ShowAsync(
            "How to answer",
            "1 is very inaccurate, 5 is very accurate, and 3 is a genuine answer, not a dodge.\n\n" +
            "Nothing here is graded, and there is no right response, only an honest one.\n\n" +
            "Answer for how you usually are, not how you feel today and not how you would like to be.\n\n" +
            "Go with your first instinct. It tends to read truer than a considered one.\n\n" +
            "You can stop anywhere; it remembers exactly which question you were on.",
            "Got it");
}
