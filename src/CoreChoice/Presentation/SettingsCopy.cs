namespace CoreChoice.Presentation;

/// <summary>
/// The words for Settings' About section — moved here from onboarding screen 4 (see spec §7):
/// a limitation someone reads when they go looking for it, not one announced before they have
/// asked anything. MAUI-free by design, like <see cref="OnboardingCopy"/> and
/// <see cref="SupportCopy"/> — linked by source into <c>CoreChoice.App.Tests</c>, where the exact
/// wording is asserted.
/// </summary>
public static class SettingsCopy
{
    public static string AboutHeadline => "What it can and cannot know";

    /// <summary>
    /// Says what the app does and does not know without promising what it will refuse to say —
    /// it still gives a straight answer, and it names what would change that answer, rather than
    /// drawing a hard line it cannot actually enforce.
    /// </summary>
    public static string AboutLimits =>
        "CoreChoice only knows what you tell it. When a decision involves someone else, it has heard "
        + "one side — yours — and it will say so rather than pretend otherwise. It will still give you a "
        + "straight answer; it will also tell you what would change it.";
}
