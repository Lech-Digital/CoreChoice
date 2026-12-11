using CoreChoice.Domain;
using CoreChoice.Server.Data;
using Microsoft.EntityFrameworkCore;

namespace CoreChoice.Server.Services;

internal sealed record PersonaView(string Id, string DisplayName, string Description, int SortOrder);

internal sealed record ActivePrompt(string Template, int Version);

internal interface IPromptStore
{
    Task<IReadOnlyList<PersonaView>> GetActivePersonasAsync(CancellationToken ct = default);

    /// <summary>
    /// The active personas with their name and description in <paramref name="language"/> where a
    /// translation exists, field by field, and in English where it does not. A null language is
    /// exactly <see cref="GetActivePersonasAsync(CancellationToken)"/>.
    /// </summary>
    Task<IReadOnlyList<PersonaView>> GetActivePersonasAsync(string? language, CancellationToken ct = default);

    /// <summary>The active template for a persona, or null when the persona is unknown or inactive.</summary>
    Task<ActivePrompt?> GetActivePromptAsync(PersonaId persona, CancellationToken ct = default);
}

internal sealed class SqlitePromptStore(IDbContextFactory<ServerDbContext> factory) : IPromptStore
{
    public async Task<IReadOnlyList<PersonaView>> GetActivePersonasAsync(CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);

        // Projected and materialized here: no IQueryable leaves this method.
        return await db.Personas.AsNoTracking()
            .Where(p => p.IsActive)
            .OrderBy(p => p.SortOrder)
            .Select(p => new PersonaView(p.Id, p.DisplayName, p.Description, p.SortOrder))
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<PersonaView>> GetActivePersonasAsync(
        string? language, CancellationToken ct = default)
    {
        var personas = await GetActivePersonasAsync(ct);
        if (language is null) return personas;

        await using var db = await factory.CreateDbContextAsync(ct);
        var translations = await db.PersonaTranslations.AsNoTracking()
            .Where(t => t.Language == language)
            .ToDictionaryAsync(t => t.PersonaId, ct);

        return personas
            .Select(p => translations.TryGetValue(p.Id, out var t)
                ? p with
                {
                    DisplayName = string.IsNullOrWhiteSpace(t.DisplayName) ? p.DisplayName : t.DisplayName,
                    Description = string.IsNullOrWhiteSpace(t.Description) ? p.Description : t.Description,
                }
                : p)
            .ToList();
    }

    public async Task<ActivePrompt?> GetActivePromptAsync(PersonaId persona, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var id = persona.Value;

        return await db.PromptTemplates.AsNoTracking()
            .Where(t => t.PersonaId == id && t.IsActive)
            .Join(db.Personas.Where(p => p.IsActive), t => t.PersonaId, p => p.Id, (t, _) => t)
            // Newest version first: two active rows for the same persona must never resolve to
            // whichever one the database happens to return first. That situation should not exist
            // (see the unique filtered index on (PersonaId, IsActive) in ServerDbContext), but a
            // hand-run migration that inserts a new active row before deactivating the old one can
            // still produce it for a moment, and this ordering is the difference between that being
            // harmless and it being arbitrary — including which of the two carries {{DOMAIN}}.
            .OrderByDescending(t => t.Version)
            .Select(t => new ActivePrompt(t.Template, t.Version))
            .FirstOrDefaultAsync(ct);
    }
}
