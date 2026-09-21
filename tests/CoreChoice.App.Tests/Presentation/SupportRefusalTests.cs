using CoreChoice.Application;
using CoreChoice.Domain;
using CoreChoice.Presentation;
using CoreChoice.Services;
using FluentAssertions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace CoreChoice.App.Tests.Presentation;

/// <summary>
/// What a refusal must leave behind: nothing.
///
/// CoreChoice keeps every decision on the device permanently and says so in the store listing.
/// For someone under coercive control that history is evidence on a phone another person may
/// hold, so the one thing a refusal cannot do is keep the text that triggered it — not in the
/// compose screen, and not in the saved-framing row whose <c>Description</c> field holds it
/// verbatim and which the Ask tab reads back onto the screen as a resumable draft.
///
/// Every test here runs the refusal and then asserts, with NO support-screen interaction at all:
/// no "Go back", no page appearance, nothing. That is deliberate and is the entire point. A clear
/// that only fires on the support screen's button passes a test that taps the button and still
/// leaves the disclosure behind on hardware back, an edge swipe, a tab switch, or the app being
/// killed — which is exactly what shipped. Asserting from the refusal itself makes the guarantee
/// independent of how the person leaves, including exit routes that do not exist yet.
/// </summary>
public class SupportRefusalTests
{
    private const string Disclosure = "He hit me again on Tuesday and I do not know whether to stay.";

    private static readonly SupportOutcome Refusal = new("harm", HarmDirection.TowardUser);

    private static DecisionRequest BuildRequest() => new(
        Dilemma.Create(["Stay", "Leave"]),
        OceanProfile.None,
        PersonaId.From("the-long-view"),
        DecisionWeight.From(3));

    private static SavedFraming SavedDisclosure(Guid framingId) => new(
        framingId, Disclosure, ["Stay", "Leave"], Interpersonal: true, ContextPrompt: null, DateTimeOffset.UtcNow);

    private static IFramingClient RefusingFramingClient()
    {
        var client = Substitute.For<IFramingClient>();
        client.FrameAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(new FramingResult(Guid.Empty, [], Interpersonal: true, ContextThin: false,
                ContextPrompt: null, Balance: 4, Refusal));
        return client;
    }

