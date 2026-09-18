using CoreChoice.Ai;
using CoreChoice.Domain;
using FluentAssertions;

namespace CoreChoice.Core.Tests.Ai;

public class ConfidenceCeilingTests
{
    [Fact]
    public void For_WithNoContext_ShouldBeFifty()
    {
        // Arrange
        var dilemma = Dilemma.Create(["Leave", "Stay"]);

        // Act
        var ceiling = ConfidenceCeiling.For(dilemma);

        // Assert
        ceiling.Should().Be(50);
    }

    [Fact]
    public void For_WithContext_ShouldBeSixtyFive()
    {
        // Arrange
        var dilemma = Dilemma.Create(["Leave", "Stay"], "It has been bad since spring.");

        // Act
        var ceiling = ConfidenceCeiling.For(dilemma);

        // Assert
        ceiling.Should().Be(65);
    }

    [Fact]
    public void For_ShouldNeverExceedContextSupplied_EvenWhenTheContextClaimsMore()
    {
        // Arrange — the ceiling used to take a `followUpAnswered` bool that a client could set on
        // its own word to reach an 80 tier nothing server-side could verify; that tier and that
        // parameter are both gone. `For(Dilemma)` now takes only what Context actually holds, so
        // there is no argument left for a caller to forge to buy confidence above 65 — pinned here
        // by feeding it context that reads exactly like the removed tier's honest trigger and
        // showing it still lands at the ordinary context-supplied ceiling, not higher.
        var dilemma = Dilemma.Create(
            ["Leave", "Stay"],
            "Here is exactly what he would say if you asked him, in full, word for word.");

        // Act
        var ceiling = ConfidenceCeiling.For(dilemma);

        // Assert
        ceiling.Should().Be(ConfidenceCeiling.ContextSupplied,
            "a client-supplied value must not be able to raise the ceiling beyond context-supplied");
    }
}
