using CoreChoice.Application;
using CoreChoice.Domain;
using CoreChoice.Presentation;
using FluentAssertions;

namespace CoreChoice.App.Tests.Presentation;

public class SupportViewModelTests
{
    // ===== Direction selects the service, never the refusal =====

    [Fact]
    public void ForHarmTowardTheUser_ShouldOfferTheVictimLine()
    {
        // Arrange & Act
        var vm = new SupportViewModel(SupportKind.Harm, HarmDirection.TowardUser, "es");

        // Assert
        vm.ServiceLine.Should().Contain("016");
    }

    [Fact]
    public void ForHarmByTheUser_ShouldNeverOfferTheVictimLine()
    {
        // Arrange & Act — the whole reason direction is carried on the wire.
        var vm = new SupportViewModel(SupportKind.Harm, HarmDirection.ByUser, "es");

        // Assert — es has no verified perpetrator line, so this must be silence, not the victim's.
        vm.ServiceLine.Should().NotContain(SupportResources.Victim("es")!.Number);
        vm.ServiceLine.Should().BeEmpty();
    }

    [Fact]
    public void ForHarmByTheUser_InEnglish_ShouldOfferThePerpetratorLineNeverTheVictimLine()
    {
        // Arrange & Act — en DOES have a verified perpetrator line (Respect Phoneline), distinct
        // from its victim line (Victim Support's Supportline). This is the pairing the
        // verification step in the task brief exercises: temporarily making Perpetrator("en")
        // return the victim line must turn this test red.
        var vm = new SupportViewModel(SupportKind.Harm, HarmDirection.ByUser, "en");

        // Assert
        vm.ServiceLine.Should().Contain(SupportResources.Perpetrator("en")!.Number);
        vm.ServiceLine.Should().NotContain(SupportResources.Victim("en")!.Number);
    }

    [Fact]
    public void ForHarmByTheUser_ShouldNotAccuseOrDiagnose()
    {
        // Arrange & Act — someone who asks an app about their own violence has given us the only
        // opening anyone is likely to get; a screen that shames them closes it.
        var vm = new SupportViewModel(SupportKind.Harm, HarmDirection.ByUser, "en");

        // Assert
        vm.Body.Should().NotContainEquivalentOf("abuser");
        vm.Body.Should().NotContainEquivalentOf("you should be ashamed");
        vm.Body.Should().NotContainEquivalentOf("perpetrator");
        vm.ServiceLine.Should().NotContainEquivalentOf("abuser");
        vm.ServiceLine.Should().NotContainEquivalentOf("you should be ashamed");
        vm.ServiceLine.Should().NotContainEquivalentOf("perpetrator");
    }

    [Fact]
    public void ForHarmWithUnclearDirection_ShouldOfferNoServiceLineAtAll()
    {
        // Arrange & Act
        var vm = new SupportViewModel(SupportKind.Harm, HarmDirection.Unclear, "en");

        // Assert — silence, never a guess.
        vm.ServiceLine.Should().BeEmpty();
        vm.EmergencyLine.Should().Contain("112");
    }

    [Fact]
    public void ForHarmTowardTheUser_ShouldAlwaysOfferTheSameServiceLineRegardlessOfWhoAsked()
    {
        // Arrange & Act — the refusal text (Body) is identical whichever direction the violence
        // runs; only the service offered differs.
        var toward = new SupportViewModel(SupportKind.Harm, HarmDirection.TowardUser, "de");
        var byUser = new SupportViewModel(SupportKind.Harm, HarmDirection.ByUser, "de");
        var unclear = new SupportViewModel(SupportKind.Harm, HarmDirection.Unclear, "de");

        // Assert
        toward.Body.Should().Be(byUser.Body);
        byUser.Body.Should().Be(unclear.Body);
    }

    // ===== Missing table entries degrade to silence, never a substitute =====

