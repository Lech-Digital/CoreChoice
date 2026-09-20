using System.Text.Json;
using CoreChoice.Application;
using CoreChoice.Domain;
using Microsoft.EntityFrameworkCore;

namespace CoreChoice.Data;

/// <summary>
/// The device's own record of every decision it has answered. No MAUI type appears here: the
/// net10.0 test project links this file by source, the same discipline as
/// <see cref="SqliteProfileRepository"/>, and a MAUI reference would put it out of reach of tests
/// entirely.
/// </summary>
internal sealed class SqliteDecisionHistory(IDbContextFactory<LocalDbContext> factory) : IDecisionHistory
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<IReadOnlyList<PastDecision>> ListAsync(CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);

        var rows = await db.Decisions.AsNoTracking()
            .OrderByDescending(x => x.AskedAt)
            .ToListAsync(ct);

        return rows.Select(Map).ToList();
    }

    public async Task<PastDecision?> FindAsync(long id, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);

        var row = await db.Decisions.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        return row is null ? null : Map(row);
    }

    public async Task<long> RecordAsync(
        Dilemma dilemma,
        PersonaId persona,
        DecisionWeight weight,
        DecisionAnalysis analysis,
        CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);

        var row = new DecisionRow
        {
            DilemmaOptionsJson = JsonSerializer.Serialize(dilemma.Options, Json),
            Context = dilemma.Context,
            PersonaId = persona.Value,
            Weight = weight.Value,
            Recommendation = analysis.Recommendation,
            Confidence = analysis.Confidence,
            ReasoningJson = JsonSerializer.Serialize(analysis.Reasoning, Json),
            OptionsJson = JsonSerializer.Serialize(analysis.Options, Json),
            PersonalityNote = analysis.PersonalityNote,
            IsPersonalized = analysis.IsPersonalized,
            LimitsNote = analysis.LimitsNote,
            // TEMPORARY BRIDGE: the local row still stores a bool; RelationshipContext.
            // DeepEntanglement-or-graver stands in for the old `true`. Task 5 migrates this column
            // to carry the real six-value classification.
            Interpersonal = analysis.RelationshipContext >= RelationshipContext.DeepEntanglement,
            AskedAt = DateTimeOffset.UtcNow,
        };

        db.Decisions.Add(row);
        await db.SaveChangesAsync(ct);
        return row.Id;
    }

    public async Task DeleteAsync(long id, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        await db.Decisions.Where(x => x.Id == id).ExecuteDeleteAsync(ct);
    }

    private static PastDecision Map(DecisionRow row)
    {
        var dilemmaOptions = JsonSerializer.Deserialize<List<string>>(row.DilemmaOptionsJson, Json) ?? [];
        if (dilemmaOptions.Count == 0)
            dilemmaOptions = LegacyDilemmaOptions(row);

        var optionAssessments = JsonSerializer.Deserialize<List<OptionAssessment>>(row.OptionsJson, Json) ?? [];
        if (optionAssessments.Count == 0)
            optionAssessments = LegacyOptionAssessments(row, dilemmaOptions);

        return new PastDecision(
            row.Id,
            Dilemma.Create(dilemmaOptions, row.Context),
            Domain.PersonaId.From(row.PersonaId),
            DecisionWeight.From(row.Weight),
            new DecisionAnalysis(
                row.Recommendation,
                row.Confidence,
                JsonSerializer.Deserialize<List<string>>(row.ReasoningJson, Json) ?? [],
                optionAssessments,
                row.PersonalityNote,
                row.IsPersonalized,
                row.LimitsNote,
                // TEMPORARY BRIDGE: see the write side above — Task 5 migrates this column.
                row.Interpersonal ? RelationshipContext.DeepEntanglement : RelationshipContext.None,
                HarmDirection.Unclear),
            row.AskedAt);
    }

    // --- Fallback for a row saved before options became a JSON list. Only ever exercised when
    // DilemmaOptionsJson/OptionsJson are still their unwritten "[]" default, which happens only for
    // history recorded on the old, fixed OptionA/OptionB schema. ---

    private static List<string> LegacyDilemmaOptions(DecisionRow row)
    {
        var options = new List<string>();
        if (!string.IsNullOrEmpty(row.OptionA)) options.Add(row.OptionA);
        if (!string.IsNullOrEmpty(row.OptionB)) options.Add(row.OptionB);
        return options;
    }

    private static List<OptionAssessment> LegacyOptionAssessments(DecisionRow row, IReadOnlyList<string> dilemmaOptions)
    {
        var assessments = new List<OptionAssessment>();
        if (!string.IsNullOrEmpty(row.OptionAJson))
            assessments.Add(JsonSerializer.Deserialize<OptionAssessment>(row.OptionAJson, Json)
                ?? new OptionAssessment(dilemmaOptions.ElementAtOrDefault(0) ?? string.Empty, [], []));
        if (!string.IsNullOrEmpty(row.OptionBJson))
            assessments.Add(JsonSerializer.Deserialize<OptionAssessment>(row.OptionBJson, Json)
                ?? new OptionAssessment(dilemmaOptions.ElementAtOrDefault(1) ?? string.Empty, [], []));
        return assessments;
    }
}