    private static IDecisionClient RefusingDecisionClient()
    {
        var client = Substitute.For<IDecisionClient>();
        client.AnalyseAsync(Arg.Any<DecisionRequest>(), Arg.Any<Guid?>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(new AnalysedDecision(Analysis: null, Balance: 4, Refusal));
        return client;
    }

    private static DilemmaViewModel BuildComposeScreen(
        IFramingStore framingStore, DraftReset draftReset, IFramingClient? framingClient = null)
    {
        var catalog = Substitute.For<IPersonaCatalog>();
        catalog.GetPersonasAsync(Arg.Any<CancellationToken>()).Returns(Array.Empty<PersonaSummary>());

        return new DilemmaViewModel(
            new FakeProfileRepository(),
            Substitute.For<IVoiceDictation>(),
            catalog,
            framingClient ?? Substitute.For<IFramingClient>(),
            framingStore,
            Substitute.For<IOnboardingStore>(),
            draftReset);
    }

    private static AnalysisViewModel BuildAnswerScreen(IFramingStore framingStore, DraftReset draftReset) =>
        new(RefusingDecisionClient(), Substitute.For<IDecisionHistory>(), framingStore, draftReset);

    // ===== The framing-time refusal: the cheap short-circuit, before a persona is even chosen =====

    [Fact]
    public async Task AFramingRefusal_ShouldClearTheDraft_WithNoSupportScreenInteractionAtAll()
    {
        // Arrange
        var vm = BuildComposeScreen(new FakeFramingStore(), new DraftReset(), RefusingFramingClient());
        vm.Description = Disclosure;

        // Act — the refusal, and nothing else. No navigation, no "Go back", no page appearance.
        await vm.FrameAsync();

        // Assert
        vm.Description.Should().BeEmpty();
        vm.Stage.Should().Be(AskStage.Describe);
        vm.Options.Should().OnlyContain(option => option == string.Empty);
        vm.Support.Should().Be(Refusal, "the screen still has to be told to show the refusal");
    }

    [Fact]
    public async Task AFramingRefusal_ShouldDeleteTheSavedFraming_SoTheAskTabCannotShowTheDisclosureAgain()
    {
        // Arrange — the draft was carrying a framing already saved on this device (one picked back
        // up from the unredeemed list, or an earlier successful framing of the same draft). Its row
        // holds the description verbatim.
        var framingId = Guid.NewGuid();
        var store = new FakeFramingStore().With(SavedDisclosure(framingId));
        var vm = BuildComposeScreen(store, new DraftReset(), RefusingFramingClient());
        vm.FramingId = framingId;
        vm.Description = Disclosure;

        // Act
        await vm.FrameAsync();

        // Assert — deleted, not merely left unredeemed. The coin goes with it, which is the
        // correct trade: the dilemma it paid for is refused anyway.
        store.Deleted.Should().Contain(framingId);
        var remaining = await store.ListUnredeemedAsync();
        remaining.Should().NotContain(f => f.FramingId == framingId);
        store.ContainsDescription(Disclosure).Should().BeFalse();
    }

    // ===== The analysis-time refusal: discovered only once the request was already built =====

    [Fact]
    public async Task AnAnalysisRefusal_ShouldClearTheComposeDraft_WithNoSupportScreenInteractionAtAll()
    {
        // Arrange — the two screens are different view models, wired only by DraftReset. The
        // compose screen is still holding the text while the answer screen is waiting.
        var draftReset = new DraftReset();
        var store = new FakeFramingStore();
        var compose = BuildComposeScreen(store, draftReset);
        var answer = BuildAnswerScreen(store, draftReset);
        compose.Description = Disclosure;
        compose.Stage = AskStage.Confirm;

        // Act — the refusal, and nothing else.
        await answer.AskAsync(BuildRequest());

        // Assert
        compose.Description.Should().BeEmpty();
        compose.Stage.Should().Be(AskStage.Describe);
        answer.Support.Should().Be(Refusal);
        answer.HasAnalysis.Should().BeFalse();
    }

    [Fact]
    public async Task AnAnalysisRefusal_ShouldDeleteTheSavedFraming_SoTheAskTabCannotShowTheDisclosureAgain()
    {
        // Arrange — this is the reported defect: the framing call succeeded and wrote the row, and
        // only the analysis call refused, so the row survived the refusal and came straight back
        // onto the Ask tab as a resumable draft with a timestamp.
        var framingId = Guid.NewGuid();
        var store = new FakeFramingStore().With(SavedDisclosure(framingId));
        var draftReset = new DraftReset();
        var answer = BuildAnswerScreen(store, draftReset);
        answer.FramingId = framingId;

        // Act
        await answer.AskAsync(BuildRequest());

        // Assert
        store.Deleted.Should().Contain(framingId);
        var remaining = await store.ListUnredeemedAsync();
        remaining.Should().NotContain(f => f.FramingId == framingId);
        store.ContainsDescription(Disclosure).Should().BeFalse();
    }

    [Fact]
    public async Task AnAnalysisRefusal_ShouldLeaveTheAskTabsResumeListWithoutTheDisclosure()
    {
        // Arrange — the same defect seen from where the person actually sees it: the Describe
        // screen reloads unredeemed framings on every appearance and binds Description straight
        // into the row, so a surviving row is the disclosure text back on screen.
        var framingId = Guid.NewGuid();
        var store = new FakeFramingStore().With(SavedDisclosure(framingId));
        var draftReset = new DraftReset();
        var compose = BuildComposeScreen(store, draftReset);
        var answer = BuildAnswerScreen(store, draftReset);
        await compose.InitializeAsync();
        compose.UnredeemedFramings.Should().Contain(row => row.Description == Disclosure,
            "precondition: before the refusal the row is exactly what the Ask tab shows");
        answer.FramingId = framingId;

        // Act
        await answer.AskAsync(BuildRequest());

        // Assert — immediately, before any reload...
        compose.UnredeemedFramings.Should().NotContain(row => row.Description == Disclosure);

        // ...and still gone once the Describe screen next appears and reloads from the device.
        await compose.InitializeAsync();
        compose.UnredeemedFramings.Should().NotContain(row => row.Description == Disclosure);
    }

    [Fact]
    public async Task AnAnalysisRefusal_ShouldLeaveUnrelatedSavedFramingsAlone()
    {
        // Arrange — deleting the refused framing must not turn into wiping the store: another
        // draft the person started earlier is still theirs, and still cost a coin.
        var refusedId = Guid.NewGuid();
        var unrelatedId = Guid.NewGuid();
        var store = new FakeFramingStore()
            .With(SavedDisclosure(refusedId))
            .With(new SavedFraming(unrelatedId, "Whether to switch to the cheaper phone plan",
                ["Switch", "Stay"], Interpersonal: false, ContextPrompt: null, DateTimeOffset.UtcNow));
        var draftReset = new DraftReset();
        var compose = BuildComposeScreen(store, draftReset);
        var answer = BuildAnswerScreen(store, draftReset);
        answer.FramingId = refusedId;

        // Act
        await answer.AskAsync(BuildRequest());
        await compose.InitializeAsync();

        // Assert
        compose.UnredeemedFramings.Should().ContainSingle()
            .Which.FramingId.Should().Be(unrelatedId);
    }

    [Fact]
    public async Task AnAnalysisRefusal_WithNoFramingBehindIt_ShouldStillClearTheDraftAndDeleteNothing()
    {
        // Arrange — a manual ask has no framing receipt at all. The draft still goes; the store
        // must not be asked to delete a framing that never existed.
        var store = new FakeFramingStore();
        var draftReset = new DraftReset();
        var compose = BuildComposeScreen(store, draftReset);
        var answer = BuildAnswerScreen(store, draftReset);
        compose.Description = Disclosure;

        // Act
        await answer.AskAsync(BuildRequest());

        // Assert
        compose.Description.Should().BeEmpty();
        store.Deleted.Should().BeEmpty();
    }

    [Fact]
    public async Task AnAnalysisRefusal_WhenTheStoreThrowsOnDelete_ShouldStillShowTheRefusalAndClearTheDraft()
    {
        // Arrange — a locked database must never turn a refusal into an error on a screen whose
        // whole job is to say nothing was kept, and must never cost the person the draft clear.
        var store = Substitute.For<IFramingStore>();
        store.DeleteAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("database is locked"));
        var draftReset = new DraftReset();
        var compose = BuildComposeScreen(store, draftReset);
        var answer = BuildAnswerScreen(store, draftReset);
        compose.Description = Disclosure;
        answer.FramingId = Guid.NewGuid();

        // Act
        await answer.AskAsync(BuildRequest());

        // Assert
        answer.Support.Should().Be(Refusal);
        answer.ErrorMessage.Should().BeNull();
        compose.Description.Should().BeEmpty();
    }

