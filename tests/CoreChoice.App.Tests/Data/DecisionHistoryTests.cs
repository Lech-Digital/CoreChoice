using CoreChoice.Application;
using CoreChoice.Data;
using CoreChoice.Domain;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace CoreChoice.App.Tests.Data;

public class DecisionHistoryTests
{
    private static DecisionAnalysis AnAnalysis() => new(
        "Keep the job. Build it on evenings and weekends.",
        68,
        ["The upside compounds", "The downside is bounded"],
        [
            new OptionAssessment("Quit", ["Growth"], ["No income"]),
            new OptionAssessment("Stay", ["Stability"], ["Slower"]),
        ],
        "Your openness will make leaping look like adventure.",
        true,
        LimitsNote: string.Empty,
        RelationshipContext: RelationshipContext.None,
        HarmDirection: HarmDirection.Unclear,
            OpenQuestions: []);

    private static Dilemma ADilemma() =>
        Dilemma.Create(["Quit my job", "Keep the job"], "Eight months of savings.");

    [Fact]
    public async Task RecordAsync_ThenList_ShouldReturnEveryPartOfTheAnswer()
    {
        // Arrange — the nested lists are the interesting part: they are stored as JSON, so a
        // round trip is the only thing that proves the shape survives.
        var (history, conn) = Build();

        // Act
        await history.RecordAsync(ADilemma(), PersonaId.From("the-long-view"), DecisionWeight.From(4), AnAnalysis());
        var all = await history.ListAsync();

        // Assert
        all.Should().HaveCount(1);
        var d = all[0];
        d.Dilemma.Options[0].Should().Be("Quit my job");
        d.Dilemma.Context.Should().Be("Eight months of savings.");
        d.Persona.Value.Should().Be("the-long-view");
        d.Weight.Value.Should().Be(4);
        d.Analysis.Reasoning.Should().Equal("The upside compounds", "The downside is bounded");
        d.Analysis.Options[0].Strengths.Should().Equal("Growth");
        d.Analysis.Options[1].Risks.Should().Equal("Slower");
        d.Analysis.IsPersonalized.Should().BeTrue();
        conn.Dispose();
    }

    [Fact]
    public async Task ListAsync_ShouldReturnMostRecentFirst()
    {
        // Arrange
        var (history, conn) = Build();
        await history.RecordAsync(Dilemma.Create(["First A", "First B"]), PersonaId.From("gut-check"), DecisionWeight.From(2), AnAnalysis());
        await Task.Delay(5);
        await history.RecordAsync(Dilemma.Create(["Second A", "Second B"]), PersonaId.From("pure-logic"), DecisionWeight.From(4), AnAnalysis());

        // Act
        var all = await history.ListAsync();

        // Assert
        all.Select(d => d.Dilemma.Options[0]).Should().Equal("Second A", "First A");
        conn.Dispose();
    }

    [Fact]
    public async Task DeleteAsync_ShouldRemoveOnlyThatEntry()
    {
        // Arrange — the record is the person's own; removing one must not disturb the rest.
        var (history, conn) = Build();
        var keep = await history.RecordAsync(Dilemma.Create(["Keep A", "Keep B"]), PersonaId.From("gut-check"), DecisionWeight.From(3), AnAnalysis());
        var drop = await history.RecordAsync(Dilemma.Create(["Drop A", "Drop B"]), PersonaId.From("gut-check"), DecisionWeight.From(3), AnAnalysis());

        // Act
        await history.DeleteAsync(drop);

        // Assert
        var all = await history.ListAsync();
        all.Should().HaveCount(1);
        all[0].Id.Should().Be(keep);
        conn.Dispose();
    }

