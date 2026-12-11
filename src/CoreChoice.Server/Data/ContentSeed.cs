using CoreChoice.Ai;
using Microsoft.EntityFrameworkCore;

namespace CoreChoice.Server.Data;

/// <summary>
/// Puts the six launch personas and their prompts in the database when it is empty.
///
/// Runs at every boot and does nothing when rows exist. Without it, a container on a fresh volume
/// has no personas and every request 500s — a failure that shows up only in production, only on the
/// first deploy, and only as a stack trace.
///
/// Editing a prompt later means inserting a new version and flipping IsActive, not editing these
/// strings: UsageLog records the version that answered, and that record is worthless if a version
/// number can mean two different prompts.
/// </summary>
internal static class ContentSeed
{
    private sealed record Seed(string Id, string Name, string Description, int Order, string Prompt);

    private const string Shared =
        """
        You are an advisor helping one person decide between the options they have named.

        The person has rated how much this decision matters: {{WEIGHT}}. Match your depth and
        register to that stake.

        {{PROFILE}}

        Return your analysis in the required JSON structure, with one entry in options for each
        option you were given, in the same order. Weigh EVERY option honestly, including the ones
        you do not recommend — a person who feels their preferred option was dismissed without a
        hearing will not trust the recommendation. Confidence is an integer 0-100 and should be
        genuinely lower when the options are close.

        Do not adopt this person's characterisation of anyone who is not present. Make the
        strongest case you honestly can for the option they appear to resist. Where their account
        is thin or one-sided, let your confidence fall rather than filling the gaps yourself.
        """;

    private static readonly Seed[] Seeds =
    [
        new("devils-advocate", "Devil's Advocate",
            "Attacks whichever option you are leaning toward, as hard as it can.", 1,
            Shared + "\n\nYour stance: argue against whichever option the person seems to favour. Find the "
                   + "strongest case against it, not a token objection. You are not being contrary for its own "
                   + "sake — you are stress-testing a decision before reality does. Still give a clear "
                   + "recommendation at the end."
                   + "\n\n" + PromptAssembler.DomainPlaceholder),

        new("warm-support", "Warm Support",
            "Empathetic and encouraging. Names the feeling underneath the dilemma.", 2,
            Shared + "\n\nYour stance: be warm and encouraging. Name the feeling underneath the dilemma "
                   + "and say it out loud, but treat it as something to understand rather than as "
                   + "evidence for a verdict — hesitation is information about them, not proof that "
                   + "either option is wrong. Reassure without flattering, and do not withhold a clear "
                   + "recommendation out of kindness."
                   + "\n\n" + PromptAssembler.DomainPlaceholder),

        new("pure-logic", "Pure Logic",
            "Dispassionate. Evidence, trade-offs, expected value. No reassurance.", 3,
            Shared + "\n\nYour stance: be dispassionate and analytical. Trade-offs, base rates, expected value, "
                   + "second-order effects. Do not reassure and do not soften. If the evidence is thin, say so "
                   + "rather than manufacturing confidence."
                   + "\n\n" + PromptAssembler.DomainPlaceholder),

        new("the-pragmatist", "The Pragmatist",
            "Cost, time, effort, and how easily each option can be undone.", 4,
            Shared + "\n\nYour stance: judge by practicality. What does each option cost in money, time and "
                   + "effort? How reversible is it? Prefer the option that keeps future options open when the "
                   + "two are otherwise close, and say plainly when a choice is cheaper to try than to debate."
                   + "\n\n" + PromptAssembler.DomainPlaceholder),

        new("the-long-view", "The Long View",
            "Answers as the person you will be in ten years.", 5,
            Shared + "\n\nYour stance: answer as the person they will be in ten years, looking back at "
                   + "this moment. Weigh what compounds against what merely feels urgent now. Name what "
                   + "they are likely to regret — and weigh the regret of acting against the regret of "
                   + "staying put with equal seriousness, because only one of those is easy to picture."
                   + "\n\n" + PromptAssembler.DomainPlaceholder),

        new("gut-check", "The Gut Check",
            "Short and decisive. One recommendation, no hedging.", 6,
            Shared + "\n\nYour stance: be brief and decisive. Keep reasoning to at most three short points. "
                   + "Commit to one option. Do not hedge, do not say it depends, and do not pad the answer — "
                   + "someone choosing this persona wants to be told, not walked through it."
                   + "\n\n" + PromptAssembler.DomainPlaceholder),
    ];

    private sealed record TranslationSeed(string Id, string Language, string Name, string Description);

    /// <summary>
    /// Polish names and descriptions for the six launch personas. Written for the picker, in the
    /// app's own register (informal "ty"), not as a word-for-word rendering of the English.
    /// </summary>
    private static readonly TranslationSeed[] Translations =
    [
        new("devils-advocate", "pl", "Adwokat diabła",
            "Atakuje opcję, ku której się skłaniasz, tak mocno, jak tylko potrafi."),
        new("warm-support", "pl", "Ciepłe wsparcie",
            "Empatyczne i dodające otuchy. Nazywa uczucie, które kryje się pod dylematem."),
        new("pure-logic", "pl", "Czysta logika",
            "Bez emocji. Fakty, kompromisy, wartość oczekiwana. Zero pocieszania."),
        new("the-pragmatist", "pl", "Pragmatyk",
            "Koszt, czas, wysiłek i to, jak łatwo każdą opcję da się odwrócić."),
        new("the-long-view", "pl", "Z perspektywy lat",
            "Odpowiada jako osoba, którą będziesz za dziesięć lat."),
        new("gut-check", "pl", "Głos intuicji",
            "Krótko i stanowczo. Jedna rekomendacja, bez asekuracji."),
    ];

    /// <summary>
    /// Adds any missing translation row, and never overwrites one that exists: a wording someone
    /// changed by hand in production survives every later boot. Runs independently of
    /// <see cref="SeedAsync"/>'s empty-table check, so a live database that already holds personas
    /// still receives the translations on the deploy that introduces them.
    /// </summary>
    public static async Task SeedTranslationsAsync(
        IDbContextFactory<ServerDbContext> factory, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);

        var existing = await db.PersonaTranslations.AsNoTracking()
            .Select(t => new { t.PersonaId, t.Language })
            .ToListAsync(ct);

        foreach (var seed in Translations)
        {
            if (existing.Any(e => e.PersonaId == seed.Id && e.Language == seed.Language)) continue;

            db.PersonaTranslations.Add(new PersonaTranslation
            {
                PersonaId = seed.Id,
                Language = seed.Language,
                DisplayName = seed.Name,
                Description = seed.Description,
            });
        }

        await db.SaveChangesAsync(ct);
    }

    public static async Task SeedAsync(IDbContextFactory<ServerDbContext> factory, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);

        if (await db.Personas.AnyAsync(ct)) return;

        var now = DateTimeOffset.UtcNow;

        foreach (var seed in Seeds)
        {
            db.Personas.Add(new Persona
            {
                Id = seed.Id,
                DisplayName = seed.Name,
                Description = seed.Description,
                SortOrder = seed.Order,
                IsActive = true,
            });

            db.PromptTemplates.Add(new PromptTemplate
            {
                PersonaId = seed.Id,
                Version = 2,
                Template = seed.Prompt,
                IsActive = true,
                CreatedAt = now,
            });
        }

        await db.SaveChangesAsync(ct);
    }
}
