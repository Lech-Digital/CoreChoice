namespace CoreChoice.Services;

/// <summary>
/// Whether the platform itself says animations should not run — Android's own
/// Settings &gt; Accessibility &gt; "Remove animations" toggle, read as
/// <c>Settings.Global.ANIMATOR_DURATION_SCALE == 0</c>. <see cref="OnboardingPage"/> is this
/// interface's one consultation point: a single boolean to check rather than the platform call
/// itself, so the page's motion code stays platform-agnostic even though today's implementation
/// is Android-only. Not MAUI-free — nothing in this file's implementation needs to be, since it is
/// consulted from a page's code-behind, never from a view model linked into
/// <c>CoreChoice.App.Tests</c>.
/// </summary>
public interface IReducedMotionPreference
{
    /// <summary>True when the platform reports animations disabled, in which case every
    /// transition this app plays must become an instant cut: no fade, no translation.</summary>
    bool IsReduced { get; }
}