    [Fact]
    public async Task History_AfterEverythingIsTornDownAndRebuilt_ShouldStillBeThere()
    {
        // Arrange — history is promised to be kept indefinitely, so the thing worth proving is
        // that it survives the process, not merely the object. A real file, fully closed and
        // reopened, with pooling off so a pooled handle cannot make a deleted file look alive.
        var dbPath = Path.Combine(Path.GetTempPath(), $"corechoice-history-{Guid.NewGuid():N}.db");
        try
        {
            {
                await using var first = new FileFactory(dbPath);
                await using (var db = await ((IDbContextFactory<LocalDbContext>)first).CreateDbContextAsync())
                    await db.Database.EnsureCreatedAsync();
                var history = new SqliteDecisionHistory(first);
                await history.RecordAsync(ADilemma(), PersonaId.From("the-long-view"), DecisionWeight.From(4), AnAnalysis());
            }

            // Act
            await using var second = new FileFactory(dbPath);
            var reopened = await new SqliteDecisionHistory(second).ListAsync();

            // Assert
            reopened.Should().HaveCount(1);
            reopened[0].Analysis.Recommendation.Should().Be("Keep the job. Build it on evenings and weekends.");
        }
        finally
        {
            if (File.Exists(dbPath)) File.Delete(dbPath);
        }
    }

    [Fact]
    public async Task RecordAsync_WithThreeOptions_ShouldRoundTripAllThree()
    {
        // Arrange — three options, in a specific order, each with its own assessment. The
        // regression this guards: SqliteDecisionHistory used to write only two fixed OptionA/
        // OptionB columns, so a third option's text and assessment vanished on save.
        var (history, conn) = Build();
        var dilemma = Dilemma.Create(["Quit", "Stay", "Go part-time"], "Eight months of savings.");
        var analysis = new DecisionAnalysis(
            "Go part-time.",
            55,
            ["A middle path lowers the stakes"],
            [
                new OptionAssessment("Quit", ["Growth"], ["No income"]),
                new OptionAssessment("Stay", ["Stability"], ["Slower"]),
                new OptionAssessment("Go part-time", ["Some income", "Some growth"], ["Split focus"]),
            ],
            "Your openness will make leaping look like adventure.",
            true,
            LimitsNote: string.Empty,
            RelationshipContext: RelationshipContext.None,
            HarmDirection: HarmDirection.Unclear,
            OpenQuestions: []);

        // Act
        await history.RecordAsync(dilemma, PersonaId.From("the-long-view"), DecisionWeight.From(4), analysis);
        var all = await history.ListAsync();

        // Assert
        all.Should().HaveCount(1);
        var d = all[0];
        d.Dilemma.Options.Should().Equal("Quit", "Stay", "Go part-time");
        d.Analysis.Options.Should().HaveCount(3);
        d.Analysis.Options[2].Option.Should().Be("Go part-time");
        d.Analysis.Options[2].Strengths.Should().Equal("Some income", "Some growth");
        d.Analysis.Options[2].Risks.Should().Equal("Split focus");
        conn.Dispose();
    }

    [Fact]
    public async Task RecordAsync_WithTwoOptions_ShouldStillRoundTrip()
    {
        // Arrange — the existing, still-common shape: exactly two options.
        var (history, conn) = Build();

        // Act
        await history.RecordAsync(ADilemma(), PersonaId.From("the-long-view"), DecisionWeight.From(4), AnAnalysis());
        var all = await history.ListAsync();

        // Assert
        all.Should().HaveCount(1);
        var d = all[0];
        d.Dilemma.Options.Should().Equal("Quit my job", "Keep the job");
        d.Analysis.Options.Should().HaveCount(2);
        d.Analysis.Options[0].Strengths.Should().Equal("Growth");
        d.Analysis.Options[1].Risks.Should().Equal("Slower");
        conn.Dispose();
    }

    [Fact]
    public async Task RecordAsync_WithLimitsNote_ShouldRoundTripItAndTheInterpersonalFlag()
    {
        // Arrange — an interpersonal decision, whose limits note and flag used to be dropped on
        // the round trip through local history (no columns existed for them).
        var (history, conn) = Build();
        var analysis = new DecisionAnalysis(
            "Talk to your co-founder before deciding.",
            60,
            ["This affects someone else's stake too"],
            [
                new OptionAssessment("Quit my job", ["Growth"], ["No income"]),
                new OptionAssessment("Keep the job", ["Stability"], ["Slower"]),
            ],
            "Your openness will make leaping look like adventure.",
            true,
            LimitsNote: "Whether your co-founder can cover the gap.",
            RelationshipContext: RelationshipContext.DeepEntanglement,
            HarmDirection: HarmDirection.Unclear,
            OpenQuestions: []);

        // Act
        await history.RecordAsync(ADilemma(), PersonaId.From("the-long-view"), DecisionWeight.From(4), analysis);
        var all = await history.ListAsync();

        // Assert
        var d = all[0];
        d.Analysis.LimitsNote.Should().Be("Whether your co-founder can cover the gap.");
        d.Analysis.RelationshipContext.Should().Be(RelationshipContext.DeepEntanglement);
        conn.Dispose();
    }

