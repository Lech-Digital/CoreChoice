namespace CoreChoice.Services;

/// <summary>
/// Remembers that the profile-completion bonus has been settled for this device, so the test's
/// intro screen stops promising coins it cannot deliver.
///
/// The server grants that bonus <b>once per device</b> (see the server's <c>GrantPolicy</c>, which
/// answers a second claim with <c>already-granted</c>), but the intro screen stated it flatly —
/// so anyone retaking was told, in bold, that finishing would add five analyses, and finishing
/// added nothing. This is the flag that turns that promise off once it is spent.
///
/// Behind an interface for the same reason as <see cref="IOnboardingStore"/>: the implementation
/// touches <c>Preferences</c>, a MAUI static, which cannot be linked into CoreChoice.App.Tests.
/// </summary>
public interface IProfileGrantStore
{
    /// <summary>True once the server has told us the bonus is spent — either because this device
    /// just claimed it, or because it had claimed it before. Never reset: the server's own rule is
    /// once per device for the life of the device, and a retake does not restore it.</summary>
    bool CompletionBonusSettled { get; set; }
}
