using CoreChoice.Application;
using CoreChoice.Domain;
using CoreChoice.Presentation;
using CoreChoice.Services;
using FluentAssertions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace CoreChoice.App.Tests.Presentation;

/// <summary>
/// "That settles it" must end the flow cleanly: the Ask tab shows a fresh Describe screen next,
/// never the just-answered options, and the framing that paid for the settled answer stops
/// surfacing as something to resume — while a framing the person genuinely abandoned (drafted, or
/// even asked and refused/failed, but never settled) still does. Mirrors
/// <see cref="SupportRefusalTests"/>'s shape: two view models wired only by the shared
/// <see cref="DraftReset"/>, exactly as they are in the running app.
/// </summary>
public class AskFlowSettleTests
{
    private static DecisionRequest BuildRequest() => new(
        Dilemma.Create(["Take the job", "Stay put"]),
        OceanProfile.None,
        PersonaId.From("the-long-view"),
        DecisionWeight.From(3));

    private static DecisionAnalysis BuildAnalysis() => new(
        Recommendation: "Take the job.",
        Confidence: 75,
        Reasoning: ["Because"],
        Options:
        [
            new OptionAssessment("Take the job", ["Strength"], ["Risk"]),
            new OptionAssessment("Stay put", ["Strength"], ["Risk"]),
        ],
        PersonalityNote: "Because it is you asking.",
        IsPersonalized: true,
        LimitsNote: string.Empty,
        RelationshipContext: RelationshipContext.None,
        HarmDirection: HarmDirection.Unclear,
        OpenQuestions: []);

    private static IDecisionClient SucceedingClient(Guid framingId) =>
        StubClient(new AnalysedDecision(BuildAnalysis(), Balance: 4), framingId);

    private static IDecisionClient StubClient(AnalysedDecision result, Guid framingId)
    {
        var client = Substitute.For<IDecisionClient>();
        client.AnalyseAsync(Arg.Any<DecisionRequest>(), framingId, Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(result);
        return client;
    }

    private static DilemmaViewModel BuildComposeScreen(IFramingStore framingStore, DraftReset draftReset)
    {
        var catalog = Substitute.For<IPersonaCatalog>();
        catalog.GetPersonasAsync(Arg.Any<CancellationToken>()).Returns(Array.Empty<PersonaSummary>());

        return new DilemmaViewModel(
            new FakeProfileRepository(),
            Substitute.For<IVoiceDictation>(),
            catalog,
            Substitute.For<IFramingClient>(),
            framingStore,
            Substitute.For<IOnboardingStore>(),
            draftReset);
    }

    private static SavedFraming Saved(Guid id, string description) =>
        new(id, description, ["Take the job", "Stay put"], Interpersonal: false, ContextPrompt: null, DateTimeOffset.UtcNow);

    [Fact]
    public async Task Settle_ShouldReturnTheComposeScreenToAFreshDescribeStage()
    {
        // Arrange — reproduces the running app's wiring: AnalysisViewModel and DilemmaViewModel
        // share one DraftReset, exactly like SettingsPage/AppShell's DI-resolved instances.
        var framingId = Guid.NewGuid();
        var store = new FakeFramingStore().With(Saved(framingId, "should I take the job"));
        var draftReset = new DraftReset();
        var compose = BuildComposeScreen(store, draftReset);
        var answer = new AnalysisViewModel(SucceedingClient(framingId), Substitute.For<IDecisionHistory>(), store, draftReset);
        answer.FramingId = framingId;
        compose.Description = "should I take the job";
        compose.Options = new System.Collections.ObjectModel.ObservableCollection<string> { "Take the job", "Stay put" };
        compose.Stage = AskStage.Confirm;
        await answer.AskAsync(BuildRequest());

        // Act — the real trigger: tapping "That settles it".
        answer.Settle();

        // Assert — the Ask tab now shows a fresh Describe screen, not the settled question.
        compose.Stage.Should().Be(AskStage.Describe);
        compose.Description.Should().BeEmpty();
        compose.Options.Should().Equal(string.Empty, string.Empty);
        compose.FramingId.Should().BeNull();
    }

    [Fact]
    public async Task Settle_ShouldLeaveTheSettledFramingOffTheResumableList()
    {
        // Arrange
        var settledId = Guid.NewGuid();
        var store = new FakeFramingStore().With(Saved(settledId, "should I take the job"));
        var draftReset = new DraftReset();
        var compose = BuildComposeScreen(store, draftReset);
        var answer = new AnalysisViewModel(SucceedingClient(settledId), Substitute.For<IDecisionHistory>(), store, draftReset);
        answer.FramingId = settledId;

        // Act — ask (which marks the framing redeemed on success), then settle, then reload
        // exactly as the Describe screen does on every appearance.
        await answer.AskAsync(BuildRequest());
        answer.Settle();
        await compose.InitializeAsync();

        // Assert — a settled question does not resurface on Ask.
        compose.UnredeemedFramings.Should().NotContain(row => row.FramingId == settledId);
    }

    [Fact]
    public async Task Settle_ShouldLeaveAnUnrelatedAbandonedFramingResumable()
    {
        // Arrange — one framing gets asked and settled; a second, unrelated one was drafted and
        // never touched again (the genuinely-abandoned case ResumableFraming/ListUnredeemedAsync
        // exists for).
        var settledId = Guid.NewGuid();
        var abandonedId = Guid.NewGuid();
        var store = new FakeFramingStore()
            .With(Saved(settledId, "should I take the job"))
            .With(Saved(abandonedId, "should I move to Berlin"));
        var draftReset = new DraftReset();
        var compose = BuildComposeScreen(store, draftReset);
        var answer = new AnalysisViewModel(SucceedingClient(settledId), Substitute.For<IDecisionHistory>(), store, draftReset);
        answer.FramingId = settledId;

        // Act
        await answer.AskAsync(BuildRequest());
        answer.Settle();
        await compose.InitializeAsync();

        // Assert — an abandoned question still resurfaces; settling one must not sweep up others.
        compose.UnredeemedFramings.Should().ContainSingle()
            .Which.FramingId.Should().Be(abandonedId);
    }

    [Fact]
    public async Task WithNoSettling_AnAbandonedFraming_ShouldStillBeResumableAfterAnUnrelatedFailure()
    {
        // Arrange — the other half of "genuine resume must not break": a framing that was asked
        // and FAILED (not settled) must remain resumable, exactly as it did before this fix — see
        // AnalysisViewModelTests.AskAsync_OnFailure_WithAFramedAsk_ShouldLeaveTheFramingUnredeemed.
        var failedId = Guid.NewGuid();
        var store = new FakeFramingStore().With(Saved(failedId, "should I quit"));
        var draftReset = new DraftReset();
        var compose = BuildComposeScreen(store, draftReset);
        var client = Substitute.For<IDecisionClient>();
        client.AnalyseAsync(Arg.Any<DecisionRequest>(), Arg.Any<Guid?>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .ThrowsForAnyArgs(new DecisionUnavailableException("down"));
        var answer = new AnalysisViewModel(client, Substitute.For<IDecisionHistory>(), store, draftReset);
        answer.FramingId = failedId;

        // Act — a failed ask, no Settle() call at all.
        await answer.AskAsync(BuildRequest());
        await compose.InitializeAsync();

        // Assert
        compose.UnredeemedFramings.Should().Contain(row => row.FramingId == failedId);
    }
}