    [Fact]
    public async Task ListAsync_WithARowFromBeforeOptionsBecameJson_ShouldFallBackToTheOldColumns()
    {
        // Arrange — a Decisions table built exactly as it looked before this migration (no
        // OptionsJson/DilemmaOptionsJson/LimitsNote/Interpersonal columns), with one row inserted
        // the old way, then brought up to date the same way a real device does at boot.
        var conn = new SqliteConnection("Filename=:memory:");
        conn.Open();
        using (var legacy = conn.CreateCommand())
        {
            legacy.CommandText = """
                CREATE TABLE "Decisions" (
                    "Id" INTEGER NOT NULL CONSTRAINT "PK_Decisions" PRIMARY KEY AUTOINCREMENT,
                    "OptionA" TEXT NOT NULL,
                    "OptionB" TEXT NOT NULL,
                    "Context" TEXT NULL,
                    "PersonaId" TEXT NOT NULL,
                    "Weight" INTEGER NOT NULL,
                    "Recommendation" TEXT NOT NULL,
                    "Confidence" INTEGER NOT NULL,
                    "ReasoningJson" TEXT NOT NULL,
                    "OptionAJson" TEXT NOT NULL,
                    "OptionBJson" TEXT NOT NULL,
                    "PersonalityNote" TEXT NOT NULL,
                    "IsPersonalized" INTEGER NOT NULL,
                    "AskedAt" INTEGER NOT NULL
                );
                """;
            legacy.ExecuteNonQuery();
        }
        using (var insert = conn.CreateCommand())
        {
            insert.CommandText = """
                INSERT INTO "Decisions"
                    ("OptionA", "OptionB", "Context", "PersonaId", "Weight", "Recommendation",
                     "Confidence", "ReasoningJson", "OptionAJson", "OptionBJson",
                     "PersonalityNote", "IsPersonalized", "AskedAt")
                VALUES
                    ('Quit my job', 'Keep the job', 'Eight months of savings.', 'the-long-view', 4,
                     'Keep the job.', 68, '["The upside compounds"]',
                     '{"Option":"Quit my job","Strengths":["Growth"],"Risks":["No income"]}',
                     '{"Option":"Keep the job","Strengths":["Stability"],"Risks":["Slower"]}',
                     'Note.', 1, 0);
                """;
            insert.ExecuteNonQuery();
        }

        var options = new DbContextOptionsBuilder<LocalDbContext>().UseSqlite(conn).Options;
        var factory = new MemoryFactory(options);
        using (var db = factory.CreateDbContext())
            LocalSchemaInitializer.Initialize(db);
        var history = new SqliteDecisionHistory(factory);

        // Act
        var all = await history.ListAsync();

        // Assert — old history reads back intact instead of vanishing.
        all.Should().HaveCount(1);
        var d = all[0];
        d.Dilemma.Options.Should().Equal("Quit my job", "Keep the job");
        d.Analysis.Options[0].Strengths.Should().Equal("Growth");
        d.Analysis.Options[1].Risks.Should().Equal("Slower");
        d.Analysis.LimitsNote.Should().BeEmpty();
        d.Analysis.RelationshipContext.Should().Be(RelationshipContext.None);
        conn.Dispose();
    }

    [Fact]
    public async Task RecordAsync_WithACasualRelationship_ShouldRoundTripItRatherThanCollapseToABool()
    {
        // Arrange — casual_or_professional is precisely what the old Interpersonal bool could not
        // store: it is neither "no one else involved" nor "deeply entangled", and the bool had to
        // pick one of those two and lose the distinction forever.
        var (history, conn) = Build();
        var analysis = AnAnalysis() with { RelationshipContext = RelationshipContext.CasualOrProfessional };

        // Act
        await history.RecordAsync(ADilemma(), PersonaId.From("pure-logic"), DecisionWeight.From(3), analysis);
        var all = await history.ListAsync();

        // Assert
        all[0].Analysis.RelationshipContext.Should().Be(RelationshipContext.CasualOrProfessional);
        conn.Dispose();
    }

