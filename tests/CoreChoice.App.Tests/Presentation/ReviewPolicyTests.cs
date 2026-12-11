using CoreChoice.Presentation;
using FluentAssertions;

namespace CoreChoice.App.Tests.Presentation;

public class ReviewPolicyTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 20, 18, 0, 0, TimeSpan.FromHours(1));

    [Fact]
    public void ShouldAsk_OnTheSecondAnswerNeverAskedBefore_ShouldAsk()
    {
        // Act
        var ask = ReviewPolicy.ShouldAsk(2, Now, null, null, "1.5.1");

        // Assert
        ask.Should().BeTrue();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void ShouldAsk_BeforeTheSecondAnswer_ShouldNotAsk(int answers)
    {
        // Act
        var ask = ReviewPolicy.ShouldAsk(answers, Now, null, null, "1.5.1");

        // Assert — one answer is a trial, not yet a reason to rate the app.
        ask.Should().BeFalse();
    }

    [Fact]
    public void ShouldAsk_AlreadyAskedInThisVersion_ShouldNotAskAgainEvenMuchLater()
    {
        // Act
        var ask = ReviewPolicy.ShouldAsk(30, Now, Now.AddDays(-200), "1.5.1", "1.5.1");

        // Assert
        ask.Should().BeFalse();
    }

    [Fact]
    public void ShouldAsk_AskedInAnOlderVersionWithinTheCoolDown_ShouldNotAsk()
    {
        // Act
        var ask = ReviewPolicy.ShouldAsk(30, Now, Now.AddDays(-30), "1.5.0", "1.5.1");

        // Assert
        ask.Should().BeFalse();
    }

    [Fact]
    public void ShouldAsk_AskedInAnOlderVersionPastTheCoolDown_ShouldAsk()
    {
        // Act
        var ask = ReviewPolicy.ShouldAsk(30, Now, Now.AddDays(-91), "1.5.0", "1.5.1");

        // Assert
        ask.Should().BeTrue();
    }

    [Fact]
    public void ShouldAsk_ClockMovedBackBeforeTheLastAsk_ShouldNotAsk()
    {
        // Act
        var ask = ReviewPolicy.ShouldAsk(30, Now, Now.AddDays(5), "1.5.0", "1.5.1");

        // Assert
        ask.Should().BeFalse();
    }
}
