using CoreChoice.Application;
using CoreChoice.Domain;
using CoreChoice.Presentation;
using FluentAssertions;
using NSubstitute;

namespace CoreChoice.App.Tests.Presentation;

public class AnswerDetailViewModelTests
{
    private static PastDecision BuildDecision(
        long id = 1, int confidence = 82, bool personalized = true, bool isRevised = false) => new(
        id,
        Dilemma.Create(["Quit my job", "Stay put"], "Eight months of savings."),
        PersonaId.From("the-long-view"),
        DecisionWeight.From(4),
        new DecisionAnalysis("Keep the job.", confidence, ["Because"],
            [
                new OptionAssessment("Quit my job", ["Growth"], ["No income"]),
                new OptionAssessment("Stay put", ["Stability"], ["Slower"]),
            ],
            "Your openness will make leaping look like adventure.", personalized,
            LimitsNote: string.Empty, RelationshipContext: RelationshipContext.None, HarmDirection: HarmDirection.Unclear, OpenQuestions: []),
        new DateTimeOffset(2026, 9, 3, 14, 30, 0, TimeSpan.Zero),
        isRevised);

    private static IDecisionHistory StubHistory(PastDecision? decision)
    {
        var history = Substitute.For<IDecisionHistory>();
        history.FindAsync(Arg.Any<long>(), Arg.Any<CancellationToken>()).Returns(decision);
        return history;
    }

    [Fact]
    public void FormatAskedAt_AKnownUtcInstant_ShouldRenderThePersonsLocalTimeNotTheUtcTime()
    {
        // Arrange — AskedAt is stored as DateTimeOffset.UtcNow, so 14:30 UTC must render as
        // 4:30 PM in a +02:00 zone (CEST), not the raw UTC clock time. Explicit TimeZoneInfo, not
        // TimeZoneInfo.Local, so this cannot pass trivially on a test runner that already sits in
        // UTC — see TestTimeZones' own doc.
        var utcInstant = new DateTimeOffset(2026, 9, 3, 14, 30, 0, TimeSpan.Zero);

        // Act
        var display = AnswerDetailViewModel.FormatAskedAt(utcInstant, TestTimeZones.Cest);

        // Assert
        display.Should().Be("Sep 3, 2026 at 4:30 PM");
        display.Should().NotBe("Sep 3, 2026 at 2:30 PM", "that is the UTC clock time, the exact bug being fixed");
    }

    [Fact]
    public async Task LoadAsync_WhenFound_ShouldExposeEveryPartOfTheAnswer()
    {
        // Arrange
        var decision = BuildDecision();
        var vm = new AnswerDetailViewModel(StubHistory(decision));

        // Act
        await vm.LoadAsync(1);

        // Assert
        vm.HasDecision.Should().BeTrue();
        vm.NotFound.Should().BeFalse();
        vm.Analysis.Should().Be(decision.Analysis);
        vm.Verdict.Should().Be("Clear direction");
        vm.Verdict.Any(char.IsDigit).Should().BeFalse();
        vm.IsVerdictStrong.Should().BeTrue();
        vm.PersonaDisplayName.Should().Be("The Long View");
        vm.WeightLabel.Should().Be("Quite a lot");
        vm.OptionA.Should().Be("Quit my job");
        vm.OptionB.Should().Be("Stay put");
        vm.Context.Should().Be("Eight months of savings.");
        vm.HasContext.Should().BeTrue();
        vm.IsRevised.Should().BeFalse();
    }

    [Fact]
    public async Task LoadAsync_WithARevisedDecision_ShouldExposeTheFlag()
    {
        // Arrange — reopening a revised decision from history reads the same quiet note the
        // answer screen showed right after the revision itself.
        var decision = BuildDecision(isRevised: true);
        var vm = new AnswerDetailViewModel(StubHistory(decision));

        // Act
        await vm.LoadAsync(1);

        // Assert
        vm.IsRevised.Should().BeTrue();
    }

