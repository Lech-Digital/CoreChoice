using CoreChoice.Presentation;
using FluentAssertions;

namespace CoreChoice.App.Tests.Presentation;

public class OnboardingCopyTests
{
    [Fact]
    public void Screens_ShouldBeFourInTheSpecifiedOrder()
    {
        // Arrange & Act
        var screens = OnboardingCopy.Screens;

        // Assert
        screens.Should().HaveCount(4);
        screens.Select(s => s.Label).Should().Equal(
            "What this is", "Why the profile", "How to ask", "What it will not do");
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
    public void Screens_WhatItWillNotDo_ShouldSayItHearsOneSide()
    {
        // Arrange & Act — asserted across the whole screen rather than one field. Saying it in
        // the headline AND the body reads as a stutter; which of the two carries it is a copy
        // decision, that the screen says it at all is the requirement.
        var screen = OnboardingCopy.Screens[3];
        var whole = $"{screen.Headline} {screen.Body}".ToLowerInvariant();

        // Assert
        whole.Should().Contain("one side");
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
