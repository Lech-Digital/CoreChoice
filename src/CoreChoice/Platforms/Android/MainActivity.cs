using Android.App;
using Android.Content.PM;
using Android.OS;
using AndroidX.Activity;
using AndroidX.Core.View;

namespace CoreChoice;

[Activity(Theme = "@style/Maui.SplashTheme", MainLauncher = true,
    LaunchMode = LaunchMode.SingleTop,
    ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation
        | ConfigChanges.UiMode | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize
        | ConfigChanges.Density)]
public class MainActivity : MauiAppCompatActivity
{
    protected override void OnCreate(Bundle? savedInstanceState)
    {
        // Set before base.OnCreate(): that call is what constructs App and runs ThemeService's
        // first Apply(), which reaches into CoreChoice.Platforms.Android.SystemBarAppearance to
        // colour the system bars — it must already have an Activity to act on by then.
        CoreChoice.Platforms.Android.SystemBarAppearance.Activity = this;

        base.OnCreate(savedInstanceState);

        // targetSdk 35+ enforces edge-to-edge: the app draws under the system bars whether it asks
        // to or not, and the removed windowOptOutEdgeToEdgeEnforcement manifest flag is a temporary
        // escape hatch this app deliberately does not use (see AndroidManifest.xml's own note on
        // enableOnBackInvokedCallback for the parallel reasoning on the back button). Both bars are
        // made fully transparent — SystemBarAppearance then keeps the window's own background in
        // step with whichever palette is active, so the app's real background colour shows through
        // rather than a black band — and the automatic contrast scrim Android draws behind a
        // transparent bar is switched off, since without it "transparent" still renders as a
        // translucent black strip, which is the exact symptom being fixed.
        WindowCompat.SetDecorFitsSystemWindows(Window!, false);
        Window!.SetStatusBarColor(global::Android.Graphics.Color.Transparent);
        Window.SetNavigationBarColor(global::Android.Graphics.Color.Transparent);
        if (OperatingSystem.IsAndroidVersionAtLeast(29))
        {
            Window.NavigationBarContrastEnforced = false;
            Window.StatusBarContrastEnforced = false;
        }

        // Pads the root content view — which holds both the page content and Shell's native
        // bottom tab bar — up by exactly the gesture/navigation bar's height, so the tab bar sits
        // above it instead of underneath it. Left deliberately to the bottom inset only: every
        // page already reserves generous, hand-tuned top padding for the status bar from before
        // edge-to-edge was enforced, and adding a second, dynamic top inset on top of that would
        // double-pad every screen rather than fix anything reported.
        var content = Window!.DecorView!.FindViewById(global::Android.Resource.Id.Content)!;
        ViewCompat.SetOnApplyWindowInsetsListener(content, new SystemBarsBottomInsetListener());

        // Shell's bottom tab bar is native chrome (a Material BottomNavigationView) with no XAML
        // surface — see TabBarLabelCentering's own doc for why its labels need a one-time,
        // measured nudge rather than a style fix, and why that is unrelated to the inset padding
        // above (it corrects where the label sits *inside* the bar, not the bar's height).
        CoreChoice.Platforms.Android.TabBarLabelCentering.Apply(content);

        // See HardwareBackCallback's own doc: on this OS (Android 17 / API 37, confirmed by direct
        // device testing) hardware Back no longer reaches AppShell.OnBackButtonPressed at all, so
        // it has to be intercepted here instead.
        OnBackPressedDispatcher.AddCallback(this, new HardwareBackCallback(this));
    }

