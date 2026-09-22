using System.Collections.ObjectModel;
using CoreChoice.Application;

namespace CoreChoice.Presentation.Controls;

/// <summary>
/// The sheet behind "Answer these" — see the header comment in <c>RevisionSheet.xaml</c> for why
/// this exists as a themed sibling of <see cref="ConfirmationDialog"/>/<see cref="InfoDialog"/>
/// rather than a third, differently-shaped reuse of either. First (and only) consumer is
/// <see cref="AnalysisPage"/>.
/// </summary>
public partial class RevisionSheet : ContentView
{
    private TaskCompletionSource<IReadOnlyList<QuestionAnswer>?>? _pending;

    /// <summary>The card's own chrome that the question viewport has to share the sheet with:
    /// <c>Margin="28,20"</c> top and bottom, <c>Padding="24,26,24,24"</c> top and bottom, and the
    /// Grid's two 18px row gaps. Kept here as one number so the XAML stays the single place those
    /// values are chosen. The margin is 20 rather than the 48 the other dialogs use: with the
    /// keyboard up this card has barely 130 device-independent units to give the questions, and 56
    /// of them were going into whitespace nobody was looking at.</summary>
    private const double CardChrome = (20 * 2) + 26 + 24 + (18 * 2);

    /// <summary>Never shrink the question below this — one Editor's own MinimumHeightRequest, so
    /// there is always a field to type into. These are device-independent units, not pixels: a
    /// floor set in pixels is roughly three times too large on this class of screen, which makes
    /// the requested height exceed the row it sits in and the card's rows draw over each other.</summary>
    private const double MinimumQuestionViewport = 72;

    /// <summary>Two or three questions at rest is already a tall sheet; past this it should scroll
    /// rather than keep growing.</summary>
    private const double MaximumQuestionViewport = 320;

    public RevisionSheet()
    {
        InitializeComponent();
        SizeChanged += (_, _) => MeasureQuestionViewport();
    }

    /// <summary>
    /// Gives <c>QuestionScroll</c> the height the card actually has room for. This has to be
    /// computed rather than laid out: a ScrollView reports almost no desired height of its own, so
    /// as the flexible row of a content-sized card it collapses to a sliver — which is exactly what
    /// happened the moment <c>MainActivity</c>'s IME inset started shrinking the page for the
    /// keyboard, leaving the question being answered off screen. A star row did not fix it (the
    /// card is sized to its content, so the row has nothing to expand into) and neither did
    /// MinimumHeightRequest.
    ///
    /// Runs on every size change, so it re-runs when the keyboard opens and again when it closes:
    /// the sheet is a child of the page, and the page is what the inset resizes.
    /// </summary>
    private void MeasureQuestionViewport()
    {
        if (Height <= 0)
            return;

        var available = Height - CardChrome - HeadingBlock.Height - ButtonBlock.Height;
        QuestionScroll.HeightRequest =
            Math.Clamp(available, MinimumQuestionViewport, MaximumQuestionViewport);
    }

    public ObservableCollection<Presentation.RevisionAnswerEntry> Entries { get; } = [];

    /// <summary>
    /// Shows the sheet for <paramref name="questions"/> and waits for a decision. Returns the
    /// answers actually typed (as <see cref="QuestionAnswer"/> pairs, blanks included — the caller,
    /// <see cref="AnalysisViewModel.ReviseAsync"/>, is what filters blanks and refuses an all-blank
    /// submission) if "Get the answer again" was tapped, or <c>null</c> if the sheet was dismissed
    /// (the cancel button or the scrim) without submitting.
    ///
    /// "Never mind" must not lose the questions — <see cref="OnCancelClicked"/>/<see
    /// cref="OnScrimTapped"/> only resolve the pending task with <c>null</c>; they never touch
    /// <see cref="Entries"/> or <c>AnalysisViewModel.RevisionToken</c>/<c>OpenQuestions</c>, so
    /// "Answer these" stays offered afterwards and reopens the same sheet. <see cref="Entries"/> is
    /// therefore only rebuilt here when <paramref name="questions"/> is actually a different set
    /// from what it already holds — reopening after a dismissal reuses the same entries, so
    /// whatever was already typed is still there rather than wiped back to blank.
    /// </summary>
    public Task<IReadOnlyList<QuestionAnswer>?> ShowAsync(IReadOnlyList<string> questions)
    {
        // A sheet already open resolves to "dismissed" before a second one starts, rather than
        // leaving the first caller's Task pending forever — same discipline as
        // ConfirmationDialog.ShowAsync/InfoDialog.ShowAsync.
        _pending?.TrySetResult(null);

        if (!Entries.Select(entry => entry.Question).SequenceEqual(questions))
        {
            Entries.Clear();
            foreach (var question in questions)
                Entries.Add(new Presentation.RevisionAnswerEntry(question));
        }

        var tcs = new TaskCompletionSource<IReadOnlyList<QuestionAnswer>?>();
        _pending = tcs;
        IsVisible = true;

        // SizeChanged does not fire for a sheet whose size has not changed since it was last
        // shown, and the heading/button heights are only real once laid out — so measure again
        // here, after the layout pass this Show has just queued.
        Dispatcher.Dispatch(MeasureQuestionViewport);

        return tcs.Task;
    }

    private void OnSubmitClicked(object? sender, EventArgs e) =>
        Resolve(Entries.Select(entry => new QuestionAnswer(entry.Question, entry.Answer)).ToList());

    private void OnCancelClicked(object? sender, EventArgs e) => Resolve(null);

    private void OnScrimTapped(object? sender, EventArgs e) => Resolve(null);

    private void Resolve(IReadOnlyList<QuestionAnswer>? result)
    {
        IsVisible = false;
        var tcs = _pending;
        _pending = null;
        tcs?.TrySetResult(result);
    }
}
