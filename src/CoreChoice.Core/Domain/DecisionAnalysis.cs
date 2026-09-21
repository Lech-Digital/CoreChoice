namespace CoreChoice.Domain;

/// <summary>One option, weighed.</summary>
public sealed record OptionAssessment(
    string Option,
    IReadOnlyList<string> Strengths,
    IReadOnlyList<string> Risks);

/// <summary>
/// The advisor's answer. <paramref name="PersonalityNote"/> is the line that ties the analysis to
/// this particular person; it is what the loading screen's copy is written to pay off, and it is
/// empty for an unpersonalized analysis.
///
/// <paramref name="LimitsNote"/> is what the analysis could not know, written as the questions
/// that would change the answer rather than as a disclaimer. It is empty unless
/// <paramref name="RelationshipContext"/> is at least <see cref="RelationshipContext.DeepEntanglement"/>.
/// The wording matters beyond this release: a future second-person feature would use these
/// questions as its prompt, and boilerplate would be a dead end where open questions are a seam.
///
/// <paramref name="RelationshipContext"/> and <paramref name="HarmDirection"/> replace the old
/// `Interpersonal` bool: the analysis call classifies the situation the same way the framing call
/// does, so a person who types their own two options — never seen by the framing advisor — still
/// gets a server-side classification from somewhere.
/// </summary>
public sealed record DecisionAnalysis(
    string Recommendation,
    int Confidence,
    IReadOnlyList<string> Reasoning,
    IReadOnlyList<OptionAssessment> Options,
    string PersonalityNote,
    bool IsPersonalized,
    string LimitsNote,
    RelationshipContext RelationshipContext,
    HarmDirection HarmDirection,
    /// <summary>
    /// Two or three short questions whose answers could move the recommendation. Distinct from
    /// <paramref name="LimitsNote"/>: that is the honest caveat about an absent second person and is
    /// prose; these are answerable gaps, and the person can answer them to get the answer again.
    /// Produced for every analysis.
    /// </summary>
    IReadOnlyList<string> OpenQuestions);
