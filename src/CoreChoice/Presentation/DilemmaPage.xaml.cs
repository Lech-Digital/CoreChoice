namespace CoreChoice.Presentation;

/// <summary>
/// The Ask tab: describe the situation, then confirm — or correct — the two or three options a
/// framing (or the person, by hand) drafted. <see cref="DilemmaViewModel.IsDescribeStage"/> and
/// <see cref="DilemmaViewModel.IsConfirmStage"/> pick which half of <c>DilemmaPage.xaml</c> is
/// visible; this file only wires the taps each half needs.
///
/// An advisor is chosen on a separate screen (<see cref="PersonaPage"/>) only when the Confirm
/// stage's "Change" row is tapped (<see cref="OnChoosePersonaTapped"/>) — the footer already names
/// a suggested advisor before that screen is ever visited (<see cref="DilemmaViewModel.SuggestedDisplayName"/>
/// is correct offline from construction, and <see cref="DilemmaViewModel.InitializeAsync"/> —
/// called below, from <see cref="OnAppearing"/> — only ever refines it further; a dead network
/// leaves the footer exactly as good as it was, never worse), and "Get the answer"
/// (<see cref="OnThinkItThroughClicked"/>) proceeds straight from that suggestion without forcing
/// a trip through the picker first — see that method's own doc.
/// </summary>
public partial class DilemmaPage : ContentPage, IQueryAttributable
{
    private readonly DilemmaViewModel _viewModel;

    public DilemmaPage(DilemmaViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        BindingContext = viewModel;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await _viewModel.InitializeAsync();
    }

    /// <summary>Receives the persona chosen on <see cref="PersonaPage"/>, passed back through the
    /// Shell navigation parameters on its way to "..", or a past decision from
    /// <see cref="AnswerDetailPage"/>'s "Ask this again" — see
    /// <see cref="DilemmaViewModel.LoadFromPastDecision"/> for why that never spends a coin.</summary>
    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        if (query.TryGetValue("SelectedPersona", out var value) && value is Application.PersonaSummary persona)
            _viewModel.Persona = persona;

