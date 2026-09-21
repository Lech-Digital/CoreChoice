using Android.App;
using Android.Runtime;

namespace CoreChoice;

[Application]
public class MainApplication(IntPtr handle, JniHandleOwnership ownership)
    : MauiApplication(handle, ownership)
{
    protected override MauiApp CreateMauiApp() => MauiProgram.CreateMauiApp();

    // The exit-crash mitigation used to live here, as an AndroidEnvironment.UnhandledExceptionRaiser
    // handler filtered on the same ObjectDisposedException/"IServiceProvider"/ShellFragmentContainer
    // signature MainActivity.OnDestroy now checks. Confirmed on a real device (Pixel, Android 17 /
    // API 37) to leave the crash completely unchanged: that event fires at the wrong boundary for
    // this specific exception (inside the fragment's own OnDestroy(), not anywhere our code calls
    // from), so Handled = true there did not stop it becoming a fatal Java exception. See
    // MainActivity.OnDestroy's own doc for the working interception point and the full reasoning —
    // it is not duplicated here to avoid the two ever drifting apart.
}
