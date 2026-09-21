using Android.App;
using Android.Runtime;

namespace CoreChoice;

[Application]
public class MainApplication(IntPtr handle, JniHandleOwnership ownership)
    : MauiApplication(handle, ownership)
{
    protected override MauiApp CreateMauiApp() => MauiProgram.CreateMauiApp();

    /// <summary>
    /// Suppresses one specific, confirmed-upstream MAUI 10.0.0 framework bug that otherwise crashes
    /// this app every single time it is destroyed (backing out from the Ask tab's true root, or
    /// swiping it away from Recents) — reproduced on this exact device (Pixel, Android 17 / API 37)
    /// via <c>adb logcat</c> while exiting, byte-for-byte matching the log the owner captured
    /// separately, and byte-for-byte matching the stack trace reported, confirmed and closed as a
    /// genuine regression in <c>dotnet/maui#32750</c> ("IServiceProvider is disposed with new Maui
    /// Project @ Android") — reproducible in a brand-new MAUI 10 project with zero custom code,
    /// affecting 10.0.0–10.0.10, fix targeted at .NET 10.0 SR2 (not yet released at the time of
    /// this fix; this project pins <c>Microsoft.Maui.Controls 10.0.0</c>, so upgrading past it is
    /// not something this change can do):
    ///
    /// <code>
    /// System.ObjectDisposedException: Cannot access a disposed object. Object name: 'IServiceProvider'.
    ///    at Microsoft.Maui.Controls.Platform.Compatibility.ShellFragmentContainer.OnDestroy()
    ///    at Microsoft.Maui.MauiContextExtensions.GetDispatcher()
    /// </code>
    ///
    /// The container that backs every <c>MauiContext</c> is disposed before Android finishes
    /// tearing down each Shell page's own hosting fragment; the last of those fragments then tries
    /// to resolve <c>IDispatcher</c> from that already-disposed container during its own
    /// <c>OnDestroy()</c> and throws. Nothing in this codebase reaches that call — decompiling the
    /// installed <c>Microsoft.Maui.Controls.dll</c>/<c>Microsoft.Maui.dll</c> (10.0.0,
    /// net10.0-android36.0) confirms <c>ShellFragmentContainer.OnDestroy</c> and
    /// <c>MauiContextExtensions.GetDispatcher</c> are both framework code with no app-level call
    /// site to fix; this is purely a MAUI hosting-layer lifecycle ordering bug.
    ///
    /// The alternative to swallowing it is what the owner actually saw before this fix: an
    /// "Application Error" dialog on every single exit from the app, of an app whose own store
    /// listing and privacy promise depend on feeling trustworthy — a strictly worse experience than
    /// a silent no-op for an exception that fires only after teardown has already begun (nothing is
    /// left running to corrupt: the fragment being destroyed has already lost its window, and neither
    /// it nor its ViewModel do anything further once <c>OnDestroy</c> returns) and carries no other
    /// symptom this session's own testing (or the upstream report) has ever tied to it. This handler
    /// is scoped as tightly as the signature allows — exact exception type, exact
    /// <see cref="ObjectDisposedException.ObjectName"/>, and the exact framework frame in the stack
    /// — specifically so it cannot mask an unrelated <see cref="ObjectDisposedException"/> (for
    /// example <c>PlayBillingService</c>'s own deliberate ones, which name themselves
    /// "PlayBillingService", not "IServiceProvider") or any other kind of crash, which still
    /// terminates the app exactly as before this change.
    /// </summary>
    public override void OnCreate()
    {
        base.OnCreate();
        AndroidEnvironment.UnhandledExceptionRaiser += OnAndroidUnhandledException;
    }

    private static void OnAndroidUnhandledException(object? sender, RaiseThrowableEventArgs e)
    {
        if (IsKnownShellTeardownDisposal(e.Exception))
            e.Handled = true;
    }

    private static bool IsKnownShellTeardownDisposal(Exception exception) =>
        exception is ObjectDisposedException { ObjectName: "IServiceProvider" } &&
        exception.StackTrace?.Contains("ShellFragmentContainer") == true;
}
