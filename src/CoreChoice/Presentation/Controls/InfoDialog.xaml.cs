namespace CoreChoice.Presentation.Controls;

/// <summary>
/// Reusable in-app informational overlay — a themed, single-button stand-in for
/// <c>DisplayAlertAsync</c>'s information form, the sibling <see cref="ConfirmationDialog"/> needs
/// for a screen that has nothing to confirm, only something to explain. First consumer is
/// <see cref="TestPage"/>'s "How to answer" help. Same usage as <see cref="ConfirmationDialog"/>:
/// add one instance to a page's own root <c>Grid</c> (a sibling placed after its
/// <see cref="PageShell"/>, so it paints on top) and drive it through <see cref="ShowAsync"/>.
/// </summary>
public partial class InfoDialog : ContentView
{
    private TaskCompletionSource? _pending;

    public InfoDialog()
    {
        InitializeComponent();
    }

    /// <summary>Shows the dialog and waits until it is dismissed — the button or the scrim both
    /// mean the same thing here, so unlike <see cref="ConfirmationDialog.ShowAsync"/> there is no
    /// bool to report back.</summary>
    public Task ShowAsync(string title, string message, string buttonText)
    {
        // A dialog already open resolves before a second one starts, rather than leaving the
        // first caller's Task pending forever — same discipline as ConfirmationDialog.ShowAsync.
        _pending?.TrySetResult();

        TitleLabel.Text = title;
        MessageLabel.Text = message;
        AcknowledgeButton.Text = buttonText;

        var tcs = new TaskCompletionSource();
        _pending = tcs;
        IsVisible = true;
        return tcs.Task;
    }

    private void OnAcknowledgeClicked(object? sender, EventArgs e) => Dismiss();

    private void OnScrimTapped(object? sender, EventArgs e) => Dismiss();

    private void Dismiss()
    {
        IsVisible = false;
        var tcs = _pending;
        _pending = null;
        tcs?.TrySetResult();
    }
}