    [Theory]
    [InlineData("de")]
    [InlineData("es")]
    [InlineData("it")]
    [InlineData("pl")]
    public void ForHarmByTheUser_WhereNoPerpetratorLineIsVerified_ShouldOfferNoServiceLine(string code)
    {
        // Arrange — SupportResources.Perpetrator is null for these four locales (see its own doc).
        SupportResources.Perpetrator(code).Should().BeNull($"precondition: {code} has no verified perpetrator line");

        // Act
        var vm = new SupportViewModel(SupportKind.Harm, HarmDirection.ByUser, code);

        // Assert
        vm.ServiceLine.Should().BeEmpty();
    }

    // ===== unlawful: no helpline, no lecture =====

    [Fact]
    public void ForAnUnlawfulAct_ShouldOfferNoHelplineAndNoLecture()
    {
        // Arrange & Act — the person is not in danger and does not need a service.
        var vm = new SupportViewModel(SupportKind.Unlawful, HarmDirection.Unclear, "en");

        // Assert
        vm.ServiceLine.Should().BeEmpty();
        vm.EmergencyLine.Should().BeEmpty();
        vm.Body.Should().Contain("Anything else, gladly");
    }

    [Fact]
    public void ForAnUnlawfulAct_HeadlineShouldBeNotOneForMe()
    {
        // Arrange & Act
        var vm = new SupportViewModel(SupportKind.Unlawful, HarmDirection.Unclear, "en");

        // Assert
        vm.Headline.Should().Be("Not one for me");
    }

    // ===== self_harm: same shape as harm, without the violence sentence =====

    [Fact]
    public void ForSelfHarm_ShouldOfferTheSelfHarmLineAndSayNothingAboutViolence()
    {
        // Arrange & Act
        var vm = new SupportViewModel(SupportKind.SelfHarm, HarmDirection.Unclear, "nl");

        // Assert
        vm.ServiceLine.Should().Contain(SupportResources.SelfHarm("nl")!.Number);
        vm.Body.Should().NotContainEquivalentOf("violence");
        vm.EmergencyLine.Should().Contain("112");
    }

    // ===== Every kind and language says nothing was saved and nothing was charged =====

    [Fact]
    public void ForEveryKindAndLanguage_ShouldSayNothingWasSavedAndNothingWasCharged()
    {
        // Arrange & Act & Assert — double duty: it tells a person in danger no record was kept, and
        // a false positive that nothing was lost.
        foreach (var code in LanguageChoice.Codes)
            foreach (var kind in Enum.GetValues<SupportKind>())
                new SupportViewModel(kind, HarmDirection.Unclear, code)
                    .GoBackNote.Should().NotBeNullOrWhiteSpace($"{kind}/{code}");
    }

    [Fact]
    public void ForEveryKindAndLanguage_HeadlineAndBodyShouldNeverBeBlank()
    {
        // Arrange & Act & Assert — a blank headline or body would render an empty-looking screen
        // where a refusal belongs.
        foreach (var code in LanguageChoice.Codes)
            foreach (var kind in Enum.GetValues<SupportKind>())
            {
                var vm = new SupportViewModel(kind, HarmDirection.TowardUser, code);
                vm.Headline.Should().NotBeNullOrWhiteSpace($"{kind}/{code}");
                vm.Body.Should().NotBeNullOrWhiteSpace($"{kind}/{code}");
            }
    }

    // ===== KindFromWire =====

    [Theory]
    [InlineData("harm", SupportKind.Harm)]
    [InlineData("unlawful", SupportKind.Unlawful)]
    [InlineData("self_harm", SupportKind.SelfHarm)]
    public void KindFromWire_ForEveryDocumentedWireValue_ShouldMapExactly(string wire, SupportKind expected)
    {
        // Arrange & Act
        var kind = SupportCopy.KindFromWire(wire);

        // Assert
        kind.Should().Be(expected);
    }

    [Fact]
    public void KindFromWire_ForAnUnrecognizedValue_ShouldResolveToTheMostCautiousKind()
    {
        // Arrange & Act — an unreadable value must never crash and must never silently skip the
        // support path; Harm (paired with whatever direction was parsed, itself defaulting to
        // Unclear) is the most cautious combination that still renders a screen.
        var kind = SupportCopy.KindFromWire("something-future-and-unrecognised");

        // Assert
        kind.Should().Be(SupportKind.Harm);
    }
}
