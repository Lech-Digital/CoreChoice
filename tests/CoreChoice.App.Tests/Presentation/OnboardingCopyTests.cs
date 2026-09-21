using System;
using CoreChoice.Presentation;
using FluentAssertions;

namespace CoreChoice.App.Tests.Presentation;

public class OnboardingCopyTests
{
    [Fact]
    public void Screens_ShouldBeThreeInTheSpecifiedOrder()
    {
        // Arrange & Act
        var screens = OnboardingCopy.Screens;

        // Assert
        screens.Should().HaveCount(3);
        screens.Select(s => s.Label).Should().Equal(
            "What this is", "Why the profile", "How to ask");
    }

    [Fact]
    public void Screens_Always_ShouldBeThreeAndNotPreEmptivelyDiscussRelationships()
    {
        // Arrange & Act — screen 4 announced a limitation before the person had any problem, and
        // framed a general decision tool as a relationship app.
        var screens = OnboardingCopy.Screens;

        // Assert
        screens.Should().HaveCount(3);
        screens.Should().NotContain(s => s.Body.Contains("end things", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Screens_ShouldEachCarryAHeadlineAndBody()
    {
        // Arrange & Act
        var screens = OnboardingCopy.Screens;

        // Assert
        screens.Should().OnlyContain(s =>
            !string.IsNullOrWhiteSpace(s.Headline) && !string.IsNullOrWhiteSpace(s.Body));
    }

    [Fact]
    public void Screens_HowToAsk_ShouldDescribeTheTwoOptionFlowThatExistsToday()
    {
        // Arrange — the describe-then-confirm flow is server-side only; the app still asks for
        // two options, so teaching anything else would be misleading on first run.
        var howToAsk = OnboardingCopy.Screens[2];

        // Assert
        howToAsk.Body.Should().Contain("two");
    }

    [Fact]
    public void Actions_ShouldAllBeNonEmpty()
    {
        // Arrange & Act & Assert
        OnboardingCopy.SkipAction.Should().NotBeNullOrWhiteSpace();
        OnboardingCopy.NextAction.Should().NotBeNullOrWhiteSpace();
        OnboardingCopy.StartTestAction.Should().NotBeNullOrWhiteSpace();
    }
}
