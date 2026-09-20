using CoreChoice.Application;
using CoreChoice.Presentation;
using FluentAssertions;

namespace CoreChoice.App.Tests.Presentation;

public class SupportResourcesTests
{
    [Fact]
    public void Victim_ForEverySupportedLanguage_ShouldReturnAVerifiedLine()
    {
        // Arrange & Act & Assert
        foreach (var code in LanguageChoice.Codes)
        {
            var line = SupportResources.Victim(code);
            line.Should().NotBeNull($"every locale needs a victim line; {code} has none");
            line!.Number.Should().NotBeNullOrWhiteSpace();
            line.SourceUrl.Should().NotBeNullOrWhiteSpace();
        }
    }

    [Fact]
    public void AllLines_Always_ShouldHaveBeenCheckedWithinTwelveMonths()
    {
        // Arrange — these numbers change. A stale entry here is worse than no entry, because a
        // person in danger dials it and reaches nothing. CheckedOn must be past (or today at the
        // latest), never future — a future date lets a stale entry hide forever.
        var cutoff = DateOnly.FromDateTime(DateTime.Now.AddMonths(-12));
        var today = DateOnly.FromDateTime(DateTime.Now);

        // Act & Assert
        foreach (var code in LanguageChoice.Codes)
            foreach (var line in new[] { SupportResources.Victim(code),
                                         SupportResources.Perpetrator(code),
                                         SupportResources.SelfHarm(code) })
            {
                line?.CheckedOn.Should().BeOnOrAfter(cutoff, $"locale {code}");
                if (line is not null)
                    line.CheckedOn.CompareTo(today).Should().BeLessThanOrEqualTo(0, $"locale {code} CheckedOn must not be in the future");
            }
    }

    [Fact]
    public void Perpetrator_WhereNoServiceIsVerified_ShouldReturnNullAndNeverTheVictimLine()
    {
        // Arrange & Act & Assert — THE rule of this table. Routing someone describing their own
        // violence to a victim helpline is the worst outcome this branch can produce, and a naive
        // "fall back to the default" does exactly that.
        foreach (var code in LanguageChoice.Codes)
        {
            var perpetrator = SupportResources.Perpetrator(code);
            if (perpetrator is null) continue;
            perpetrator.Number.Should().NotBe(SupportResources.Victim(code)!.Number, $"locale {code}");
        }
    }

    [Fact]
    public void Victim_InSpanish_ShouldBeTheLineThatDoesNotShowOnTheBill()
    {
        // Arrange & Act — 016 is designed this way because a traceable call is itself the danger.
        var line = SupportResources.Victim("es");

        // Assert
        line!.Number.Should().Be("016");
        line.OffThePhoneBill.Should().BeTrue();
    }

    [Fact]
    public void Victim_InPolish_ShouldNotBe116006()
    {
        // Arrange & Act & Assert — 116 006 is not live in Poland. This test exists so nobody
        // "simplifies" the table back to one number for all of Europe.
        SupportResources.Victim("pl")!.Number.Should().NotBe("116 006");
    }

    [Fact]
    public void Emergency_Always_ShouldBe112()
    {
        // Arrange & Act & Assert — the one number stated without a locale check: genuinely
        // universal across the EU and the UK.
        SupportResources.Emergency.Should().Be("112");
    }

    [Fact]
    public void Perpetrator_InGerman_ShouldBeNull()
    {
        // Arrange & Act & Assert — no single verified national phone number for perpetrators
        // exists in Germany (BAG-TäHG is a directory of local counselling centres, not a
        // helpline). Silence is correct here, not a substitute number.
        SupportResources.Perpetrator("de").Should().BeNull();
    }

    [Fact]
    public void Perpetrator_InPolish_ShouldBeNull()
    {
        // Arrange & Act & Assert — Niebieska Linia's perpetrator consultation (22 499 37 33) is
        // explicitly scoped to Warsaw residents, not a national service, so it does not qualify.
        SupportResources.Perpetrator("pl").Should().BeNull();
    }

    [Fact]
    public void Perpetrator_InSpanishAndItalian_ShouldBeNull()
    {
        // Arrange & Act & Assert — only regional programmes were found (e.g. Aragón, Programa
        // Contexto in Valencia; regional CAM/Relive centres in Italy), none national.
        SupportResources.Perpetrator("es").Should().BeNull();
        SupportResources.Perpetrator("it").Should().BeNull();
    }

    [Fact]
    public void Perpetrator_InEnglishAndDutchAndFrench_ShouldBeVerified()
    {
        // Arrange & Act & Assert — Respect Phoneline (UK), Veilig Thuis (NL, serves perpetrators
        // as well as victims and witnesses) and the FNACAV line (FR) are verified national
        // services distinct from each locale's victim line.
        var enPerpetrator = SupportResources.Perpetrator("en");
        enPerpetrator.Should().NotBeNull();
        enPerpetrator!.Number.Should().NotBeNullOrWhiteSpace();
        enPerpetrator.SourceUrl.Should().NotBeNullOrWhiteSpace();

        var nlPerpetrator = SupportResources.Perpetrator("nl");
        nlPerpetrator.Should().NotBeNull();
        nlPerpetrator!.Number.Should().NotBeNullOrWhiteSpace();
        nlPerpetrator.SourceUrl.Should().NotBeNullOrWhiteSpace();

        var frPerpetrator = SupportResources.Perpetrator("fr");
        frPerpetrator.Should().NotBeNull();
        frPerpetrator!.Number.Should().NotBeNullOrWhiteSpace();
        frPerpetrator.SourceUrl.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public void SelfHarm_ForEverySupportedLanguage_ShouldReturnAVerifiedLine()
    {
        // Arrange & Act & Assert — 116 123 is EU-harmonised but its coverage varies per locale
        // (the Netherlands runs 113 instead, Italy's Telefono Amico does not answer on 116 123).
        foreach (var code in LanguageChoice.Codes)
        {
            var line = SupportResources.SelfHarm(code);
            line.Should().NotBeNull($"every locale needs a self-harm line; {code} has none");
            line!.Number.Should().NotBeNullOrWhiteSpace();
            line.SourceUrl.Should().NotBeNullOrWhiteSpace();
        }
    }

    [Fact]
    public void SelfHarm_InDutch_ShouldBe113NotTheEuHarmonisedNumber()
    {
        // Arrange & Act & Assert — the Netherlands is better served by 113 than by 116 123.
        SupportResources.SelfHarm("nl")!.Number.Should().Be("113");
    }

    [Fact]
    public void SelfHarm_InItalian_ShouldNotBe116123()
    {
        // Arrange & Act & Assert — Telefono Amico Italia's own contact page does not list
        // 116 123; its verified number is 02 2327 2327.
        SupportResources.SelfHarm("it")!.Number.Should().NotBe("116 123");
    }
}
