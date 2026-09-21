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
        SizeChanged += OnSizeChanged;
    }

    /// <summary>
    /// Keeps the scrollable message area sized against the actual screen rather than a fixed guess.
    /// This overlay fills its whole host page (see the class doc: it is a sibling painted over
    /// <see cref="PageShell"/> inside that page's own root <c>Grid</c>), so once MAUI lays it out,
    /// its own <see cref="VisualElement.Height"/> already <em>is</em> the real available height —
    /// including on a screen much shorter than the Pixel this control was designed against. The
    /// XAML's own <c>MaximumHeightRequest="360"</c> is only the pre-layout fallback (before the
    /// first <c>SizeChanged</c> fires, <c>Height</c> is still -1).
    ///
    /// A first fix here capped the scroll body at half of this height, which still cut the fifth of
    /// five paragraphs short on the device this was verified against: that cap tracked only the
    /// scroll body itself, not the title/button/padding/margin sharing the same card, so the card's
    /// real total height was never actually kept inside a screen-relative budget — see
    /// <see cref="InfoDialogSizing.ComputeMessageScrollCap"/>'s own doc for the arithmetic that
    /// replaces it (that class also carries this control's unit tests, since it is the one part of
    /// this sizing that can be tested without a device).
    /// </summary>
    private void OnSizeChanged(object? sender, EventArgs e)
    {
        if (Height <= 0)
            return;

        MessageScroll.MaximumHeightRequest = InfoDialogSizing.ComputeMessageScrollCap(Height);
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