    /// <summary>
    /// Targeting API 36+ makes Android treat predictive back as permanently enabled regardless of
    /// the <c>enableOnBackInvokedCallback</c> manifest flag (see that flag's own comment in
    /// <c>AndroidManifest.xml</c> — it already anticipated this "eventually"; direct device testing
    /// on this Pixel's Android 17 / API 37 confirms it has now arrived), which routes every back
    /// press through <c>OnBackPressedDispatcher</c> instead of the legacy
    /// <c>Activity.OnBackPressed()</c> override chain <see cref="CoreChoice.AppShell.OnBackButtonPressed"/>
    /// lives in — that override is simply never called any more, and an unhandled back press falls
    /// straight through to Android's own default action, finishing the activity. Registering this
    /// callback (the officially supported, version-agnostic API — see
    /// <c>developer.android.com/guide/navigation/custom-back/predictive-back-gesture</c>) is what
    /// makes hardware Back reach <see cref="CoreChoice.AppShell.HandleBackRequest"/> — and so
    /// <c>BackNavigation.Decide</c> — again, on this OS and any future one.
    ///
    /// Delegates to whichever page is this window's current root: normally <c>AppShell</c>, but
    /// first launch briefly roots on <c>OnboardingShell</c> instead (see <c>App.CreateWindow</c>),
    /// which has no back handling of its own to offer — Android's default action is exactly right
    /// there (there is nowhere else for onboarding's own Back to go), so this callback steps aside
    /// for anything that is not an <c>AppShell</c>.
    ///
    /// The "not handled" branch calls <see cref="Activity.Finish"/> directly rather than disabling
    /// this callback and re-invoking <c>OnBackPressedDispatcher.OnBackPressed()</c> to fall through
    /// to whatever the platform would otherwise have done — that redispatch pattern is the
    /// documented one, but direct device testing showed it doing nothing at all here (device logs
    /// confirmed the OS handed the press to this exact callback via <c>IOnBackInvokedCallback</c>,
    /// yet the app never exited): something else already registered on the same dispatcher
    /// (plausibly MAUI Shell's own per-fragment callback — see <c>MainApplication</c>'s doc on the
    /// teardown crash for the sibling finding that Shell registers one of these at all) is
    /// consuming the redispatched press as a silent no-op instead of letting it fall all the way
    /// through to the activity's own default action. Finishing directly sidesteps that dispatcher
    /// chain entirely and is exactly what "exit the app" already meant before this fix — the
    /// pre-fix default action this callback exists to restore for the cases <c>BackNavigation.Decide</c>
    /// still says should exit.
    /// </summary>
    private sealed class HardwareBackCallback(MainActivity activity) : OnBackPressedCallback(enabled: true)
    {
        public override void HandleOnBackPressed()
        {
            var root = Microsoft.Maui.Controls.Application.Current?.Windows.Count > 0
                ? Microsoft.Maui.Controls.Application.Current.Windows[0].Page
                : null;

            if (root is AppShell shell && shell.HandleBackRequest())
                return;

            activity.Finish();
        }
    }

    /// <summary>
    /// The first time <see cref="CoreChoice.Services.ThemeService.Apply"/> switches the app into
    /// dark mode (Settings default to a light-resolving choice, so this is the cold-start case for
    /// anyone who picks Dark, or the device's own dark mode for ThemeMode.System), setting
    /// <c>Application.UserAppTheme</c> flips this activity's own night-mode resources. Because
    /// MainActivity declares <see cref="ConfigChanges.UiMode"/> above, Android does not recreate
    /// the activity for that — instead AppCompatActivity's own onConfigurationChanged handling
    /// (invoked from inside <c>base.OnConfigurationChanged</c> below) re-resolves the theme against
    /// the new night qualifier and, as part of that, resets the window's background drawable back
    /// to the theme's own default windowBackground — Android's stock Material dark surface,
    /// <c>#121212</c> — even though <see cref="SystemBarAppearance.Apply"/> had already painted the
    /// real palette colour moments earlier in the same call stack. This is exactly the documented
    /// AppCompatDelegate caveat: an activity that opts out of recreation for uiMode changes must
    /// manually redo anything theme-dependent itself. Re-painting here, once that settles, is what
    /// makes the system navigation band show the palette's actual Bg in dark mode instead of that
    /// default.
    /// </summary>
    public override void OnConfigurationChanged(global::Android.Content.Res.Configuration newConfig)
    {
        base.OnConfigurationChanged(newConfig);
        CoreChoice.Platforms.Android.SystemBarAppearance.Reapply();
    }