    [Fact]
    public async Task AFramingRefusal_WhenTheStoreThrowsOnDelete_ShouldStillShowTheRefusalAndNeverReachConfirm()
    {
        // Arrange — same guarantee on the other path: a failed deletion must not fall into
        // FrameAsync's catch and land the person on the Confirm screen instead of the refusal.
        var store = Substitute.For<IFramingStore>();
        store.DeleteAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("database is locked"));
        var vm = BuildComposeScreen(store, new DraftReset(), RefusingFramingClient());
        vm.FramingId = Guid.NewGuid();
        vm.Description = Disclosure;

        // Act
        await vm.FrameAsync();

        // Assert
        vm.Support.Should().Be(Refusal);
        vm.Stage.Should().Be(AskStage.Describe);
        vm.Description.Should().BeEmpty();
        vm.FramingFailed.Should().BeFalse();
    }

    // ===== The signal itself =====

    [Fact]
    public void DraftReset_WithNothingListening_ShouldNotThrow()
    {
        // Arrange — a refusal can happen before any compose screen exists (a deep link, a resumed
        // process). There is no draft to clear in that case, and it must not be an error.
        var draftReset = new DraftReset();

        // Act
        Action act = draftReset.Request;

        // Assert
        act.Should().NotThrow();
    }

    [Fact]
    public void DraftReset_ShouldReachEveryComposeScreenListening()
    {
        // Arrange — the Ask tab resolves its view model once today, but nothing in the container
        // guarantees that forever; the signal is a broadcast, not a handshake with one instance.
        var draftReset = new DraftReset();
        var store = new FakeFramingStore();
        var first = BuildComposeScreen(store, draftReset);
        var second = BuildComposeScreen(store, draftReset);
        first.Description = Disclosure;
        second.Description = Disclosure;

        // Act
        draftReset.Request();

        // Assert
        first.Description.Should().BeEmpty();
        second.Description.Should().BeEmpty();
    }
}
