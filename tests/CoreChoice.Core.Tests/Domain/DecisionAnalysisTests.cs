using CoreChoice.Domain;
using FluentAssertions;

namespace CoreChoice.Core.Tests.Domain;

public class DecisionAnalysisTests
{
    [Fact]
    public void Empty_ShouldBeAllZeroes()
    {
        // Act
        var usage = TokenUsage.Empty;

        // Assert
        usage.PromptTokens.Should().Be(0);
        usage.OutputTokens.Should().Be(0);
        usage.TotalTokens.Should().Be(0);
    }

    [Fact]
    public void Analysis_WithThreeOptions_ShouldExposeThemInOrder()
    {
        // Arrange
        var options = new[]
        {
            new OptionAssessment("Leave now", ["clean"], ["final"]),
            new OptionAssessment("Stay", ["familiar"], ["unchanged"]),
            new OptionAssessment("Say it first", ["honest"], ["hard"]),
        };

        // Act
        var analysis = new DecisionAnalysis(
            "Say it first", 45, ["you have not said it"], options, "", false,
            "I have heard your side only.", RelationshipContext.DeepEntanglement, HarmDirection.Unclear,
            ["What would he say has changed?"]);

        // Assert
        analysis.Options.Select(o => o.Option)
            .Should().Equal("Leave now", "Stay", "Say it first");
        analysis.RelationshipContext.Should().Be(RelationshipContext.DeepEntanglement);
        analysis.LimitsNote.Should().NotBeEmpty();
    }
}
