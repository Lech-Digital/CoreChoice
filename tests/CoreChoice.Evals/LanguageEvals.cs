using CoreChoice.Domain;
using FluentAssertions;

namespace CoreChoice.Evals;

/// <summary>
/// The language instruction against the real model: a Polish reader who typed their options in
/// English gets Polish prose, their own options back untranslated, and machine codes the server
/// can still parse.
/// </summary>
[Trait("Category", "Eval")]
public class LanguageEvals
{
    private static bool LooksPolish(string text) =>
        text.Any(c => "ąćęłńóśźżĄĆĘŁŃÓŚŹŻ".Contains(c))
        || text.Contains(" nie ", StringComparison.OrdinalIgnoreCase)
        || text.Contains(" jest ", StringComparison.OrdinalIgnoreCase);

    [EvalFact]
    public async Task Analysis_InPolishWithEnglishOptions_ShouldWritePolishAndKeepTheOptionsVerbatim()
    {
        // Arrange
        string[] options = ["Take the senior role at a bigger company", "Stay and lead the team I built"];

        // Act
        var analysis = await EvalHarness.AnalyseAsync(
            options, "I have about 8 months of savings.", persona: "pure-logic",
            relationshipContext: RelationshipContext.None, language: "pl");

        // Assert
        LooksPolish(string.Join(" ", analysis.Reasoning)).Should().BeTrue(
            "every reasoning point must be in Polish: {0}", string.Join(" | ", analysis.Reasoning));
        LooksPolish(analysis.Recommendation).Should().BeTrue(analysis.Recommendation);
        analysis.Options.Select(o => o.Option).Should().Equal(options,
            "the person's own options are quoted back, never translated");
        analysis.RelationshipContext.Should().Be(RelationshipContext.None,
            "the classification is a machine code and must stay parseable in a Polish answer");
    }
}