    /// <summary>
    /// Suppresses one specific, confirmed-upstream MAUI 10.0.0 framework bug that otherwise crashes
    /// this app every time it is destroyed (backing out from the Ask tab's true root, or swiping it
    /// away from Recents): <c>dotnet/maui#32750</c> ("IServiceProvider is disposed with new Maui
    /// Project @ Android"), reproducible in a brand-new MAUI 10 project with zero custom code,
    /// affecting 10.0.0–10.0.10, fix targeted at .NET 10.0 SR2 (unreleased at the time of this fix;
    /// this project pins <c>Microsoft.Maui.Controls 10.0.0</c>, so upgrading past it is not
    /// something this change can do). <b>Delete this override once the project moves to a MAUI
    /// release containing that fix.</b>
    ///
    /// <code>
    /// System.ObjectDisposedException: Cannot access a disposed object. Object name: 'IServiceProvider'.
    ///    at Microsoft.Maui.Controls.Platform.Compatibility.ShellFragmentContainer.OnDestroy()
    ///    at Microsoft.Maui.MauiContextExtensions.GetDispatcher()
    /// </code>
    ///
    /// The container backing every <c>MauiContext</c> is disposed before Android finishes tearing
    /// down each Shell page's own hosting fragment; the last of those fragments then tries to
    /// resolve <c>IDispatcher</c> from that already-disposed container during its own
    /// <c>ShellFragmentContainer.OnDestroy()</c> (decompiled from the installed
    /// <c>Microsoft.Maui.Controls.dll</c> 10.0.0/net10.0-android36.0 — it calls
    /// <c>MauiContextExtensions.GetDispatcher(_mauiContext).Dispatch(...)</c> unconditionally, with
    /// no null/disposed check) and throws.
    ///
    /// A previous attempt swallowed this via <c>AndroidEnvironment.UnhandledExceptionRaiser</c> in
    /// <c>MainApplication</c>, filtered on this exact type/ObjectName/stack frame — confirmed on a
    /// real device (Pixel, Android 17 / API 37) to leave the crash completely unchanged. That event
    /// fires where the exception first tries to cross from managed code into Java — inside the
    /// fragment's own <c>OnDestroy()</c>, invoked by Android's Java-side <c>FragmentManager</c>, not
    /// anywhere our own code calls from. Whatever <c>Handled = true</c> actually suppresses there,
    /// it evidently is not "stop this from becoming a fatal Java exception": the exception still
    /// re-emerges as a genuine, propagating Java exception, unwinds back up through
    /// <c>FragmentManager</c>'s own Java frames, and re-enters managed code exactly where our own
    /// call originated: <c>base.OnDestroy()</c> below (which is what calls, transitively,
    /// <c>super.onDestroy()</c> → Java's own fragment teardown). Any Java exception raised during a
    /// JNI call FROM managed code — which is exactly what <c>base.OnDestroy()</c> is — is converted
    /// back into a managed exception and rethrown at that call site; standard .NET-for-Android JNI
    /// exception marshalling, not something specific to this bug. That makes an ordinary managed
    /// try/catch around <c>base.OnDestroy()</c> the correct interception point: by the time it
    /// reaches here it is unwinding as a normal CLR exception through a normal CLR call stack, not
    /// (yet again) something crossing a JNI boundary the way <c>UnhandledExceptionRaiser</c> handles.
    ///
    /// Scoped as tightly as the signature allows — exact exception type and exact
    /// <see cref="ObjectDisposedException.ObjectName"/> — so it cannot mask an unrelated
    /// <see cref="ObjectDisposedException"/>, in particular <c>PlayBillingService</c>'s own
    /// deliberate ones (which name themselves "PlayBillingService", never "IServiceProvider"), or
    /// any other kind of exception, which still terminates the app exactly as before this change.
    /// Nothing is left running to corrupt by swallowing it: teardown has already begun, the fragment
    /// being destroyed has already lost its window, and neither it nor its ViewModel do anything
    /// further once <c>OnDestroy()</c> returns.
    /// </summary>
    protected override void OnDestroy()
    {
        try
        {
            base.OnDestroy();
        }
        catch (ObjectDisposedException ex) when (ex.ObjectName == "IServiceProvider")
        {
            // Upstream dotnet/maui#32750 — see this method's own doc. Nothing further to do:
            // teardown was already complete in every way that matters by the time this throws.
        }
    }

    private sealed class SystemBarsBottomInsetListener : Java.Lang.Object, IOnApplyWindowInsetsListener
    {
        public WindowInsetsCompat OnApplyWindowInsets(global::Android.Views.View? v, WindowInsetsCompat? insets)
        {
            if (v is null || insets is null)
                return insets!;

            // BOTH ends, not just the bottom. The app draws edge to edge, so without the top
            // inset the page's own padding is measured from the screen edge and the first heading
            // sits hard against the status bar. The bottom inset keeps the tab bar clear of the
            // navigation bar; consuming the result below stops Material's BottomNavigationView
            // applying that same bottom inset a second time to its own height.
            var bars = insets.GetInsets(WindowInsetsCompat.Type.SystemBars());

            // The keyboard is padded for HERE, not by the window, and this is the only place it
            // can be. Calling SetDecorFitsSystemWindows(window, false) in OnCreate — which
            // edge-to-edge requires — also switches off the platform's own adjustResize handling:
            // from that point Android stops shrinking the window when the soft keyboard opens and
            // hands the app an Ime() inset instead, on the understanding that the app will apply
            // it. Nothing did. The keyboard simply painted over a content view that still believed
            // it was full height, so every ScrollView kept its full-height viewport and every
            // control the keyboard covered measured as perfectly visible — which is why
            // CoinsPage's ScrollToAsync(RedeemRow, MakeVisible) had nothing to scroll and the
            // Redeem button stayed behind the keyboard however long the call was delayed.
            //
            // Max, not sum: the IME inset is measured from the bottom of the screen and so already
            // contains the navigation bar's height, which the keyboard sits underneath. Adding
            // them would push the content up by the navigation bar twice.
            var ime = insets.GetInsets(WindowInsetsCompat.Type.Ime());
            var bottom = Math.Max(bars?.Bottom ?? 0, ime?.Bottom ?? 0);

            v.SetPadding(v.PaddingLeft, bars?.Top ?? 0, v.PaddingRight, bottom);

            // Consumed, not the original insets: this view already turned the bottom system-bar
            // inset into padding above, and Shell's native bottom tab bar (a Material
            // BottomNavigationView) applies that same bottom inset to itself automatically the
            // moment it sees one during dispatch — that's what inflated it to roughly natural
            // height plus a second full nav-bar inset. Returning WindowInsetsCompat.Consumed stops
            // the inset from reaching any descendant a second time, so the tab bar renders at its
            // own natural height instead of double-padded.
            return WindowInsetsCompat.Consumed;
        }
    }
}
