using System.Collections;
using System.Globalization;
using System.Resources;
using System.Text.RegularExpressions;
using CoreChoice.Application;
using CoreChoice.Domain;
using CoreChoice.Localization;
using CoreChoice.Presentation;
using FluentAssertions;

namespace CoreChoice.App.Tests.Presentation;

/// <summary>
/// English and Polish (1.5.0): the string tables stay in step, and the composers that build
/// sentences in code speak Polish when the app does.
/// </summary>
public class LocalizationTests
{
    private static readonly ResourceManager Tables =
        new("CoreChoice.Resources.Localization.AppResources", typeof(AppResources).Assembly);

    private static Dictionary<string, string> Table(string culture)
    {
        var set = Tables.GetResourceSet(CultureInfo.GetCultureInfo(culture), createIfNotExists: true, tryParents: false)!;
        return set.Cast<DictionaryEntry>().ToDictionary(e => (string)e.Key, e => (string)e.Value!);
    }

    [Fact]
    public void PolishTable_ShouldHaveExactlyTheEnglishKeys()
    {
        var english = Table(string.Empty);
        var polish = Table("pl");

        english.Should().NotBeEmpty();
        polish.Keys.Should().BeEquivalentTo(english.Keys);
    }

    [Fact]
    public void PolishTable_ShouldKeepEveryPlaceholderOfTheEnglishOne()
    {
        var english = Table(string.Empty);
        var polish = Table("pl");

        foreach (var (key, value) in english)
        {
            var placeholders = Regex.Matches(value, @"\{\d+\}").Select(m => m.Value).Distinct().Order();
            Regex.Matches(polish[key], @"\{\d+\}").Select(m => m.Value).Distinct().Order()
                .Should().Equal(placeholders, $"'{key}' must format the same arguments in both languages");
        }
    }

    [Fact]
    public void PolishTable_ShouldNotAddressThePersonInAGenderedPastTense()
    {
        // The app speaks to "ty" without assuming a gender: "opisujesz", not "opisałeś/opisałaś".
        var gendered = new Regex(@"\p{L}+(łeś|łaś|łbyś|łabyś)\b");

        foreach (var (key, value) in Table("pl"))
            gendered.IsMatch(value).Should().BeFalse($"'{key}' reads \"{value}\"");
    }

    [Fact]
    public void Get_ShouldFollowTheAppLanguage()
    {
        using (Lang.Use("pl"))
            AppResources.Get("TabSettings").Should().Be("Ustawienia");

        using (Lang.Use("en"))
            AppResources.Get("TabSettings").Should().Be("Settings");
    }

    [Fact]
    public void Get_AnUnknownKey_ShouldReturnTheKeyRatherThanThrow()
    {
        AppResources.Get("NoSuchKey").Should().Be("NoSuchKey");
    }

    [Fact]
    public void Use_AnUnsupportedLanguage_ShouldFallBackToEnglish()
    {
        using (Lang.Use("de"))
        {
            Lang.Code.Should().Be("en");
            AppResources.Get("TabSettings").Should().Be("Settings");
        }
    }

    [Fact]
    public void TestPosition_InPolish_ShouldReadZ()
    {
        using (Lang.Use("pl"))
            PresentationMath.FormatTestPosition(2, 50).Should().Be("3 z 50");
    }

    [Theory]
    [InlineData(0, false, "Zrób test")]
    [InlineData(12, false, "Wznów · 12 z 50")]
    [InlineData(50, true, "Powtórz test")]
    public void TestProgressLabel_InPolish(int answered, bool hasProfile, string expected)
    {
        using (Lang.Use("pl"))
            TestProgressLabel.For(answered, 50, hasProfile).Should().Be(expected);
    }

    [Fact]
    public void PersonalityItems_InPolish_ShouldBeFiftyDistinctStatements()
    {
        var polish = Enumerable.Range(1, IpipItemBank.ItemCount).Select(n => IpipItemBank.Statement(n, "pl")).ToList();
        var english = Enumerable.Range(1, IpipItemBank.ItemCount).Select(n => IpipItemBank.Statement(n, "en")).ToList();

        polish.Should().OnlyHaveUniqueItems();
        polish.Should().NotIntersectWith(english);
        polish[0].Should().Be("Jestem duszą towarzystwa.");
    }

    [Fact]
    public void DateLabel_InPolish_ShouldUseTheTwentyFourHourClock()
    {
        var at = new DateTimeOffset(2026, 3, 5, 18, 7, 0, TimeSpan.Zero);

        using (Lang.Use("pl"))
            DateLabels.Format(at, TimeZoneInfo.Utc, withYear: true).Should().Be("5 mar 2026 o 18:07");
    }

    [Fact]
    public void DateLabel_InEnglish_ShouldStayAsItWas()
    {
        var at = new DateTimeOffset(2026, 3, 5, 18, 7, 0, TimeSpan.Zero);

        using (Lang.Use("en"))
            DateLabels.Format(at, TimeZoneInfo.Utc, withYear: true).Should().Be("Mar 5, 2026 at 6:07 PM");
    }

    [Fact]
    public void JoinOptions_InPolish_ShouldUseCzy()
    {
        using (Lang.Use("pl"))
            DateLabels.JoinOptions(["Zostać", "Odejść"]).Should().Be("Zostać czy Odejść");
    }

    [Fact]
    public void PersonaNames_InPolish()
    {
        using (Lang.Use("pl"))
        {
            PersonaDisplayNames.DisplayName("devils-advocate").Should().Be("Adwokat diabła");
            PersonaDisplayNames.DisplayName("gut-check").Should().Be("Głos intuicji");
        }
    }

    [Fact]
    public void TraitNames_InPolish_ShouldNameAllFive()
    {
        using (Lang.Use("pl"))
        {
            Enum.GetValues<Trait>().Select(TraitNames.Display).Should().OnlyHaveUniqueItems()
                .And.Contain("Ugodowość");
        }
    }

    [Fact]
    public void SettingsAbout_InPolish()
    {
        using (Lang.Use("pl"))
        {
            SettingsCopy.AboutHeadline.Should().Be("Czym jest CoreChoice");
            SettingsCopy.AboutVersionLabel("1.5.0").Should().Be("Wersja 1.5.0");
        }
    }

    [Fact]
    public void AskCopy_InPolish_ShouldDifferFromEnglish()
    {
        string english, polish;
        using (Lang.Use("en")) english = AskCopy.DescribePrompt;
        using (Lang.Use("pl")) polish = AskCopy.DescribePrompt;

        polish.Should().Be("Co się dzieje?").And.NotBe(english);
    }

    [Fact]
    public void SupportScreen_InPolish_ShouldNotAssumeAGender()
    {
        var copy = SupportCopy.For(SupportKind.SelfHarm, HarmDirection.Unclear, "pl");

        copy.Body.Should().Contain("opisujesz").And.NotContain("opisałeś");
    }
}
