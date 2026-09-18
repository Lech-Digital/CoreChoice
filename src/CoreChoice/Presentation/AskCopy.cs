namespace CoreChoice.Presentation;

/// <summary>
/// Every word the describe-then-confirm Ask flow says, in one place and free of MAUI types so it
/// can be asserted on by exact string — the same reason <see cref="OnboardingCopy"/> and
/// <see cref="WaitingLineComposer"/> live where they do.
///
/// <see cref="ConfirmHeading"/> is deliberately tentative ("Sounds like...") rather than
/// declarative ("Your options are..."): the drafted options are a guess from a free-text
/// description, and a declarative heading invites acceptance where a tentative one invites the
/// correction <see cref="ConfirmHelp"/> asks for.
/// </summary>
public static class AskCopy
{
    public static string DescribePrompt => "What's going on?";

    public static string DescribePlaceholder =>
        "Things have been bad for months and I don't know if I'm giving up too early.";

    public static string DescribeAction => "Continue";

    public static string ManualEscapeHatch => "I already know my two options";

    public static string ConfirmHeading => "Sounds like you're deciding between";

    public static string ConfirmHelp => "Change these if they're not right. They're a guess from what you wrote.";

    public static string AddContextHeading => "One more thing, if you want";

    public static string SubmitAction => "Get the answer";

    public static string ResumeFramingPrefix => "You started this";
}
