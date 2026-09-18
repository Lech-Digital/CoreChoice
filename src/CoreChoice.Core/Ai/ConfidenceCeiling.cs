using CoreChoice.Domain;

namespace CoreChoice.Ai;

/// <summary>
/// How confident an analysis is allowed to be when it concerns someone who is not present.
///
/// Deliberately not a user setting. A switch labelled "just give me a straight answer" would be
/// found by exactly the person the ceiling protects, and the research this was designed against is
/// specific that people prefer the flattering answer even when it is worse. Confidence is earned
/// by closing the gap instead: say more about the absent person, and the ceiling rises because
/// there is now something to be confident on.
///
/// A pure function because it is evaluated twice — once to fill the prompt's placeholder before
/// the call, once to clamp the model's answer after it — and those two values must never disagree.
/// </summary>
public static class ConfidenceCeiling
{
    public const int BareAccount = 50;
    public const int ContextSupplied = 65;
    public const int OtherSideDescribed = 80;

    /// <param name="followUpAnswered">
    /// Whether the person answered the framing step's one follow-up question. It can only raise the
    /// ceiling on top of real context, never on its own: the flag travels from the client, so a
    /// forged value must be unable to buy confidence by itself.
    /// </param>
    public static int For(Dilemma dilemma, bool followUpAnswered)
    {
        ArgumentNullException.ThrowIfNull(dilemma);

        if (string.IsNullOrWhiteSpace(dilemma.Context))
            return BareAccount;

        return followUpAnswered ? OtherSideDescribed : ContextSupplied;
    }
}
