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
        var ceiling = ConfidenceCeiling.For(dilemma, followUpAnswered: false);

        // Assert
        ceiling.Should().Be(50);
    }

    [Fact]
    public void For_WithContext_ShouldBeSixtyFive()
    {
        // Arrange
        var dilemma = Dilemma.Create(["Leave", "Stay"], "It has been bad since spring.");

        // Act
        var ceiling = ConfidenceCeiling.For(dilemma, followUpAnswered: false);

        // Assert
        ceiling.Should().Be(65);
    }

    [Fact]
    public void For_WithContextAndAnsweredFollowUp_ShouldBeEighty()
    {
        // Arrange
        var dilemma = Dilemma.Create(["Leave", "Stay"], "It has been bad since spring.");

        // Act
        var ceiling = ConfidenceCeiling.For(dilemma, followUpAnswered: true);

        // Assert
        ceiling.Should().Be(80);
    }

    [Fact]
    public void For_WithAnsweredFollowUpButNoContext_ShouldStayAtFifty()
    {
        // Arrange — a forged flag must not buy confidence on its own.
        var dilemma = Dilemma.Create(["Leave", "Stay"]);

        // Act
        var ceiling = ConfidenceCeiling.For(dilemma, followUpAnswered: true);

        // Assert
        ceiling.Should().Be(50);
    }
}
