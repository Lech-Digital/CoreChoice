using CoreChoice.Application;
using CoreChoice.Presentation;
using CoreChoice.Localization;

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
        tabs.Items.Add(new ShellContent { Title = AppResources.Get("TabAsk"), Route = nameof(DilemmaPage), Content = dilemmaPage });
        tabs.Items.Add(new ShellContent { Title = AppResources.Get("TabAnswers"), Route = nameof(AnswersPage), Content = answersPage });
        tabs.Items.Add(new ShellContent { Title = AppResources.Get("TabProfile"), Route = nameof(TestIntroPage), Content = introPage });
        tabs.Items.Add(new ShellContent { Title = AppResources.Get("TabCoins"), Route = nameof(CoinsPage), Content = coinsPage });
        tabs.Items.Add(new ShellContent { Title = AppResources.Get("TabSettings"), Route = nameof(SettingsPage), Content = settingsPage });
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
    ///
    /// On this device (Android 17 / API 37) this override is never actually invoked at all — see
    /// <see cref="HandleBackRequest"/>'s own doc for why, and for the code path that now actually
    /// runs. Left intact rather than removed: it costs nothing, and it is exactly what still runs
    /// on any older OS build where Android still calls the legacy back-button dispatch.
    /// </summary>
    protected override bool OnBackButtonPressed()
    {
        var canPop = Navigation.NavigationStack.Count > 1;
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

    /// <summary>
    /// Same decision as <see cref="OnBackButtonPressed"/>, driven instead from
    /// <c>MainActivity</c>'s own <c>AndroidX.Activity.OnBackPressedCallback</c> — see that
    /// callback's own doc for the full story; in short, targeting API 36+ makes Android treat
    /// predictive back as permanently on regardless of the <c>enableOnBackInvokedCallback</c>
    /// manifest flag (confirmed by direct device testing: adb-driven hardware Back from the Ask
    /// tab's Confirm/options sub-stage exited the app outright on a Pixel running Android 17 / API
    /// 37, with that flag left <c>false</c> exactly as this project's manifest already sets it —
    /// <see cref="OnBackButtonPressed"/> above was simply never reached), so the legacy
    /// <c>Activity.OnBackPressed()</c> chain <see cref="OnBackButtonPressed"/> lives in is never
    /// called by the platform any more, and hardware back fell straight through to Android's own
    /// default action — finishing the activity — without ever reaching <see cref="BackNavigation.Decide"/>.
    /// Registering our own callback with the <c>OnBackPressedDispatcher</c> (the officially
    /// supported, version-agnostic replacement Google ships specifically to keep working whether
    /// or not predictive back is active) is what makes back work again.
    ///
    /// Has no <c>base.OnBackButtonPressed()</c> to defer to (an <c>OnBackPressedCallback</c> is not
    /// a <see cref="Shell"/> override), so unlike <see cref="OnBackButtonPressed"/> this method
    /// pops with this Shell's own <c>Navigation</c> directly —
    /// the same navigation stack <c>base.OnBackButtonPressed()</c> would otherwise have popped —
    /// and returns one plain answer: was the press consumed here (something popped, the
    /// Confirm/options sub-stage was backed out of, or we switched to the primary tab), or should
    /// the platform's own default action — exiting the app — run instead.
    /// </summary>
    /// <remarks>
    /// <c>Navigation.NavigationStack.Count &gt; 1</c>, not <c>&gt; 0</c> — confirmed by
    /// constructing this exact TabBar/ShellContent shape in isolation (Microsoft.Maui.Controls
    /// 10.0.0, no platform involved, so this is a pure-library fact rather than a device-specific
    /// one): a fresh <see cref="Shell"/> tab's own <c>Navigation.NavigationStack</c> already
    /// contains one entry — its own root content page — before anything is ever pushed onto it,
    /// exactly like a <c>NavigationPage</c>'s stack always includes its root. The previous
    /// <c>&gt; 0</c> comparison was therefore <em>always true</em>, on every tab, at every depth:
    /// this method always took the <see cref="BackNavigationAction.PopStack"/> branch and called
    /// <c>Navigation.PopAsync()</c> — including from the Ask tab's Confirm/options sub-stage
    /// with nothing actually pushed, where popping the one and only (root) entry either faults or
    /// no-ops, silently, since the call is fire-and-forget. <c>ReturnToDescribeStage()</c> was
    /// consequently never reached from here: this is the reported defect — hardware Back appearing
    /// to do nothing at all instead of returning to Describe, while still reporting the press as
    /// handled (so it also no longer fell through to exiting the app). Confirmed correct instead:
    /// each tab's own root reliably reports exactly 1, independently of which tab is current and of
    /// switching between them.
    /// </remarks>
    public bool HandleBackRequest()
    {
        var canPop = Navigation.NavigationStack.Count > 1;
        var isOnPrimaryTab = CurrentItem?.CurrentItem?.CurrentItem?.Route == nameof(DilemmaPage);

        var action = BackNavigation.Decide(canPop, isOnPrimaryTab, isOnPrimaryTab && _dilemmaPage.IsConfirmStage);

        switch (action)
        {
            case BackNavigationAction.PopStack:
                _ = Navigation.PopAsync();
                return true;
            case BackNavigationAction.GoToPrimaryTab:
                _ = GoToAsync($"//{nameof(DilemmaPage)}");
                return true;
            case BackNavigationAction.ReturnToDescribeStage:
                _dilemmaPage.ReturnToDescribeStage();
                return true;
            default:
                return false;
        }
    }
}
