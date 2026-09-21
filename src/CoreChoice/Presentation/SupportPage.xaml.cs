namespace CoreChoice.Presentation;

/// <summary>
/// The support screen: what a person sees instead of an analysis when the server's refused
/// because what they described involves violence, an unlawful act, or self-harm. Reached from two
/// places — <see cref="DilemmaPage"/>'s Describe screen (the cheap short-circuit, before a persona
/// is even chosen) and <see cref="AnalysisPage"/> (a refusal discovered only once the request was
/// already built) — both of which build the already-resolved <see cref="SupportViewModel"/>
/// themselves and hand it across as a Shell navigation parameter, the same way
/// <see cref="AnalysisPage"/> already receives its <c>DecisionRequest</c>.
///
/// This page deliberately owns no part of the clean-up. By the time it appears, the draft has
/// already been cleared and the saved framing already deleted, both at the moment the refusal was
/// detected (see <see cref="DilemmaViewModel.ClearDraft"/> and <see cref="DraftReset"/>). That is
/// what makes "Go back", hardware back, an edge-swipe, a tab switch and the app being killed
/// outright all equivalent here — this screen has nothing left to tidy up, so there is no exit
/// route that can skip it.
///
/// The only MAUI-touching file among the three the support feature added — <see cref="SupportCopy"/>,
/// <see cref="SupportViewModel"/> and <see cref="SupportResources"/> are all MAUI-free by design so
/// their exact copy can be asserted in <c>CoreChoice.App.Tests</c>.
/// </summary>
public partial class SupportPage : ContentPage, IQueryAttributable
{
    public SupportPage()
    {
        InitializeComponent();
    }

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        if (query.TryGetValue("Support", out var value) && value is SupportViewModel viewModel)
            BindingContext = viewModel;
    }

    /// <summary>
    /// "Go back" — nothing was saved, and this did not use an analysis. Returns to the Ask tab's
    /// own root, never back onto the refused request that is still sitting further down the
    /// navigation stack. Clears nothing: that already happened, at the refusal.
    /// </summary>
    private async void OnGoBackClicked(object? sender, EventArgs e) =>
        await Shell.Current.GoToAsync($"//{nameof(DilemmaPage)}");
}
