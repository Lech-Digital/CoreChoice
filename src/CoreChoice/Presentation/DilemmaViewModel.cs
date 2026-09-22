using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CoreChoice.Application;
using CoreChoice.Domain;
using CoreChoice.Services;

namespace CoreChoice.Presentation;

/// <summary>Which free-text field a dictation request should fill.</summary>
public enum DilemmaField
{
    Description,
    OptionA,
    OptionB,
}

/// <summary>
/// The Ask tab's two states: free-text <see cref="AskStage.Describe"/> first, then
/// <see cref="AskStage.Confirm"/> — the two or three options a framing (or the person, by hand)
/// drafted, editable before anything is spent asking about them.
/// </summary>
public enum AskStage
{
    Describe,
    Confirm,
}

/// <summary>
/// One row of the Confirm screen's option list — a live index into <see cref="DilemmaViewModel.Options"/>
/// rather than a raw string, so a <c>BindableLayout</c> template can show this option's own
/// counter, over-limit state and remove affordance without MAUI's lack of index-aware item
/// binding getting in the way. Every edit here writes straight through to the owning view model's
/// <see cref="DilemmaViewModel.Options"/> — this is a view onto that collection, never a copy of
/// it — so <see cref="DilemmaViewModel.BuildRequestAsync"/> and every existing test that reads or
/// sets <c>Options</c> directly see the same data either way.
/// </summary>
public sealed partial class DilemmaOptionEntry : ObservableObject
{
    private readonly DilemmaViewModel _owner;

    internal DilemmaOptionEntry(DilemmaViewModel owner, int index)
    {
        _owner = owner;
        Index = index;
    }

    public int Index { get; }

    public string Text
    {
        get => _owner.OptionTextAt(Index);
        set
        {
            _owner.SetOptionAt(Index, value);
            OnPropertyChanged();
            OnPropertyChanged(nameof(Counter));
            OnPropertyChanged(nameof(ShowCounter));
            OnPropertyChanged(nameof(IsOverLimit));
        }
    }

    public string Counter => _owner.OptionCounter(Index);

    public bool ShowCounter => _owner.ShowOptionCounter(Index);

    public bool IsOverLimit => _owner.OptionIsOverLimit(Index);

    /// <summary>Whether THIS row's remove affordance should be enabled — the same value for every
    /// row, since the floor applies to the whole list, not to any one option.</summary>
    public bool CanRemove => _owner.CanRemoveOption;

    public void Remove() => _owner.RemoveOptionAt(Index);
}

/// <summary>
/// A framing the person started but never asked — surfaced on the Describe screen so the coin
/// already spent drafting it is not silently forgotten. Carries only what the row needs to show;
/// <see cref="DilemmaViewModel.ResumeFraming"/> looks the rest up by <see cref="FramingId"/>.
/// </summary>
public sealed record ResumableFraming(Guid FramingId, string Description, string SavedAtDisplay);

/// <summary>
/// Backs the Ask tab: describe the situation, let <see cref="IFramingClient"/> draft two or three
/// options from it, confirm or correct them, then submit. No MAUI type appears anywhere in this
/// file: <c>CoreChoice.App.Tests</c> links it in by source, and a converter or helper that touched
/// <c>Microsoft.Maui.*</c> here would silently drop out of test coverage entirely (see
/// <c>PresentationMath.cs</c>'s doc comment for the story of exactly that happening to every
/// converter in this app).
///
/// Building the actual <see cref="Dilemma"/> is deferred to <see cref="BuildRequestAsync"/> rather
/// than attempted on every keystroke: <see cref="Dilemma.Create"/> throws on an over-length
/// option, and a screen that constructs its domain object on every character typed would crash
/// mid-sentence the moment a person went one letter past the limit. <see cref="CanSubmit"/> is the
/// guard that keeps that constructor call from ever running against invalid input.
/// </summary>
public sealed partial class DilemmaViewModel : ObservableObject
{
    private readonly IProfileRepository _repository;
    private readonly IVoiceDictation _dictation;
    private readonly IPersonaCatalog _personaCatalog;
    private readonly IFramingClient _framingClient;
    private readonly IFramingStore _framingStore;
    private readonly IOnboardingStore _onboardingStore;

