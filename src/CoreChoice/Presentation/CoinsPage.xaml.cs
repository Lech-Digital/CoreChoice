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
    /// "Both sides" toggle.
    ///
    /// This scroll only became capable of moving anything once <c>MainActivity</c>'s window-insets
    /// listener started applying the <c>Ime()</c> inset (see its own comment). Before that the
    /// keyboard painted over a content view that kept its full height, so the ScrollView's viewport
    /// never shrank and <c>MakeVisible</c> measured <c>RedeemRow</c> as already on screen — the
    /// call ran on every focus and did nothing, at any delay.
    ///
    /// The delay stays, for the reason the delay was always for: <c>Entry.Focused</c> fires the
    /// instant focus changes, and the inset arrives with the keyboard's show animation rather than
    /// before it. Scrolling immediately would still measure against the pre-keyboard height.
    /// </summary>
    private async void OnPromoCodeFocused(object? sender, FocusEventArgs e)
    {
        await Task.Delay(300);
        await CoinsShell.Scroller.ScrollToAsync(RedeemRow, ScrollToPosition.MakeVisible, true);
    }
}
