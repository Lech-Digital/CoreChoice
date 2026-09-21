using CoreChoice.Application;
using CoreChoice.Domain;
using CoreChoice.Presentation;
using FluentAssertions;

namespace CoreChoice.App.Tests.Presentation;

public class PastDecisionRowTests
{
    private static PastDecision BuildDecision(int confidence, bool isRevised = false) => new(
        5,
        Dilemma.Create(["Move to Berlin", "Stay in Rotterdam"]),
        PersonaId.From("the-pragmatist"),
        DecisionWeight.From(3),
        new DecisionAnalysis("Move.", confidence, ["Because"],
            [new OptionAssessment("Move to Berlin", [], []), new OptionAssessment("Stay in Rotterdam", [], [])],
            string.Empty, false, LimitsNote: string.Empty, RelationshipContext: RelationshipContext.None, HarmDirection: HarmDirection.Unclear, OpenQuestions: []),
        new DateTimeOffset(2026, 3, 14, 9, 5, 0, TimeSpan.Zero),
        isRevised);

    [Fact]
    public void From_ShouldCarryTheIdAndBothOptions()
    {
        // Arrange & Act
        var row = PastDecisionRow.From(BuildDecision(70));

        // Assert
        row.Id.Should().Be(5);
        row.OptionA.Should().Be("Move to Berlin");
        row.OptionB.Should().Be("Stay in Rotterdam");
    }

    [Fact]
    public void From_ShouldFormatWhenItWasAskedInThePersonsLocalTime()
    {
        // Arrange — AskedAt is stored as DateTimeOffset.UtcNow (see SqliteDecisionHistory), so
        // 9:05 UTC must render as 11:05 AM in a +02:00 zone (CEST) — the bug report's own repro:
        // an answer asked at 16:45 CEST used to read back as "2:45 PM", the raw UTC clock time.
        // Explicit TimeZoneInfo, not TimeZoneInfo.Local, so this cannot pass trivially on a test
        // runner that happens to already sit in UTC — see TestTimeZones' own doc.
        var row = PastDecisionRow.From(BuildDecision(70), TestTimeZones.Cest);

        // Assert
        row.AskedAtDisplay.Should().Be("Mar 14, 2026 at 11:05 AM");
        row.AskedAtDisplay.Should().NotBe("Mar 14, 2026 at 9:05 AM", "that is the UTC clock time, the exact bug being fixed");
    }

    [Fact]
    public void From_WithoutAnExplicitTimeZone_ShouldUseTheMachinesOwnLocalTimeZone()
    {
        // Arrange & Act — the public overload every real call site uses.
        var row = PastDecisionRow.From(BuildDecision(70));

        // Assert
        row.AskedAtDisplay.Should().Be(PastDecisionRow.From(BuildDecision(70), TimeZoneInfo.Local).AskedAtDisplay);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(49)]
    [InlineData(50)]
    [InlineData(64)]
    [InlineData(65)]
    [InlineData(79)]
    [InlineData(80)]
    [InlineData(100)]
    public void From_TheVerdict_ShouldNeverContainADigit(int confidence)
    {
        // Arrange & Act
        var row = PastDecisionRow.From(BuildDecision(confidence));

        // Assert — this app's rule that a raw confidence number never reaches a screen applies to
        // a reopened past decision exactly as it does to a freshly-answered one.
        row.Verdict.Any(char.IsDigit).Should().BeFalse();
    }

    [Fact]
    public void From_WithAStrongConfidence_ShouldUseTheClearDirectionLabel()
    {
        // Arrange & Act
        var row = PastDecisionRow.From(BuildDecision(85));

        // Assert
        row.Verdict.Should().Be("Clear direction");
    }

    private static PastDecision BuildThreeOptionDecision() => new(
        9,
        Dilemma.Create(["Move to Berlin", "Stay in Rotterdam", "Try Utrecht first"]),
        PersonaId.From("the-pragmatist"),
        DecisionWeight.From(3),
        new DecisionAnalysis("Move.", 70, ["Because"],
            [
                new OptionAssessment("Move to Berlin", [], []),
                new OptionAssessment("Stay in Rotterdam", [], []),
                new OptionAssessment("Try Utrecht first", [], []),
            ],
            string.Empty, false, LimitsNote: string.Empty, RelationshipContext: RelationshipContext.None, HarmDirection: HarmDirection.Unclear, OpenQuestions: []),
        new DateTimeOffset(2026, 3, 14, 9, 5, 0, TimeSpan.Zero));

    [Fact]
    public void From_WithThreeOptions_ShouldSummariseAllThreeWithoutDroppingOne()
    {
        // Arrange & Act
        var row = PastDecisionRow.From(BuildThreeOptionDecision());

        // Assert — the fixed OptionA/OptionB pair alone would silently drop the third option;
        // OptionsSummary is what the row's own template actually displays.
        row.OptionsSummary.Should().Be("Move to Berlin vs Stay in Rotterdam vs Try Utrecht first");
    }

    [Fact]
    public void From_WithARevisedDecision_ShouldCarryTheFlag()
    {
        // Arrange & Act
        var row = PastDecisionRow.From(BuildDecision(70, isRevised: true));

        // Assert — the Answers list shows this flag rather than a second row for the same decision.
        row.IsRevised.Should().BeTrue();
    }

    [Fact]
    public void From_WithADecisionNeverRevised_ShouldLeaveTheFlagFalse()
    {
        // Arrange & Act
        var row = PastDecisionRow.From(BuildDecision(70));

        // Assert
        row.IsRevised.Should().BeFalse();
    }
}
