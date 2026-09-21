using CoreChoice.Presentation;
using FluentAssertions;

namespace CoreChoice.App.Tests.Presentation;

public class SettingsCopyTests
{
    [Fact]
    public void AboutBody_Always_ShouldSayItHearsOneSideWithoutPromisingWhatItWillNotDo()
    {
        // Arrange & Act
        var copy = SettingsCopy.AboutBody;

        // Assert — it still gives a straight answer; it does not draw an unenforceable hard line.
        copy.Should().Contain("one side");
        copy.Should().NotContainEquivalentOf("will not tell you to end");
    }

    [Fact]
    public void AboutBody_Always_ShouldSayWhatItIsAndWhoMakesIt()
    {
        // Arrange & Act
        var copy = SettingsCopy.AboutBody;

        // Assert — a real About, not just the caveat.
        copy.Should().Contain("CoreChoice");
        copy.Should().Contain("adziusmaster");
    }

    [Fact]
    public void AboutHeadline_Always_ShouldBeNonEmpty()
    {
        // Arrange & Act & Assert
        SettingsCopy.AboutHeadline.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public void AboutVersionLabel_GivenVersion_ShouldPrefixWithVersion()
    {
        // Arrange & Act
        var label = SettingsCopy.AboutVersionLabel("1.4.0");

        // Assert
        label.Should().Be("Version 1.4.0");
    }
}
