namespace CoreChoice.Services;

/// <summary>
/// The two pieces of onboarding state, behind an interface purely so the view model stays free of
/// <c>Preferences</c> — a MAUI static, and therefore unlinkable into CoreChoice.App.Tests.
/// </summary>
public interface IOnboardingStore
{
    /// <summary>Set once the person finishes or skips onboarding; never reset by re-opening it.</summary>
    bool HasSeenOnboarding { get; set; }

    /// <summary>Set when the person dismisses the take-the-test strip on the Ask tab.</summary>
    bool SkipStripDismissed { get; set; }
}
