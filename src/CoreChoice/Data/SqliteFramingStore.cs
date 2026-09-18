using System.Text.Json;
using CoreChoice.Application;
using Microsoft.EntityFrameworkCore;

namespace CoreChoice.Data;

/// <summary>
/// The device's own record of framings drafted by <see cref="IFramingClient"/>. No MAUI type
/// appears here, the same discipline as <see cref="SqliteDecisionHistory"/> and
/// <see cref="SqliteProfileRepository"/>, so the net10.0 test project can link this file by
/// source. Nothing saved here is ever sent back to the server: the description and the options
/// are exactly the text the "nothing you type is written down" invariant is about.
/// </summary>
internal sealed class SqliteFramingStore(IDbContextFactory<LocalDbContext> factory) : IFramingStore
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task SaveAsync(SavedFraming framing, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);

        db.Framings.Add(new FramingRow
        {
            FramingId = framing.FramingId,
            Description = framing.Description,
            OptionsJson = JsonSerializer.Serialize(framing.Options, Json),
            Interpersonal = framing.Interpersonal,
            ContextPrompt = framing.ContextPrompt,
            Redeemed = false,
            SavedAt = framing.SavedAt,
        });

        await db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<SavedFraming>> ListUnredeemedAsync(CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);

        var rows = await db.Framings.AsNoTracking()
            .Where(x => !x.Redeemed)
            .OrderByDescending(x => x.SavedAt)
            .ToListAsync(ct);

        return rows.Select(Map).ToList();
    }

    public async Task MarkRedeemedAsync(Guid framingId, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        await db.Framings
            .Where(x => x.FramingId == framingId)
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.Redeemed, true), ct);
    }

    public async Task DeleteAsync(Guid framingId, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        await db.Framings.Where(x => x.FramingId == framingId).ExecuteDeleteAsync(ct);
    }

    private static SavedFraming Map(FramingRow row) => new(
        row.FramingId,
        row.Description,
        JsonSerializer.Deserialize<List<string>>(row.OptionsJson, Json) ?? [],
        row.Interpersonal,
        row.ContextPrompt,
        row.SavedAt);
}
