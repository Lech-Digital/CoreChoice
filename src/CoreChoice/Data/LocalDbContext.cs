using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;

namespace CoreChoice.Data;

/// <summary>One answered IPIP item. <see cref="ItemNumber"/> is the primary key, so re-answering
/// the same item upserts rather than accumulating rows.</summary>
internal sealed class AnswerRow
{
    public int ItemNumber { get; set; }

    public int Response { get; set; }

    public DateTimeOffset AnsweredAt { get; set; }
}

/// <summary>The scored profile. A single row keyed at <see cref="Id"/> = 1, because there is one
/// person per phone.</summary>
internal sealed class ProfileRow
{
    public int Id { get; set; } = 1;

    public int Openness { get; set; }

    public int Conscientiousness { get; set; }

    public int Extraversion { get; set; }

    public int Agreeableness { get; set; }

    public int Neuroticism { get; set; }

    public DateTimeOffset ScoredAt { get; set; }
}


/// <summary>
/// One answered decision, kept on the device for as long as the person keeps the app. The three
/// list-shaped parts of an analysis (the reasoning, and each option's strengths and risks) are held
/// as JSON in a single column rather than in child tables: they are only ever read and written
/// whole, never queried across, and three extra tables would buy nothing but joins.
/// </summary>
internal sealed class DecisionRow
{
    public long Id { get; set; }

    /// <summary>The dilemma's own option strings (two or three, in order), as a JSON array.</summary>
    public string DilemmaOptionsJson { get; set; } = "[]";

    public string? Context { get; set; }

    public string PersonaId { get; set; } = string.Empty;

    public int Weight { get; set; }

    public string Recommendation { get; set; } = string.Empty;

    public int Confidence { get; set; }

    /// <summary>The reasoning points, as a JSON array of strings.</summary>
    public string ReasoningJson { get; set; } = "[]";

    /// <summary>Every option's strengths and risks (two or three, same order as
    /// <see cref="DilemmaOptionsJson"/>), as a JSON array of option assessments.</summary>
    public string OptionsJson { get; set; } = "[]";

    public string PersonalityNote { get; set; } = string.Empty;

    public bool IsPersonalized { get; set; }

    public string LimitsNote { get; set; } = string.Empty;

    /// <summary>
    /// SUPERSEDED by <see cref="RelationshipContext"/>, and kept rather than dropped so history
    /// recorded by an earlier build does not silently lose its classification. Still written, in
    /// step with the column below.
    /// </summary>
    public bool Interpersonal { get; set; }

    /// <summary>
    /// The wire form of <see cref="Domain.RelationshipContext"/> ("none", "deep_entanglement", …).
    /// Empty means the row predates this column, and only then is <see cref="Interpersonal"/> read
    /// instead — see <c>SqliteDecisionHistory.Map</c>.
    /// </summary>
    public string RelationshipContext { get; set; } = string.Empty;

    public DateTimeOffset AskedAt { get; set; }

    /// <summary>Whether this row's answer was replaced by a free revision after it was first
    /// recorded — see <c>CoreChoice.Application.PastDecision.IsRevised</c> and
    /// <c>SqliteDecisionHistory.ReviseAsync</c>. Defaults false, so a row from before this column
    /// existed reads back as never revised, which is exactly what was true of it.</summary>
    public bool Revised { get; set; }

    // --- Pre-migration columns, from when a dilemma always had exactly two options. A row written
    // before DilemmaOptionsJson/OptionsJson existed has real data here and "[]" in those two above;
    // SqliteDecisionHistory falls back to these four only for such a row. Nothing written from now
    // on touches them: they are read-only history, kept rather than dropped so an old decision
    // does not silently vanish. See LocalSchemaInitializer for how they survive on an existing,
    // already-deployed database. ---
    public string? OptionA { get; set; }

    public string? OptionB { get; set; }

    public string? OptionAJson { get; set; }

    public string? OptionBJson { get; set; }
}

/// <summary>
/// A framing drafted by <c>POST /api/dilemma/frame</c> and kept on the device, never on the
/// server. <see cref="Options"/> is held as JSON exactly the way <see cref="DecisionRow.OptionsJson"/>
/// already is: read and written whole, never queried across.
/// </summary>
internal sealed class FramingRow
{
    public Guid FramingId { get; set; }

    public string Description { get; set; } = string.Empty;

    /// <summary>The drafted options (two or three), as a JSON array.</summary>
    public string OptionsJson { get; set; } = "[]";

    public bool Interpersonal { get; set; }

    public string? ContextPrompt { get; set; }

    public bool Redeemed { get; set; }

    public DateTimeOffset SavedAt { get; set; }
}

/// <summary>
/// On-device storage for the personality test. No MAUI types belong here: the database path is
/// supplied by the caller through <see cref="DbContextOptions{TContext}"/>, so this class (and the
/// test project that links it by source) never needs to resolve <c>FileSystem.AppDataDirectory</c>.
/// </summary>
internal sealed class LocalDbContext(DbContextOptions<LocalDbContext> options) : DbContext(options)
{
    public DbSet<AnswerRow> Answers => Set<AnswerRow>();

    public DbSet<ProfileRow> Profiles => Set<ProfileRow>();

    public DbSet<DecisionRow> Decisions => Set<DecisionRow>();

    public DbSet<FramingRow> Framings => Set<FramingRow>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        // UTC ticks, not DateTimeOffset, on every date column: EF Core's SQLite provider cannot
        // translate DateTimeOffset comparisons, and left as DateTimeOffset a filter silently moves
        // client-side. Mirrors CoreChoice.Server's ServerDbContext.
        b.Entity<AnswerRow>(e =>
        {
            e.HasKey(x => x.ItemNumber);
            e.Property(x => x.AnsweredAt).HasConversion(Ticks.To, Ticks.From);
        });

        b.Entity<ProfileRow>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.ScoredAt).HasConversion(Ticks.To, Ticks.From);
        });

        b.Entity<DecisionRow>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedOnAdd();
            e.Property(x => x.AskedAt).HasConversion(Ticks.To, Ticks.From);
            // History is listed newest-first on every visit, so the sort is the access pattern.
            e.HasIndex(x => x.AskedAt);
        });

        b.Entity<FramingRow>(e =>
        {
            e.HasKey(x => x.FramingId);
            e.Property(x => x.SavedAt).HasConversion(Ticks.To, Ticks.From);
            // Unredeemed framings are listed newest-first, same access pattern as Decisions.
            e.HasIndex(x => x.SavedAt);
        });
    }

    private static class Ticks
    {
        public static readonly Expression<Func<DateTimeOffset, long>> To =
            v => v.UtcTicks;

        public static readonly Expression<Func<long, DateTimeOffset>> From =
            v => new DateTimeOffset(v, TimeSpan.Zero);
    }
}
