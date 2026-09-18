using Android.Provider;
using CoreChoice.Services;

namespace CoreChoice.Platforms.Android;

/// <summary>
/// Reads Android's own "remove animations" accessibility setting
/// (<c>Settings.Global.ANIMATOR_DURATION_SCALE</c>) once per check. This file touches
/// <c>Android.*</c> types throughout, so — like <see cref="AndroidVoiceDictation"/> — it cannot be
/// linked into <c>CoreChoice.App.Tests</c> and is verified statically here and on-device, not by a
/// unit test.
/// </summary>
internal sealed class AndroidReducedMotionPreference : IReducedMotionPreference
{
    public bool IsReduced
    {
        get
        {
            try
            {
                var context = global::Android.App.Application.Context;
                var scale = Settings.Global.GetFloat(context.ContentResolver, Settings.Global.AnimatorDurationScale, 1f);
                return scale == 0f;
            }
            catch (Exception)
            {
                // A missing or unreadable setting must never crash the onboarding screen — it
                // simply keeps the ordinary, animated motion.
                return false;
            }
        }
    }
}
