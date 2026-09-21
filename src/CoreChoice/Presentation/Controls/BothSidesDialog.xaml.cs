using CoreChoice.Domain;

namespace CoreChoice.Presentation.Controls;

/// <summary>
/// The "Both sides" modal — see the header comment in <c>BothSidesDialog.xaml</c> for why this
/// exists as its own control rather than a second shape bolted onto <see cref="InfoDialog"/>.
/// First (and only) consumer is <see cref="AnalysisPage"/>.
/// </summary>
public partial class BothSidesDialog : ContentView
{
    private TaskCompletionSource? _pending;

    public BothSidesDialog()
    {
        InitializeComponent();
        SizeChanged += OnSizeChanged;
    }

    /// <summary>Keeps the scrollable options area sized against the actual screen rather than a
    /// fixed guess — the exact reasoning behind <see cref="InfoDialog.OnSizeChanged"/>, reused
    /// rather than duplicated via the same <see cref="InfoDialogSizing.ComputeMessageScrollCap"/>
    /// this overlay's own real <see cref="VisualElement.Height"/> is handed to once MAUI lays it
    /// out (it fills its whole host page, the same as InfoDialog).</summary>
    private void OnSizeChanged(object? sender, EventArgs e)
    {
        if (Height <= 0)
            return;

        OptionsScroll.MaximumHeightRequest = InfoDialogSizing.ComputeMessageScrollCap(Height);
    }

    /// <summary>Shows the dialog and waits until it is dismissed — the button or the scrim both
    /// mean the same thing here, same as <see cref="InfoDialog.ShowAsync"/>.</summary>
    public Task ShowAsync(IReadOnlyList<OptionAssessment> options)
    {
        // A dialog already open resolves before a second one starts, rather than leaving the
        // first caller's Task pending forever — same discipline as InfoDialog.ShowAsync.
        _pending?.TrySetResult();

        OptionsList.Options = options;

        var tcs = new TaskCompletionSource();
        _pending = tcs;
        IsVisible = true;
        return tcs.Task;
    }

    private void OnCloseClicked(object? sender, EventArgs e) => Dismiss();

    private void OnScrimTapped(object? sender, EventArgs e) => Dismiss();

    private void Dismiss()
    {
        IsVisible = false;
        var tcs = _pending;
        _pending = null;
        tcs?.TrySetResult();
    }
}