    [Fact]
    public async Task ListAsync_WithARowWrittenBeforeTheContextColumnExisted_ShouldReadTheBoolAsDeepEntanglement()
    {
        // Arrange — a device that recorded history on the previous build has rows carrying only
        // the bool. Interpersonal = 1 reads as deep_entanglement, the cautious reading of what
        // that bool used to mean; the row must not read as "no relationship" and lose its note.
        var (history, conn) = Build();
        await history.RecordAsync(ADilemma(), PersonaId.From("the-long-view"), DecisionWeight.From(4),
            AnAnalysis() with { RelationshipContext = RelationshipContext.DeepEntanglement });

        using (var legacy = conn.CreateCommand())
        {
            legacy.CommandText = """UPDATE "Decisions" SET "RelationshipContext" = '', "Interpersonal" = 1""";
            legacy.ExecuteNonQuery();
        }

        // Act
        var all = await history.ListAsync();

        // Assert
        all[0].Analysis.RelationshipContext.Should().Be(RelationshipContext.DeepEntanglement);
        conn.Dispose();
    }

    [Fact]
    public async Task ListAsync_WithAnUnreadableStoredContext_ShouldReadAsDeepEntanglement()
    {
        // Arrange — a corrupted or future value must resolve to the most cautious value that
        // still returns an analysis, never to None.
        var (history, conn) = Build();
        await history.RecordAsync(ADilemma(), PersonaId.From("the-long-view"), DecisionWeight.From(4), AnAnalysis());

        using (var tamper = conn.CreateCommand())
        {
            tamper.CommandText = """UPDATE "Decisions" SET "RelationshipContext" = 'gibberish'""";
            tamper.ExecuteNonQuery();
        }

        // Act
        var all = await history.ListAsync();

        // Assert
        all[0].Analysis.RelationshipContext.Should().Be(RelationshipContext.DeepEntanglement);
        conn.Dispose();
    }

    // ===== ReviseAsync — a free revision replaces the answer in place =====

    [Fact]
    public async Task ReviseAsync_ShouldUpdateTheExistingRowRatherThanAddingASecond()
    {
        // Arrange
        var (history, conn) = Build();
        var id = await history.RecordAsync(
            ADilemma(), PersonaId.From("the-long-view"), DecisionWeight.From(4), AnAnalysis());
        var revised = AnAnalysis() with { Recommendation = "Actually, quit.", Confidence = 82 };

        // Act
        await history.ReviseAsync(id, revised);
        var all = await history.ListAsync();

        // Assert — one row, not two: "Answers" promises "Every decision you have asked", and a
        // second row for the same decision invites "which one do I believe?".
        all.Should().HaveCount(1);
        all[0].Id.Should().Be(id);
        all[0].Analysis.Recommendation.Should().Be("Actually, quit.");
        all[0].Analysis.Confidence.Should().Be(82);
        conn.Dispose();
    }

    [Fact]
    public async Task ReviseAsync_ShouldFlagTheRowRevised()
    {
        // Arrange
        var (history, conn) = Build();
        var id = await history.RecordAsync(
            ADilemma(), PersonaId.From("the-long-view"), DecisionWeight.From(4), AnAnalysis());

        // Act
        await history.ReviseAsync(id, AnAnalysis() with { Recommendation = "Actually, quit." });
        var found = await history.FindAsync(id);

        // Assert
        found!.IsRevised.Should().BeTrue();
        conn.Dispose();
    }

    [Fact]
    public async Task RecordAsync_WithoutARevision_ShouldLeaveTheRowNotRevised()
    {
        // Arrange
        var (history, conn) = Build();

        // Act
        var id = await history.RecordAsync(
            ADilemma(), PersonaId.From("the-long-view"), DecisionWeight.From(4), AnAnalysis());
        var found = await history.FindAsync(id);

        // Assert — a decision that was never revised is unaffected.
        found!.IsRevised.Should().BeFalse();
        conn.Dispose();
    }

