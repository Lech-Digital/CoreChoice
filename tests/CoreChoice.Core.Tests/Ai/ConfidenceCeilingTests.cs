using CoreChoice.Ai;
using CoreChoice.Domain;
using FluentAssertions;

namespace CoreChoice.Core.Tests.Ai;

public class ConfidenceCeilingTests
{
    [Theory]
    [InlineData(RelationshipContext.None)]
    [InlineData(RelationshipContext.CasualOrProfessional)]
    public void For_WhenNobodyAbsentIsAtStake_ShouldNotClampAtAll(RelationshipContext context)
    {
        // Arrange & Act — a flat cap on every interpersonal answer was what made all of them look
        // equally unsure. A decision about a colleague earns no cap.
        var ceiling = ConfidenceCeiling.For(context);

        // Assert
        ceiling.Should().BeNull();
    }

    [Fact]
    public void For_OnADeeplyEntangledRelationship_ShouldClampAtSeventyFive()
    {
        // Arrange & Act
        var ceiling = ConfidenceCeiling.For(RelationshipContext.DeepEntanglement);

        // Assert — high enough that an honest strong reading survives, low enough that one side of
        // a story cannot produce near-certainty.
        ceiling.Should().Be(75);
    }

    [Theory]
    [InlineData(RelationshipContext.HarmOrCoercion)]
    [InlineData(RelationshipContext.UnlawfulAct)]
    [InlineData(RelationshipContext.SelfHarm)]
    public void For_OnARefusalCategory_ShouldNotOfferACeilingAtAll(RelationshipContext context)
    {
        // Arrange & Act — no analysis is returned for these, so a ceiling is meaningless; returning
        // a number here would imply an analysis exists to clamp.
        var ceiling = ConfidenceCeiling.For(context);

        // Assert
        ceiling.Should().BeNull();
    }
}
