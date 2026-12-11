using CommunityToolkit.Mvvm.ComponentModel;
using CoreChoice.Application;
using CoreChoice.Domain;
using CoreChoice.Localization;

namespace CoreChoice.Presentation;

/// <summary>
/// One IPIP item as the test page renders it. <see cref="Response"/> is non-null only once this
/// session has tapped an answer for an item currently on <see cref="TestViewModel.CurrentPage"/> —
/// an item the repository already holds an answer for from an earlier session never appears on a
/// page again at all.
/// </summary>
public sealed record TestItem(int Number, string Text, int? Response);

/// <summary>
/// Drives the fifty-item personality test, three items at a time. Answers persist to
/// <see cref="IProfileRepository"/> the moment they are made, not on page turn, so a person killed
/// by Android mid-test (or who simply gives up) loses nothing already tapped. No MAUI type is
/// referenced here: the page that hosts this view model owns navigation and layout, this view
/// model only reports progress and when the last item has been answered.
/// </summary>
public sealed partial class TestViewModel(IProfileRepository repository) : ObservableObject
{
    private const int PageSize = 3;

    // 0-based: the last page can hold fewer than PageSize items (50 is not a multiple of 3).
    private static readonly int TotalPages = (IpipItemBank.ItemCount + PageSize - 1) / PageSize;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanAdvance))]
    private IReadOnlyList<TestItem> currentPage = [];

    [ObservableProperty]
    private int answeredCount;

    /// <summary>0-based index of the page currently shown. Tracked so <see cref="BackAsync"/> and
    /// <see cref="AdvanceAsync"/> can step through pages one at a time once the person has gone
    /// back, rather than only ever landing on the unanswered frontier.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanGoBack))]
    [NotifyPropertyChangedFor(nameof(DisplayPosition))]
    private int pageIndex;

    public int TotalCount => IpipItemBank.ItemCount;

    /// <summary>
    /// The progress basis for the header counter and the hairline: the number of items "before"
    /// the page currently on screen, capped at <see cref="TotalCount"/> (<see cref="PageIndex"/>
    /// can sit one page past the last real one once the test is complete — see
    /// <see cref="BuildFrontierPage"/>'s own doc).
    ///
    /// Deliberately <see cref="PageIndex"/>-derived, not <see cref="AnsweredCount"/>: the two used
    /// to be interchangeable back when the frontier page was the only page ever shown (answering
    /// item 1-3 in order always left exactly <c>PageIndex * PageSize</c> items answered), which is
    /// exactly why the mismatch went unnoticed until <see cref="BackAsync"/> existed. Once a page
    /// behind the frontier can be shown again, <see cref="AnsweredCount"/> keeps counting every
    /// answer on the phone regardless of which page is on screen — reading e.g. "7 of 50" while
    /// items 1-3 are what's actually visible, the reported defect — whereas this always matches
    /// the page actually being shown, before, during, and after stepping back and forward through
    /// it again one page at a time (see <see cref="AdvanceAsync"/>'s own doc for why that never
    /// jumps straight to the frontier either).
    /// </summary>
    public int DisplayPosition => Math.Min(PageIndex * PageSize, TotalCount);

    /// <summary>
    /// True once every item on the current page carries a response. The page enables its "Next"
    /// control from this rather than from a raw count, so a partially answered page can never be
    /// advanced past.
    /// </summary>
    public bool CanAdvance => CurrentPage.Count > 0 && CurrentPage.All(i => i.Response.HasValue);

    /// <summary>True once there is a previous page to return to. The first page has nothing behind
    /// it, so the page hides its back control entirely rather than showing a dead one.</summary>
    public bool CanGoBack => PageIndex > 0;

    /// <summary>Loads (or resumes) the test: the first unanswered trio, in bank order.</summary>
    public async Task LoadAsync(CancellationToken ct = default)
    {
        var stored = await repository.LoadAnswersAsync(ct);
        AnsweredCount = stored.Responses.Count;
        CurrentPage = BuildFrontierPage(stored.Responses, out var frontierIndex);
        PageIndex = frontierIndex;
    }

    /// <summary>
    /// Persists one tap immediately and reflects it on the current page without reshuffling the
    /// other items on it, so answering the first of three does not make the second and third jump
    /// before the person has finished the page.
    /// </summary>
    public async Task AnswerAsync(int itemNumber, int response, CancellationToken ct = default)
    {
        await repository.SaveAnswerAsync(itemNumber, response, ct);

        var stored = await repository.LoadAnswersAsync(ct);
        AnsweredCount = stored.Responses.Count;

        CurrentPage = CurrentPage
            .Select(i => i.Number == itemNumber ? i with { Response = response } : i)
            .ToList();
    }

    /// <summary>
    /// Moves forward one page. If the person had gone back to review or correct an earlier trio,
    /// this steps to the next page in sequence — still showing whatever is already answered on it
    /// — rather than jumping straight to the unanswered frontier. Once the frontier is reached
    /// again, it behaves as before: returns true once there is nothing left to show — the page's
    /// cue to move on to the profile screen — or false with the next unanswered trio otherwise.
    /// </summary>
    public async Task<bool> AdvanceAsync(CancellationToken ct = default)
    {
        var stored = await repository.LoadAnswersAsync(ct);
        AnsweredCount = stored.Responses.Count;

        var frontierPage = BuildFrontierPage(stored.Responses, out var frontierIndex);
        var nextIndex = PageIndex + 1;

        if (nextIndex < frontierIndex)
        {
            // Still stepping through pages behind the frontier (reached via BackAsync) — show the
            // next one as-is rather than skipping ahead to the unanswered trio.
            CurrentPage = BuildPageAt(nextIndex, stored.Responses);
            PageIndex = nextIndex;
            return false;
        }

        if (AnsweredCount >= IpipItemBank.ItemCount)
        {
            CurrentPage = [];
            PageIndex = frontierIndex;
            return true;
        }

        CurrentPage = frontierPage;
        PageIndex = frontierIndex;
        return false;
    }

    /// <summary>
    /// Moves back to the previous page of three, pre-filling whatever responses are already stored
    /// for them so a mis-tap can be corrected. Does not touch any answer, and never reaches past
    /// what has already been recorded further forward. A no-op on the first page — the page must
    /// hide its back control there instead of calling this, per <see cref="CanGoBack"/>.
    /// </summary>
    public async Task BackAsync(CancellationToken ct = default)
    {
        if (PageIndex <= 0) return;

        var stored = await repository.LoadAnswersAsync(ct);
        AnsweredCount = stored.Responses.Count;

        var previousIndex = PageIndex - 1;
        CurrentPage = BuildPageAt(previousIndex, stored.Responses);
        PageIndex = previousIndex;
    }

    /// <summary>The first unanswered trio, in bank order — the frontier the person is progressing
    /// through. Already-answered items are skipped entirely rather than shown, which is what makes
    /// this different from <see cref="BuildPageAt"/>.</summary>
    private static IReadOnlyList<TestItem> BuildFrontierPage(
        IReadOnlyDictionary<int, int> responses, out int frontierIndex)
    {
        var page = IpipItemBank.Items
            .Where(i => !responses.ContainsKey(i.Number))
            .OrderBy(i => i.Number)
            .Take(PageSize)
            .Select(i => new TestItem(i.Number, Phrase(i), null))
            .ToList();

        frontierIndex = page.Count > 0 ? (page[0].Number - 1) / PageSize : TotalPages;
        return page;
    }

    /// <summary>The literal trio for a 0-based page index, in bank order, with any already-stored
    /// response filled in rather than skipped — used for revisiting a page, forward or back.</summary>
    private static IReadOnlyList<TestItem> BuildPageAt(int index, IReadOnlyDictionary<int, int> responses)
    {
        var start = index * PageSize + 1;
        var end = start + PageSize;

        return IpipItemBank.Items
            .Where(i => i.Number >= start && i.Number < end)
            .OrderBy(i => i.Number)
            .Select(i => new TestItem(i.Number, Phrase(i),
                responses.TryGetValue(i.Number, out var response) ? response : null))
            .ToList();
    }

    /// <summary>The item as a sentence in the language in effect: the bank's English stem with "I"
    /// in front ("I am the life of the party."), or its Polish translation. Only the words change;
    /// the item number, and with it the trait and the keying, never does.</summary>
    private static string Phrase(IpipItem item) => IpipItemBank.Statement(item.Number, Lang.Code);
}
