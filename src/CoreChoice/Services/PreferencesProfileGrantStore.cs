namespace CoreChoice.Services;

/// <summary>
/// Persists <see cref="IProfileGrantStore"/> via <see cref="Preferences"/>, following
/// <see cref="PreferencesOnboardingStore"/>'s <c>corechoice_*</c> key convention.
/// </summary>
internal sealed class PreferencesProfileGrantStore : IProfileGrantStore
{
    private const string SettledKey = "corechoice_profile_bonus_settled";

    public bool CompletionBonusSettled
    {
        get => Preferences.Default.Get(SettledKey, false);
        set => Preferences.Default.Set(SettledKey, value);
    }
}
