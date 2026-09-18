using CoreChoice.Domain;

namespace CoreChoice.Ai;

/// <summary>
/// How confident an analysis is allowed to be when it concerns someone who is not present.
///
/// Deliberately not a user setting. A switch labelled "just give me a straight answer" would be
/// found by exactly the person the ceiling protects, and the research this was designed against is
/// specific that people prefer the flattering answer even when it is worse.
///
/// Only two tiers, both earned from what was actually supplied in <see cref="Dilemma.Context"/> —
/// nothing here rises on a client-supplied claim of having done more than that. A third tier for
/// "described what the other person would say" existed once and was removed: nothing server-side
/// can verify that claim, so its only honest trigger was a JSON boolean the client set on its own
/// word, which is worse than not having the tier at all.
///
/// A pure function because it is evaluated twice — once to fill the prompt's placeholder before
/// the call, once to clamp the model's answer after it — and those two values must never disagree.
/// </summary>
public static class ConfidenceCeiling
{
    public const int BareAccount = 50;
    public const int ContextSupplied = 65;

    public static int For(Dilemma dilemma)
    {
        ArgumentNullException.ThrowIfNull(dilemma);

        return string.IsNullOrWhiteSpace(dilemma.Context) ? BareAccount : ContextSupplied;
    }
}
