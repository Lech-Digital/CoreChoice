namespace CoreChoice.Services;

/// <summary>
/// Persists onboarding state via <see cref="Preferences"/>, mirroring <see cref="ThemeService"/>'s
/// <c>corechoice_*</c> key convention. Touches a MAUI static, so unlike
/// <see cref="IOnboardingStore"/> this file is not linked into CoreChoice.App.Tests.
/// </summary>
internal sealed class PreferencesOnboardingStore : IOnboardingStore
{
    private const string SeenKey = "corechoice_onboarding_seen";
    private const string StripKey = "corechoice_skip_strip_dismissed";

    public bool HasSeenOnboarding
    {
        get => Preferences.Default.Get(SeenKey, false);
        set => Preferences.Default.Set(SeenKey, value);
    }

    public bool SkipStripDismissed
    {
        get => Preferences.Default.Get(StripKey, false);
        set => Preferences.Default.Set(StripKey, value);
    }
}