        if (query.TryGetValue("ReaskDecision", out var decisionValue) && decisionValue is Application.PastDecision decision)
            _viewModel.LoadFromPastDecision(decision);
    }

    private async void OnSpeakDescriptionClicked(object? sender, EventArgs e) =>
        await _viewModel.DictateAsync(DilemmaField.Description);

    private async void OnContinueClicked(object? sender, EventArgs e)
    {
        if (!_viewModel.CanFrame)
            return;

        await _viewModel.FrameAsync();

        // The cheap short-circuit: refused before a persona is even chosen. Navigate straight to
        // the support screen rather than falling through to Confirm — FrameAsync's own support
        // branch returns before Stage is ever set to AskStage.Confirm, so without this the person
        // would simply stay on the Describe screen with nothing having visibly happened.
        if (_viewModel.Support is { } support && _viewModel.SupportKind is { } kind)
        {
            await Shell.Current.GoToAsync(nameof(SupportPage), new Dictionary<string, object>
            {
                ["Support"] = new SupportViewModel(kind, support.Direction, CurrentLanguage.Code()),
            });
        }
    }

    private void OnSkipToManualEntryTapped(object? sender, EventArgs e) =>
        _viewModel.SkipToManualEntry();

    /// <summary>The Describe screen's own route to Coins, shown only alongside
    /// <see cref="DilemmaViewModel.IsOutOfCoins"/> — same destination as
    /// <c>AnalysisPage.OnGetCoinsClicked</c>.</summary>
    private async void OnGetCoinsTapped(object? sender, EventArgs e) =>
        await Shell.Current.GoToAsync($"//{nameof(CoinsPage)}");

    /// <summary>The post-skip strip's own dismiss control — hides the strip for good, without
    /// touching the test itself.</summary>
    private void OnDismissSkipStripTapped(object? sender, EventArgs e) =>
        _viewModel.DismissSkipStrip();

    /// <summary>The post-skip strip's link into the test — the same Profile tab
    /// <c>TestIntroPage.OnAskAQuestionTapped</c> already reaches from the opposite direction.</summary>
    private async void OnTakeTheTestTapped(object? sender, EventArgs e) =>
        await Shell.Current.GoToAsync($"//{nameof(TestIntroPage)}");

    /// <summary>A row of "you started this" on the Describe screen — the Grid's own
    /// <c>BindingContext</c> (set by the enclosing <c>DataTemplate</c>) is the tapped
    /// <see cref="ResumableFraming"/>.</summary>
    private void OnResumeFramingTapped(object? sender, EventArgs e)
    {
        if (sender is Element { BindingContext: ResumableFraming framing })
            _viewModel.ResumeFraming(framing.FramingId);
    }

    /// <summary>Whether the Confirm/options stage is currently showing — what
    /// <c>AppShell.OnBackButtonPressed</c> reads before deciding the hardware back button should
    /// back out of it rather than exit the app. See <see cref="BackNavigation"/>'s own doc.</summary>
    public bool IsConfirmStage => _viewModel.IsConfirmStage;

    /// <summary>The Confirm screen's own visible way back — same shape as <c>PersonaPage</c>'s
    /// "‹ Back" — and also what the hardware back button now does on this stage (see
    /// <c>AppShell.OnBackButtonPressed</c>), so both routes land in the same place. Simply flips
    /// the stage back to Describe: this is the one page toggling which half is visible, not a
    /// second page to navigate away from, so there is nothing to pop.</summary>
    public void ReturnToDescribeStage() => _viewModel.ReturnToDescribe();

    private void OnBackToDescribeTapped(object? sender, EventArgs e) => ReturnToDescribeStage();

    private void OnToggleDescriptionRecapTapped(object? sender, EventArgs e)
    {
        var expanded = !DescriptionRecapText.IsVisible;
        DescriptionRecapText.IsVisible = expanded;
        DescriptionRecapChevron.Text = expanded ? "⌃" : "⌄";
    }

    /// <summary>A row's own remove button — the tapped <see cref="Button"/>'s
    /// <c>BindingContext</c> (set by the enclosing <c>DataTemplate</c>) is that row's own
    /// <see cref="DilemmaOptionEntry"/>, so it removes itself rather than needing an index passed
    /// in some other way.</summary>
    private void OnRemoveOptionClicked(object? sender, EventArgs e)
    {
        if (sender is Element { BindingContext: DilemmaOptionEntry entry })
            entry.Remove();
    }

    private async void OnChoosePersonaTapped(object? sender, EventArgs e) =>
        await Shell.Current.GoToAsync($"{nameof(PersonaPage)}?weight={_viewModel.Weight}");

    /// <summary>
    /// "Get the answer" — always goes straight to <see cref="AnalysisPage"/> with whichever
    /// persona is currently in effect, explicitly chosen or not: <see cref="PersonaPage"/> is
    /// reachable only through the "Change" row above this button now (see
    /// <see cref="OnChoosePersonaTapped"/>). This button used to open the picker itself whenever
    /// no persona had been explicitly chosen — the device-reported defect: the footer already read
    /// "Answering as The Pragmatist" before the picker was ever opened, so a screen that already
    /// names its answerer sending the person to choose one again, only to be returned right back
    /// here having done so, read as a loop with no obvious "proceed" (the picker's own rows and its
    /// "Ask ..." button all just changed the selection and came back here). Removing the branch
    /// here — <see cref="DilemmaViewModel.BuildRequestAsync"/> now resolves the same suggested
    /// persona the footer already shows whenever nothing was explicitly picked, via
    /// <see cref="DilemmaViewModel.EffectivePersona"/> — collapses that loop into one tap.
    /// </summary>
    private async void OnThinkItThroughClicked(object? sender, EventArgs e)
    {
        if (!_viewModel.CanSubmit)
            return;

        var request = await _viewModel.BuildRequestAsync();
        if (request is null)
            return;

        // FramingId/FollowUpAnswered travel alongside the request exactly the way
        // PersonaDisplayName already does — see AnalysisViewModel.FramingId's own doc for why
        // neither rides inside the request itself. A Guid? boxes to either a plain Guid or null;
        // AnalysisPage.ApplyQueryAttributes' `is Guid` check on the other end treats a null value
        // as "nothing to carry", exactly like a manual ask.
        await Shell.Current.GoToAsync(nameof(AnalysisPage), new Dictionary<string, object>
        {
            ["Request"] = request,
            ["PersonaDisplayName"] = _viewModel.FooterDisplayName,
            ["FramingId"] = _viewModel.FramingId!,
            ["FollowUpAnswered"] = _viewModel.FollowUpAnswered,
        });
    }
}
