using CoreChoice.Application;
using CoreChoice.Presentation;

namespace CoreChoice;

/// <summary>
/// The bottom tab bar: <b>Ask</b> (<see cref="DilemmaPage"/>, the primary/default tab),
/// <b>Answers</b> (<see cref="AnswersPage"/>, the person's own decision history), <b>Profile</b>
/// (<see cref="TestIntroPage"/>, which auto-navigates on to <see cref="ProfilePage"/> once it is
/// safe to — see that page's own doc comment), <b>Coins</b> (<see cref="CoinsPage"/> — the
/// purchase screen; named for what it does now that a real list of analyses lives on the Answers
/// tab instead) and <b>Settings</b> (<see cref="SettingsPage"/>). The five tab roots are
/// constructed here from the five injected instances, not declared as ShellContent DataTemplates
/// in XAML, so each is guaranteed to come from the composition root's DI container (and so get its
/// view model by constructor injection) rather than an ambiguous Activator.CreateInstance path —
/// the same reasoning this class used for its single root page before tabs existed.
/// <see cref="TestPage"/>, <see cref="ProfilePage"/>, <see cref="PersonaPage"/>,
/// <see cref="AnalysisPage"/>, <see cref="AnswerDetailPage"/> and <see cref="SupportPage"/> stay
/// ordinary routes, pushed onto whichever tab's own stack sent the person there, never tabs of
/// their own.
/// </summary>
public partial class AppShell : Shell
{
    // Kept so the hardware back-button override below can ask the Ask tab's own root whether it
    // is showing a sub-stage (Confirm/options) worth backing out of — see OnBackButtonPressed.
    private readonly DilemmaPage _dilemmaPage;

    public AppShell(
        TestIntroPage introPage,
        DilemmaPage dilemmaPage,
        AnswersPage answersPage,
        CoinsPage coinsPage,
        SettingsPage settingsPage,
        ICoinLedgerClient coinLedger)
    {
        InitializeComponent();

        _dilemmaPage = dilemmaPage;

        Routing.RegisterRoute(nameof(TestPage), typeof(TestPage));
        Routing.RegisterRoute(nameof(ProfilePage), typeof(ProfilePage));
        Routing.RegisterRoute(nameof(PersonaPage), typeof(PersonaPage));
        Routing.RegisterRoute(nameof(AnalysisPage), typeof(AnalysisPage));
        Routing.RegisterRoute(nameof(AnswerDetailPage), typeof(AnswerDetailPage));
        Routing.RegisterRoute(nameof(SupportPage), typeof(SupportPage));

        var tabs = new TabBar();
        tabs.Items.Add(new ShellContent { Title = "Ask", Route = nameof(DilemmaPage), Content = dilemmaPage });
        tabs.Items.Add(new ShellContent { Title = "Answers", Route = nameof(AnswersPage), Content = answersPage });
        tabs.Items.Add(new ShellContent { Title = "Profile", Route = nameof(TestIntroPage), Content = introPage });
        tabs.Items.Add(new ShellContent { Title = "Coins", Route = nameof(CoinsPage), Content = coinsPage });
        tabs.Items.Add(new ShellContent { Title = "Settings", Route = nameof(SettingsPage), Content = settingsPage });
        Items.Add(tabs);

        // First contact: seeds the free coins. Fire-and-forget from the constructor, the same
        // shape this class previously used for its returning-person routing (now superseded by
        // Ask simply being the default tab): never blocks first render, and a dead network or an
        // unreachable backend simply leaves the balance wherever it already was — invisible and
        // harmless, never a crash or a hang. Safe to call on every launch because the server is
        // idempotent (see ICoinLedgerClient.EnsureSeededAsync's own doc comment).
        _ = SeedFirstContactCoinsAsync(coinLedger);
    }

    private static async Task SeedFirstContactCoinsAsync(ICoinLedgerClient coinLedger)
    {
        try
        {
            await coinLedger.EnsureSeededAsync();
        }
        catch (Exception)
        {
            // No signal, a dead server, a cold start with nothing reachable yet — none of it may
            // surface to the person. The balance simply stays whatever it last was.
        }
    }

    /// <summary>
    /// The hardware back button: pops the current tab's own pushed-page stack when there is
    /// something on it; failing that, backs the Ask tab's own root out of its Confirm/options
    /// sub-stage when that is what is showing (see <see cref="BackNavigation.Decide"/>'s own doc —
    /// this used to fall straight through to exiting the app instead, the reported defect);
    /// otherwise returns to the primary Ask tab from any other tab's root, and only exits the app
    /// from the Ask tab's own true root — standard Android behaviour, and the one case Shell's own
    /// default handling (which this defers to below) already gets right. The actual decision is
    /// <see cref="BackNavigation.Decide"/>, a MAUI-free pure function so it can be unit tested;
    /// this override is only the thin adapter reading Shell's and DilemmaPage's live state.
    /// </summary>
    protected override bool OnBackButtonPressed()
    {
        var canPop = Navigation.NavigationStack.Count > 0;
        var isOnPrimaryTab = CurrentItem?.CurrentItem?.CurrentItem?.Route == nameof(DilemmaPage);

        var action = BackNavigation.Decide(canPop, isOnPrimaryTab, isOnPrimaryTab && _dilemmaPage.IsConfirmStage);

        switch (action)
        {
            case BackNavigationAction.GoToPrimaryTab:
                _ = GoToAsync($"//{nameof(DilemmaPage)}");
                return true;
            case BackNavigationAction.ReturnToDescribeStage:
                _dilemmaPage.ReturnToDescribeStage();
                return true;
        }

        return base.OnBackButtonPressed();
    }
}
