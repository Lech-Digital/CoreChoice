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

    /// <summary>Shown on the Describe screen itself when <c>DilemmaViewModel.IsOutOfCoins</c> is
    /// set — a balance of zero, not the model failing, so this never talks about drafting at all.
    /// What was typed stays right where it is; this only adds the plain fact and a way to Coins.</summary>
    public static string OutOfCoinsNote =>
        "You're out of coins, so there's nothing left to draft this with.";

    /// <summary>The Describe screen's own route to the Coins tab from <see cref="OutOfCoinsNote"/>
    /// — same label as the analysis screen's equivalent button, so the two read as one idea.</summary>
    public static string OutOfCoinsAction => "Get more coins";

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

    /// <summary>Replaces <see cref="SpeakAction"/> on the button while the microphone is open.
    /// Present tense and an ellipsis, because it is a state, not an action to take.</summary>
    public static string ListeningLabel => "Listening…";

    /// <summary>Headline over the post-skip strip's own progress label
    /// (<c>DilemmaViewModel.SkipStripLabel</c>) — shown only once, while no profile exists yet
    /// and the strip has not been dismissed. First person, on purpose (the owner's own direction):
    /// it is the advisor speaking about itself, not a description of "the advice" in the abstract
    /// — the same voice already used at <see cref="GenericAnswerNote"/> ("I don't know you yet")
    /// and <see cref="RevisedNote"/> ("now that I know a bit more").</summary>
    public static string SkipStripHeadline => "I get sharper once I know you";

    /// <summary>The quiet line an answer closes with when it was not personalized — the one
    /// moment the pitch for the test is concrete (a felt loss) rather than promised.</summary>
    public static string GenericAnswerNote => "This was general advice — I don't know you yet.";

    /// <summary>The link beside <see cref="GenericAnswerNote"/> into the test.</summary>
    public static string GenericAnswerAction => "Take the test";

    // --- Follow-up questions / revision (1.4.0) --------------------------------------------------
    // The frame around the model's own OpenQuestions — see DecisionAnalysis.OpenQuestions' own
    // doc. Plain, calm, no jargon: this is a free look, not a negotiation, and the person has
    // already spent their coin and has an answer either way.

    /// <summary>The action bar's second affordance, beside "That settles it" — leads to the
    /// revision sheet rather than ending the flow.</summary>
    public static string ReviseAction => "Answer these";

    /// <summary>Heading over the sheet's own question list.</summary>
    public static string ReviseSheetHeading => "Answer what you can";

    /// <summary>Explains the sheet is optional per question and free — this is the one free
    /// revision the coin already paid for, not a second charge.</summary>
    public static string ReviseSheetIntro =>
        "Skip anything you're not sure about. This won't cost you another coin.";

    public static string ReviseSubmitAction => "Get the answer again";

    public static string ReviseCancelAction => "Never mind";

    /// <summary>The quiet line <see cref="Controls.AnswerView"/> shows once a revision has actually
    /// replaced the answer — never alarming, since a changed recommendation from added context is
    /// the most honest thing this product does, not a correction of a mistake.</summary>
    public static string RevisedNote => "Revised, now that I know a bit more.";

    /// <summary>Shown, quietly, when the free revision has already been used (a 409) — not an
    /// error: the person has their answer, they have simply used it once already.</summary>
    public static string RevisionAlreadyUsedNote => "That free revision has already been used.";

    /// <summary>Shown when the advisor could not be reached (a 502) — the token was not consumed,
    /// so this says plainly that nothing was spent and the action is still there to try again.</summary>
    public static string RevisionUnavailableNote =>
        "The advisor could not be reached. Nothing was spent — try again.";

    /// <summary>The generic fallback for any other failure while revising.</summary>
    public static string RevisionFailedNote => "Something went wrong. Nothing was spent — try again.";
}
