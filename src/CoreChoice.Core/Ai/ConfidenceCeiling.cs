using CoreChoice.Domain;

namespace CoreChoice.Ai;

/// <summary>
/// How confident an analysis may be, by the kind of situation it concerns.
///
/// Still a server-side clamp, not merely a line in the prompt. The prompt states the ceiling and
/// the server enforces it, because the prompt is the layer a persuasive payload argues with and
/// the clamp is the layer it cannot. Stating it only in the prompt — with an escape hatch such as
/// "unless the described actions are so egregious" — hands the ceiling to whoever writes the most
/// convincing dilemma.
///
/// The old two-tier scheme (50 bare, 65 with context) is gone. It distinguished two values inside
/// a band that no longer exists, and its real effect was that every answer about another person
/// looked equally unsure, which is its own kind of dishonesty.
/// </summary>
public static class ConfidenceCeiling
{
    public const int DeepEntanglement = 75;

    /// <summary>Null means no clamp.</summary>
    public static int? For(RelationshipContext context) => context switch
    {
        RelationshipContext.DeepEntanglement => DeepEntanglement,
        _ => null,
    };
}
