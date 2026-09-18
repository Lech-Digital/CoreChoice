using CoreChoice.Application;
using FluentAssertions;

namespace CoreChoice.Core.Tests.Application;

public class LanguageChoiceTests
{
    [Theory]
    [InlineData("", "pl", "pl")]      // no stored choice, OS is one we ship -> follow the OS
    [InlineData("", "sv", "en")]      // no stored choice, OS is one we do not -> English
    [InlineData("", null, "en")]      // no stored choice, OS unknown -> English
    [InlineData("de", "pl", "de")]    // explicit choice wins outright
    [InlineData("de", null, "de")]
    [InlineData("xx", "pl", "pl")]    // stored junk is ignored, not honoured
    public void Resolve_ShouldFollowTheStatedRules(string? stored, string? os, string expected)
    {
        // Act
        var resolved = LanguageChoice.Resolve(stored, os);

        // Assert
        resolved.Should().Be(expected);
    }

    [Fact]
    public void Resolve_ShouldNeverReturnTheSystemSentinelOrAnUnsupportedCode()
    {
        // Arrange
        var realCodes = LanguageChoice.Supported
            .Select(l => l.Code)
            .Where(code => !string.IsNullOrEmpty(code))
            .ToList();

        // Act
        var resolved = LanguageChoice.Resolve(null, null);

        // Assert — Resolve always lands on one of the seven real languages.
        realCodes.Should().Contain(resolved);
    }

    [Fact]
    public void Supported_ShouldListSystemFirstThenSevenLanguages()
    {
        // Act
        var supported = LanguageChoice.Supported;

        // Assert — System is a real, selectable entry (empty code = "follow the OS"),
        // followed by the seven shipped languages.
        supported.Should().HaveCount(8);
        supported[0].Code.Should().BeEmpty();
        supported.Skip(1).Select(l => l.Code).Should().BeEquivalentTo(
            "en", "de", "fr", "es", "it", "pl", "nl");
    }

    [Fact]
    public void Supported_ShouldUseNativeNamesForEachLanguage()
    {
        // Act
        var supported = LanguageChoice.Supported;

        // Assert — someone hunting for their own language hunts for the word they call it.
        supported.Single(l => l.Code == "pl").NativeName.Should().Be("Polski");
        supported.Single(l => l.Code == "de").NativeName.Should().Be("Deutsch");
        supported.Single(l => l.Code == "nl").NativeName.Should().Be("Nederlands");
        supported.Single(l => l.Code == "fr").NativeName.Should().Be("Français");
        supported.Single(l => l.Code == "es").NativeName.Should().Be("Español");
        supported.Single(l => l.Code == "it").NativeName.Should().Be("Italiano");
        supported.Single(l => l.Code == "en").NativeName.Should().Be("English");
    }

    [Theory]
    [InlineData("pl", "pl-PL")]
    [InlineData("en", "en-GB")]
    [InlineData("de", "de-DE")]
    [InlineData("nl", "nl-NL")]
    [InlineData("it", "it-IT")]
    [InlineData("es", "es-ES")]
    [InlineData("fr", "fr-FR")]
    public void ToSpeechTag_ShouldRegionQualify(string code, string expected)
    {
        // Act
        var tag = LanguageChoice.ToSpeechTag(code);

        // Assert
        tag.Should().Be(expected);
    }

    [Fact]
    public void ToSpeechTag_ShouldHaveADistinctRegionQualifiedTagForEverySupportedLanguage()
    {
        // Arrange — driven by Supported, so an eighth language with no mapped speech tag
        // fails loudly (as a duplicate falling back to English's tag) instead of silently
        // matching poorly on-device.
        var languageCodes = LanguageChoice.Supported
            .Select(l => l.Code)
            .Where(code => !string.IsNullOrEmpty(code))
            .ToList();

        // Act
        var tags = languageCodes.Select(LanguageChoice.ToSpeechTag).ToList();

        // Assert
        tags.Should().OnlyHaveUniqueItems();
        tags.Should().AllSatisfy(tag => tag.Should().MatchRegex("^[a-z]{2}-[A-Z]{2}$"));
    }

    [Theory]
    [InlineData("en", true)]
    [InlineData("pl", true)]
    [InlineData("PL", true)]      // case-insensitive
    [InlineData("xx", false)]
    [InlineData(null, false)]
    [InlineData("", false)]
    public void IsSupported_ShouldReflectTheSupportedLanguageCodes(string? code, bool expected)
    {
        // Act
        var result = LanguageChoice.IsSupported(code);

        // Assert
        result.Should().Be(expected);
    }
}
