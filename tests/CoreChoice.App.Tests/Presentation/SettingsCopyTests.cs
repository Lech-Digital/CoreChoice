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
    public void AboutBody_Always_ShouldSayWhatItIsAndNotClaimWhoMakesIt()
    {
        // Arrange & Act
        var copy = SettingsCopy.AboutBody;

        // Assert — a real About, not just the caveat. It used to add "built by adziusmaster, one
        // person, not a company", which the owner removed as untrue: they are a solo developer,
        // but there is a company. Nothing replaced it, so this asserts the claim stays gone rather
        // than asserting some other wording that was never asked for.
        copy.Should().Contain("CoreChoice");
        copy.Should().NotContainEquivalentOf("not a company");
        copy.Should().NotContain("adziusmaster");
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
