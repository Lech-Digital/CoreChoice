using CoreChoice.Application;

namespace CoreChoice.Presentation;

/// <summary>
/// The payoff screen: artboard 6 ("While it thinks") while <see cref="AnalysisViewModel.IsWorking"/>
/// is true, artboard 7 ("The answer") once <see cref="AnalysisViewModel.HasAnalysis"/> is true, and
/// a third state — not covered by either artboard — while <see cref="AnalysisViewModel.HasError"/>
/// is true. The three sections are laid out as overlapping <c>Grid</c> children in
/// <c>AnalysisPage.xaml</c>, each shown or hidden by its own <c>IsVisible</c> binding, so exactly
/// one is ever visible at a time.
///
/// Receives the already-built <see cref="DecisionRequest"/> and the chosen persona's display name
/// through Shell navigation parameters, the same mechanism <see cref="PersonaPage"/> uses to hand
/// the chosen persona back to <see cref="DilemmaPage"/> — passing the request as an object rather
/// than flattening it into a query string keeps its nested value objects (the profile, the
/// dilemma) intact rather than round-tripping them through string parsing.
/// </summary>
public partial class AnalysisPage : ContentPage, IQueryAttributable
{
    private readonly AnalysisViewModel _viewModel;
    private DecisionRequest? _request;
    private bool _hasAsked;

    public AnalysisPage(AnalysisViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        BindingContext = viewModel;
    }

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        if (query.TryGetValue("Request", out var value) && value is DecisionRequest request)
            _request = request;

        if (query.TryGetValue("PersonaDisplayName", out var name) && name is string displayName)
            _viewModel.PersonaDisplayName = displayName;

        // Carried alongside the request exactly like PersonaDisplayName above — see
        // AnalysisViewModel.FramingId's own doc for why this never rides inside the request
        // itself. Absent (or explicitly null, for a manual ask) leaves FramingId at its default
        // of null, which is exactly what a full-price analysis needs.
        if (query.TryGetValue("FramingId", out var framingIdValue) && framingIdValue is Guid framingId)
            _viewModel.FramingId = framingId;

        if (query.TryGetValue("FollowUpAnswered", out var followUpValue) && followUpValue is bool followUpAnswered)
            _viewModel.FollowUpAnswered = followUpAnswered;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();

        // Back onto this page from the support screen — hardware back, or an edge-swipe, since
        // "Go back" itself jumps to the Ask tab's root. There is nothing to show here: the
        // refusal set neither Analysis nor ErrorMessage, so IsWorking, HasAnalysis and HasError
        // are all false and this page would render an entirely blank screen. Re-asking is out of
        // the question (it would spend a coin to be refused again), so treat any return here as
        // the same "go back" the support screen's own button performs. The draft was already
        // cleared at the refusal, so the Ask tab is genuinely empty by the time this lands.
        if (_viewModel.Support is not null)
        {
            await Shell.Current.GoToAsync($"//{nameof(DilemmaPage)}");
            return;
        }

        // Guard against asking twice: OnAppearing fires again when the "Both sides" state is
        // merely toggled or the app is resumed from background, and re-sending an already-paid-for
        // request would spend a second coin for nothing.
        if (_hasAsked || _request is null)
            return;

        _hasAsked = true;
        await _viewModel.AskAsync(_request);

