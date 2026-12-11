using CoreChoice.Localization;

namespace CoreChoice.Presentation;

/// <summary>
/// The words for Settings' About section — a real About (what CoreChoice is, who makes it, the
/// version), not the "what it can and cannot know" caveat that used to occupy this space. That
/// caveat was deliberately moved here from onboarding screen 4 when onboarding went from four
/// screens to three (see spec §7); the owner has since asked twice for this space to stop being
/// an entire section about the app's limits. It still gets one honest sentence, folded into the
/// real answer to "what is this" rather than announced on its own. MAUI-free by design, like
/// <see cref="OnboardingCopy"/> and <see cref="SupportCopy"/> — linked by source into
/// <c>CoreChoice.App.Tests</c>, where the exact wording is asserted.
/// </summary>
public static class SettingsCopy
{
    public static string AboutHeadline => Lang.Pick("What CoreChoice is", "Czym jest CoreChoice");

    /// <summary>
    /// What the app does, who makes it, and — in one sentence, not a section — what it does not
    /// know. Says what would need to be true (someone else's side) rather than drawing a hard
    /// line it cannot actually enforce.
    /// </summary>
    public static string AboutBody => Lang.Pick(
        "CoreChoice helps you decide between two options — not by predicting which is right, but by "
        + "weighing what actually matters to you against how you tend to choose. It only knows what "
        + "you tell it, so when someone else is involved, it has still only heard one side — yours.",
        "CoreChoice pomaga wybrać między dwiema opcjami — nie przewidując, która jest właściwa, tylko "
        + "zestawiając to, co naprawdę jest dla ciebie ważne, z tym, jak zwykle wybierasz. Wie tylko to, "
        + "co mu powiesz, więc gdy w grę wchodzi ktoś jeszcze, wciąż zna tylko jedną stronę — twoją.");

    /// <summary>Formats the version line from whatever the build actually produced — never a
    /// literal here, so this can't drift from the csproj's <c>ApplicationDisplayVersion</c>. The
    /// caller (<see cref="SettingsPage"/>'s code-behind, the one MAUI-aware place this copy
    /// reaches) supplies that value from <c>AppInfo.Current.VersionString</c>.</summary>
    public static string AboutVersionLabel(string version) => Lang.Pick($"Version {version}", $"Wersja {version}");
}
