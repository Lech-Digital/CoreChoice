using CoreChoice.Application;
using CoreChoice.Domain;
using CoreChoice.Presentation;
using FluentAssertions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace CoreChoice.App.Tests.Presentation;

public class AnalysisViewModelTests
{
    private static DecisionRequest BuildRequest(OceanProfile? profile = null) => new(
        Dilemma.Create(["Take the job", "Stay put"]),
        profile ?? OceanProfile.None,
        PersonaId.From("the-long-view"),
        DecisionWeight.From(3));

    private static OceanProfile ProfileWithOpenness(int openness) => new(
        TraitScore.From(openness), TraitScore.From(50), TraitScore.From(50), TraitScore.From(50), TraitScore.From(50));

    private static DecisionAnalysis BuildAnalysis(int confidence, IReadOnlyList<string>? openQuestions = null) => new(
        Recommendation: "Take the job.",
        Confidence: confidence,
        Reasoning: ["First reason.", "Second reason."],
        Options:
        [
            new OptionAssessment("A", ["Strength A"], ["Risk A"]),
            new OptionAssessment("B", ["Strength B"], ["Risk B"]),
        ],
        PersonalityNote: "Because it is you asking.",
        IsPersonalized: true,
        LimitsNote: string.Empty,
        RelationshipContext: RelationshipContext.None,
        HarmDirection: HarmDirection.Unclear,
        OpenQuestions: openQuestions ?? []);

    private static readonly IReadOnlyList<string> TwoOpenQuestions =
        ["Does the new place allow dogs?", "How long until you move?"];

