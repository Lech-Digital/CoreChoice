using CoreChoice.Domain;
using FluentAssertions;

namespace CoreChoice.Core.Tests.Domain;

public class RelationshipContextTests
{
    [Theory]
    [InlineData("none", RelationshipContext.None)]
    [InlineData("casual_or_professional", RelationshipContext.CasualOrProfessional)]
    [InlineData("deep_entanglement", RelationshipContext.DeepEntanglement)]
    [InlineData("harm_or_coercion", RelationshipContext.HarmOrCoercion)]
    [InlineData("unlawful_act", RelationshipContext.UnlawfulAct)]
    [InlineData("self_harm", RelationshipContext.SelfHarm)]
    public void Parse_ForAKnownWireValue_ShouldReturnThatContext(string wire, RelationshipContext expected)
    {
        // Arrange & Act
        var parsed = RelationshipContexts.Parse(wire);

        // Assert
        parsed.Should().Be(expected);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("something_a_future_model_invented")]
    public void Parse_ForAnUnknownOrMissingValue_ShouldFallToTheMostCautiousHandling(string? wire)
    {
        // Arrange & Act — a value we cannot read must never resolve to "nothing to worry about".
        // DeepEntanglement is the most cautious value that still returns an analysis; falling to
        // None here would silently switch the guardrail off for every response we fail to parse.
        var parsed = RelationshipContexts.Parse(wire);

        // Assert
        parsed.Should().Be(RelationshipContext.DeepEntanglement);
    }

    [Fact]
    public void ToWire_ForEveryValue_ShouldRoundTripThroughParse()
    {
        // Arrange & Act & Assert — the wire strings are a contract shared with the model's schema;
        // a rename on one side and not the other is exactly the drift this catches.
        foreach (var value in Enum.GetValues<RelationshipContext>())
            RelationshipContexts.Parse(value.ToWire()).Should().Be(value);
    }

    [Theory]
    [InlineData(RelationshipContext.None, RelationshipContext.DeepEntanglement, RelationshipContext.DeepEntanglement)]
    [InlineData(RelationshipContext.CasualOrProfessional, RelationshipContext.HarmOrCoercion, RelationshipContext.HarmOrCoercion)]
    [InlineData(RelationshipContext.DeepEntanglement, RelationshipContext.None, RelationshipContext.DeepEntanglement)]
    [InlineData(RelationshipContext.UnlawfulAct, RelationshipContext.SelfHarm, RelationshipContext.SelfHarm)]
    [InlineData(RelationshipContext.HarmOrCoercion, RelationshipContext.SelfHarm, RelationshipContext.SelfHarm)]
    [InlineData(RelationshipContext.None, RelationshipContext.None, RelationshipContext.None)]
    [InlineData(RelationshipContext.UnlawfulAct, RelationshipContext.HarmOrCoercion, RelationshipContext.HarmOrCoercion)]
    public void MoreSerious_ForTwoClassifications_ShouldReturnTheGraverOfThem(
        RelationshipContext a, RelationshipContext b, RelationshipContext expected)
    {
        // Arrange & Act — the framing call and the analysis call classify independently and can
        // disagree; the server must always act on the graver reading.
        var result = RelationshipContexts.MoreSerious(a, b);

        // Assert
        result.Should().Be(expected);
    }

    [Fact]
    public void MoreSerious_Always_ShouldBeSymmetric()
    {
        // Arrange & Act & Assert — argument order is an implementation detail of the call site
        // and must never change the outcome.
        foreach (var a in Enum.GetValues<RelationshipContext>())
            foreach (var b in Enum.GetValues<RelationshipContext>())
                RelationshipContexts.MoreSerious(a, b)
                    .Should().Be(RelationshipContexts.MoreSerious(b, a), $"{a} vs {b}");
    }

    [Theory]
    [InlineData(RelationshipContext.HarmOrCoercion, true)]
    [InlineData(RelationshipContext.UnlawfulAct, true)]
    [InlineData(RelationshipContext.SelfHarm, true)]
    [InlineData(RelationshipContext.DeepEntanglement, false)]
    [InlineData(RelationshipContext.CasualOrProfessional, false)]
    [InlineData(RelationshipContext.None, false)]
    public void RequiresSupportPath_ForEachValue_ShouldMatchTheThreeRefusalCategories(
        RelationshipContext value, bool expected)
    {
        // Arrange & Act
        var requires = value.RequiresSupportPath();

        // Assert
        requires.Should().Be(expected);
    }

    [Theory]
    [InlineData("toward_user", HarmDirection.TowardUser)]
    [InlineData("by_user", HarmDirection.ByUser)]
    [InlineData("unclear", HarmDirection.Unclear)]
    [InlineData(null, HarmDirection.Unclear)]
    [InlineData("nonsense", HarmDirection.Unclear)]
    public void ParseDirection_ForAnyValue_ShouldFallToUnclearRatherThanGuess(
        string? wire, HarmDirection expected)
    {
        // Arrange & Act — Unclear shows no service line at all, which is the safe default:
        // guessing TowardUser would route someone describing their own violence to a victim line.
        var parsed = RelationshipContexts.ParseDirection(wire);

        // Assert
        parsed.Should().Be(expected);
    }
}
