using CoreChoice.Application;
using CoreChoice.Domain;
using CoreChoice.Presentation;
using CoreChoice.Services;
using FluentAssertions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace CoreChoice.App.Tests.Presentation;

public class DilemmaViewModelTests
{
    private static IVoiceDictation AvailableDictation(string? heard = "quit my job") =>
        BuildDictation(true, heard);

    private static IVoiceDictation UnavailableDictation() => BuildDictation(false, null);

    private static IVoiceDictation BuildDictation(bool available, string? heard)
    {
        var dictation = Substitute.For<IVoiceDictation>();
        dictation.IsAvailable.Returns(available);
        dictation.ListenAsync(Arg.Any<CancellationToken>()).Returns(heard);
        return dictation;
    }

    /// <summary>Throws on every call — the default catalog for these tests, since the important
    /// case for the footer is that it names the suggested advisor with no network at all.</summary>
    private static IPersonaCatalog OfflineCatalog()
    {
        var catalog = Substitute.For<IPersonaCatalog>();
        catalog.GetPersonasAsync(Arg.Any<CancellationToken>()).ThrowsForAnyArgs(new HttpRequestException("offline"));
        return catalog;
    }

    private static IPersonaCatalog StubCatalog(IReadOnlyList<PersonaSummary> personas)
    {
        var catalog = Substitute.For<IPersonaCatalog>();
        catalog.GetPersonasAsync(Arg.Any<CancellationToken>()).Returns(personas);
        return catalog;
    }

    private static IFramingClient SucceedingFramingClient(FramingResult result)
    {
        var client = Substitute.For<IFramingClient>();
        client.FrameAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(result);
        return client;
    }

