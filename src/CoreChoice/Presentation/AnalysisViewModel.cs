using CommunityToolkit.Mvvm.ComponentModel;
using CoreChoice.Application;
using CoreChoice.Domain;
using CoreChoice.Services;

namespace CoreChoice.Presentation;

/// <summary>
/// Backs the waiting screen and the answer itself — the payoff of the whole app. No MAUI type
/// appears anywhere in this file, same discipline as <see cref="DilemmaViewModel"/> and
/// <see cref="PersonaViewModel"/>: <c>CoreChoice.App.Tests</c> links this in by source, and a
/// converter or helper that touched <c>Microsoft.Maui.*</c> here would silently drop out of test
/// coverage entirely.
///
/// Every successful call is also recorded to <see cref="IDecisionHistory"/> — see the try/catch
/// inside <see cref="AskAsync"/>'s success branch — the moment the answer is known, so no later
/// screen can be built without a decision reaching history. That write is deliberately
/// best-effort: the person already has the answer on screen and has already spent the coin for
/// it, so a history-write failure must never look like either was taken away.
///
/// Every failure path is written to say one thing explicitly: the coin was not spent. The backend
/// refunds on every failure after the spend, but a person who cannot see that happened assumes the
/// worst, and that assumption costs more trust than the error itself — so <see cref="AskAsync"/>
/// never lets a bare exception reach the screen. Nothing escapes it uncaught, with one deliberate
/// exception: a caller-cancelled request (the person navigated away) propagates as the
/// <see cref="OperationCanceledException"/> it is, rather than being dressed up as a user-facing
/// error. That one exception is carved out as its own <c>catch (OperationCanceledException) when
/// (ct.IsCancellationRequested)</c> arm — mirroring <c>CoreChoiceApiClient.SendAsync</c>'s own
/// cancellation arm — that rethrows, ahead of a second, unconditional <c>catch (Exception)</c>.
/// Splitting them this way (rather than one <c>catch (Exception) when (!ct.IsCancellationRequested)</c>
/// filter doing both jobs) matters: with the single filter, a genuine bug thrown while <c>ct</c>
/// happened to already be cancelled fell through uncaught and crashed the screen instead of
/// showing the reassurance above.
/// </summary>
public sealed partial class AnalysisViewModel(
    IDecisionClient client, IDecisionHistory history, IFramingStore framingStore, DraftReset draftReset)
    : ObservableObject
{
    [ObservableProperty]
    private bool isWorking;

    /// <summary>The local, offline line shown the instant a request is sent — see
    /// <see cref="WaitingLineComposer"/>. Never blank: it is set before the call starts, from the
    /// request's own profile, so it never waits on a reply that has not arrived.</summary>
    [ObservableProperty]
    private string waitingLine = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Verdict))]
    [NotifyPropertyChangedFor(nameof(IsVerdictStrong))]
    [NotifyPropertyChangedFor(nameof(HasAnalysis))]
    [NotifyPropertyChangedFor(nameof(OpenQuestions))]
    [NotifyPropertyChangedFor(nameof(CanRevise))]
    private DecisionAnalysis? analysis;

    /// <summary>The balance left after paying for the analysis — arrives on the very response
    /// that spent the coin, so it is never a separate, potentially-stale round trip.</summary>
    [ObservableProperty]
    private int balance;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string? errorMessage;

    /// <summary>Whether the failure just shown is worth trying again for. False only for
    /// <see cref="InsufficientCoinsException"/> — retrying without more coins fails the same way
    /// every time.</summary>
    [ObservableProperty]
    private bool canRetry;

    /// <summary>True only for <see cref="InsufficientCoinsException"/>. The page uses this to
    /// offer a route to buying more coins instead of a retry button that cannot succeed.</summary>
    [ObservableProperty]
    private bool isOutOfCoins;

    /// <summary>
    /// The single-use proof this analysis earns for one free revision — see
    /// <see cref="AnalysedDecision.RevisionToken"/>. Null before an analysis exists, null for a
    /// refusal (nothing to revise), and null again once a revision has been submitted (no second
    /// one is offered) — <see cref="CanRevise"/> is what the page should actually check.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanRevise))]
    private Guid? revisionToken;

    /// <summary>Whether "Answer these" should be offered at all. False for a refusal
    /// (<see cref="RevisionToken"/> is null), false once <see cref="OpenQuestions"/> is empty (a
    /// refusal carries none, and the server may one day answer with none for an ordinary analysis
    /// too), and false again after a revision has already been redeemed.</summary>
    public bool CanRevise => RevisionToken is not null && OpenQuestions.Count > 0;

    /// <summary>The two or three questions this analysis said would change its answer — see
    /// <see cref="DecisionAnalysis.OpenQuestions"/>. Empty until an analysis exists.</summary>
    public IReadOnlyList<string> OpenQuestions => Analysis?.OpenQuestions ?? [];

    /// <summary>Set once a revision has actually replaced <see cref="Analysis"/> in place — drives
    /// the quiet "revised after added context" note <see cref="Controls.AnswerView"/> shows. Never
    /// reset by anything except a fresh <see cref="AskAsync"/>.</summary>
    [ObservableProperty]
    private bool isRevised;

    /// <summary>
    /// A plain, non-alarming sentence about the free revision itself — never routed through
    /// <see cref="ErrorMessage"/>, which swaps the whole screen for the error state. A 409 (the
    /// revision was already used) is not an error to shout about: the person has their answer, they
    /// have simply used it, so this sits quietly near where "Answer these" was instead. A 502 (the
    /// advisor unreachable) uses the same property with different wording, and leaves
    /// <see cref="CanRevise"/> true so the person can just try again.
    /// </summary>
    [ObservableProperty]
    private string? revisionNote;

    /// <summary>The recorded history row's id for the current analysis, captured from
    /// <see cref="IDecisionHistory.RecordAsync"/>'s return value so a later revision can update the
    /// same row in place rather than adding a second — see <see cref="IDecisionHistory.ReviseAsync"/>.
    /// Null when nothing was ever successfully recorded (the write is best-effort; see
    /// <see cref="AskAsync"/>'s own history try/catch).</summary>
    private long? _historyId;

    /// <summary>The advisor persona's display name, for the header. Set by the page from the
    /// navigation parameters handed forward from the persona picker — this view model has no
    /// dependency on <c>IPersonaCatalog</c> of its own, since the name was already resolved before
    /// this screen was ever reached.</summary>
    [ObservableProperty]
    private string personaDisplayName = string.Empty;

    /// <summary>The receipt from a framing drafted on the Ask screen, carried alongside the
    /// request exactly the way <see cref="PersonaDisplayName"/> already is — set by the page from
    /// Shell navigation parameters, never part of <see cref="DecisionRequest"/> itself. Null for a
    /// manual ask, which has no receipt to redeem.</summary>
    [ObservableProperty]
    private Guid? framingId;

    /// <summary>Whether the framing's follow-up question was actually answered — travels the same
    /// way as <see cref="FramingId"/>, for the same reason.</summary>
    [ObservableProperty]
    private bool followUpAnswered;

    /// <summary>
    /// The loading screen's small "reading" footer — every trait's coarse band, in the same
    /// "Openness low" style <see cref="ProfileViewModel.BuildSummary"/> already uses, not the raw
    /// 0-100 score the artboard's own mockup shows. This app never puts a bare number in front of
    /// someone (see <see cref="VerdictLabel"/>'s doc for why), so the footer follows that rule
    /// rather than the artboard's literal placeholder figures. Empty when there is no profile —
    /// <see cref="HasReadingSummary"/> is what the page checks before showing this section at all.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasReadingSummary))]
    private string readingSummary = string.Empty;

    private DecisionRequest? _lastRequest;

    /// <summary>Set exactly when the server refused to analyse and returned a support payload
    /// instead. <see cref="Analysis"/> is never set alongside this — see <see cref="AskAsync"/>'s
    /// support branch, which returns before either the history write or the framing redemption
    /// below it, so a refusal never produces a history row and never redeems a receipt it did not
    /// use. That branch also deletes the saved framing outright and clears the compose screen's
    /// draft (through <see cref="DraftReset"/>) before returning: the refused text must not
    /// survive on this device by any exit route, and losing the coin with it is the accepted
    /// price. The page reads this after <see cref="AskAsync"/> completes and navigates to the
    /// support screen instead of rendering an analysis.</summary>
    public SupportOutcome? Support { get; private set; }

    /// <summary>The client-side kind <see cref="SupportPage"/> switches its copy on, resolved from
    /// <see cref="Support"/>'s raw wire string. Null until a support outcome exists.</summary>
    public SupportKind? SupportKind => Support is null ? null : SupportCopy.KindFromWire(Support.Kind);

    public bool HasReadingSummary => !string.IsNullOrEmpty(ReadingSummary);

    public bool HasAnalysis => Analysis is not null;

    public bool HasError => ErrorMessage is not null;

    /// <summary>The four-word verdict, never the raw confidence number — see
    /// <see cref="VerdictLabel"/>'s own doc for why the number itself never reaches a screen.
    /// Empty until an analysis exists.</summary>
    public string Verdict => Analysis is null ? string.Empty : VerdictLabel.For(Analysis.Confidence);

    /// <summary>Whether the verdict badge should carry accent emphasis.</summary>
    public bool IsVerdictStrong => Analysis is not null && VerdictLabel.IsStrong(Analysis.Confidence);

    /// <summary>Whether the "Both sides" detail — each option's strengths and risks — is
    /// currently expanded on the answer screen. Local, page-only state: never reset by anything
    /// except a fresh <see cref="AskAsync"/>.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BothSidesButtonLabel))]
    private bool areBothSidesShown;

    /// <summary>The toggle button's own label, so tapping it visibly changes something even
    /// though the content it reveals is appended far below the fold — without this the button
    /// read as though it did nothing at all, the reported defect.</summary>
    public string BothSidesButtonLabel => AreBothSidesShown ? "Hide both sides" : "Both sides";

    public void ToggleBothSides() => AreBothSidesShown = !AreBothSidesShown;

    /// <summary>
    /// "That settles it" — the flow is genuinely over. Requests the same <see cref="DraftReset"/>
    /// signal a refusal already uses, so the compose screen this analysis came from (a different
    /// view model — see <see cref="DraftReset"/>'s own doc for why this is the only channel between
    /// them) drops back to a fresh Describe screen: empty, Stage reset, no lingering FramingId.
    /// Without this, the Ask tab kept showing the same Confirm/options screen the person had just
    /// finished, one tap away from spending another coin right after they said they were done —
    /// the reported defect. The framing this analysis redeemed was already marked so in
    /// <see cref="AskAsync"/>'s success branch, so it also stops surfacing as resumable; an
    /// abandoned framing (never asked) is untouched by either and still resumes normally.
    /// </summary>
    public void Settle() => draftReset.Request();

    /// <summary>
    /// Sends one request and resolves into exactly one of: a rendered analysis, or a message that
    /// explicitly says the coin is safe. <see cref="WaitingLine"/> is computed from
    /// <paramref name="request"/>'s own profile before the call starts, and <see cref="IsWorking"/>
    /// is guaranteed true for the call's duration and false afterward — including when the call
    /// throws — because both are set in a <c>finally</c> block.
    /// </summary>
    public async Task AskAsync(DecisionRequest request, CancellationToken ct = default)
    {
        _lastRequest = request;
        WaitingLine = WaitingLineComposer.Compose(request.Profile);
        ReadingSummary = request.Profile.IsPresent ? BuildReadingSummary(request.Profile) : string.Empty;
        ErrorMessage = null;
        CanRetry = false;
        IsOutOfCoins = false;
        Analysis = null;
        Support = null;
        AreBothSidesShown = false;
        RevisionToken = null;
        RevisionNote = null;
        IsRevised = false;
        _historyId = null;
        IsWorking = true;
        try
        {
            var result = await client.AnalyseAsync(request, FramingId, FollowUpAnswered, ct);

            if (result.Support is not null)
            {
                // A refusal, not a failure: the server understood the request perfectly and the
                // answer is that this is not something to weigh up. Nothing here may write a
                // history row (see this class's own doc — that history is evidence on a phone
                // another person may hold) or mark FramingId redeemed.
                //
                // What it must do, before anything navigates anywhere, is get rid of what the
                // person already wrote down. The framing this request was built from is a row on
                // this device holding the description VERBATIM (see SavedFraming), and it is
                // surfaced back on the Ask tab's resume list; and the compose screen is still
                // holding the same text in memory. Both go now — not on the support screen's "Go
                // back", which only covers the one exit route that happens to be a button.
                //
                // The unredeemed framing is deleted rather than merely left unredeemed, so the
                // coin it paid for is lost. That is the correct trade and not a regression: the
                // dilemma that coin paid for is refused anyway, and the alternative is leaving a
                // disclosure on disk in order to save it.
                Support = result.Support;
                Balance = result.Balance;

                if (FramingId is { } refusedFramingId)
                {
                    try
                    {
                        await framingStore.DeleteAsync(refusedFramingId, CancellationToken.None);
                    }
                    catch (Exception)
                    {
                        // Best-effort, and CancellationToken.None, for the same reason the history
                        // write below is: the person is already on their way to a screen that says
                        // nothing was kept, and a locked database must not turn into an error there.
                    }
                }

                // The compose screen's own draft — see DraftReset for why this is a signal rather
                // than a reference to DilemmaViewModel.
                draftReset.Request();
                return;
            }

            // Never null here: the branch above already returned for the one case
            // (result.Support is not null) where the API client leaves Analysis unset.
            var analysis = result.Analysis!;
            Analysis = analysis;
            Balance = result.Balance;
            RevisionToken = result.RevisionToken;

            // Recorded the instant the answer is known — the moment no later screen can miss it —
            // and deliberately with CancellationToken.None: the person already has both the answer
            // on screen and the spent coin by this point, so a slow disk, a locked database file,
            // or the caller navigating away right now must never look like either was taken back.
            // Nothing from this call is allowed to reach the person: not an error message, not a
            // thrown exception, nothing.
            try
            {
                // Captured so a later ReviseAsync can update this exact row in place rather than
                // adding a second — see IDecisionHistory.ReviseAsync. Left null (the default) if
                // this write fails, which simply means a later revision's own history update is a
                // no-op: the answer on screen is still correct either way, only local bookkeeping
                // of it is not, same trade the catch below already makes.
                _historyId = await history.RecordAsync(request.Dilemma, request.Persona, request.Weight, analysis, CancellationToken.None);
            }
            catch (Exception)
            {
                // Best-effort only. The answer the person already has is worth more than a
                // perfect history, so a storage failure here is swallowed, never surfaced.
            }

            // The framing is marked redeemed only now that the analysis it paid for has actually
            // succeeded — never when it was merely sent. A failed analysis (below) must leave it
            // exactly as it was: still unredeemed, so it can be picked back up without spending a
            // second coin. Best-effort and CancellationToken.None for the same reason as the
            // history write above: the person already has the answer, so a local bookkeeping
            // failure here must never look like anything was taken away.
            if (FramingId is { } framingId)
            {
                try
                {
                    await framingStore.MarkRedeemedAsync(framingId, CancellationToken.None);
                }
                catch (Exception)
                {
                    // Best-effort only — see above.
                }
            }
        }
        catch (InsufficientCoinsException ex)
        {
            // ex.Message already carries both numbers ("This costs {required} coin(s); the
            // balance is {available}.") — repeating them by hand here would risk drifting from
            // what the exception actually carries.
            ErrorMessage = $"{ex.Message} Get more coins to continue.";
            CanRetry = false;
            IsOutOfCoins = true;
        }
        catch (DecisionUnavailableException ex)
        {
            // ex.Message is always one of CoreChoiceApiClient's own short, person-facing
            // sentences ("The server could not be reached.", "The request timed out.", the
            // advisor being temporarily unavailable, or a rate limit) — using it here is what
            // lets this screen say which of those actually happened, instead of flattening all
            // of them into one guess.
            ErrorMessage = $"{ex.Message} Your coin was not spent.";
            CanRetry = true;
        }
        catch (MalformedAdvisorResponseException)
        {
            ErrorMessage = "That came back unusable. Your coin was not spent.";
            CanRetry = true;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Genuine caller cancellation (the person navigated away): propagate it as the
            // cancellation it is, rather than showing an error the person did not cause.
            throw;
        }
        catch (Exception)
        {
            // The catch-all this codebase needs: three too-narrow-catch bugs have already shipped
            // in the HTTP client here, and a bare exception reaching this screen would show a
            // stack-trace-shaped message where a reassurance belongs. Split from the cancellation
            // arm above on purpose: a single `when (!ct.IsCancellationRequested)` filter used to
            // gate this whole catch, which meant a genuine bug thrown while ct happened to already
            // be cancelled fell through both arms and crashed the screen instead of showing the
            // reassurance. This arm now catches everything that is not the caller's own
            // cancellation, unconditionally.
            ErrorMessage = "Something went wrong. Your coin was not spent.";
            CanRetry = true;
        }
        finally
        {
            IsWorking = false;
        }
    }

    /// <summary>Re-sends the last request verbatim — the "try again" affordance for every
    /// retryable failure. Does nothing if nothing has been asked yet.</summary>
    public Task RetryAsync(CancellationToken ct = default) =>
        _lastRequest is null ? Task.CompletedTask : AskAsync(_lastRequest, ct);

    /// <summary>
    /// Submits the person's answers to <see cref="OpenQuestions"/> against <see cref="RevisionToken"/>,
    /// redeeming the free revision the original analysis earned. Does nothing if there is nothing to
    /// revise (no analysis, no token) or if every answer is blank — the plan is "answering a subset
    /// is the common case, answering none is refused client-side before a request is even made", so
    /// this mirrors the server's own belt-and-braces check rather than sending a request the server
    /// would only reject.
    ///
    /// <see cref="Analysis"/> is set to null for the call's duration, exactly like
    /// <see cref="AskAsync"/>'s own opening — the page's three states are mutually exclusive
    /// (<c>IsWorking</c>/<c>HasAnalysis</c>/<c>HasError</c>, each its own overlapping Grid child), so
    /// the existing loading treatment can only show cleanly if the answer currently on screen steps
    /// aside for it. It is restored — the ORIGINAL analysis, unchanged — on every outcome that
    /// leaves the person back on this screen looking at an answer: a spent token, an unreachable
    /// advisor, or an unexpected failure. It is deliberately NOT restored when the revision itself
    /// is refused (a grave reclassification): the person is not coming back to look at the original
    /// answer, they are on their way to the support screen, the same way <see cref="AskAsync"/>'s
    /// own support branch never sets <see cref="Analysis"/> at all.
    /// </summary>
    public async Task ReviseAsync(IReadOnlyList<QuestionAnswer> answers, CancellationToken ct = default)
    {
        if (Analysis is null || RevisionToken is not { } token || _lastRequest is null)
            return;

        var nonBlank = answers.Where(a => !string.IsNullOrWhiteSpace(a.Answer)).ToList();
        if (nonBlank.Count == 0)
            return;

        var original = Analysis;
        RevisionNote = null;
        Analysis = null;
        IsWorking = true;
        try
        {
            var outcome = await client.ReviseAsync(
                new RevisionRequest(_lastRequest, token, original.Recommendation, nonBlank), ct);

            if (outcome.Failure == RevisionFailure.TokenUnavailable)
            {
                // Not an error to shout about: the person has their answer, they have simply used
                // the one free revision already. The action disappears rather than staying to fail
                // the same way again.
                Analysis = original;
                RevisionToken = null;
                RevisionNote = AskCopy.RevisionAlreadyUsedNote;
                return;
            }

            if (outcome.Failure == RevisionFailure.ModelUnavailable)
            {
                // The advisor could not be reached, but the token was deliberately not consumed
                // server-side (see ReviseEndpoint) — RevisionToken stays exactly as it was, so
                // CanRevise stays true and the person can simply try again.
                Analysis = original;
                RevisionNote = AskCopy.RevisionUnavailableNote;
                return;
            }

            var decision = outcome.Decision!;

            if (decision.Support is not null)
            {
                // A revision that classifies graver than the original: handled exactly like any
                // other refusal (see AskAsync's own support branch). Analysis is left null — this
                // screen renders nothing of the old answer while the page navigates to the support
                // screen, and the original is not restored: the person is not coming back to it.
                Support = decision.Support;
                Balance = decision.Balance;
                RevisionToken = null;
                return;
            }

            Analysis = decision.Analysis;
            Balance = decision.Balance;
            RevisionToken = null;
            IsRevised = true;

            if (_historyId is { } id)
            {
                try
                {
                    await history.ReviseAsync(id, decision.Analysis!, CancellationToken.None);
                }
                catch (Exception)
                {
                    // Best-effort, same reasoning as AskAsync's own history write: the revised
                    // answer the person already has on screen is worth more than a perfect history.
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            Analysis = original;
            throw;
        }
        catch (Exception)
        {
            Analysis = original;
            RevisionNote = AskCopy.RevisionFailedNote;
        }
        finally
        {
            IsWorking = false;
        }
    }

    /// <summary>Same "Openness low" style <see cref="ProfileViewModel.BuildSummary"/> uses for the
    /// free result screen — the coarse three-level band, never the raw score.</summary>
    private static string BuildReadingSummary(OceanProfile profile) => string.Join(" · ",
    [
        $"Openness {profile.Openness.Band}",
        $"Conscientiousness {profile.Conscientiousness.Band}",
        $"Extraversion {profile.Extraversion.Band}",
        $"Agreeableness {profile.Agreeableness.Band}",
        $"Neuroticism {profile.Neuroticism.Band}",
    ]);
}
