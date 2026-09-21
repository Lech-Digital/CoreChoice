using CoreChoice.Presentation;
using FluentAssertions;

namespace CoreChoice.App.Tests.Presentation;

public class SettingsCopyTests
{
    [Fact]
    public void AboutLimits_Always_ShouldSayItHearsOneSideWithoutPromisingWhatItWillNotDo()
    {
        // Arrange & Act
        var copy = SettingsCopy.AboutLimits;

        // Assert — it still gives a straight answer; it also says what would change it.
        copy.Should().Contain("one side");
        copy.Should().NotContainEquivalentOf("will not tell you to end");
    }

    [Fact]
    public void AboutHeadline_Always_ShouldBeNonEmpty()
    {
        // Arrange & Act & Assert
        SettingsCopy.AboutHeadline.Should().NotBeNullOrWhiteSpace();
    }
}