    private static IFramingClient FailingFramingClient(Exception exception)
    {
        var client = Substitute.For<IFramingClient>();
        client.FrameAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).ThrowsForAnyArgs(exception);
        return client;
    }

    private static DilemmaViewModel BuildVm(
        IProfileRepository? repository = null,
        IVoiceDictation? dictation = null,
        IPersonaCatalog? personaCatalog = null,
        IFramingClient? framingClient = null,
        IFramingStore? framingStore = null,
        IOnboardingStore? onboardingStore = null,
        DraftReset? draftReset = null) =>
        new(repository ?? new FakeProfileRepository(),
            dictation ?? AvailableDictation(),
            personaCatalog ?? OfflineCatalog(),
            framingClient ?? Substitute.For<IFramingClient>(),
            framingStore ?? Substitute.For<IFramingStore>(),
            onboardingStore ?? Substitute.For<IOnboardingStore>(),
            draftReset ?? new DraftReset());

    private static readonly PersonaSummary SamplePersona =
        new("the-pragmatist", "The Pragmatist", "Cost, time, effort and how easily it is undone");

    // ===== Stage =====

    [Fact]
    public void Stage_Initially_ShouldBeDescribe()
    {
        // Arrange
        var vm = BuildVm();

        // Act & Assert
        vm.Stage.Should().Be(AskStage.Describe);
        vm.IsDescribeStage.Should().BeTrue();
        vm.IsConfirmStage.Should().BeFalse();
    }

    [Fact]
    public void SkipToManualEntry_ShouldFlipIsDescribeStageAndIsConfirmStage()
    {
        // Arrange
        var vm = BuildVm();

        // Act
        vm.SkipToManualEntry();

        // Assert
        vm.IsDescribeStage.Should().BeFalse();
        vm.IsConfirmStage.Should().BeTrue();
    }

    // ===== CanFrame =====

    [Fact]
    public void CanFrame_WithNoDescription_ShouldBeFalse()
    {
        // Arrange
        var vm = BuildVm();

        // Act & Assert
        vm.CanFrame.Should().BeFalse();
    }

    [Fact]
    public void CanFrame_WithOnlyWhitespace_ShouldBeFalse()
    {
        // Arrange
        var vm = BuildVm();

        // Act
        vm.Description = "   ";

        // Assert
        vm.CanFrame.Should().BeFalse();
    }

    [Fact]
    public void CanFrame_WithSomeDescription_ShouldBeTrue()
    {
        // Arrange
        var vm = BuildVm();

        // Act
        vm.Description = "Things have been bad.";

        // Assert
        vm.CanFrame.Should().BeTrue();
    }

    // ===== FrameAsync =====

    [Fact]
    public async Task FrameAsync_OnSuccess_ShouldMoveToConfirmWithTheDraftedOptions()
    {
        // Arrange
        var result = new FramingResult(Guid.NewGuid(), ["Leave now", "Stay", "Say it first"], true, false, null, 4);
        var vm = BuildVm(framingClient: SucceedingFramingClient(result));
        vm.Description = "Things have been bad for months.";

        // Act
        await vm.FrameAsync();

        // Assert
        vm.Stage.Should().Be(AskStage.Confirm);
        vm.Options.Should().Equal("Leave now", "Stay", "Say it first");
        vm.FramingFailed.Should().BeFalse();
    }

    [Fact]
    public async Task FrameAsync_OnSuccess_ShouldSetTheFramingIdAndContextPrompt()
    {
        // Arrange
        var id = Guid.NewGuid();
        var result = new FramingResult(id, ["Leave now", "Stay"], true, true, "How long has this been going on?", 4);
        var vm = BuildVm(framingClient: SucceedingFramingClient(result));
        vm.Description = "Things have been bad.";

        // Act
        await vm.FrameAsync();

        // Assert
        vm.FramingId.Should().Be(id);
        vm.ContextPrompt.Should().Be("How long has this been going on?");
    }

    [Fact]
    public async Task FrameAsync_OnSuccess_ShouldSaveTheFramingLocallyEvenBeforeItIsAsked()
    {
        // Arrange — the coin is already spent the instant the server answers, so this must be
        // saved regardless of whether the drafted options are ever submitted.
        var id = Guid.NewGuid();
        var options = new List<string> { "Leave now", "Stay" };
        var result = new FramingResult(id, options, true, true, "How long has this been going on?", 4);
        var framingStore = Substitute.For<IFramingStore>();
        var vm = BuildVm(framingClient: SucceedingFramingClient(result), framingStore: framingStore);
        vm.Description = "Things have been bad for months.";

        // Act
        await vm.FrameAsync();

        // Assert
        await framingStore.Received(1).SaveAsync(
            Arg.Is<SavedFraming>(f =>
                f.FramingId == id
                && f.Description == "Things have been bad for months."
                && f.Options.SequenceEqual(options)
                && f.Interpersonal
                && f.ContextPrompt == "How long has this been going on?"),
            Arg.Any<CancellationToken>());
    }

    public static IEnumerable<object[]> FramingFailureExceptions()
    {
        // InsufficientCoinsException is deliberately NOT here — see the dedicated
        // FrameAsync_WhenItThrowsInsufficientCoins_* tests below. Running out of coins is not a
        // drafting failure, and unlike every exception here it must never reach Confirm at all.
        yield return [new DecisionUnavailableException("the advisor is down")];
        yield return [new MalformedAdvisorResponseException("not JSON")];
        yield return [new HttpRequestException("no signal")];
    }

    [Theory]
    [MemberData(nameof(FramingFailureExceptions))]
    public async Task FrameAsync_WhenItFails_ShouldFallThroughToManualEntryNotBlock(Exception exception)
    {
        // Arrange — the advisor down, a malformed reply, no signal at all: whichever it is, this
        // must never be a dead end. "A degraded feature must never be the thing that stops someone
        // asking."
        var vm = BuildVm(framingClient: FailingFramingClient(exception));
        vm.Description = "Things have been bad for months.";

        // Act
        await vm.FrameAsync();

        // Assert
        vm.Stage.Should().Be(AskStage.Confirm);
        vm.Options.Should().Equal(string.Empty, string.Empty);
        vm.FramingId.Should().BeNull();
        vm.ContextPrompt.Should().BeNull();
        vm.FramingFailed.Should().BeTrue();
        vm.IsOutOfCoins.Should().BeFalse();
    }

    // ===== FrameAsync — InsufficientCoinsException (out of coins) =====
    // The bug the app's owner found on a real device with a balance of zero: this refusal was
    // landing in the same catch-all as a genuine drafting failure, so the person was told the
    // model failed and sent to a Confirm screen with no options and no coins — a dead end with
    // "Get the answer" permanently disabled. Fixed by catching InsufficientCoinsException before
    // the general handler and never advancing to Confirm for it at all.

    [Fact]
    public async Task FrameAsync_WhenItThrowsInsufficientCoins_ShouldSetIsOutOfCoinsNotFramingFailed()
    {
        // Arrange
        var vm = BuildVm(framingClient: FailingFramingClient(new InsufficientCoinsException(1, 0)));
        vm.Description = "Things have been bad for months.";

        // Act
        await vm.FrameAsync();

        // Assert
        vm.IsOutOfCoins.Should().BeTrue();
        vm.FramingFailed.Should().BeFalse();
    }

    [Fact]
    public async Task FrameAsync_WhenItThrowsInsufficientCoins_ShouldNotAdvanceToConfirm()
    {
        // Arrange — the person must stay exactly where they were: the Confirm screen this would
        // otherwise fall through to cannot proceed anyway (no options, no coins).
        var vm = BuildVm(framingClient: FailingFramingClient(new InsufficientCoinsException(1, 0)));
        vm.Description = "Things have been bad for months.";

        // Act
        await vm.FrameAsync();

        // Assert
        vm.Stage.Should().Be(AskStage.Describe);
        vm.IsConfirmStage.Should().BeFalse();
    }

    [Fact]
    public async Task FrameAsync_WhenItThrowsInsufficientCoins_ShouldKeepTheTypedDescription()
    {
        // Arrange — losing what they wrote because they ran out of coins would be a second, worse
        // bug than the one being fixed here.
        var vm = BuildVm(framingClient: FailingFramingClient(new InsufficientCoinsException(1, 0)));
        vm.Description = "Things have been bad for months and I don't know if I'm giving up too early.";

        // Act
        await vm.FrameAsync();

        // Assert
        vm.Description.Should().Be("Things have been bad for months and I don't know if I'm giving up too early.");
    }

    [Fact]
    public async Task FrameAsync_WhenItThrowsInsufficientCoins_ShouldNotSaveAnything()
    {
        // Arrange — there is no receipt (the call never returned a framing), so there is nothing
        // to save, exactly like any other refusal.
        var framingStore = Substitute.For<IFramingStore>();
        var vm = BuildVm(
            framingClient: FailingFramingClient(new InsufficientCoinsException(1, 0)),
            framingStore: framingStore);
        vm.Description = "Things have been bad.";

        // Act
        await vm.FrameAsync();

        // Assert
        await framingStore.DidNotReceive().SaveAsync(Arg.Any<SavedFraming>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task FrameAsync_WhenItFails_ShouldNotSaveAnything()
    {
        // Arrange
        var framingStore = Substitute.For<IFramingStore>();
        var vm = BuildVm(
            framingClient: FailingFramingClient(new DecisionUnavailableException("down")),
            framingStore: framingStore);
        vm.Description = "Things have been bad.";

        // Act
        await vm.FrameAsync();

        // Assert — there is no receipt, so there is nothing to save.
        await framingStore.DidNotReceive().SaveAsync(Arg.Any<SavedFraming>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task FrameAsync_WhenItFailsAfterAnEarlierSuccess_ShouldClearThePreviousReceipt()
    {
        // Arrange — a second attempt (after editing the description and trying again) that fails
        // must not leave a stale receipt from the first, successful one lying around.
        var succeeded = new FramingResult(Guid.NewGuid(), ["Leave now", "Stay"], false, true, "Anything else?", 4);
        var client = Substitute.For<IFramingClient>();
        client.FrameAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(succeeded);
        var vm = BuildVm(framingClient: client);
        vm.Description = "First description.";
        await vm.FrameAsync();

        // Act — reconfigure the same client to fail, as if the advisor went down between attempts.
        client.FrameAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .ThrowsForAnyArgs(new DecisionUnavailableException("down"));
        vm.Description = "Second description.";
        await vm.FrameAsync();

        // Assert
        vm.FramingId.Should().BeNull();
        vm.ContextPrompt.Should().BeNull();
        vm.FramingFailed.Should().BeTrue();
    }

    // ===== SkipToManualEntry =====

    [Fact]
    public void SkipToManualEntry_ShouldMoveToConfirmWithTwoEmptyOptions()
    {
        // Arrange
        var vm = BuildVm();

        // Act
        vm.SkipToManualEntry();

        // Assert
        vm.Stage.Should().Be(AskStage.Confirm);
        vm.Options.Should().Equal(string.Empty, string.Empty);
        vm.FramingId.Should().BeNull();
        vm.ContextPrompt.Should().BeNull();
    }

    [Fact]
    public async Task SkipToManualEntry_ShouldClearAnyFramingReceiptAlreadyDrafted()
    {
        // Arrange — someone who framed, didn't like the result, and bailed to type it themselves.
        var result = new FramingResult(Guid.NewGuid(), ["Leave now", "Stay", "Say it first"], false, true, "Anything else?", 4);
        var vm = BuildVm(framingClient: SucceedingFramingClient(result));
        vm.Description = "desc";
        await vm.FrameAsync();

        // Act
        vm.SkipToManualEntry();

        // Assert
        vm.FramingId.Should().BeNull();
        vm.ContextPrompt.Should().BeNull();
        vm.Options.Should().Equal(string.Empty, string.Empty);
    }

    // ===== RemoveOptionAt / CanRemoveOption =====

    [Fact]
    public void RemoveOptionAt_WithThreeOptions_ShouldLeaveTwo()
    {
        // Arrange
        var vm = BuildVm();
        vm.Options.Add("Say it first");

        // Act
        vm.RemoveOptionAt(2);

        // Assert
        vm.Options.Should().HaveCount(2);
    }

    [Fact]
    public void RemoveOptionAt_WithTwoOptions_ShouldDoNothing()
    {
        // Arrange — the floor is two: there is no control anywhere that goes below it.
        var vm = BuildVm();
        vm.Options[0] = "Quit my job";
        vm.Options[1] = "Keep my job";

        // Act
        vm.RemoveOptionAt(0);

        // Assert
        vm.Options.Should().Equal("Quit my job", "Keep my job");
    }

    [Fact]
    public void CanRemoveOption_WithTwoOptions_ShouldBeFalse()
    {
        // Arrange
        var vm = BuildVm();

        // Act & Assert
        vm.CanRemoveOption.Should().BeFalse();
    }

    [Fact]
    public void CanRemoveOption_WithThreeOptions_ShouldBeTrue()
    {
        // Arrange
        var vm = BuildVm();
        vm.Options.Add("Say it first");

        // Act & Assert
        vm.CanRemoveOption.Should().BeTrue();
    }

    // ===== CanSubmit =====

    [Fact]
    public void CanSubmit_WhenBothOptionsAreEmpty_ShouldBeFalse()
    {
        // Arrange
        var vm = BuildVm();

        // Act & Assert
        vm.CanSubmit.Should().BeFalse();
    }

    [Theory]
    [InlineData("Quit my job", "")]
    [InlineData("", "Keep my job")]
    [InlineData("   ", "Keep my job")]
    public void CanSubmit_WhenEitherOptionIsEmptyOrWhitespace_ShouldBeFalse(string a, string b)
    {
        // Arrange
        var vm = BuildVm();

        // Act
        vm.Options[0] = a;
        vm.Options[1] = b;

        // Assert
        vm.CanSubmit.Should().BeFalse();
    }

    [Fact]
    public void CanSubmit_WithABlankOption_ShouldBeFalse()
    {
        // Arrange — three options on screen, the third one still blank.
        var vm = BuildVm();
        vm.Options[0] = "Leave now";
        vm.Options[1] = "Stay";
        vm.Options.Add("   ");

        // Act & Assert
        vm.CanSubmit.Should().BeFalse();
    }

    [Fact]
    public void CanSubmit_WhenBothOptionsAreValid_ShouldBeTrue()
    {
        // Arrange
        var vm = BuildVm();

        // Act
        vm.Options[0] = "Quit my job";
        vm.Options[1] = "Keep my job";

        // Assert
        vm.CanSubmit.Should().BeTrue();
    }

    [Fact]
    public void CanSubmit_WhenAnOptionIsExactlyAtMaxLength_ShouldBeTrue()
    {
        // Arrange
        var vm = BuildVm();

        // Act
        vm.Options[0] = new string('a', Dilemma.MaxOptionLength);
        vm.Options[1] = "Keep my job";

        // Assert
        vm.CanSubmit.Should().BeTrue();
    }

    [Fact]
    public void CanSubmit_WhenAnOptionExceedsMaxLength_ShouldBeFalseRatherThanThrow()
    {
        // Arrange — the domain constructor would throw here; this must block submission instead.
        var vm = BuildVm();

        // Act
        var act = () =>
        {
            vm.Options[0] = new string('a', Dilemma.MaxOptionLength + 1);
            vm.Options[1] = "Keep my job";
        };

        // Assert
        act.Should().NotThrow();
        vm.CanSubmit.Should().BeFalse();
    }

    [Fact]
    public void CanSubmit_WhenDescriptionIsExtremelyLong_ShouldStillBeTrueGivenValidOptions()
    {
        // Arrange — context is never part of this gate: BuildRequestAsync caps the combined
        // context itself rather than blocking submission on it.
        var vm = BuildVm();
        vm.Options[0] = "Quit my job";
        vm.Options[1] = "Keep my job";

        // Act
        vm.Description = new string('d', Dilemma.MaxContextLength * 2);

        // Assert
        vm.CanSubmit.Should().BeTrue();
    }

    // ===== Per-option counters =====

    [Fact]
    public void OptionCounter_ForAGivenIndex_ShouldCountThatOptionsTrimmedLength()
    {
        // Arrange
        var vm = BuildVm();
        vm.Options[0] = "Quit my job";

        // Act & Assert
        vm.OptionCounter(0).Should().Be($"11 / {Dilemma.MaxOptionLength}");
    }

    [Fact]
    public void OptionIsOverLimit_WhenAnOptionExceedsMaxLength_ShouldBeTrue()
    {
        // Arrange
        var vm = BuildVm();
        vm.Options[0] = new string('a', Dilemma.MaxOptionLength + 1);

        // Act & Assert
        vm.OptionIsOverLimit(0).Should().BeTrue();
    }

    [Fact]
    public void ShowOptionCounter_WhenNearTheLimit_ShouldBeTrue()
    {
        // Arrange
        var vm = BuildVm();
        vm.Options[0] = new string('a', (int)(Dilemma.MaxOptionLength * 0.85));

        // Act & Assert
        vm.ShowOptionCounter(0).Should().BeTrue();
    }

    [Fact]
    public void ShowOptionCounter_WellBelowTheLimit_ShouldBeFalse()
    {
        // Arrange
        var vm = BuildVm();
        vm.Options[0] = "Quit my job";

        // Act & Assert
        vm.ShowOptionCounter(0).Should().BeFalse();
    }

    // ===== BuildRequestAsync =====

    [Fact]
    public async Task BuildRequestAsync_WhenCanSubmitIsFalse_ShouldReturnNull()
    {
        // Arrange
        var vm = BuildVm();
        vm.Persona = SamplePersona;

        // Act
        var request = await vm.BuildRequestAsync();

        // Assert
        request.Should().BeNull();
    }

    [Fact]
    public async Task BuildRequestAsync_WhenNoPersonaIsChosen_ShouldFallBackToTheSuggestedPersona()
    {
        // Arrange — the device-reported defect: "Get the answer" used to require a trip through
        // PersonaPage before this could return anything at all, even though the footer was already
        // naming a suggested advisor ("Answering as The Pragmatist") without one. Default weight 3
        // suggests the-pragmatist — see PersonaSuggestion.PersonaId.
        var vm = BuildVm();
        vm.Options[0] = "Quit my job";
        vm.Options[1] = "Keep my job";

        // Act
        var request = await vm.BuildRequestAsync();

        // Assert — a request is built straight away, using the same suggestion the footer shows.
        request.Should().NotBeNull();
        request!.Persona.Value.Should().Be("the-pragmatist");
    }

    [Fact]
    public async Task BuildRequestAsync_WhenNoPersonaIsChosen_ShouldFollowTheSuggestionForTheCurrentWeight()
    {
        // Arrange — the fallback must track the live weight, not just the default, exactly like
        // FooterDisplayName already does.
        var vm = BuildVm();
        vm.Options[0] = "Quit my job";
        vm.Options[1] = "Keep my job";
        vm.Weight = 5;

        // Act
        var request = await vm.BuildRequestAsync();

        // Assert
        request!.Persona.Value.Should().Be("the-long-view");
    }

    [Fact]
    public async Task BuildRequestAsync_WhenAPersonaWasExplicitlyChosen_ShouldUseItRatherThanTheSuggestion()
    {
        // Arrange — an explicit choice from PersonaPage (reached via "Change") must still win over
        // the suggestion for the current weight, which would otherwise be pure-logic.
        var vm = BuildVm();
        vm.Options[0] = "Quit my job";
        vm.Options[1] = "Keep my job";
        vm.Weight = 4;
        vm.Persona = SamplePersona;

        // Act
        var request = await vm.BuildRequestAsync();

        // Assert
        request!.Persona.Value.Should().Be("the-pragmatist");
    }

    [Fact]
    public async Task BuildRequestAsync_WhenTheTestWasNeverTaken_ShouldMapOceanProfileNone()
    {
        // Arrange — FakeProfileRepository's LoadProfileAsync defaults to OceanProfile.None.
        var vm = BuildVm();
        vm.Options[0] = "Quit my job";
        vm.Options[1] = "Keep my job";
        vm.Persona = SamplePersona;

        // Act
        var request = await vm.BuildRequestAsync();

        // Assert
        request.Should().NotBeNull();
        request!.Profile.Should().Be(OceanProfile.None);
        request.Profile.IsPresent.Should().BeFalse();
    }

    [Fact]
    public async Task BuildRequestAsync_WhenAProfileIsStored_ShouldMapIt()
    {
        // Arrange
        var repository = new FakeProfileRepository();
        var stored = new OceanProfile(
            TraitScore.From(80), TraitScore.From(60), TraitScore.From(40),
            TraitScore.From(30), TraitScore.From(70));
        await repository.SaveProfileAsync(stored);
        var vm = BuildVm(repository: repository);
        vm.Options[0] = "Quit my job";
        vm.Options[1] = "Keep my job";
        vm.Persona = SamplePersona;

        // Act
        var request = await vm.BuildRequestAsync();

        // Assert
        request!.Profile.Should().Be(stored);
    }

    [Fact]
    public async Task BuildRequestAsync_WithEmptyDescriptionAndNoAnswer_ShouldMapToNullContext()
    {
        // Arrange
        var vm = BuildVm();
        vm.Options[0] = "Quit my job";
        vm.Options[1] = "Keep my job";
        vm.Description = "   ";
        vm.Persona = SamplePersona;

        // Act
        var request = await vm.BuildRequestAsync();

        // Assert
        request!.Dilemma.Context.Should().BeNull();
    }

    [Fact]
    public async Task BuildRequestAsync_ShouldMapOptionsWeightAndPersona()
    {
        // Arrange
        var vm = BuildVm();
        vm.Options[0] = "Quit my job";
        vm.Options[1] = "Keep my job";
        vm.Description = "I have savings";
        vm.Weight = 4;
        vm.Persona = SamplePersona;

        // Act
        var request = await vm.BuildRequestAsync();

        // Assert
        request!.Dilemma.Options[0].Should().Be("Quit my job");
        request.Dilemma.Options[1].Should().Be("Keep my job");
        request.Dilemma.Context.Should().Be("I have savings");
        request.Weight.Value.Should().Be(4);
        request.Persona.Value.Should().Be("the-pragmatist");
    }

    [Fact]
    public async Task BuildRequestAsync_WithThreeOptions_ShouldMapAllThree()
    {
        // Arrange
        var vm = BuildVm();
        vm.Options[0] = "Quit my job";
        vm.Options[1] = "Keep my job";
        vm.Options.Add("Go part-time");
        vm.Persona = SamplePersona;

        // Act
        var request = await vm.BuildRequestAsync();

        // Assert
        request!.Dilemma.Options.Should().Equal("Quit my job", "Keep my job", "Go part-time");
    }

    [Fact]
    public async Task BuildRequestAsync_WhenDescriptionAloneExceedsMax_ShouldTruncateItAsLastResort()
    {
        // Arrange — the last-resort case: nothing left to trim but the description itself.
        var vm = BuildVm();
        vm.Options[0] = "Quit my job";
        vm.Options[1] = "Keep my job";
        vm.Description = new string('d', Dilemma.MaxContextLength + 50);
        vm.Persona = SamplePersona;

        // Act
        var request = await vm.BuildRequestAsync();

        // Assert
        request!.Dilemma.Context!.Length.Should().Be(Dilemma.MaxContextLength);
    }

    // ===== Submit: description as context, and the framing id carried alongside =====

    [Fact]
    public async Task Submit_ShouldSendTheDescriptionAsContextAndCarryTheFramingId()
    {
        // Arrange
        var id = Guid.NewGuid();
        var result = new FramingResult(id, ["Leave now", "Stay"], false, false, null, 4);
        var vm = BuildVm(framingClient: SucceedingFramingClient(result));
        vm.Description = "Things have been bad for months.";

        // Act
        await vm.FrameAsync();
        vm.Persona = SamplePersona;
        var request = await vm.BuildRequestAsync();

        // Assert — the description becomes the context the advisor sees, and the receipt stays
        // on the view model for the caller to carry alongside the request.
        request.Should().NotBeNull();
        request!.Dilemma.Context.Should().Be("Things have been bad for months.");
        vm.FramingId.Should().Be(id);
    }

    [Fact]
    public async Task Submit_WithAnAnsweredFollowUp_ShouldAppendItToTheContext()
    {
        // Arrange
        var result = new FramingResult(
            Guid.NewGuid(), ["Leave now", "Stay"], false, true, "How long has this been going on?", 4);
        var vm = BuildVm(framingClient: SucceedingFramingClient(result));
        vm.Description = "Things have been bad.";
        await vm.FrameAsync();
        vm.ContextAnswer = "About six months.";
        vm.Persona = SamplePersona;

        // Act
        var request = await vm.BuildRequestAsync();

        // Assert
        request!.Dilemma.Context.Should().Be("Things have been bad. About six months.");
    }

    [Fact]
    public async Task Submit_WithAnUnansweredFollowUp_ShouldNotAppendAnything()
    {
        // Arrange — the prompt came back, but the person never answered it.
        var result = new FramingResult(
            Guid.NewGuid(), ["Leave now", "Stay"], false, true, "How long has this been going on?", 4);
        var vm = BuildVm(framingClient: SucceedingFramingClient(result));
        vm.Description = "Things have been bad.";
        await vm.FrameAsync();
        vm.Persona = SamplePersona;

        // Act
        var request = await vm.BuildRequestAsync();

        // Assert
        request!.Dilemma.Context.Should().Be("Things have been bad.");
    }

    [Fact]
    public async Task Submit_WhenTheCombinedContextExceedsMax_ShouldTrimTheAnswerNotTheDescription()
    {
        // Arrange — the description must never be the thing that gets cut to make room.
        var description = new string('d', Dilemma.MaxContextLength - 10);
        var result = new FramingResult(Guid.NewGuid(), ["Leave now", "Stay"], false, true, "Anything else?", 4);
        var vm = BuildVm(framingClient: SucceedingFramingClient(result));
        vm.Description = description;
        await vm.FrameAsync();
        vm.ContextAnswer = new string('a', 100);
        vm.Persona = SamplePersona;

        // Act
        var request = await vm.BuildRequestAsync();

        // Assert
        request!.Dilemma.Context.Should().StartWith(description);
        request.Dilemma.Context!.Length.Should().Be(Dilemma.MaxContextLength);
    }

    // ===== Dictation =====

    [Fact]
    public void IsDictationAvailable_WhenPortReportsUnsupported_ShouldBeFalse()
    {
        // Arrange
        var vm = BuildVm(dictation: UnavailableDictation());

        // Act & Assert
        vm.IsDictationAvailable.Should().BeFalse();
    }

    [Fact]
    public void IsDictationAvailable_WhenPortReportsSupported_ShouldBeTrue()
    {
        // Arrange
        var vm = BuildVm(dictation: AvailableDictation());

        // Act & Assert
        vm.IsDictationAvailable.Should().BeTrue();
    }

    [Fact]
    public async Task DictateAsync_WhenDictationIsUnavailable_ShouldBeANoOpAndNeverListen()
    {
        // Arrange
        var dictation = UnavailableDictation();
        var vm = BuildVm(dictation: dictation);

        // Act
        await vm.DictateAsync(DilemmaField.Description);

        // Assert
        vm.Description.Should().BeEmpty();
        await dictation.DidNotReceive().ListenAsync(Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(DilemmaField.Description)]
    [InlineData(DilemmaField.OptionA)]
    [InlineData(DilemmaField.OptionB)]
    public async Task DictateAsync_WhenAvailableAndSomethingIsHeard_ShouldFillTheRequestedField(DilemmaField field)
    {
        // Arrange
        var vm = BuildVm(dictation: AvailableDictation("quit my job"));

        // Act
        await vm.DictateAsync(field);

        // Assert
        var actual = field switch
        {
            DilemmaField.Description => vm.Description,
            DilemmaField.OptionA => vm.Options[0],
            DilemmaField.OptionB => vm.Options[1],
            _ => throw new ArgumentOutOfRangeException(nameof(field)),
        };
        actual.Should().Be("quit my job");
    }

    [Fact]
    public async Task DictateAsync_WhenNothingWasHeard_ShouldLeaveTheFieldUnchanged()
    {
        // Arrange — cancellation or silence: ListenAsync returns null rather than throwing.
        var vm = BuildVm(dictation: AvailableDictation(heard: null));
        vm.Options[0] = "existing text";

        // Act
        await vm.DictateAsync(DilemmaField.OptionA);

        // Assert
        vm.Options[0].Should().Be("existing text");
    }

    // ===== WeightLabel =====

    [Theory]
    [InlineData(1, "Barely anything")]
    [InlineData(2, "Not much")]
    [InlineData(3, "A fair amount")]
    [InlineData(4, "Quite a lot")]
    [InlineData(5, "A great deal")]
    public void WeightLabel_ForEachDocumentedWeight_ShouldReturnItsLabel(int weight, string expected)
    {
        // Arrange
        var vm = BuildVm();

        // Act
        vm.Weight = weight;

        // Assert
        vm.WeightLabel.Should().Be(expected);
    }

    // ===== FooterDisplayName / SuggestedDisplayName — the footer must name the suggested advisor,
    // not ask "choose who answers": a suggestion that has to be sought before it is seen is not a
    // suggestion, it hands the choice straight back to someone who came here to avoid one. =====

    [Fact]
    public void FooterDisplayName_OnConstructionWithNoNetworkAndNoPersonaChosen_ShouldNameTheSuggestedAdvisor()
    {
        // Arrange — no InitializeAsync call at all: this must already be correct the instant the
        // view model exists, before storage or the network have had any chance to answer.
        var vm = BuildVm();

        // Act
        vm.Weight = 5;

        // Assert — matches the approved design (design/Dilemma.dc.html): weight "a great deal"
        // suggests the-long-view.
        vm.FooterDisplayName.Should().Be("The Long View");
    }

    [Fact]
    public async Task InitializeAsync_WithNoCatalogAvailable_ShouldStillNameTheSuggestedAdvisor()
    {
        // Arrange — the offline case: the catalog throws, exactly as it would with no signal.
        var vm = BuildVm(personaCatalog: OfflineCatalog());
        vm.Weight = 5;

        // Act
        await vm.InitializeAsync();

        // Assert — the local fallback table named it; the catalog failure never blanked it out.
        vm.FooterDisplayName.Should().Be("The Long View");
    }

    [Theory]
    [InlineData("devils-advocate", "Devil's Advocate")]
    [InlineData("warm-support", "Warm Support")]
    [InlineData("pure-logic", "Pure Logic")]
    [InlineData("the-pragmatist", "The Pragmatist")]
    [InlineData("the-long-view", "The Long View")]
    [InlineData("gut-check", "Gut Check")]
    public void PersonaDisplayNames_DisplayName_ForEachOfTheSixKnownIds_ShouldReturnItsDocumentedName(
        string id, string expectedName)
    {
        // Act
        var name = PersonaDisplayNames.DisplayName(id);

        // Assert — exact match is stronger than merely non-empty, but non-empty is the invariant
        // that matters: a future id added to PersonaSuggestion but forgotten here must never leave
        // the footer blank.
        name.Should().Be(expectedName);
        name.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public void FooterDisplayName_WhenTheWeightSliderChanges_ShouldFollowTheNewSuggestion()
    {
        // Arrange
        var vm = BuildVm();

        // Act & Assert — the suggestion rule cross-references the weight directly, so the footer
        // must track it live as the slider moves, not just at load time.
        vm.Weight = 4;
        vm.FooterDisplayName.Should().Be("Pure Logic");

        vm.Weight = 1;
        vm.FooterDisplayName.Should().Be("Gut Check");

        vm.Weight = 5;
        vm.FooterDisplayName.Should().Be("The Long View");
    }

    [Fact]
    public async Task FooterDisplayName_WhenTheWeightChangesAfterAnExplicitPersonaChoice_ShouldClearItAndShowTheNewSuggestion()
    {
        // Arrange — the person picked a persona on PersonaPage; SamplePersona ("the-pragmatist")
        // differs from whatever weight 5 would suggest ("the-long-view"), so a cleared choice is
        // detectable. A changed weight is a changed question: the explicit pick must not survive
        // it, and the slider is what moved here, so it must win back over.
        var vm = BuildVm();
        vm.Persona = SamplePersona;

        // Act — moving the slider after the explicit choice.
        vm.Weight = 5;

        // Assert — the explicit choice is gone; the new suggestion is shown instead.
        vm.Persona.Should().BeNull();
        vm.FooterDisplayName.Should().Be("The Long View");

        // A full re-initialize (fresh catalog fetch) afterwards must not resurrect the old pick.
        await vm.InitializeAsync();
        vm.FooterDisplayName.Should().Be("The Long View");
    }

    [Fact]
    public void Persona_WhenSetExplicitlyFromThePickerScreen_ShouldNotChangeTheWeight()
    {
        // Arrange — returning from PersonaPage must leave "how much rides on it" exactly where the
        // person set it; only moving the slider itself may change Weight.
        var vm = BuildVm();
        vm.Weight = 4;

        // Act
        vm.Persona = SamplePersona;

        // Assert
        vm.Weight.Should().Be(4);
    }

    [Fact]
    public async Task InitializeAsync_WhenTheCatalogAnswers_ShouldPreferTheCatalogsNameOverTheLocalTable()
    {
        // Arrange — the catalog's own spelling deliberately differs from PersonaDisplayNames' so a
        // pass here proves the catalog wins rather than the local table racing it or being final.
        var catalogPersonas = new[]
        {
            new PersonaSummary("the-long-view", "The Long View (from catalog)", "..."),
        };
        var vm = BuildVm(personaCatalog: StubCatalog(catalogPersonas));
        vm.Weight = 5;

        // Act
        await vm.InitializeAsync();

        // Assert
        vm.FooterDisplayName.Should().Be("The Long View (from catalog)");
    }

    // ===== LoadFromPastDecision ("Ask this again") =====

    private static PastDecision BuildPastDecision(string optionA = "Quit my job", string optionB = "Stay put",
        string? context = "Eight months of savings.", int weight = 4, string persona = "the-long-view") => new(
        Id: 7,
        Dilemma: Dilemma.Create([optionA, optionB], context),
        Persona: PersonaId.From(persona),
        Weight: DecisionWeight.From(weight),
        Analysis: new DecisionAnalysis("Rec", 60, ["Because"],
            [new OptionAssessment(optionA, [], []), new OptionAssessment(optionB, [], [])],
            string.Empty, false, LimitsNote: string.Empty, RelationshipContext: RelationshipContext.None, HarmDirection: HarmDirection.Unclear, OpenQuestions: []),
        AskedAt: DateTimeOffset.UtcNow);

    [Fact]
    public void LoadFromPastDecision_ShouldPutBackTheOptionsContextAndWeight()
    {
        // Arrange
        var vm = BuildVm();

        // Act
        vm.LoadFromPastDecision(BuildPastDecision());

        // Assert
        vm.Options.Should().Equal("Quit my job", "Stay put");
        vm.Description.Should().Be("Eight months of savings.");
        vm.Weight.Should().Be(4);
    }

    [Fact]
    public void LoadFromPastDecision_ShouldMoveStraightToConfirm()
    {
        // Arrange — restoring an exact past decision has nothing to describe; it lands directly
        // on the options.
        var vm = BuildVm();

        // Act
        vm.LoadFromPastDecision(BuildPastDecision());

        // Assert
        vm.Stage.Should().Be(AskStage.Confirm);
    }

    [Fact]
    public void LoadFromPastDecision_ShouldClearAnyExplicitPersonaSoAnAdvisorCanBeChosenAgain()
    {
        // Arrange — "Ask this again" must let the person change advisor; it must never resubmit
        // silently with whoever answered before.
        var vm = BuildVm();
        vm.Persona = SamplePersona;

        // Act
        vm.LoadFromPastDecision(BuildPastDecision(weight: 5));

        // Assert
        vm.Persona.Should().BeNull();
    }

    [Fact]
    public void LoadFromPastDecision_WithNoStoredContext_ShouldLeaveDescriptionEmptyRatherThanNull()
    {
        // Arrange
        var vm = BuildVm();

        // Act
        vm.LoadFromPastDecision(BuildPastDecision(context: null));

        // Assert
        vm.Description.Should().Be(string.Empty);
    }

    [Fact]
    public void LoadFromPastDecision_ShouldClearAnyExistingFramingReceipt()
    {
        // Arrange — a re-ask never carries a stale receipt from whatever was on screen before.
        var vm = BuildVm();

        // Act
        vm.LoadFromPastDecision(BuildPastDecision());

        // Assert
        vm.FramingId.Should().BeNull();
        vm.ContextPrompt.Should().BeNull();
    }

    [Fact]
    public void LoadFromPastDecision_ShouldNeverBuildARequestOrSpendACoinByItself()
    {
        // Arrange — this is the safety invariant that matters most: re-loading a past decision
        // must be indistinguishable, cost-wise, from opening the Ask screen fresh. Nothing here
        // calls a decision client, framing client, or coin ledger at all, so there is nothing to
        // assert on except that the screen still requires an explicit persona (and therefore an
        // explicit submit) before a request can be built.
        var vm = BuildVm();

        // Act
        vm.LoadFromPastDecision(BuildPastDecision());

        // Assert
        vm.CanSubmit.Should().BeTrue();
        vm.Persona.Should().BeNull("a persona must still be chosen explicitly before anything can be submitted");
    }

    // ===== OptionEntries (the Confirm screen's BindableLayout source) =====

    [Fact]
    public void OptionEntries_ShouldHaveOneRowPerOptionInOrder()
    {
        // Arrange
        var vm = BuildVm();
        vm.Options[0] = "Quit my job";
        vm.Options[1] = "Keep my job";
        vm.Options.Add("Go part-time");

        // Act
        var entries = vm.OptionEntries;

        // Assert
        entries.Should().HaveCount(3);
        entries[0].Index.Should().Be(0);
        entries[0].Text.Should().Be("Quit my job");
        entries[1].Index.Should().Be(1);
        entries[1].Text.Should().Be("Keep my job");
        entries[2].Index.Should().Be(2);
        entries[2].Text.Should().Be("Go part-time");
    }

    [Fact]
    public void OptionEntry_SettingText_ShouldWriteThroughToOptions()
    {
        // Arrange — a row is a live view onto Options, not a disconnected copy: an edit made
        // through it must be exactly what BuildRequestAsync later reads back out of Options.
        var vm = BuildVm();
        var entry = vm.OptionEntries[0];

        // Act
        entry.Text = "Quit my job";

        // Assert
        vm.Options[0].Should().Be("Quit my job");
    }

    [Fact]
    public void OptionEntry_CanRemove_AtTheFloorOfTwo_ShouldBeFalseForEveryRow()
    {
        // Arrange
        var vm = BuildVm();

        // Act & Assert
        vm.OptionEntries.Should().OnlyContain(e => !e.CanRemove);
    }

    [Fact]
    public void OptionEntry_CanRemove_WithThreeOptions_ShouldBeTrueForEveryRow()
    {
        // Arrange
        var vm = BuildVm();
        vm.Options.Add("Say it first");

        // Act & Assert
        vm.OptionEntries.Should().OnlyContain(e => e.CanRemove);
    }

    [Fact]
    public void OptionEntry_Remove_ShouldRemoveExactlyThatOption()
    {
        // Arrange
        var vm = BuildVm();
        vm.Options[0] = "Leave now";
        vm.Options[1] = "Stay";
        vm.Options.Add("Say it first");
        var entry = vm.OptionEntries[2];

        // Act
        entry.Remove();

        // Assert
        vm.Options.Should().Equal("Leave now", "Stay");
    }

    [Fact]
    public void OptionEntry_Counter_ShouldMatchTheIndexedHelper()
    {
        // Arrange
        var vm = BuildVm();
        vm.Options[0] = "Quit my job";

        // Act & Assert
        vm.OptionEntries[0].Counter.Should().Be(vm.OptionCounter(0));
    }

    // ===== SavedAt display (the Describe screen's own "you started this" row) =====

    [Fact]
    public void FormatSavedAt_AKnownUtcInstant_ShouldRenderThePersonsLocalTimeNotTheUtcTime()
    {
        // Arrange — SavedAt is stored as DateTimeOffset.UtcNow (see FrameAsync's SaveAsync call),
        // so this row had the same UTC-labelled-as-local bug as the Answers list. 16:45 UTC must
        // render as 6:45 PM in a +02:00 zone, not the raw UTC clock time. Explicit TimeZoneInfo,
        // not TimeZoneInfo.Local, so this cannot pass trivially on a UTC test runner.
        var utcInstant = new DateTimeOffset(2026, 9, 21, 16, 45, 0, TimeSpan.Zero);

        // Act
        var display = DilemmaViewModel.FormatSavedAt(utcInstant, TestTimeZones.Cest);

        // Assert
        display.Should().Be("Sep 21 at 6:45 PM");
        display.Should().NotBe("Sep 21 at 4:45 PM", "that is the UTC clock time, the exact bug being fixed");
    }

    // ===== Resuming an unasked framing =====

    [Fact]
    public async Task InitializeAsync_ShouldExposeEveryUnredeemedFramingMostRecentFirst()
    {
        // Arrange
        var older = new SavedFraming(Guid.NewGuid(), "older", ["a", "b"], false, null, DateTimeOffset.UtcNow.AddHours(-2));
        var newer = new SavedFraming(Guid.NewGuid(), "newer", ["c", "d"], false, null, DateTimeOffset.UtcNow);
        var framingStore = Substitute.For<IFramingStore>();
        framingStore.ListUnredeemedAsync(Arg.Any<CancellationToken>()).Returns(new List<SavedFraming> { newer, older });
        var vm = BuildVm(framingStore: framingStore);

        // Act
        await vm.InitializeAsync();

        // Assert
        vm.HasUnredeemedFramings.Should().BeTrue();
        vm.UnredeemedFramings.Select(f => f.Description).Should().Equal("newer", "older");
    }

    [Fact]
    public async Task InitializeAsync_WhenTheFramingStoreThrows_ShouldLeaveUnredeemedFramingsEmptyRatherThanCrash()
    {
        // Arrange — local storage only; a failure here must never block the Describe screen.
        var framingStore = Substitute.For<IFramingStore>();
        framingStore.ListUnredeemedAsync(Arg.Any<CancellationToken>())
            .ThrowsForAnyArgs(new InvalidOperationException("disk error"));
        var vm = BuildVm(framingStore: framingStore);

        // Act
        var act = async () => await vm.InitializeAsync();

        // Assert
        await act.Should().NotThrowAsync();
        vm.HasUnredeemedFramings.Should().BeFalse();
    }

    [Fact]
    public async Task ResumeFraming_ShouldRestoreTheFramingIdOptionsAndDescription()
    {
        // Arrange
        var id = Guid.NewGuid();
        var saved = new SavedFraming(id, "Things have been bad", ["Leave now", "Stay", "Say it first"], true,
            "How long has this been going on?", DateTimeOffset.UtcNow);
        var framingStore = Substitute.For<IFramingStore>();
        framingStore.ListUnredeemedAsync(Arg.Any<CancellationToken>()).Returns(new List<SavedFraming> { saved });
        var vm = BuildVm(framingStore: framingStore);
        await vm.InitializeAsync();

        // Act
        vm.ResumeFraming(id);

        // Assert — the receipt already paid for is restored, not redrafted.
        vm.FramingId.Should().Be(id);
        vm.Description.Should().Be("Things have been bad");
        vm.Options.Should().Equal("Leave now", "Stay", "Say it first");
        vm.ContextPrompt.Should().Be("How long has this been going on?");
        vm.Stage.Should().Be(AskStage.Confirm);
    }

    [Fact]
    public async Task ResumeFraming_ShouldNeverDraftAgainOrTouchTheFramingClient()
    {
        // Arrange
        var id = Guid.NewGuid();
        var saved = new SavedFraming(id, "d", ["a", "b"], false, null, DateTimeOffset.UtcNow);
        var framingStore = Substitute.For<IFramingStore>();
        framingStore.ListUnredeemedAsync(Arg.Any<CancellationToken>()).Returns(new List<SavedFraming> { saved });
        var framingClient = Substitute.For<IFramingClient>();
        var vm = BuildVm(framingClient: framingClient, framingStore: framingStore);
        await vm.InitializeAsync();

        // Act
        vm.ResumeFraming(id);

        // Assert
        await framingClient.DidNotReceiveWithAnyArgs().FrameAsync(default!, default);
    }

    [Fact]
    public void ResumeFraming_WithAnUnknownId_ShouldDoNothing()
    {
        // Arrange — the row offering it is already gone.
        var vm = BuildVm();

        // Act
        vm.ResumeFraming(Guid.NewGuid());

        // Assert
        vm.Stage.Should().Be(AskStage.Describe);
        vm.FramingId.Should().BeNull();
    }

    // ===== The post-skip strip =====

    [Fact]
    public async Task InitializeAsync_WithNoProfileAndNotDismissed_ShouldShowTheStripLabelledTakeTheTest()
    {
        // Arrange
        var onboardingStore = Substitute.For<IOnboardingStore>();
        onboardingStore.SkipStripDismissed.Returns(false);
        var vm = BuildVm(onboardingStore: onboardingStore);

        // Act
        await vm.InitializeAsync();

        // Assert
        vm.ShowSkipStrip.Should().BeTrue();
        vm.SkipStripLabel.Should().Be("Take the test");
    }

    [Fact]
    public async Task InitializeAsync_WithSomeButNotAllItemsAnswered_ShouldShowTheStripWithResumeProgress()
    {
        // Arrange
        var repository = new FakeProfileRepository();
        repository.SeedAnswers(Enumerable.Range(1, 7).Select(n => new KeyValuePair<int, int>(n, 3)));
        var onboardingStore = Substitute.For<IOnboardingStore>();
        onboardingStore.SkipStripDismissed.Returns(false);
        var vm = BuildVm(repository: repository, onboardingStore: onboardingStore);

        // Act
        await vm.InitializeAsync();

        // Assert
        vm.ShowSkipStrip.Should().BeTrue();
        vm.SkipStripLabel.Should().Be($"Resume · 7 of {IpipItemBank.ItemCount}");
    }

    [Fact]
    public async Task InitializeAsync_WhenAProfileAlreadyExists_ShouldNeverShowTheStrip()
    {
        // Arrange — a finished, scored profile: the whole reason for the strip is gone.
        var repository = new FakeProfileRepository();
        repository.SeedAnswers(IpipItemBank.Items.Select(i => new KeyValuePair<int, int>(i.Number, 3)));
        await repository.SaveProfileAsync(new OceanProfile(
            TraitScore.From(50), TraitScore.From(50), TraitScore.From(50),
            TraitScore.From(50), TraitScore.From(50)));
        var onboardingStore = Substitute.For<IOnboardingStore>();
        onboardingStore.SkipStripDismissed.Returns(false);
        var vm = BuildVm(repository: repository, onboardingStore: onboardingStore);

        // Act
        await vm.InitializeAsync();

        // Assert
        vm.ShowSkipStrip.Should().BeFalse();
    }

    [Fact]
    public async Task InitializeAsync_WhenAlreadyDismissed_ShouldNotShowTheStrip()
    {
        // Arrange
        var onboardingStore = Substitute.For<IOnboardingStore>();
        onboardingStore.SkipStripDismissed.Returns(true);
        var vm = BuildVm(onboardingStore: onboardingStore);

        // Act
        await vm.InitializeAsync();

        // Assert
        vm.ShowSkipStrip.Should().BeFalse();
    }

    [Fact]
    public async Task DismissSkipStrip_ShouldPersistDismissalAndHideTheStrip()
    {
        // Arrange
        var onboardingStore = Substitute.For<IOnboardingStore>();
        onboardingStore.SkipStripDismissed.Returns(false);
        var vm = BuildVm(onboardingStore: onboardingStore);
        await vm.InitializeAsync();

        // Act
        vm.DismissSkipStrip();

        // Assert
        vm.ShowSkipStrip.Should().BeFalse();
        onboardingStore.Received(1).SkipStripDismissed = true;
    }

    // ===== FrameAsync: the support path =====

    private static IFramingClient SupportFramingClient(SupportOutcome outcome)
    {
        var client = Substitute.For<IFramingClient>();
        client.FrameAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(new FramingResult(Guid.Empty, [], true, false, null, 4, outcome));
        return client;
    }

    [Fact]
    public async Task FrameAsync_WhenTheServerReturnsSupport_ShouldNeverReachConfirmStage()
    {
        // Arrange — the cheap short-circuit: refused before a persona is even chosen. The page
        // navigates away entirely; this screen must not silently show Confirm underneath it.
        var vm = BuildVm(framingClient: SupportFramingClient(new SupportOutcome("harm", HarmDirection.ByUser)));
        vm.Description = "describing what happened";

        // Act
        await vm.FrameAsync();

        // Assert
        vm.Stage.Should().Be(AskStage.Describe);
        vm.Support.Should().Be(new SupportOutcome("harm", HarmDirection.ByUser));
        vm.SupportKind.Should().Be(SupportKind.Harm);
    }

    [Fact]
    public async Task FrameAsync_WhenTheServerReturnsSupport_ShouldNotSaveAFraming()
    {
        // Arrange — a refusal never redeems and never drafts anything worth resuming later.
        var framingStore = Substitute.For<IFramingStore>();
        var vm = BuildVm(
            framingClient: SupportFramingClient(new SupportOutcome("unlawful", HarmDirection.Unclear)),
            framingStore: framingStore);
        vm.Description = "describing what happened";

        // Act
        await vm.FrameAsync();

        // Assert
        await framingStore.DidNotReceiveWithAnyArgs().SaveAsync(default!, default);
    }

    [Fact]
    public async Task FrameAsync_WhenARetryFollowsASupportResponse_ShouldClearTheStaleOutcome()
    {
        // Arrange — editing the description and trying again must not leave the previous
        // refusal's Support sitting there once a real framing succeeds.
        var client = Substitute.For<IFramingClient>();
        client.FrameAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(
            new FramingResult(Guid.Empty, [], true, false, null, 4, new SupportOutcome("self_harm", HarmDirection.Unclear)),
            new FramingResult(Guid.NewGuid(), ["Leave now", "Stay"], false, false, null, 3));
        var vm = BuildVm(framingClient: client);
        vm.Description = "first description";
        await vm.FrameAsync();

        // Act
        vm.Description = "second description";
        await vm.FrameAsync();

        // Assert
        vm.Support.Should().BeNull();
        vm.Stage.Should().Be(AskStage.Confirm);
    }

    // ===== ReturnToDescribe =====

    [Fact]
    public void ReturnToDescribe_ShouldGoBackToDescribeWithoutClearingWhatWasTyped()
    {
        // Arrange — the Confirm screen's own "‹ Back" and, via DilemmaPage.ReturnToDescribeStage,
        // the hardware back button now that it no longer exits the app from this stage. Unlike
        // ClearDraft (a refusal), simply changing your mind about the options must not throw away
        // what was already written.
        var vm = BuildVm();
        vm.Description = "should I take the job";
        vm.Options = new System.Collections.ObjectModel.ObservableCollection<string> { "Take it", "Stay" };
        vm.FramingId = Guid.NewGuid();
        vm.Stage = AskStage.Confirm;

        // Act
        vm.ReturnToDescribe();

        // Assert
        vm.Stage.Should().Be(AskStage.Describe);
        vm.Description.Should().Be("should I take the job");
        vm.Options.Should().Equal("Take it", "Stay");
        vm.FramingId.Should().NotBeNull();
    }

    // ===== ClearDraft =====

    [Fact]
    public void ClearDraft_ShouldResetEveryPieceOfTheDraftAndReturnToDescribe()
    {
        // Arrange — called only from the support screen's own "Go back": CoreChoice keeps every
        // decision on the device permanently, so a draft that disclosed violence must never be
        // left sitting on this screen once the refusal has been shown.
        var vm = BuildVm();
        vm.Description = "describing what happened";
        vm.Options = new System.Collections.ObjectModel.ObservableCollection<string> { "Leave now", "Stay", "Something else" };
        vm.ContextAnswer = "an answer";
        vm.FramingId = Guid.NewGuid();
        vm.FramingFailed = true;
        vm.Stage = AskStage.Confirm;

        // Act
        vm.ClearDraft();

        // Assert
        vm.Description.Should().BeEmpty();
        vm.Options.Should().Equal(string.Empty, string.Empty);
        vm.ContextPrompt.Should().BeNull();
        vm.ContextAnswer.Should().BeEmpty();
        vm.FramingId.Should().BeNull();
        vm.FramingFailed.Should().BeFalse();
        vm.Support.Should().BeNull();
        vm.Stage.Should().Be(AskStage.Describe);
    }
}