        // A refusal discovered only once the request was already built and sent — the analysis
        // call classified it, not the framing call. Navigate straight to the support screen rather
        // than rendering any of this page's own states: HasAnalysis and HasError are both false
        // here (AskAsync's support branch sets neither), so falling through would leave this page
        // showing nothing at all instead of the refusal.
        if (_viewModel.Support is { } support && _viewModel.SupportKind is { } kind)
        {
            await Shell.Current.GoToAsync(nameof(SupportPage), new Dictionary<string, object>
            {
                ["Support"] = new SupportViewModel(kind, support.Direction, CurrentLanguage.Code()),
            });
        }
    }

    private async void OnRetryClicked(object? sender, EventArgs e) =>
        await _viewModel.RetryAsync();

    /// <summary>
    /// "Both sides" toggles <see cref="AnalysisViewModel.AreBothSidesShown"/> (which also swaps
    /// this button's own label — see <see cref="AnalysisViewModel.BothSidesButtonLabel"/>) and,
    /// on expansion, scrolls the revealed section into view: it is appended far below the fold, so
    /// without this a tap here had no visible effect from where the person was actually looking —
    /// the reported defect. Collapsing needs no scroll of its own; the toggle label is signal
    /// enough there.
    /// </summary>
    private void OnBothSidesClicked(object? sender, EventArgs e)
    {
        _viewModel.ToggleBothSides();

        if (_viewModel.AreBothSidesShown)
            ScrollBothSidesIntoView();
    }

    /// <summary>
    /// On the very first expansion, waits for the just-revealed section's own
    /// <see cref="VisualElement.SizeChanged"/> rather than scrolling immediately or after a fixed
    /// delay: flipping <c>IsVisible</c> to true for the first time does not give the section its
    /// real height until the platform's next layout pass, so scrolling right away would act on
    /// stale (zero-height, <see cref="VisualElement.Height"/> still -1) bounds, and a fixed delay
    /// would either race a slow device or waste time on a fast one.
    ///
    /// Every expansion after the first skips that wait and scrolls immediately instead — the
    /// device-reported defect this replaces: hiding the section again (collapsing) does not zero
    /// out its already-known height, it simply excludes an unchanged-size element from the layout
    /// pass, so re-showing it later does not change its size at all and <c>SizeChanged</c> never
    /// fires a second time. The old code waited for that event unconditionally, so only the very
    /// first "Both sides" ever actually scrolled — every reopen after the first looked like the tap
    /// had done nothing. Once <see cref="VisualElement.Height"/> is known to be real (greater than
    /// zero), there is nothing left to wait for.
    /// </summary>
    private void ScrollBothSidesIntoView()
    {
        var section = Answer.BothSidesSection;

        if (section.Height > 0)
        {
            _ = AnswerShell.Scroller.ScrollToAsync(section, ScrollToPosition.MakeVisible, true);
            return;
        }

        void OnSectionSized(object? sender, EventArgs e)
        {
            section.SizeChanged -= OnSectionSized;
            _ = AnswerShell.Scroller.ScrollToAsync(section, ScrollToPosition.MakeVisible, true);
        }

        section.SizeChanged += OnSectionSized;
    }

    /// <summary>
    /// "That settles it" — the flow is complete. <see cref="AnalysisViewModel.Settle"/> resets the
    /// Ask tab's own draft first (so it shows a fresh Describe screen next time, not the
    /// just-answered options), then this lands on the Answers list — where the kept answer now
    /// appears — rather than back on the Ask tab: this button reads as "I'm done", and returning
    /// to a screen whose primary button is "Get the answer" one tap after saying so undercuts that.
    ///
    /// <see cref="AnalysisViewModel.Settle"/> only resets the draft's own in-memory state — it has
    /// no way to touch Shell's navigation, and must not (see <see cref="DraftReset"/>'s own doc for
    /// why it stays MAUI-free). This page is always pushed onto the Ask tab's own stack, on top of
    /// <see cref="DilemmaPage"/> (see <c>AppShell</c>'s class doc), so without popping it back off
    /// too, that stack still held this settled answer on top of the now-fresh Describe screen
    /// underneath it — the device-reported defect: selecting Ask afterwards showed the settled
    /// answer again, with no way to ask anything new. Landing on the Ask tab's own root first — the
    /// same reset-to-root navigation this page's own <see cref="OnAppearing"/> refusal branch and
    /// <c>SupportPage.OnBackTapped</c> already use to the same end — pops this page off that stack
    /// before switching to Answers, so the Ask tab is genuinely fresh the next time it is selected.
    /// </summary>
    private async void OnSettledClicked(object? sender, EventArgs e)
    {
        _viewModel.Settle();
        await Shell.Current.GoToAsync($"//{nameof(DilemmaPage)}");
        await Shell.Current.GoToAsync($"//{nameof(AnswersPage)}");
    }

    /// <summary>"Get more coins" — switches to the Coins tab (<see cref="CoinsPage"/>).
    /// Buying itself is disabled there for now (see <see cref="CoinsViewModel"/>'s own doc), but
    /// the balance and real Play Store prices are worth seeing regardless.</summary>
    private async void OnGetCoinsClicked(object? sender, EventArgs e) =>
        await Shell.Current.GoToAsync($"//{nameof(CoinsPage)}");

    private async void OnChangeQuestionClicked(object? sender, EventArgs e) =>
        await Shell.Current.GoToAsync("..");

    /// <summary>
    /// "Answer these" — opens the sheet, then submits whatever was typed. Does nothing further if
    /// the sheet was dismissed without submitting (<see cref="Controls.RevisionSheet.ShowAsync"/>
    /// returns null); every-answer-blank and "nothing to revise" are both guarded again inside
    /// <see cref="AnalysisViewModel.ReviseAsync"/> itself, so this is not the only thing standing
    /// between a careless tap and a wasted round trip.
    ///
    /// After the call, checks <see cref="AnalysisViewModel.Support"/> exactly the way
    /// <see cref="OnAppearing"/> already does for the initial ask: a revision whose added context
    /// classifies graver than the original is handled as the refusal it is, navigating to the
    /// support screen rather than leaving this page showing nothing.
    /// </summary>
    private async void OnAnswerTheseClicked(object? sender, EventArgs e)
    {
        var answers = await Revision.ShowAsync(_viewModel.OpenQuestions);
        if (answers is null)
            return;

        await _viewModel.ReviseAsync(answers);

        if (_viewModel.Support is { } support && _viewModel.SupportKind is { } kind)
        {
            await Shell.Current.GoToAsync(nameof(SupportPage), new Dictionary<string, object>
            {
                ["Support"] = new SupportViewModel(kind, support.Direction, CurrentLanguage.Code()),
            });
        }
    }
}