    [Fact]
    public async Task LoadAsync_WhenNotFound_ShouldExposeNotFoundWithoutThrowing()
    {
        // Arrange — the entry was deleted elsewhere (or the id never resolved), so the page must
        // show a plain message rather than crash on a null decision.
        var vm = new AnswerDetailViewModel(StubHistory(null));

        // Act
        await vm.LoadAsync(999);

        // Assert
        vm.HasDecision.Should().BeFalse();
        vm.NotFound.Should().BeTrue();
        vm.Analysis.Should().BeNull();
        vm.Verdict.Should().BeEmpty();
    }

    [Fact]
    public async Task Context_WhenTheDilemmaHasNone_ShouldBeEmptyNotNull()
    {
        // Arrange
        var decision = new PastDecision(
            1, Dilemma.Create(["A", "B"]), PersonaId.From("gut-check"), DecisionWeight.From(1),
            BuildDecision().Analysis, DateTimeOffset.UtcNow);
        var vm = new AnswerDetailViewModel(StubHistory(decision));

        // Act
        await vm.LoadAsync(1);

        // Assert
        vm.Context.Should().Be(string.Empty);
        vm.HasContext.Should().BeFalse();
    }

    [Fact]
    public async Task DeleteAsync_ShouldRemoveExactlyTheLoadedDecision()
    {
        // Arrange
        var decision = BuildDecision(id: 42);
        var history = StubHistory(decision);
        var vm = new AnswerDetailViewModel(history);
        await vm.LoadAsync(42);

        // Act
        await vm.DeleteAsync();

        // Assert
        await history.Received(1).DeleteAsync(42, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task DeleteAsync_WhenNothingHasBeenLoaded_ShouldDoNothing()
    {
        // Arrange
        var history = StubHistory(null);
        var vm = new AnswerDetailViewModel(history);

        // Act
        await vm.DeleteAsync();

        // Assert
        await history.DidNotReceiveWithAnyArgs().DeleteAsync(default, default);
    }

    private static PastDecision BuildThreeOptionDecision() => new(
        3,
        Dilemma.Create(["Quit my job", "Stay put", "Go part-time"], "Eight months of savings."),
        PersonaId.From("the-long-view"),
        DecisionWeight.From(4),
        new DecisionAnalysis("Go part-time.", 70, ["Because"],
            [
                new OptionAssessment("Quit my job", ["Growth"], ["No income"]),
                new OptionAssessment("Stay put", ["Stability"], ["Slower"]),
                new OptionAssessment("Go part-time", ["Some income"], ["Split focus"]),
            ],
            string.Empty, false, LimitsNote: string.Empty, RelationshipContext: RelationshipContext.None, HarmDirection: HarmDirection.Unclear, OpenQuestions: []),
        new DateTimeOffset(2026, 9, 3, 14, 30, 0, TimeSpan.Zero));

    [Fact]
    public async Task LoadAsync_WithAThreeOptionAnalysis_ShouldExposeAllThreeAssessments()
    {
        // Arrange — the fixed OptionA/OptionB pair alone would silently drop the third
        // assessment; a three-option analysis must survive display intact.
        var decision = BuildThreeOptionDecision();
        var vm = new AnswerDetailViewModel(StubHistory(decision));

        // Act
        await vm.LoadAsync(3);

        // Assert
        vm.Analysis!.Options.Should().HaveCount(3);
        vm.Analysis.Options.Select(o => o.Option).Should()
            .Equal("Quit my job", "Stay put", "Go part-time");
    }

    [Fact]
    public async Task LoadAsync_WithAThreeOptionAnalysis_ShouldSummariseAllThreeOptions()
    {
        // Arrange
        var decision = BuildThreeOptionDecision();
        var vm = new AnswerDetailViewModel(StubHistory(decision));

        // Act
        await vm.LoadAsync(3);

        // Assert
        vm.OptionsSummary.Should().Be("Quit my job vs Stay put vs Go part-time");
    }
}
