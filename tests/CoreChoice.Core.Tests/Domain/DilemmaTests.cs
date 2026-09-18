using CoreChoice.Domain;
using FluentAssertions;

namespace CoreChoice.Core.Tests.Domain;

public class DilemmaTests
{
    [Fact]
    public void Create_WithTwoOptions_ShouldKeepBothInOrder()
    {
        // Arrange
        var options = new[] { "Take the job", "Stay put" };

        // Act
        var dilemma = Dilemma.Create(options);

        // Assert
        dilemma.Options.Should().Equal("Take the job", "Stay put");
    }

    [Fact]
    public void Create_WithThreeOptions_ShouldKeepAllThree()
    {
        // Arrange
        var options = new[] { "Leave now", "Stay and set a deadline", "Say the thing first" };

        // Act
        var dilemma = Dilemma.Create(options);

        // Assert
        dilemma.Options.Should().HaveCount(3);
    }

    [Fact]
    public void Create_WithOneOption_ShouldThrow()
    {
        // Arrange
        var options = new[] { "Take the job" };

        // Act
        var act = () => Dilemma.Create(options);

        // Assert
        act.Should().Throw<ArgumentException>().WithMessage("*at least 2*");
    }

    [Fact]
    public void Create_WithFourOptions_ShouldThrow()
    {
        // Arrange
        var options = new[] { "a", "b", "c", "d" };

        // Act
        var act = () => Dilemma.Create(options);

        // Assert
        act.Should().Throw<ArgumentException>().WithMessage("*at most 3*");
    }

    [Fact]
    public void Create_WithBlankOption_ShouldThrow()
    {
        // Arrange
        var options = new[] { "Take the job", "   " };

        // Act
        var act = () => Dilemma.Create(options);

        // Assert
        act.Should().Throw<ArgumentException>().WithMessage("*cannot be empty*");
    }

    [Fact]
    public void Create_WithContextOf1500_ShouldBeAccepted()
    {
        // Arrange
        var context = new string('x', 1500);

        // Act
        var dilemma = Dilemma.Create(["a", "b"], context);

        // Assert
        dilemma.Context.Should().HaveLength(1500);
    }

    [Fact]
    public void Create_WithContextOver1500_ShouldThrow()
    {
        // Arrange
        var context = new string('x', 1501);

        // Act
        var act = () => Dilemma.Create(["a", "b"], context);

        // Assert
        act.Should().Throw<ArgumentException>().WithMessage("*at most 1500*");
    }
}