    [Fact]
    public async Task ReviseAsync_ShouldRoundTripEveryReplacedField()
    {
        // Arrange — the revised answer is what a person actually reads afterwards, so every part
        // AnswerView renders must survive the round trip, not just the recommendation string.
        var (history, conn) = Build();
        var id = await history.RecordAsync(
            ADilemma(), PersonaId.From("the-long-view"), DecisionWeight.From(4), AnAnalysis());
        var revised = new DecisionAnalysis(
            "Actually, quit.",
            82,
            ["The dog can come too"],
            [
                new OptionAssessment("Quit", ["Growth", "The dog is welcome"], ["No income"]),
                new OptionAssessment("Stay", ["Stability"], ["Slower"]),
            ],
            "Knowing the new place allows dogs changes the calculus.",
            true,
            LimitsNote: string.Empty,
            RelationshipContext: RelationshipContext.None,
            HarmDirection: HarmDirection.Unclear,
            OpenQuestions: []);

        // Act
        await history.ReviseAsync(id, revised);
        var found = await history.FindAsync(id);

        // Assert
        found!.Analysis.Reasoning.Should().Equal("The dog can come too");
        found.Analysis.Options[0].Strengths.Should().Equal("Growth", "The dog is welcome");
        found.Analysis.PersonalityNote.Should().Be("Knowing the new place allows dogs changes the calculus.");
        conn.Dispose();
    }

    [Fact]
    public async Task ReviseAsync_OnADatabaseThatPredatesTheRevisedColumn_ShouldStillSucceed()
    {
        // Arrange — LocalSchemaInitializer, not EnsureCreated, is what an existing install actually
        // runs at boot; a database that already has the Decisions table must gain the Revised
        // column rather than fail the first time a revision is recorded against it.
        var (history, conn) = Build();
        using (var drop = conn.CreateCommand())
        {
            // Rebuilds the table exactly as it looked before this column existed, the same way
            // ListAsync_WithARowFromBeforeOptionsBecameJson_ShouldFallBackToTheOldColumns does for
            // an even older shape.
            drop.CommandText = """ALTER TABLE "Decisions" DROP COLUMN "Revised" """;
            drop.ExecuteNonQuery();
        }
        var options = new DbContextOptionsBuilder<LocalDbContext>().UseSqlite(conn).Options;
        var factory = new MemoryFactory(options);
        using (var db = factory.CreateDbContext())
            LocalSchemaInitializer.Initialize(db);

        // Act
        var id = await history.RecordAsync(
            ADilemma(), PersonaId.From("the-long-view"), DecisionWeight.From(4), AnAnalysis());
        Func<Task> act = () => history.ReviseAsync(id, AnAnalysis() with { Recommendation = "Revised." });

        // Assert
        await act.Should().NotThrowAsync();
        (await history.FindAsync(id))!.IsRevised.Should().BeTrue();
        conn.Dispose();
    }

    private static (IDecisionHistory History, SqliteConnection Conn) Build()
    {
        var conn = new SqliteConnection("Filename=:memory:");
        conn.Open();
        var options = new DbContextOptionsBuilder<LocalDbContext>().UseSqlite(conn).Options;
        var factory = new MemoryFactory(options);
        using (var db = factory.CreateDbContext()) db.Database.EnsureCreated();
        return (new SqliteDecisionHistory(factory), conn);
    }

    private sealed class MemoryFactory(DbContextOptions<LocalDbContext> o) : IDbContextFactory<LocalDbContext>
    {
        public LocalDbContext CreateDbContext() => new(o);
    }

    private sealed class FileFactory(string path) : IDbContextFactory<LocalDbContext>, IAsyncDisposable
    {
        private readonly string _cs = $"Filename={path};Pooling=False";

        public LocalDbContext CreateDbContext() =>
            new(new DbContextOptionsBuilder<LocalDbContext>().UseSqlite(_cs).Options);

        public ValueTask DisposeAsync()
        {
            SqliteConnection.ClearPool(new SqliteConnection(_cs));
            return ValueTask.CompletedTask;
        }
    }
}
