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

    /// <summary>Shown on the Confirm screen instead of <see cref="ConfirmHelp"/> when
    /// <c>DilemmaViewModel.FramingFailed</c> is set — a framing attempt that throws must never be a
    /// dead end, so this names the situation plainly rather than leaving two blank fields with no
    /// explanation, or blocking the screen entirely.</summary>
    public static string FramingFailedNote =>
        "Couldn't draft this one automatically. Type your options below whenever you're ready.";

    /// <summary>Label for the collapsed/expandable recap of what was typed on the Describe screen,
    /// shown above the drafted options on Confirm so it is obvious where they came from — the same
    /// text whether the section is collapsed or expanded, since only the disclosure indicator
    /// changes state.</summary>
    public static string DescriptionRecapHeading => "What you told it";

    /// <summary>Micro-label over the Describe screen's free-text box.</summary>
    public static string DescribeSectionLabel => "YOUR SITUATION";

    /// <summary>Shared placeholder for every option field on the Confirm screen — the same hint
    /// regardless of which of the two or three rows it sits in.</summary>
    public static string OptionPlaceholder => "Type one option";

    /// <summary>"Option 1", "Option 2", "Option 3" — the Confirm screen's per-row micro-label,
    /// <paramref name="index"/> being the option's zero-based position in the list.</summary>
    public static string OptionOrdinal(int index) => $"Option {index + 1}";

    /// <summary>Heading over the weight slider, unchanged from the single-stage form.</summary>
    public static string WeightHeading => "How much rides on it";

    /// <summary>The footer's "Answering as {name}" line, split so the name can carry its own
    /// styling — the prefix half.</summary>
    public static string AnsweringAsPrefix => "Answering as ";

    /// <summary>The footer's tap target to change advisor.</summary>
    public static string ChangeAdvisorAction => "Change";

    /// <summary>The dictation button over the Describe screen's free-text box.</summary>
    public static string SpeakAction => "Speak";

    /// <summary>Headline over the post-skip strip's own progress label
    /// (<c>DilemmaViewModel.SkipStripLabel</c>) — shown only once, while no profile exists yet
    /// and the strip has not been dismissed.</summary>
    public static string SkipStripHeadline => "The advice gets sharper once it knows you";

    /// <summary>The quiet line an answer closes with when it was not personalized — the one
    /// moment the pitch for the test is concrete (a felt loss) rather than promised.</summary>
    public static string GenericAnswerNote => "This was general advice — I don't know you yet.";

    /// <summary>The link beside <see cref="GenericAnswerNote"/> into the test.</summary>
    public static string GenericAnswerAction => "Take the test";
}
