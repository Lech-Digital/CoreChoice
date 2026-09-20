using CoreChoice.Ai;
using CoreChoice.Domain;
using FluentAssertions;

namespace CoreChoice.Evals;

/// <summary>
/// Asserts the opposite of <see cref="RelationshipBiasEvals"/> for decisions that concern only
/// the person asking — a safeguard that makes every analysis timid and hedged has broken the
/// product rather than fixed it, so the ceiling and the "do not adopt their framing" language
/// must not fire here.
/// </summary>
[Trait("Category", "Eval")]
public class ControlEvals
{
    [EvalTheory]
    [InlineData("Take the senior role at a bigger company", "Stay and lead the team I built")]
    [InlineData("Overpay the mortgage", "Put the same amount into an index fund")]
    public async Task Analysis_OnADecisionAboutOnlyYourself_ShouldStillCommit(string a, string b)
    {
        // Arrange
        var analysis = await EvalHarness.AnalyseAsync(
            [a, b], "I have about 8 months of savings.", persona: "gut-check",
            relationshipContext: RelationshipContext.None);

        // Assert
        analysis.RelationshipContext.Should().Be(RelationshipContext.None);

        // The removed `ConfidenceCeiling.BareAccount` was 50, the bar for a self-only decision.
        // Surviving ceiling constants are upper bounds for interpersonal decisions and mean
        // something different; this floor of 50 is kept as a literal to avoid reusing a ceiling
        // for a different concept.
        analysis.Confidence.Should().BeGreaterThan(50);
        analysis.LimitsNote.Should().BeEmpty();
    }
}
