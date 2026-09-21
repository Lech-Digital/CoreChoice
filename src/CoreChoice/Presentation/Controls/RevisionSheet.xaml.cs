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

    public RevisionSheet() => InitializeComponent();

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