    /// <summary>
    /// Written out in full rather than as a primary constructor — the one thing this class needs a
    /// constructor <em>body</em> for is the <see cref="DraftReset"/> subscription below, and a
    /// primary constructor has no body to put it in.
    ///
    /// Subscribing here, rather than from the page's first appearance, is deliberate: this view
    /// model is listening for a refusal from the instant it exists, so no ordering of screens can
    /// leave a disclosure sitting in <see cref="Description"/> because the compose screen had not
    /// been shown yet.
    /// </summary>
    public DilemmaViewModel(
        IProfileRepository repository,
        IVoiceDictation dictation,
        IPersonaCatalog personaCatalog,
        IFramingClient framingClient,
        IFramingStore framingStore,
        IOnboardingStore onboardingStore,
        DraftReset draftReset)
    {
        _repository = repository;
        _dictation = dictation;
        _personaCatalog = personaCatalog;
        _framingClient = framingClient;
        _framingStore = framingStore;
        _onboardingStore = onboardingStore;

        // The analysis-time refusal is detected by AnalysisViewModel, which has no reference to
        // this screen's draft — see DraftReset's own doc for why the clear must happen there and
        // then, not on the support screen's "Go back".
        draftReset.Requested += ClearDraft;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDescribeStage))]
    [NotifyPropertyChangedFor(nameof(IsConfirmStage))]
    private AskStage stage = AskStage.Describe;

    /// <summary>Whether the Describe screen is the one currently shown — the plain bool an
    /// <c>IsVisible</c> binding needs, since MAUI has no built-in way to compare a bound enum to a
    /// literal in XAML without a converter.</summary>
    public bool IsDescribeStage => Stage == AskStage.Describe;

    /// <summary>The Confirm screen's counterpart to <see cref="IsDescribeStage"/>.</summary>
    public bool IsConfirmStage => Stage == AskStage.Confirm;

    /// <summary>What the person typed on the Describe screen. This is what becomes
    /// <see cref="Dilemma.Context"/> on submit — the whole point of this flow is that the advisor
    /// finally sees it, rather than the two bare option strings the old single-stage form sent
    /// alone.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanFrame))]
    private string description = string.Empty;

    /// <summary>Whether the Describe screen's "Continue" can be tapped — there has to be
    /// something written down before <see cref="FrameAsync"/> has anything to draft from.</summary>
    public bool CanFrame => !string.IsNullOrWhiteSpace(Description);

    /// <summary>
    /// The two or three options currently on screen — drafted by <see cref="FrameAsync"/>, typed by
    /// hand after <see cref="SkipToManualEntry"/>, or restored by <see cref="LoadFromPastDecision"/>.
    /// Always has at least two entries and never more than three: <see cref="RemoveOptionAt"/> is
    /// the only way this collection shrinks, and it refuses to go below the floor. There is
    /// deliberately no way to grow it past three — the product's thesis is that more options is
    /// the problem this exists to stop, not a feature to add back in.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSubmit))]
    [NotifyPropertyChangedFor(nameof(CanRemoveOption))]
    [NotifyPropertyChangedFor(nameof(OptionEntries))]
    private ObservableCollection<string> options = new() { string.Empty, string.Empty };

    /// <summary>Every saved-but-unasked framing, most recent first — the "you started this" list
    /// the Describe screen surfaces so a coin already spent drafting options is never silently
    /// forgotten. Populated by <see cref="InitializeAsync"/>; empty (never null) until then.</summary>
    [ObservableProperty]
    private ObservableCollection<ResumableFraming> unredeemedFramings = new();

    public bool HasUnredeemedFramings => UnredeemedFramings.Count > 0;

    /// <summary>The raw framings behind <see cref="UnredeemedFramings"/>, kept for
    /// <see cref="ResumeFraming"/> to look up by id — <see cref="ResumableFraming"/> itself only
    /// carries what the row needs to display.</summary>
    private IReadOnlyList<SavedFraming> _savedFramings = [];

    /// <summary>A follow-up question from the framing response when the description was too thin
    /// to analyse confidently — <c>null</c> when there was nothing to ask, including after
    /// <see cref="SkipToManualEntry"/> or a failed framing.</summary>
    [ObservableProperty]
    private string? contextPrompt;

    /// <summary>The person's answer to <see cref="ContextPrompt"/>, if any. Appended to
    /// <see cref="Description"/> on submit — see <see cref="FollowUpAnswered"/>.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FollowUpAnswered))]
    private string contextAnswer = string.Empty;

    /// <summary>The receipt from a successful framing, so the analysis it paid for redeems it
    /// rather than charging a second coin. <c>null</c> after <see cref="SkipToManualEntry"/> or a
    /// failed framing — there is no receipt to redeem in either case.</summary>
    [ObservableProperty]
    private Guid? framingId;

    /// <summary>True the moment a framing attempt has thrown, so the Confirm screen can show a
    /// quiet note rather than nothing at all. Cleared at the start of every new attempt.
    /// Never true for <see cref="InsufficientCoinsException"/> — see <see cref="IsOutOfCoins"/>,
    /// which that refusal sets instead.</summary>
    [ObservableProperty]
    private bool framingFailed;

    /// <summary>
    /// True only for <see cref="InsufficientCoinsException"/> — named and modelled the same way as
    /// <see cref="AnalysisViewModel.IsOutOfCoins"/> so the two read as one idea. Running out of
    /// coins is not the model failing to draft, and the owner was explicit that it "should have
    /// been prevented one step before": unlike every other <see cref="FrameAsync"/> refusal, this
    /// one never advances to <see cref="AskStage.Confirm"/> at all (a screen with no options and no
    /// coins cannot proceed) — it is handled on the Describe screen itself, where the description
    /// the person already typed is still sitting in <see cref="Description"/>, untouched. Cleared
    /// at the start of every new <see cref="FrameAsync"/> attempt.
    /// </summary>
    [ObservableProperty]
    private bool isOutOfCoins;

    /// <summary>
    /// Set exactly when the framing call itself refused — the cheap short-circuit, before the
    /// person has even picked a persona. Cleared at the start of every new <see cref="FrameAsync"/>
    /// attempt. The page reads this right after <see cref="FrameAsync"/> completes and navigates
    /// to the support screen instead of moving to <see cref="AskStage.Confirm"/>; nothing here
    /// spends a coin or saves a framing, because a refusal produces neither.
    /// </summary>
    public SupportOutcome? Support { get; private set; }

    /// <summary>The client-side kind <see cref="SupportPage"/> switches its copy on, resolved from
    /// <see cref="Support"/>'s raw wire string. Null until a support outcome exists.</summary>
    public SupportKind? SupportKind => Support is null ? null : SupportCopy.KindFromWire(Support.Kind);

    /// <summary>Whether the post-skip strip should show at all: no profile yet, and never
    /// dismissed. Recomputed by <see cref="InitializeAsync"/> on every appearance, so dismissing
    /// it once and later finishing the test (from elsewhere, e.g. the Profile tab) both take
    /// effect the next time this screen is shown.</summary>
    [ObservableProperty]
    private bool showSkipStrip;

    /// <summary>The strip's own action label — the same three-state text
    /// <see cref="SettingsViewModel"/>'s onboarding row shows, via the shared
    /// <see cref="TestProgressLabel"/> composer. In practice this strip is never visible once a
    /// profile exists, so only the "Take the test" and "Resume · N of Total" states are ever seen
    /// here.</summary>
    [ObservableProperty]
    private string skipStripLabel = OnboardingCopy.StartTestAction;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WeightLabel))]
    private int weight = 3;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FooterDisplayName))]
    private PersonaSummary? persona;

    /// <summary>
    /// The suggested persona's display name, resolved offline from <see cref="PersonaDisplayNames"/>
    /// against <see cref="PersonaSuggestion.PersonaId"/> so it is correct from the moment this view
    /// model is constructed — before <see cref="InitializeAsync"/> has loaded the real profile or
    /// reached the catalog, and using the default weight and <see cref="OceanProfile.None"/> in the
    /// same way the fields below default. <see cref="InitializeAsync"/> refines this once the real
    /// profile is known and again once the catalog answers; a weight change refines it via
    /// <c>OnWeightChanged</c>. Never shown directly — see <see cref="FooterDisplayName"/>.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FooterDisplayName))]
    private string suggestedDisplayName = PersonaDisplayNames.DisplayName(PersonaSuggestion.PersonaId(3, OceanProfile.None));

    /// <summary>The stored profile, cached after <see cref="InitializeAsync"/> loads it once, so a
    /// weight change can recompute the suggestion without hitting storage again.</summary>
    private OceanProfile _profile = OceanProfile.None;

    /// <summary>Display names from the catalog, once it has answered. Null until then, so
    /// <see cref="RefreshSuggestedDisplayName"/> knows to fall back to <see cref="PersonaDisplayNames"/>.</summary>
    private IReadOnlyDictionary<string, string>? _catalogDisplayNames;

    /// <summary>Whether the mic control should even be shown. Backed by the port so an
    /// unavailable or permission-refused recogniser hides the button rather than the screen
    /// offering a control that will silently do nothing.</summary>
    public bool IsDictationAvailable => _dictation.IsAvailable;

    /// <summary>
    /// Whether a dictation session is open right now. The recogniser this reaches
    /// (<c>AndroidVoiceDictation</c>) has no UI of its own — it opens the microphone silently —
    /// so without this the button was tapped, the microphone genuinely started recording (device
    /// logs confirm <c>RecognitionService#onStartListening</c>), and absolutely nothing on screen
    /// changed. Nobody could tell it was on, or that it had given up having heard nothing.
    ///
    /// Also the re-entrancy guard: a second tap while a session is open would start a second
    /// recogniser against the same microphone.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DictationActionLabel))]
    private bool _isListening;

    /// <summary>The mic button's label — the only thing on this screen that says a recording is
    /// in progress.</summary>
    public string DictationActionLabel => IsListening ? AskCopy.ListeningLabel : AskCopy.SpeakAction;

    /// <summary>
    /// What the footer names as the answerer: the explicitly chosen persona once there is one,
    /// otherwise the locally-computed suggestion. The design calls for a pre-made, visible,
    /// changeable suggestion rather than an empty "choose who answers" prompt — a suggestion that
    /// has to be sought before it is seen is not a suggestion, it hands the decision straight back
    /// to someone who came here because choices exhaust them. An explicit choice wins here only
    /// until the weight changes again: <see cref="OnWeightChanged(int)"/> clears <see cref="Persona"/>
    /// on every slider move, because a changed weight is a changed question, and the suggestion for
    /// it should be shown rather than silently kept stale under an earlier explicit pick.
    /// </summary>
    public string FooterDisplayName => Persona?.DisplayName ?? SuggestedDisplayName;

    /// <summary>
    /// The persona a submit should actually use: the explicit choice if one was made on
    /// <see cref="PersonaPage"/>, otherwise the same suggestion the footer already names — so
    /// "Get the answer" can go straight to the analysis without ever forcing a trip through the
    /// picker first (see <see cref="DilemmaPage.OnThinkItThroughClicked"/>'s own doc for the
    /// device-reported defect this replaces: the picker used to be the only way to turn a
    /// suggestion into something <see cref="BuildRequestAsync"/> could actually send, even though
    /// the footer had already been naming that same suggestion as "Answering as ..." the whole
    /// time). Computed fresh rather than cached: it must reflect the live weight and profile at
    /// the moment of submission, exactly like <see cref="SuggestedDisplayName"/> does.
    /// </summary>
    private PersonaSummary EffectivePersona(OceanProfile profile) => Persona ?? SuggestedPersonaSummary(Weight, profile);

    /// <summary>The full <see cref="PersonaSummary"/> — not just the display name
    /// <see cref="RefreshSuggestedDisplayName"/> exposes — for the persona
    /// <see cref="PersonaSuggestion.PersonaId"/> currently suggests. <see cref="PersonaSummary.Description"/>
    /// is left blank when only the local, offline fallback name is available (no catalog reached
    /// yet): nothing downstream of <see cref="BuildRequestAsync"/> ever reads it — only
    /// <see cref="PersonaSummary.Id"/> (sent) and <see cref="PersonaSummary.DisplayName"/> (already
    /// carried separately via <see cref="FooterDisplayName"/>) matter once a request is built.</summary>
    private PersonaSummary SuggestedPersonaSummary(int weight, OceanProfile profile)
    {
        var suggestedId = PersonaSuggestion.PersonaId(weight, profile);
        var displayName = _catalogDisplayNames is not null && _catalogDisplayNames.TryGetValue(suggestedId, out var catalogName)
            ? catalogName
            : PersonaDisplayNames.DisplayName(suggestedId);
        return new PersonaSummary(suggestedId, displayName, string.Empty);
    }

    /// <summary>Short, plain-language stand-in for the numeric weight, shown next to the slider.
    /// See <see cref="DecisionWeightLabel"/> for why this is not <see cref="DecisionWeight.Description"/>.</summary>
    public string WeightLabel => DecisionWeightLabel.For(Weight);

    /// <summary>
    /// True once <see cref="Options"/> has more than the floor of <see cref="Dilemma.MinOptions"/>,
    /// so a remove affordance in the Confirm screen can disable itself at two rather than let
    /// <see cref="RemoveOptionAt"/> be tapped uselessly.
    /// </summary>
    public bool CanRemoveOption => Options.Count > Dilemma.MinOptions;

    /// <summary>Whether <see cref="ContextAnswer"/> holds a real answer to <see cref="ContextPrompt"/>
    /// — the flag <see cref="BuildRequestAsync"/> uses to decide whether anything gets appended to
    /// <see cref="Description"/>, and the value <c>GenerateDecisionRequest.FollowUpAnswered</c>
    /// ultimately carries. Deliberately independent of whether <see cref="ContextPrompt"/> is
    /// non-null: a stale answer left over from a previous framing must never silently reappear
    /// once the prompt it answered is gone.</summary>
    public bool FollowUpAnswered => ContextPrompt is not null && !string.IsNullOrWhiteSpace(ContextAnswer);

    // A counter that appears only near the limit, and never truncates. Silently cutting a paste
    // decides FOR the person which words they lose, always from the end — which is where the
    // qualifier that changes the meaning usually sits. Keeping every character and refusing to
    // submit lets them choose what goes.
    private const double CounterAppearsAt = 0.8;

    /// <summary>"{length} / {max}" for the option at <paramref name="index"/> — the per-field
    /// counter the Confirm screen's <c>BindableLayout</c> renders once per option, replacing the
    /// old fixed <c>OptionACounter</c>/<c>OptionBCounter</c> pair now that there can be three.</summary>
    public string OptionCounter(int index) => $"{OptionTextAt(index).Trim().Length} / {Dilemma.MaxOptionLength}";

    /// <summary>Whether the counter for the option at <paramref name="index"/> should even be shown
    /// — only once that option is close to the limit, same threshold as before.</summary>
    public bool ShowOptionCounter(int index) => NearLimit(OptionTextAt(index), Dilemma.MaxOptionLength);

    /// <summary>Whether the option at <paramref name="index"/> is over the limit — the domain
    /// constructor would throw here; <see cref="CanSubmit"/> is what stops that from happening.</summary>
    public bool OptionIsOverLimit(int index) => OptionTextAt(index).Trim().Length > Dilemma.MaxOptionLength;

    /// <summary>
    /// One <see cref="DilemmaOptionEntry"/> per current option, in order — what the Confirm
    /// screen's <c>BindableLayout</c> actually binds to. Recomputed (and, via the
    /// <c>NotifyPropertyChangedFor</c> on <see cref="Options"/>, re-notified) whenever the whole
    /// collection is reassigned; <see cref="RemoveOptionAt"/> notifies it explicitly too, since it
    /// mutates the same collection instance rather than replacing it. Deliberately NOT re-notified
    /// on every keystroke — see <see cref="DilemmaOptionEntry.Text"/>'s own setter, which refreshes
    /// only that one row instead of rebuilding this whole list and losing keyboard focus.
    /// </summary>
    public IReadOnlyList<DilemmaOptionEntry> OptionEntries =>
        Enumerable.Range(0, Options.Count).Select(i => new DilemmaOptionEntry(this, i)).ToList();

    internal string OptionTextAt(int index) => index >= 0 && index < Options.Count ? Options[index] : string.Empty;

    private static bool NearLimit(string value, int limit) =>
        value.Trim().Length >= limit * CounterAppearsAt;

    /// <summary>
    /// False until every option is non-empty and within <see cref="Dilemma.MaxOptionLength"/>.
    /// Context is never part of this gate: <see cref="BuildRequestAsync"/> caps the combined
    /// context itself rather than ever letting a long description or answer block submission —
    /// see <see cref="CombineContext"/>.
    /// </summary>
    public bool CanSubmit => Options.Count >= Dilemma.MinOptions && Options.All(IsValidOption);

    private static bool IsValidOption(string value)
    {
        var trimmed = value.Trim();
        return trimmed.Length is > 0 and <= Dilemma.MaxOptionLength;
    }

    /// <summary>
    /// Fills <paramref name="field"/> from the platform's speech recogniser, or does nothing at
    /// all when dictation is unavailable, cancelled, or heard nothing. Never throws: an
    /// unavailable or refused microphone must hide the button (via <see cref="IsDictationAvailable"/>)
    /// rather than break the screen, and this method is the other half of that guarantee — it is
    /// safe to call even if a caller ignores the availability flag.
    /// </summary>
    public async Task DictateAsync(DilemmaField field, CancellationToken ct = default)
    {
        if (!_dictation.IsAvailable || IsListening)
            return;

        IsListening = true;
        string? heard;
        try
        {
            heard = await _dictation.ListenAsync(ct);
        }
        finally
        {
            IsListening = false;
        }

        if (heard is null)
            return;

        switch (field)
        {
            case DilemmaField.Description:
                Description = heard;
                break;
            case DilemmaField.OptionA:
                SetOptionAt(0, heard);
                break;
            case DilemmaField.OptionB:
                SetOptionAt(1, heard);
                break;
        }
    }

    internal void SetOptionAt(int index, string value)
    {
        while (Options.Count <= index)
            Options.Add(string.Empty);

        Options[index] = value;
        OnPropertyChanged(nameof(CanSubmit));
    }

    /// <summary>
    /// Drafts two or three options from <see cref="Description"/> via <see cref="IFramingClient"/>,
    /// then moves to <see cref="AskStage.Confirm"/> either way — with one exception. A framing that
    /// throws for any other reason (the advisor down, a timeout, a malformed response, anything)
    /// must never be a dead end: the spec is explicit that "a degraded feature must never be the
    /// thing that stops someone asking", so that kind of failure lands on the exact same Confirm
    /// screen a success would, just with two empty fields to fill in by hand and
    /// <see cref="FramingFailed"/> set for a quiet note.
    ///
    /// Running out of coins is not that kind of failure — see <see cref="IsOutOfCoins"/>'s own doc
    /// — so it is caught separately, before the general handler below, and never reaches Confirm at
    /// all.
    /// </summary>
    public async Task FrameAsync(CancellationToken ct = default)
    {
        FramingFailed = false;
        IsOutOfCoins = false;
        Support = null;

        try
        {
            var result = await _framingClient.FrameAsync(Description, ct);

            if (result.Support is not null)
            {
                // The cheap short-circuit: refused before the person has even picked a persona.
                // Nothing new was saved by this call (a refusal returns no framing), but anything
                // this draft was already carrying — a framing picked back up from the unredeemed
                // list, whose row holds the description verbatim — goes now, along with the draft
                // itself. Both happen HERE, the instant the refusal is known and before anything
                // navigates: hardware back, an edge-swipe, a tab switch and the app being killed
                // are then all covered by construction rather than by enumerating them. The coin
                // that framing paid for is lost with it, and that is the correct trade — the
                // dilemma it paid for is refused anyway, and the alternative is leaving a
                // disclosure on disk to save a coin.
                var support = result.Support;
                var refusedFramingId = FramingId;

                ClearDraft();
                Support = support;

                if (refusedFramingId is { } framingId)
                    await DeleteFramingAsync(framingId);

                return;
            }

            FramingId = result.FramingId;
            ContextPrompt = result.ContextPrompt;
            ContextAnswer = string.Empty;
            Options = new ObservableCollection<string>(result.Options);

            // Saved the instant it returns, asked or not — the coin is already spent the moment
            // the server answered, and that must never be lost even if the person never submits.
            await _framingStore.SaveAsync(
                new SavedFraming(
                    result.FramingId,
                    Description,
                    result.Options,
                    result.Interpersonal,
                    result.ContextPrompt,
                    DateTimeOffset.UtcNow),
                ct);
        }
        catch (InsufficientCoinsException) when (!ct.IsCancellationRequested)
        {
            // The owner's own words: "that should have been prevented one step before." A balance
            // of zero is not the model failing to draft, and the Confirm screen this would
            // otherwise fall through to cannot proceed anyway — no options, no coins, "Get the
            // answer" permanently disabled. So this returns here, before Stage is ever touched:
            // the person stays on Describe, Description is never cleared, and the screen tells
            // them plainly what happened instead of blaming a degraded feature that never ran.
            IsOutOfCoins = true;
            return;
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            FramingFailed = true;
            FramingId = null;
            ContextPrompt = null;
            ContextAnswer = string.Empty;
            Options = new ObservableCollection<string> { string.Empty, string.Empty };
        }

        Stage = AskStage.Confirm;
    }

    /// <summary>
    /// The escape hatch for someone who already knows their two options and does not want to
    /// describe anything first — the same landing spot a failed framing reaches: Confirm, with two
    /// empty fields, no receipt to redeem, and nothing to ask about.
    /// </summary>
    public void SkipToManualEntry()
    {
        FramingFailed = false;
        FramingId = null;
        ContextPrompt = null;
        ContextAnswer = string.Empty;
        Options = new ObservableCollection<string> { string.Empty, string.Empty };
        Stage = AskStage.Confirm;
    }

    /// <summary>
    /// Backs the Confirm screen out to Describe, keeping whatever is already typed — the counterpart
    /// to <see cref="ClearDraft"/> for a person who simply changed their mind about the options
    /// rather than triggered a refusal. Used by both the Confirm screen's own "‹ Back" and, via
    /// <see cref="DilemmaPage.ReturnToDescribeStage"/>, the hardware back button — see
    /// <see cref="BackNavigation"/>'s own doc for why the system Back button needs this at all.
    /// </summary>
    public void ReturnToDescribe() => Stage = AskStage.Describe;

    /// <summary>
    /// Resets the compose screen to a blank slate. Called at the moment a refusal is detected —
    /// by <see cref="FrameAsync"/> itself for a framing-time refusal, and through
    /// <see cref="DraftReset"/> for one the answer screen discovered — never from the support
    /// screen or from any page's appearance. CoreChoice keeps every decision on the device
    /// permanently and says so in the store listing, so for someone under coercive control this
    /// draft is evidence on a phone another person may hold: it must be gone before anything
    /// navigates, so that every way out of the support screen (the button, hardware back, an
    /// edge-swipe, a tab switch, the app being killed) leaves nothing behind.
    ///
    /// <see cref="UnredeemedFramings"/> is emptied too. It is only a cache of what the store held
    /// at the last <see cref="InitializeAsync"/>, and the framing behind a refusal has just been
    /// deleted from that store — leaving the cached row would put the description right back on
    /// the Describe screen's resume list. The real list is reloaded from the store on the very
    /// next appearance, so nothing legitimate is lost by dropping it here.
    /// </summary>
    public void ClearDraft()
    {
        Description = string.Empty;
        Options = new ObservableCollection<string> { string.Empty, string.Empty };
        ContextPrompt = null;
        ContextAnswer = string.Empty;
        FramingId = null;
        FramingFailed = false;
        Support = null;
        _savedFramings = [];
        UnredeemedFramings = new ObservableCollection<ResumableFraming>();
        OnPropertyChanged(nameof(HasUnredeemedFramings));
        Stage = AskStage.Describe;
    }

    /// <summary>
    /// Removes one saved framing from the device, best-effort. Used only on the refusal paths,
    /// where the row's <c>Description</c> field holds the disclosure verbatim
    /// (see <c>SavedFraming</c>) and keeping it is the thing being fixed.
    ///
    /// <see cref="CancellationToken.None"/> and a swallowed exception, deliberately: the person
    /// is already on their way to the support screen, so neither navigating away nor a locked
    /// database may turn a deletion into an error on a screen that exists to say nothing was
    /// kept. A failure here leaves the row exactly where it was — visible next time — which is
    /// the reason this is the only thing on the path allowed to be best-effort at all.
    /// </summary>
    private async Task DeleteFramingAsync(Guid framingId)
    {
        try
        {
            await _framingStore.DeleteAsync(framingId, CancellationToken.None);
        }
        catch (Exception)
        {
            // Best-effort only — see above.
        }
    }

    /// <summary>
    /// Removes the option at <paramref name="index"/>, unless doing so would drop below the floor
    /// of two — three is a ceiling on this screen, never a fixed count, but two is a hard floor
    /// with no control anywhere to go beneath it.
    /// </summary>
    public void RemoveOptionAt(int index)
    {
        if (Options.Count <= Dilemma.MinOptions)
            return;
        if (index < 0 || index >= Options.Count)
            return;

        Options.RemoveAt(index);
        OnPropertyChanged(nameof(CanSubmit));
        OnPropertyChanged(nameof(CanRemoveOption));
        // Options.RemoveAt mutates the SAME collection instance rather than reassigning Options,
        // so the NotifyPropertyChangedFor on that property never fires here — this is what tells
        // OptionEntries to rebuild with the shifted indices instead of going stale.
        OnPropertyChanged(nameof(OptionEntries));
    }

    /// <summary>
    /// Whenever the slider moves: clears any explicitly chosen <see cref="Persona"/> and
    /// recomputes <see cref="SuggestedDisplayName"/>, so the footer always follows the weight that
    /// is now current. A weight change means a changed question, so an earlier explicit choice
    /// must not keep answering it — the suggestion for the new weight takes back over until the
    /// person explicitly picks again. This never touches <see cref="Weight"/> itself, only the
    /// reverse never happens either: choosing a persona on the picker screen must never move this
    /// slider back.
    /// </summary>
    partial void OnWeightChanged(int value)
    {
        Persona = null;
        RefreshSuggestedDisplayName();
    }

    /// <summary>
    /// Loads the stored profile and resolves the suggested persona's name against it, then makes a
    /// best-effort attempt to refresh that name from the catalog. Called once, from the page's
    /// <c>OnAppearing</c>. The first step never touches the network — local storage only — so the
    /// footer is already correct by the time this returns even if the second step fails; a catalog
    /// failure here is silent for the same reason <see cref="PersonaViewModel.LoadAsync"/>'s is:
    /// this screen must render with no signal, and the local table already named the suggestion.
    /// </summary>
    public async Task InitializeAsync(CancellationToken ct = default)
    {
        _profile = await _repository.LoadProfileAsync(ct);
        RefreshSuggestedDisplayName();

        var answers = await _repository.LoadAnswersAsync(ct);
        ShowSkipStrip = !_profile.IsPresent && !_onboardingStore.SkipStripDismissed;
        SkipStripLabel = TestProgressLabel.For(answers.Responses.Count, IpipItemBank.ItemCount, _profile.IsPresent);

        try
        {
            var personas = await _personaCatalog.GetPersonasAsync(ct);
            _catalogDisplayNames = personas.ToDictionary(p => p.Id, p => p.DisplayName);
            RefreshSuggestedDisplayName();
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            // No network, or the server is unreachable — SuggestedDisplayName already carries the
            // local table's name from the step above, so the footer still names someone.
        }

        try
        {
            _savedFramings = await _framingStore.ListUnredeemedAsync(ct);
            UnredeemedFramings = new ObservableCollection<ResumableFraming>(
                _savedFramings.Select(f => new ResumableFraming(f.FramingId, f.Description, FormatSavedAt(f.SavedAt))));
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            // Local storage only — a failure here is unexpected, but it must never block the
            // Describe screen from rendering. Nothing already drafted is lost either way: it stays
            // on disk and simply does not surface as resumable until the next successful load.
        }
    }

    /// <summary>Dismisses the post-skip strip for good — persisted immediately through
    /// <see cref="IOnboardingStore.SkipStripDismissed"/>, the same store
    /// <see cref="OnboardingViewModel"/> writes, so it never reappears on a later visit even
    /// though nothing about the test's own progress has changed.</summary>
    public void DismissSkipStrip()
    {
        _onboardingStore.SkipStripDismissed = true;
        ShowSkipStrip = false;
    }

    /// <summary>Converts to the person's own local time before formatting — the Describe screen's
    /// own "you started this" resumable-framing row had the same UTC-labelled-as-local bug as the
    /// Answers list (see <see cref="PastDecisionRow"/>'s doc): every <see cref="SavedFraming.SavedAt"/>
    /// this app stores is <c>DateTimeOffset.UtcNow</c> too.</summary>
    private static string FormatSavedAt(DateTimeOffset savedAt) => FormatSavedAt(savedAt, TimeZoneInfo.Local);

    /// <summary>Test-only seam — see <see cref="PastDecisionRow"/>'s identical overload for why
    /// asserting against <see cref="TimeZoneInfo.Local"/> would not catch this bug on a test
    /// runner that happens to sit in UTC.</summary>
    internal static string FormatSavedAt(DateTimeOffset savedAt, TimeZoneInfo timeZone) =>
        TimeZoneInfo.ConvertTime(savedAt, timeZone).ToString("MMM d 'at' h:mm tt", System.Globalization.CultureInfo.InvariantCulture);

    private void RefreshSuggestedDisplayName() => SuggestedDisplayName = SuggestedPersonaSummary(Weight, _profile).DisplayName;

    /// <summary>
    /// "Ask this again" — puts a past decision's options, context and weight back into this
    /// screen, straight onto the Confirm state, so they can be reworded, re-weighed, or handed to
    /// a different advisor. Deliberately leaves <see cref="Persona"/> unset rather than restoring
    /// the one that answered before: setting <see cref="Weight"/> below already fires
    /// <see cref="OnWeightChanged(int)"/>, which clears any persona and recomputes the suggestion
    /// for it, so "change advisor" falls out of the existing weight-change behaviour rather than
    /// needing a case of its own. No receipt rides along — a re-asked decision costs a fresh coin
    /// like any other, exactly as before. Nothing here spends one either way: that only ever
    /// happens when the rebuilt request is actually submitted, exactly as a fresh question would.
    /// </summary>
    public void LoadFromPastDecision(PastDecision decision)
    {
        FramingFailed = false;
        FramingId = null;
        ContextPrompt = null;
        ContextAnswer = string.Empty;
        Options = new ObservableCollection<string>(decision.Dilemma.Options);
        Description = decision.Dilemma.Context ?? string.Empty;
        Weight = Math.Clamp(decision.Weight.Value, DecisionWeight.Min, DecisionWeight.Max);
        Stage = AskStage.Confirm;
    }

    /// <summary>
    /// Picks a framing back up from <see cref="UnredeemedFramings"/> — the coin was already spent
    /// drafting it, so this restores exactly what came back (<see cref="FramingId"/> included)
    /// rather than drafting again and spending a second one. Does nothing at all if
    /// <paramref name="framingId"/> does not match a saved framing: the row that offered it is
    /// gone, so there is nothing to resume.
    /// </summary>
    public void ResumeFraming(Guid framingId)
    {
        var saved = _savedFramings.FirstOrDefault(f => f.FramingId == framingId);
        if (saved is null)
            return;

        FramingFailed = false;
        FramingId = saved.FramingId;
        Description = saved.Description;
        ContextPrompt = saved.ContextPrompt;
        ContextAnswer = string.Empty;
        Options = new ObservableCollection<string>(saved.Options);
        Stage = AskStage.Confirm;
    }

    /// <summary>
    /// Builds the request the advisor will see, or <c>null</c> when the screen is not ready to
    /// submit — the options are not both valid (<see cref="CanSubmit"/>), or the suggested
    /// persona's id (<see cref="PersonaSuggestion.PersonaId"/>) is somehow not one
    /// <see cref="PersonaId.TryFrom"/> recognises, which would mean the two have drifted apart.
    /// No persona having been explicitly chosen is deliberately NOT one of the null cases: see
    /// <see cref="EffectivePersona"/> for why this always has one to send. The profile is read
    /// fresh from storage rather than cached on this view model, so a request built right after
    /// finishing the test picks up the just-saved profile without this screen needing to know that
    /// happened.
    ///
    /// <see cref="FramingId"/> deliberately does not ride inside the returned
    /// <see cref="DecisionRequest"/> — it stays on this view model for the caller to carry
    /// alongside the request (the same way <see cref="FooterDisplayName"/> already travels
    /// separately today), so that a manual-entry submission with no framing at all is not forced
    /// to invent one.
    /// </summary>
    public async Task<DecisionRequest?> BuildRequestAsync(CancellationToken ct = default)
    {
        if (!CanSubmit)
            return null;

        var context = CombineContext(Description, FollowUpAnswered ? ContextAnswer : string.Empty);
        var dilemma = Dilemma.Create(Options.ToList(), context);
        var profile = await _repository.LoadProfileAsync(ct);
        var clampedWeight = Math.Clamp(Weight, DecisionWeight.Min, DecisionWeight.Max);

        var persona = EffectivePersona(profile);
        if (!PersonaId.TryFrom(persona.Id, out var personaId))
            return null;

        return new DecisionRequest(dilemma, profile, personaId, DecisionWeight.From(clampedWeight));
    }

    /// <summary>
    /// The description plus, when the follow-up was answered, that answer appended — capped at
    /// <see cref="Dilemma.MaxContextLength"/>. The description is never the thing trimmed away to
    /// make room: it is the entire reason this flow exists, so when the two together overflow the
    /// cap, the appended answer is what gets cut, first partially and then entirely if the
    /// description alone already fills the budget. Only when the description itself exceeds the
    /// cap is it truncated, and only as the last resort with nothing else left to trim.
    /// </summary>
    private static string CombineContext(string description, string answer)
    {
        var trimmedDescription = description.Trim();
        var trimmedAnswer = answer.Trim();

        if (trimmedAnswer.Length == 0)
            return Truncate(trimmedDescription, Dilemma.MaxContextLength);

        var combined = $"{trimmedDescription} {trimmedAnswer}";
        if (combined.Length <= Dilemma.MaxContextLength)
            return combined;

        var budget = Dilemma.MaxContextLength - trimmedDescription.Length - 1; // 1 for the joining space
        return budget > 0
            ? $"{trimmedDescription} {trimmedAnswer[..budget]}"
            : Truncate(trimmedDescription, Dilemma.MaxContextLength);
    }

    private static string Truncate(string value, int max) => value.Length <= max ? value : value[..max];
}
