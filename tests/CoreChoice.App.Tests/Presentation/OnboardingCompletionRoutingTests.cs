using CoreChoice.Presentation;
using FluentAssertions;

namespace CoreChoice.App.Tests.Presentation;

public class OnboardingCompletionRoutingTests
{
    [Fact]
    public void ShouldOpenTest_WhenFinished_ShouldBeTrue()
    {
        // Arrange & Act
        var result = OnboardingCompletionRouting.ShouldOpenTest(OnboardingOutcome.Finished);

        // Assert — "Retake the test" → the three intro screens → "Take the test" must actually
        // open the test, not merely pop back to Settings. This is the reported defect.
        result.Should().BeTrue();
    }

    [Fact]
    public void ShouldOpenTest_WhenSkipped_ShouldBeFalse()
    {
        // Arrange & Act
        var result = OnboardingCompletionRouting.ShouldOpenTest(OnboardingOutcome.Skipped);

        // Assert — "Skip for now" must land the person back on Settings, never push them into a
        // test they just declined.
        result.Should().BeFalse();
    }
}
