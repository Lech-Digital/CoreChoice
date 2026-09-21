namespace CoreChoice.Presentation;

/// <summary>
/// Artboard 8 · "Coins" — the coins/analyses store the answer screen's "Get more coins" links to.
/// Named "Coins" rather than the artboard's original "Analyses": this is the purchase screen, and
/// calling it "Analyses" would be actively misleading once the Answers tab holds a real list of
/// past analyses. Buying is fully implemented in <see cref="CoinsViewModel.BuyAsync"/> but disabled for now
/// (see that class's own doc): there is no backend endpoint yet to redeem a Play purchase, so
/// <see cref="CoinsViewModel.CanBuy"/> is false today regardless of the device. Each row's
/// <c>IsEnabled</c> binding already reflects that (blocking the gesture recognizer), and the
/// handlers below guard on it again defensively, since this page cannot be exercised on a device
/// from this machine.
/// </summary>
public partial class CoinsPage : ContentPage
{
    private readonly CoinsViewModel _viewModel;

    public CoinsPage(CoinsViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        BindingContext = viewModel;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await _viewModel.LoadAsync();
    }

    private Task BuyAsync(string productId) =>
        _viewModel.CanBuy ? _viewModel.BuyAsync(productId) : Task.CompletedTask;

    private async void OnBuyTenTapped(object? sender, TappedEventArgs e) =>
        await BuyAsync(CoinsViewModel.TenAnalysesProductId);

    private async void OnBuyThirtyTapped(object? sender, TappedEventArgs e) =>
        await BuyAsync(CoinsViewModel.ThirtyAnalysesProductId);

    private async void OnBuyHundredTapped(object? sender, TappedEventArgs e) =>
        await BuyAsync(CoinsViewModel.HundredAnalysesProductId);

    private async void OnRedeemTapped(object? sender, EventArgs e)
    {
        if (_viewModel.CanRedeem)
            await _viewModel.RedeemPromoCodeAsync();
    }

    /// <summary>
    /// Scrolls the Redeem row into view when the code field is focused and the keyboard comes up —
    /// the reported defect: the button sits directly under the promo-code entry, low enough on the
    /// page that the keyboard covered it entirely, with nothing on screen suggesting it was still
    /// there. Same control this reaches through (<c>PageShell.Scroller</c>) as <c>AnalysisPage</c>'s
    /// "Both sides" toggle. The short delay is deliberate, unlike that case: <c>Entry.Focused</c>
    /// fires the instant focus changes, before the platform's keyboard-show animation has actually
    /// shrunk the visible viewport, so scrolling immediately can measure <c>RedeemRow</c> as already
    /// visible against the still-tall pre-keyboard height and do nothing.
    /// </summary>
    private async void OnPromoCodeFocused(object? sender, FocusEventArgs e)
    {
        await Task.Delay(250);
        await CoinsShell.Scroller.ScrollToAsync(RedeemRow, ScrollToPosition.MakeVisible, true);
    }
}