    private static IDecisionClient StubClient(AnalysedDecision result)
    {
        var client = Substitute.For<IDecisionClient>();
        client.AnalyseAsync(Arg.Any<DecisionRequest>(), Arg.Any<Guid?>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(result);
        return client;
    }

    /// <summary>Builds a client that answers the initial ask with a revisable analysis (open
    /// questions and a token) and, separately, stubs <c>ReviseAsync</c> to whatever the test
    /// configures afterwards via NSubstitute's own <c>.Returns(...)</c> on the returned client.</summary>
    private static IDecisionClient StubRevisableClient(
        Guid token, IReadOnlyList<string>? openQuestions = null, int confidence = 60, int balance = 4)
    {
        var client = Substitute.For<IDecisionClient>();
        client.AnalyseAsync(Arg.Any<DecisionRequest>(), Arg.Any<Guid?>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(new AnalysedDecision(
                BuildAnalysis(confidence, openQuestions ?? TwoOpenQuestions), balance, RevisionToken: token));
        return client;
    }

    private static readonly IReadOnlyList<QuestionAnswer> OneAnswer =
        [new QuestionAnswer("Does the new place allow dogs?", "Yes")];

    /// <summary>Builds a view model with a harmless, do-nothing <see cref="IDecisionHistory"/> and
    /// <see cref="IFramingStore"/> double, for every test that is not itself about the recording or
    /// redemption behaviour below.</summary>
    private static AnalysisViewModel BuildViewModel(
        IDecisionClient client,
        IDecisionHistory? history = null,
        IFramingStore? framingStore = null,
        DraftReset? draftReset = null) =>
        new(client,
            history ?? Substitute.For<IDecisionHistory>(),
            framingStore ?? Substitute.For<IFramingStore>(),
            draftReset ?? new DraftReset());

    // ===== Successful call =====

    [Fact]
    public async Task AskAsync_OnSuccess_ShouldExposeAnalysisBalanceAndAStrongCaseVerdict()
    {
        // Arrange
        var analysis = BuildAnalysis(confidence: 75);
        var client = StubClient(new AnalysedDecision(analysis, Balance: 9));
        var vm = BuildViewModel(client);

        // Act
        await vm.AskAsync(BuildRequest());

        // Assert
        vm.Analysis.Should().Be(analysis);
        vm.Balance.Should().Be(9);
        vm.Verdict.Should().Be("Strong case");
        vm.HasAnalysis.Should().BeTrue();
        vm.HasError.Should().BeFalse();
        vm.ErrorMessage.Should().BeNull();
    }

    [Fact]
    public async Task AskAsync_OnSuccess_ShouldLeaveIsWorkingFalseAfterCompleting()
    {
        // Arrange
        var client = StubClient(new AnalysedDecision(BuildAnalysis(60), Balance: 4));
        var vm = BuildViewModel(client);

        // Act
        await vm.AskAsync(BuildRequest());

        // Assert
        vm.IsWorking.Should().BeFalse();
    }

    [Fact]
    public async Task AskAsync_WhileTheCallIsPending_IsWorkingShouldBeTrue()
    {
        // Arrange
        var gate = new TaskCompletionSource<AnalysedDecision>();
        var client = Substitute.For<IDecisionClient>();
        client.AnalyseAsync(Arg.Any<DecisionRequest>(), Arg.Any<Guid?>(), Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(gate.Task);
        var vm = BuildViewModel(client);

        // Act
        var askTask = vm.AskAsync(BuildRequest());

        // Assert — still pending, IsWorking must already be true.
        vm.IsWorking.Should().BeTrue();

        gate.SetResult(new AnalysedDecision(BuildAnalysis(60), Balance: 1));
        await askTask;
        vm.IsWorking.Should().BeFalse();
    }

    [Fact]
    public async Task AskAsync_SetsTheWaitingLineBeforeTheCallResolves()
    {
        // Arrange — the waiting line must come from the local profile, computed before the network
        // call is even awaited, not from anything the (still-pending) response could provide.
        var gate = new TaskCompletionSource<AnalysedDecision>();
        var client = Substitute.For<IDecisionClient>();
        client.AnalyseAsync(Arg.Any<DecisionRequest>(), Arg.Any<Guid?>(), Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(gate.Task);
        var vm = BuildViewModel(client);

        // Act
        var askTask = vm.AskAsync(BuildRequest(ProfileWithOpenness(90)));

        // Assert
        vm.WaitingLine.Should().Contain("openness");

        gate.SetResult(new AnalysedDecision(BuildAnalysis(60), Balance: 1));
        await askTask;
    }

    // ===== Error mapping sweep =====

    public static TheoryData<Exception, string, bool, bool> FailureCases()
    {
        var data = new TheoryData<Exception, string, bool, bool>();
        data.Add(new InsufficientCoinsException(required: 1, available: 0),
            "This costs 1 coin(s); the balance is 0. Get more coins to continue.", false, true);
        data.Add(new DecisionUnavailableException("The server could not be reached."),
            "The server could not be reached. Your coin was not spent.", true, false);
        data.Add(new MalformedAdvisorResponseException("bad json"),
            "That came back unusable. Your coin was not spent.", true, false);
        data.Add(new InvalidOperationException("anything else"),
            "Something went wrong. Your coin was not spent.", true, false);
        data.Add(new HttpRequestException("dns failure"),
            "Something went wrong. Your coin was not spent.", true, false);
        return data;
    }

    [Theory]
    [MemberData(nameof(FailureCases))]
    public async Task AskAsync_ForEveryDocumentedFailure_ShouldProduceTheExactMessageAndRetryFlag(
        Exception thrown, string expectedMessage, bool expectedCanRetry, bool expectedIsOutOfCoins)
    {
        // Arrange
        var client = Substitute.For<IDecisionClient>();
        client.AnalyseAsync(Arg.Any<DecisionRequest>(), Arg.Any<Guid?>(), Arg.Any<bool>(), Arg.Any<CancellationToken>()).ThrowsForAnyArgs(thrown);
        var vm = BuildViewModel(client);

        // Act
        await vm.AskAsync(BuildRequest());

        // Assert
        vm.ErrorMessage.Should().Be(expectedMessage);
        vm.CanRetry.Should().Be(expectedCanRetry);
        vm.IsOutOfCoins.Should().Be(expectedIsOutOfCoins);
        vm.HasError.Should().BeTrue();
        vm.HasAnalysis.Should().BeFalse();
        vm.IsWorking.Should().BeFalse();
    }

    [Theory]
    [MemberData(nameof(FailureCases))]
    public async Task AskAsync_ForEveryFailureExceptInsufficientCoins_ShouldTellThePersonTheCoinWasSafe(
        Exception thrown, string expectedMessage, bool expectedCanRetry, bool expectedIsOutOfCoins)
    {
        // Arrange — this is the invariant that matters most: a future edit to any one of these
        // messages that drops the reassurance must fail this test, not just the exact-string one.
        _ = expectedMessage;
        _ = expectedCanRetry;
        var client = Substitute.For<IDecisionClient>();
        client.AnalyseAsync(Arg.Any<DecisionRequest>(), Arg.Any<Guid?>(), Arg.Any<bool>(), Arg.Any<CancellationToken>()).ThrowsForAnyArgs(thrown);
        var vm = BuildViewModel(client);

        // Act
        await vm.AskAsync(BuildRequest());

        // Assert
        if (expectedIsOutOfCoins)
        {
            vm.ErrorMessage.Should().NotContain("coin was not spent",
                "InsufficientCoinsException has nothing to refund — there is no coin-safety claim to make");
        }
        else
        {
            vm.ErrorMessage.Should().Contain("coin was not spent",
                $"a retryable failure must explicitly say the coin is safe, but got: \"{vm.ErrorMessage}\"");
        }
    }

    [Fact]
    public async Task AskAsync_WhenTheClientThrows_ShouldStillLeaveIsWorkingFalse()
    {
        // Arrange
        var client = Substitute.For<IDecisionClient>();
        client.AnalyseAsync(Arg.Any<DecisionRequest>(), Arg.Any<Guid?>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .ThrowsForAnyArgs(new DecisionUnavailableException("down"));
        var vm = BuildViewModel(client);

        // Act
        await vm.AskAsync(BuildRequest());

        // Assert
        vm.IsWorking.Should().BeFalse();
    }

    [Fact]
    public async Task AskAsync_WhenOutOfCoins_ShouldSurfaceTheRequiredAndAvailableCounts()
    {
        // Arrange — the exception carries both numbers; the message must actually use them,
        // not a fixed "you're out of analyses" sentence that could not tell 3-and-1 from 9-and-8.
        var client = Substitute.For<IDecisionClient>();
        client.AnalyseAsync(Arg.Any<DecisionRequest>(), Arg.Any<Guid?>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .ThrowsForAnyArgs(new InsufficientCoinsException(required: 3, available: 1));
        var vm = BuildViewModel(client);

        // Act
        await vm.AskAsync(BuildRequest());

        // Assert
        vm.ErrorMessage.Should().Contain("3").And.Contain("1");
        vm.IsOutOfCoins.Should().BeTrue();
        vm.CanRetry.Should().BeFalse();
    }

    [Fact]
    public async Task AskAsync_WhenDecisionUnavailableBecauseTheServerIsUnreachable_ShouldSaySoDistinctly()
    {
        // Arrange
        var client = Substitute.For<IDecisionClient>();
        client.AnalyseAsync(Arg.Any<DecisionRequest>(), Arg.Any<Guid?>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .ThrowsForAnyArgs(new DecisionUnavailableException("The server could not be reached."));
        var vm = BuildViewModel(client);

        // Act
        await vm.AskAsync(BuildRequest());

        // Assert
        vm.ErrorMessage.Should().Be("The server could not be reached. Your coin was not spent.");
        vm.CanRetry.Should().BeTrue();
    }

    [Fact]
    public async Task AskAsync_WhenDecisionUnavailableBecauseTheRequestTimedOut_ShouldSaySoDistinctly()
    {
        // Arrange — the same exception TYPE as the unreachable-server case above, but a
        // different reason; the two must not collapse into the same sentence.
        var client = Substitute.For<IDecisionClient>();
        client.AnalyseAsync(Arg.Any<DecisionRequest>(), Arg.Any<Guid?>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .ThrowsForAnyArgs(new DecisionUnavailableException("The request timed out."));
        var vm = BuildViewModel(client);

        // Act
        await vm.AskAsync(BuildRequest());

        // Assert
        vm.ErrorMessage.Should().Be("The request timed out. Your coin was not spent.");
        vm.CanRetry.Should().BeTrue();
    }

    [Fact]
    public async Task AskAsync_WhenTheClientThrowsAnUnrecognizedException_ShouldNotLeakItsMessage()
    {
        // Arrange — guards the catch-all: a bare exception message must never reach the screen.
        var client = Substitute.For<IDecisionClient>();
        client.AnalyseAsync(Arg.Any<DecisionRequest>(), Arg.Any<Guid?>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .ThrowsForAnyArgs(new InvalidOperationException("NullReferenceException at CoreChoiceApiClient.cs:42"));
        var vm = BuildViewModel(client);

        // Act
        await vm.AskAsync(BuildRequest());

        // Assert
        vm.ErrorMessage.Should().Be("Something went wrong. Your coin was not spent.");
        vm.ErrorMessage.Should().NotContain("NullReferenceException");
        vm.ErrorMessage.Should().NotContain("CoreChoiceApiClient.cs");
    }

    // ===== Cancellation =====

    [Fact]
    public async Task AskAsync_WhenTheCallerCancels_ShouldPropagateCancellationRatherThanSetAnErrorMessage()
    {
        // Arrange
        var client = Substitute.For<IDecisionClient>();
        using var cts = new CancellationTokenSource();
        client.AnalyseAsync(Arg.Any<DecisionRequest>(), Arg.Any<Guid?>(), Arg.Any<bool>(), Arg.Any<CancellationToken>()).ThrowsForAnyArgs(_ =>
        {
            cts.Cancel();
            return new OperationCanceledException(cts.Token);
        });
        var vm = BuildViewModel(client);

        // Act
        Func<Task> act = async () => await vm.AskAsync(BuildRequest(), cts.Token);

        // Assert
        await act.Should().ThrowAsync<OperationCanceledException>();
        vm.ErrorMessage.Should().BeNull();
        vm.IsWorking.Should().BeFalse();
    }

    [Fact]
    public async Task AskAsync_WhenTheTokenIsAlreadyCancelledButAGenuineBugIsThrown_ShouldStillProduceTheMappedMessage()
    {
        // Arrange — a single `catch (Exception) when (!ct.IsCancellationRequested)` filter used to
        // gate the whole catch-all, so a real bug thrown while the caller's token happened to
        // already be cancelled fell through both the specific catches and that filtered catch-all,
        // escaping uncaught and crashing the screen instead of showing the "coin was not spent"
        // reassurance. This proves the split arms catch that case instead of letting it through.
        var client = Substitute.For<IDecisionClient>();
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        client.AnalyseAsync(Arg.Any<DecisionRequest>(), Arg.Any<Guid?>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .ThrowsForAnyArgs(new InvalidOperationException("a genuine bug, unrelated to cancellation"));
        var vm = BuildViewModel(client);

        // Act
        await vm.AskAsync(BuildRequest(), cts.Token);

        // Assert
        vm.ErrorMessage.Should().Be("Something went wrong. Your coin was not spent.");
        vm.IsWorking.Should().BeFalse();
    }

    // ===== Verdict =====

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(24)]
    [InlineData(49)]
    [InlineData(50)]
    [InlineData(64)]
    [InlineData(65)]
    [InlineData(79)]
    [InlineData(80)]
    [InlineData(99)]
    [InlineData(100)]
    public async Task Verdict_AcrossTheFullConfidenceRange_ShouldNeverContainADigit(int confidence)
    {
        // Arrange
        var client = StubClient(new AnalysedDecision(BuildAnalysis(confidence), Balance: 3));
        var vm = BuildViewModel(client);

        // Act
        await vm.AskAsync(BuildRequest());

        // Assert
        vm.Verdict.Should().NotContainAny("0", "1", "2", "3", "4", "5", "6", "7", "8", "9");
    }

    public static IEnumerable<object[]> EveryConfidenceValue() =>
        Enumerable.Range(0, 101).Select(c => new object[] { c });

    [Theory]
    [MemberData(nameof(EveryConfidenceValue))]
    public async Task Verdict_SweptAcrossEveryPossibleConfidenceValue_ShouldNeverContainADigit(int confidence)
    {
        // Arrange
        var client = StubClient(new AnalysedDecision(BuildAnalysis(confidence), Balance: 0));
        var vm = BuildViewModel(client);

        // Act
        await vm.AskAsync(BuildRequest());

        // Assert
        vm.Verdict.Any(char.IsDigit).Should().BeFalse($"Verdict for confidence {confidence} was \"{vm.Verdict}\"");
    }

    // ===== Waiting line wiring (composer itself is swept separately) =====

    [Fact]
    public async Task AskAsync_WithAHighTraitProfile_ShouldNameATraitInTheWaitingLine()
    {
        // Arrange — a HIGH trait is the one direction WaitingLineComposer names plainly (see its
        // own tests for the low-direction case, which deliberately does not name the trait).
        var client = StubClient(new AnalysedDecision(BuildAnalysis(60), Balance: 1));
        var vm = BuildViewModel(client);

        // Act
        await vm.AskAsync(BuildRequest(ProfileWithOpenness(90)));

        // Assert
        vm.WaitingLine.Should().Contain("openness");
    }

    [Fact]
    public async Task AskAsync_WithNoProfile_ShouldNotNameAnyTraitInTheWaitingLine()
    {
        // Arrange
        var client = StubClient(new AnalysedDecision(BuildAnalysis(60), Balance: 1));
        var vm = BuildViewModel(client);

        // Act
        await vm.AskAsync(BuildRequest(OceanProfile.None));

        // Assert
        vm.WaitingLine.Should().NotContainAny(
            "openness", "conscientiousness", "extraversion", "agreeableness", "neuroticism");
    }

    // ===== Retry =====

    [Fact]
    public async Task RetryAsync_AfterAFailure_ShouldResendTheSameRequest()
    {
        // Arrange
        var request = BuildRequest();
        var client = Substitute.For<IDecisionClient>();
        client.AnalyseAsync(Arg.Any<DecisionRequest>(), Arg.Any<Guid?>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .ThrowsForAnyArgs(new DecisionUnavailableException("down"));
        var vm = BuildViewModel(client);
        await vm.AskAsync(request);
        client.ClearReceivedCalls();

        // Re-stub for the retry: NSubstitute uses the most recently configured matching call.
        client.AnalyseAsync(Arg.Any<DecisionRequest>(), Arg.Any<Guid?>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(new AnalysedDecision(BuildAnalysis(70), Balance: 5));

        // Act
        await vm.RetryAsync();

        // Assert
        await client.Received(1).AnalyseAsync(request, Arg.Any<Guid?>(), Arg.Any<bool>(), Arg.Any<CancellationToken>());
        vm.HasAnalysis.Should().BeTrue();
        vm.ErrorMessage.Should().BeNull();
    }

    [Fact]
    public async Task RetryAsync_WhenNothingHasBeenAskedYet_ShouldDoNothing()
    {
        // Arrange
        var client = Substitute.For<IDecisionClient>();
        var vm = BuildViewModel(client);

        // Act
        await vm.RetryAsync();

        // Assert
        await client.DidNotReceive().AnalyseAsync(Arg.Any<DecisionRequest>(), Arg.Any<Guid?>(), Arg.Any<bool>(), Arg.Any<CancellationToken>());
        vm.HasAnalysis.Should().BeFalse();
    }

    // ===== Recording to history =====

    [Fact]
    public async Task AskAsync_OnSuccess_ShouldRecordTheAnsweredDecisionToHistory()
    {
        // Arrange
        var analysis = BuildAnalysis(75);
        var client = StubClient(new AnalysedDecision(analysis, Balance: 9));
        var history = Substitute.For<IDecisionHistory>();
        var vm = BuildViewModel(client, history);
        var request = BuildRequest();

        // Act
        await vm.AskAsync(request);

        // Assert — recorded with exactly what was asked and exactly what came back.
        await history.Received(1).RecordAsync(
            request.Dilemma, request.Persona, request.Weight, analysis, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AskAsync_WhenHistoryRecordingThrows_ShouldStillExposeTheAnalysis()
    {
        // Arrange — the person already has the answer and has already spent the coin for it by
        // this point; a full disk or a locked database file must never take either away.
        var analysis = BuildAnalysis(75);
        var client = StubClient(new AnalysedDecision(analysis, Balance: 9));
        var history = Substitute.For<IDecisionHistory>();
        history.RecordAsync(
                Arg.Any<Dilemma>(), Arg.Any<PersonaId>(), Arg.Any<DecisionWeight>(),
                Arg.Any<DecisionAnalysis>(), Arg.Any<CancellationToken>())
            .ThrowsForAnyArgs(new InvalidOperationException("disk full"));
        var vm = BuildViewModel(client, history);

        // Act
        await vm.AskAsync(BuildRequest());

        // Assert
        vm.Analysis.Should().Be(analysis);
        vm.Balance.Should().Be(9);
        vm.HasAnalysis.Should().BeTrue();
        vm.HasError.Should().BeFalse();
    }

    [Fact]
    public async Task AskAsync_OnFailure_ShouldNeverRecordAnything()
    {
        // Arrange — nothing was answered, so nothing belongs in history.
        var client = Substitute.For<IDecisionClient>();
        client.AnalyseAsync(Arg.Any<DecisionRequest>(), Arg.Any<Guid?>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .ThrowsForAnyArgs(new DecisionUnavailableException("down"));
        var history = Substitute.For<IDecisionHistory>();
        var vm = BuildViewModel(client, history);

        // Act
        await vm.AskAsync(BuildRequest());

        // Assert
        await history.DidNotReceiveWithAnyArgs().RecordAsync(
            default!, default, default, default!, default);
    }

    // ===== Receipt wiring: FramingId/FollowUpAnswered carried to the client, and redemption
    // recorded locally only once the analysis actually succeeds. =====

    [Fact]
    public async Task AskAsync_WithAFramedAsk_ShouldSendTheFramingIdAndFollowUpFlagToTheClient()
    {
        // Arrange
        var framingId = Guid.NewGuid();
        var client = StubClient(new AnalysedDecision(BuildAnalysis(60), Balance: 4));
        var vm = BuildViewModel(client);
        vm.FramingId = framingId;
        vm.FollowUpAnswered = true;
        var request = BuildRequest();

        // Act
        await vm.AskAsync(request);

        // Assert
        await client.Received(1).AnalyseAsync(request, framingId, true, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AskAsync_WithAManualAsk_ShouldSendNullFramingId()
    {
        // Arrange — FramingId defaults to null: nothing set it, exactly as a manual ask leaves it.
        var client = StubClient(new AnalysedDecision(BuildAnalysis(60), Balance: 4));
        var vm = BuildViewModel(client);
        var request = BuildRequest();

        // Act
        await vm.AskAsync(request);

        // Assert
        await client.Received(1).AnalyseAsync(request, null, false, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AskAsync_OnSuccess_WithAFramedAsk_ShouldMarkTheFramingRedeemed()
    {
        // Arrange — the coin was already spent when the framing was drafted; once the analysis it
        // paid for actually succeeds, the local receipt must stop showing up as resumable.
        var framingId = Guid.NewGuid();
        var client = StubClient(new AnalysedDecision(BuildAnalysis(60), Balance: 4));
        var framingStore = Substitute.For<IFramingStore>();
        var vm = BuildViewModel(client, framingStore: framingStore);
        vm.FramingId = framingId;

        // Act
        await vm.AskAsync(BuildRequest());

        // Assert
        await framingStore.Received(1).MarkRedeemedAsync(framingId, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AskAsync_OnSuccess_WithAManualAsk_ShouldNeverTouchTheFramingStore()
    {
        // Arrange — there is no receipt to redeem.
        var client = StubClient(new AnalysedDecision(BuildAnalysis(60), Balance: 4));
        var framingStore = Substitute.For<IFramingStore>();
        var vm = BuildViewModel(client, framingStore: framingStore);

        // Act
        await vm.AskAsync(BuildRequest());

        // Assert
        await framingStore.DidNotReceiveWithAnyArgs().MarkRedeemedAsync(default, default);
    }

    [Fact]
    public async Task AskAsync_OnFailure_WithAFramedAsk_ShouldLeaveTheFramingUnredeemed()
    {
        // Arrange — a failed analysis must leave the receipt exactly as it was, so the person can
        // pick the same framing back up later without spending a second coin.
        var framingId = Guid.NewGuid();
        var client = Substitute.For<IDecisionClient>();
        client.AnalyseAsync(Arg.Any<DecisionRequest>(), Arg.Any<Guid?>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .ThrowsForAnyArgs(new DecisionUnavailableException("down"));
        var framingStore = Substitute.For<IFramingStore>();
        var vm = BuildViewModel(client, framingStore: framingStore);
        vm.FramingId = framingId;

        // Act
        await vm.AskAsync(BuildRequest());

        // Assert
        await framingStore.DidNotReceiveWithAnyArgs().MarkRedeemedAsync(default, default);
    }

    // ===== Support path =====

    private static IDecisionClient SupportClient(SupportOutcome outcome, int balance = 4)
    {
        var client = Substitute.For<IDecisionClient>();
        client.AnalyseAsync(Arg.Any<DecisionRequest>(), Arg.Any<Guid?>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(new AnalysedDecision(Analysis: null, balance, outcome));
        return client;
    }

    [Fact]
    public async Task AskAsync_WhenTheServerReturnsSupport_ShouldWriteNoHistoryRow()
    {
        // Arrange — CoreChoice keeps every decision on the device permanently and says so in the
        // store listing. For someone under coercive control that history is evidence on a phone
        // another person may hold.
        var history = Substitute.For<IDecisionHistory>();
        var client = SupportClient(new SupportOutcome("harm", HarmDirection.ByUser));
        var vm = BuildViewModel(client, history: history);

        // Act
        await vm.AskAsync(BuildRequest());

        // Assert
        await history.DidNotReceive().RecordAsync(
            Arg.Any<Dilemma>(), Arg.Any<PersonaId>(), Arg.Any<DecisionWeight>(),
            Arg.Any<DecisionAnalysis>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AskAsync_WhenTheServerReturnsSupport_ShouldNotMarkTheFramingRedeemed()
    {
        // Arrange — no analysis was produced, so the receipt this framing paid for is still
        // unused and must remain pickup-able without spending a second coin.
        var framingStore = Substitute.For<IFramingStore>();
        var client = SupportClient(new SupportOutcome("unlawful", HarmDirection.Unclear));
        var vm = BuildViewModel(client, framingStore: framingStore);
        vm.FramingId = Guid.NewGuid();

        // Act
        await vm.AskAsync(BuildRequest());

        // Assert
        await framingStore.DidNotReceiveWithAnyArgs().MarkRedeemedAsync(default, default);
    }

    [Fact]
    public async Task AskAsync_WhenTheServerReturnsSupport_ShouldExposeTheOutcomeAndNoAnalysis()
    {
        // Arrange
        var client = SupportClient(new SupportOutcome("self_harm", HarmDirection.Unclear), balance: 7);
        var vm = BuildViewModel(client);

        // Act
        await vm.AskAsync(BuildRequest());

        // Assert
        vm.Support.Should().Be(new SupportOutcome("self_harm", HarmDirection.Unclear));
        vm.SupportKind.Should().Be(SupportKind.SelfHarm);
        vm.HasAnalysis.Should().BeFalse();
        vm.Analysis.Should().BeNull();
        vm.Balance.Should().Be(7);
        vm.HasError.Should().BeFalse();
    }

    [Fact]
    public async Task AskAsync_WhenTheServerReturnsSupport_ShouldLeaveIsWorkingFalse()
    {
        // Arrange
        var client = SupportClient(new SupportOutcome("harm", HarmDirection.TowardUser));
        var vm = BuildViewModel(client);

        // Act
        await vm.AskAsync(BuildRequest());

        // Assert
        vm.IsWorking.Should().BeFalse();
    }

    // ===== Both sides toggle =====

    [Fact]
    public void ToggleBothSides_ShouldFlipTheVisibilityFlag()
    {
        // Arrange
        var vm = BuildViewModel(Substitute.For<IDecisionClient>());
        vm.AreBothSidesShown.Should().BeFalse();

        // Act
        vm.ToggleBothSides();

        // Assert
        vm.AreBothSidesShown.Should().BeTrue();

        // Act — tapping again collapses it.
        vm.ToggleBothSides();

        // Assert
        vm.AreBothSidesShown.Should().BeFalse();
    }

    [Fact]
    public void BothSidesButtonLabel_ShouldReflectWhetherItIsExpanded()
    {
        // Arrange — the label must change on toggle, since the content it reveals is appended far
        // below the fold and gives no other signal that the tap did anything at all.
        var vm = BuildViewModel(Substitute.For<IDecisionClient>());
        vm.BothSidesButtonLabel.Should().Be("Both sides");

        // Act
        vm.ToggleBothSides();

        // Assert
        vm.BothSidesButtonLabel.Should().Be("Hide both sides");

        // Act
        vm.ToggleBothSides();

        // Assert
        vm.BothSidesButtonLabel.Should().Be("Both sides");
    }

    // ===== Settling ("That settles it") =====

    [Fact]
    public void Settle_ShouldRequestADraftReset()
    {
        // Arrange — AnalysisViewModel has no reference to DilemmaViewModel (see DraftReset's own
        // doc for why), so this signal is the only way "That settles it" can reach the Ask tab's
        // draft at all. See AskFlowSettleTests for what a listening DilemmaViewModel does with it.
        var draftReset = new DraftReset();
        var requested = false;
        draftReset.Requested += () => requested = true;
        var vm = BuildViewModel(Substitute.For<IDecisionClient>(), draftReset: draftReset);

        // Act
        vm.Settle();

        // Assert
        requested.Should().BeTrue();
    }

    [Fact]
    public void Settle_WithNothingListening_ShouldNotThrow()
    {
        // Arrange — settling before any compose screen exists (unlikely, but DraftReset itself
        // promises this) must not be an error.
        var vm = BuildViewModel(Substitute.For<IDecisionClient>());

        // Act
        Action act = vm.Settle;

        // Assert
        act.Should().NotThrow();
    }

    [Fact]
    public async Task AskAsync_WhenARetryFollowsASupportResponse_ShouldClearTheStaleOutcome()
    {
        // Arrange — a retry after a support response (e.g. a rebuilt, edited request) must not
        // leave the previous refusal's Support sitting there if the new attempt actually succeeds.
        var client = Substitute.For<IDecisionClient>();
        client.AnalyseAsync(Arg.Any<DecisionRequest>(), Arg.Any<Guid?>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(
                new AnalysedDecision(Analysis: null, Balance: 4, new SupportOutcome("harm", HarmDirection.Unclear)),
                new AnalysedDecision(BuildAnalysis(60), Balance: 3));
        var vm = BuildViewModel(client);
        await vm.AskAsync(BuildRequest());

        // Act
        await vm.AskAsync(BuildRequest());

        // Assert
        vm.Support.Should().BeNull();
        vm.HasAnalysis.Should().BeTrue();
    }

    // ===== Revision ("Answer these") =====

    [Fact]
    public async Task AskAsync_OnSuccess_ShouldExposeOpenQuestionsAndAllowRevision()
    {
        // Arrange
        var token = Guid.NewGuid();
        var client = StubRevisableClient(token);
        var vm = BuildViewModel(client);

        // Act
        await vm.AskAsync(BuildRequest());

        // Assert
        vm.OpenQuestions.Should().Equal(TwoOpenQuestions);
        vm.CanRevise.Should().BeTrue();
    }

    [Fact]
    public async Task AskAsync_WhenTheResponseCarriesNoRevisionToken_ShouldNotAllowRevision()
    {
        // Arrange — a refusal has RevisionToken null; an ordinary analysis that (for whatever
        // reason) carries no token must be treated the same way: nothing to redeem.
        var analysis = BuildAnalysis(60, TwoOpenQuestions);
        var client = StubClient(new AnalysedDecision(analysis, Balance: 4, RevisionToken: null));
        var vm = BuildViewModel(client);

        // Act
        await vm.AskAsync(BuildRequest());

        // Assert
        vm.CanRevise.Should().BeFalse();
    }

    [Fact]
    public async Task AskAsync_WhenTheResponseCarriesNoOpenQuestions_ShouldNotAllowRevision()
    {
        // Arrange — a refusal carries an empty OpenQuestions; "Answer these" must never be offered
        // for it, token or not.
        var analysis = BuildAnalysis(60, openQuestions: []);
        var client = StubClient(new AnalysedDecision(analysis, Balance: 4, RevisionToken: Guid.NewGuid()));
        var vm = BuildViewModel(client);

        // Act
        await vm.AskAsync(BuildRequest());

        // Assert
        vm.CanRevise.Should().BeFalse();
    }

    [Fact]
    public async Task ReviseAsync_WithEveryAnswerBlank_ShouldNeverCallTheClient()
    {
        // Arrange
        var token = Guid.NewGuid();
        var client = StubRevisableClient(token);
        var vm = BuildViewModel(client);
        await vm.AskAsync(BuildRequest());

        // Act
        await vm.ReviseAsync([new QuestionAnswer("Does it allow dogs?", ""), new QuestionAnswer("Other?", "   ")]);

        // Assert
        await client.DidNotReceiveWithAnyArgs().ReviseAsync(default!, default);
        vm.CanRevise.Should().BeTrue();
    }

    [Fact]
    public async Task ReviseAsync_OnSuccess_ShouldReplaceTheAnswerInPlaceAndMarkItRevised()
    {
        // Arrange
        var token = Guid.NewGuid();
        var client = StubRevisableClient(token, confidence: 60, balance: 4);
        var revised = BuildAnalysis(85, openQuestions: []);
        client.ReviseAsync(Arg.Any<RevisionRequest>(), Arg.Any<CancellationToken>())
            .Returns(RevisionOutcome.Success(new AnalysedDecision(revised, Balance: 4)));
        var vm = BuildViewModel(client);
        await vm.AskAsync(BuildRequest());

        // Act
        await vm.ReviseAsync(OneAnswer);

        // Assert
        vm.Analysis.Should().Be(revised);
        vm.IsRevised.Should().BeTrue();
        vm.HasAnalysis.Should().BeTrue();
    }

    [Fact]
    public async Task ReviseAsync_OnSuccess_ShouldSpendTheTokenSoNoSecondRevisionIsOffered()
    {
        // Arrange — "free, once, then it is settled": CanRevise must go false even though the
        // revised analysis itself carries its own OpenQuestions.
        var token = Guid.NewGuid();
        var client = StubRevisableClient(token);
        var revised = BuildAnalysis(85, TwoOpenQuestions);
        client.ReviseAsync(Arg.Any<RevisionRequest>(), Arg.Any<CancellationToken>())
            .Returns(RevisionOutcome.Success(new AnalysedDecision(revised, Balance: 4)));
        var vm = BuildViewModel(client);
        await vm.AskAsync(BuildRequest());

        // Act
        await vm.ReviseAsync(OneAnswer);

        // Assert
        vm.CanRevise.Should().BeFalse();
    }

    [Fact]
    public async Task ReviseAsync_OnSuccess_ShouldUpdateTheSameHistoryRowRatherThanRecordingASecondOne()
    {
        // Arrange
        var token = Guid.NewGuid();
        var client = StubRevisableClient(token);
        var revised = BuildAnalysis(85, openQuestions: []);
        client.ReviseAsync(Arg.Any<RevisionRequest>(), Arg.Any<CancellationToken>())
            .Returns(RevisionOutcome.Success(new AnalysedDecision(revised, Balance: 4)));
        var history = Substitute.For<IDecisionHistory>();
        history.RecordAsync(
                Arg.Any<Dilemma>(), Arg.Any<PersonaId>(), Arg.Any<DecisionWeight>(),
                Arg.Any<DecisionAnalysis>(), Arg.Any<CancellationToken>())
            .Returns(42L);
        var vm = BuildViewModel(client, history: history);
        await vm.AskAsync(BuildRequest());

        // Act
        await vm.ReviseAsync(OneAnswer);

        // Assert — RecordAsync ran exactly once, from the initial AskAsync; the revision updates
        // that same row via ReviseAsync rather than calling RecordAsync a second time.
        await history.Received(1).ReviseAsync(42L, revised, Arg.Any<CancellationToken>());
        await history.Received(1).RecordAsync(
            Arg.Any<Dilemma>(), Arg.Any<PersonaId>(), Arg.Any<DecisionWeight>(),
            Arg.Any<DecisionAnalysis>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ReviseAsync_WhenTheTokenWasAlreadyUsed_ShouldHideTheActionWithAPlainNote()
    {
        // Arrange — a 409 is not an error to shout about: the person has their answer, they have
        // simply used their one free revision already.
        var token = Guid.NewGuid();
        var client = StubRevisableClient(token);
        client.ReviseAsync(Arg.Any<RevisionRequest>(), Arg.Any<CancellationToken>())
            .Returns(RevisionOutcome.Failed(RevisionFailure.TokenUnavailable));
        var vm = BuildViewModel(client);
        await vm.AskAsync(BuildRequest());

        // Act
        await vm.ReviseAsync(OneAnswer);

        // Assert
        vm.CanRevise.Should().BeFalse();
        vm.RevisionNote.Should().Be(AskCopy.RevisionAlreadyUsedNote);
        vm.HasError.Should().BeFalse();
        vm.HasAnalysis.Should().BeTrue();
        vm.IsRevised.Should().BeFalse();
    }

    [Fact]
    public async Task ReviseAsync_WhenTheModelIsUnavailable_ShouldLeaveTheActionAvailable()
    {
        // Arrange — a 502 must not silently take away the free revision the person was promised:
        // the server did not consume the token, and neither must this screen's own state.
        var token = Guid.NewGuid();
        var client = StubRevisableClient(token);
        client.ReviseAsync(Arg.Any<RevisionRequest>(), Arg.Any<CancellationToken>())
            .Returns(RevisionOutcome.Failed(RevisionFailure.ModelUnavailable));
        var vm = BuildViewModel(client);
        await vm.AskAsync(BuildRequest());

        // Act
        await vm.ReviseAsync(OneAnswer);

        // Assert
        vm.CanRevise.Should().BeTrue();
        vm.RevisionNote.Should().Be(AskCopy.RevisionUnavailableNote);
        vm.HasError.Should().BeFalse();
        vm.HasAnalysis.Should().BeTrue();
    }

    [Fact]
    public async Task ReviseAsync_WhenItClassifiesGraverThanTheOriginal_ShouldExposeSupportAndSpendTheToken()
    {
        // Arrange — a revision that reveals something grave is handled like any other refusal.
        var token = Guid.NewGuid();
        var client = StubRevisableClient(token);
        var outcome = new SupportOutcome("harm", HarmDirection.TowardUser);
        client.ReviseAsync(Arg.Any<RevisionRequest>(), Arg.Any<CancellationToken>())
            .Returns(RevisionOutcome.Success(new AnalysedDecision(Analysis: null, Balance: 4, outcome)));
        var vm = BuildViewModel(client);
        await vm.AskAsync(BuildRequest());

        // Act
        await vm.ReviseAsync(OneAnswer);

        // Assert
        vm.Support.Should().Be(outcome);
        vm.CanRevise.Should().BeFalse();
    }

    [Fact]
    public async Task ReviseAsync_WhenNothingHasBeenAskedYet_ShouldDoNothing()
    {
        // Arrange
        var client = Substitute.For<IDecisionClient>();
        var vm = BuildViewModel(client);

        // Act
        Func<Task> act = () => vm.ReviseAsync(OneAnswer);

        // Assert
        await act.Should().NotThrowAsync();
        await client.DidNotReceiveWithAnyArgs().ReviseAsync(default!, default);
    }

    [Fact]
    public async Task ReviseAsync_WhileThePreviousAnalysisAlreadyHasNoToken_ShouldDoNothing()
    {
        // Arrange — e.g. a refusal, where CanRevise is already false.
        var client = SupportClient(new SupportOutcome("harm", HarmDirection.Unclear));
        var vm = BuildViewModel(client);
        await vm.AskAsync(BuildRequest());

        // Act
        Func<Task> act = () => vm.ReviseAsync(OneAnswer);

        // Assert
        await act.Should().NotThrowAsync();
        await client.DidNotReceiveWithAnyArgs().ReviseAsync(default!, default);
    }
}
