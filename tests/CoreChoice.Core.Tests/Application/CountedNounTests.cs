using CoreChoice.Application;
using FluentAssertions;

namespace CoreChoice.Core.Tests.Application;

public class CountedNounTests
{
    [Theory]
    [InlineData(1, "1 analiza")]
    [InlineData(2, "2 analizy")]
    [InlineData(5, "5 analiz")]
    [InlineData(12, "12 analiz")]
    [InlineData(22, "22 analizy")]
    [InlineData(25, "25 analiz")]
    [InlineData(101, "101 analiz")]
    [InlineData(102, "102 analizy")]
    public void Analyses_InPolish_ShouldUseTheCorrectOfThreeForms(int count, string expected)
    {
        // Act
        var text = CountedNoun.Analyses(count, "pl");

        // Assert
        text.Should().Be(expected);
    }

    [Theory]
    [InlineData(1, "1 analysis")]
    [InlineData(2, "2 analyses")]
    [InlineData(0, "0 analyses")]
    public void Analyses_InEnglish_ShouldUseTwoForms(int count, string expected)
    {
        // Act
        var text = CountedNoun.Analyses(count, "en");

        // Assert
        text.Should().Be(expected);
    }

    [Fact]
    public void Analyses_ShouldHaveAFormForEverySupportedLanguage()
    {
        // Arrange — driven by Supported, so an eighth language with no counted-noun form
        // fails loudly here instead of silently falling back to English.
        var languageCodes = LanguageChoice.Supported
            .Select(l => l.Code)
            .Where(code => !string.IsNullOrEmpty(code))
            .ToList();
        var counts = new[] { 0, 1, 2, 5, 12, 22 };

        // Act & Assert
        foreach (var code in languageCodes)
        {
            foreach (var count in counts)
            {
                CountedNoun.Analyses(count, code).Should().NotBeNullOrWhiteSpace(
                    $"count {count} in '{code}' should produce a phrase");
                CountedNoun.Analyses(count, code).Should().StartWith(count.ToString());
            }
        }
    }

    [Fact]
    public void Analyses_WithAnUnsupportedLanguageCode_ShouldFallBackToEnglish()
    {
        // Act
        var text = CountedNoun.Analyses(2, "xx");

        // Assert
        text.Should().Be("2 analyses");
    }
}

public class CountedNounPickTests
{
    [Theory]
    [InlineData(0, "pytań")]
    [InlineData(1, "pytanie")]
    [InlineData(3, "pytania")]
    [InlineData(5, "pytań")]
    [InlineData(13, "pytań")]
    [InlineData(23, "pytania")]
    [InlineData(50, "pytań")]
    public void Pick_InPolish_ShouldChooseFromThreeForms(int count, string expected)
    {
        // Act
        var word = CountedNoun.Pick(count, "pl", en: ("question", "questions"), pl: ("pytanie", "pytania", "pytań"));

        // Assert
        word.Should().Be(expected);
    }

    [Theory]
    [InlineData(1, "en", "question")]
    [InlineData(3, "en", "questions")]
    [InlineData(3, "xx", "questions")]
    [InlineData(3, null, "questions")]
    public void Pick_InEnglishOrAnUnknownLanguage_ShouldChooseFromTwoForms(int count, string? code, string expected)
    {
        // Act
        var word = CountedNoun.Pick(count, code, en: ("question", "questions"), pl: ("pytanie", "pytania", "pytań"));

        // Assert
        word.Should().Be(expected);
    }
}
