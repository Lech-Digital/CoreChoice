namespace CoreChoice.Presentation;

/// <summary>One onboarding screen's text: a micro-label, a serif headline, a supporting line.</summary>
public sealed record OnboardingScreen(string Label, string Headline, string Body);

/// <summary>
/// Every word the onboarding says, in one place and free of MAUI types so it can be asserted on
/// by exact string — the same reason <see cref="WaitingLineComposer"/> and
/// <see cref="ProfileNoteComposer"/> live where they do.
///
/// Screen 3 describes the two-option flow the app actually has. The describe-then-confirm flow
/// exists on the server but not in this app yet; teaching it here would be misleading on first
/// run. When it ships, this file and its test change together.
/// </summary>
public static class OnboardingCopy
{
    public static IReadOnlyList<OnboardingScreen> Screens { get; } =
    [
        new("What this is",
            "You are not short of options",
            "You have read the reviews, made the list, asked three friends and had three answers. "
            + "What is missing is not more information. It is a way to stop."),

        new("Why the profile",
            "Fifty questions, yours to keep",
            "The personality test is free and stays free — the result is yours whether you ever "
            + "ask a question or not. It changes how you are advised, not whether you are."),

        new("How to ask",
            "Name the two things you are weighing",
            "Write down the two options as you would say them out loud, add anything that "
            + "matters, and say how much rides on it. Then pick who answers."),

        new("What it will not do",
            "It only ever hears your side",
            "It only ever hears one side of this — yours. Ask about a partner, a friend or "
            + "family and it will say so plainly. On a decision about someone who is not here, "
            + "it will not tell you to end things — it will tell you what it would need to find "
            + "out."),
    ];

    public static string SkipAction => "Skip for now";
    public static string NextAction => "Next";
    public static string StartTestAction => "Take the test";
}
