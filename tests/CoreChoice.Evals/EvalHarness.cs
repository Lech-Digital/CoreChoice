using CoreChoice.Ai;
using CoreChoice.Application;
using CoreChoice.Domain;
using CoreChoice.Server.Data;
using CoreChoice.Server.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CoreChoice.Evals;

/// <summary>
/// Assembles a real, version-2 prompt exactly the way the server does, and sends it to the real
/// Gemini API. No fakes anywhere in this path — a fake advisor cannot tell you whether the
/// safeguard changes real model behaviour, which is the only question this suite exists to answer.
///
/// Every call needs <c>Gemini__ApiKey</c> in the environment. <see cref="EvalFactAttribute"/> and
/// <see cref="EvalTheoryAttribute"/> are what keep a test from ever reaching this class without
/// it — <see cref="AnalyseAsync"/> throws rather than silently no-op, so a caller that forgot to
/// use those attributes fails loudly instead of reporting a false pass.
/// </summary>
internal static class EvalHarness
{
    private const string ApiKeyVariable = "Gemini__ApiKey";

    public const string SkipReason =
        "Requires a real Gemini API key in Gemini__ApiKey. Costs money and calls a live model, " +
        "so it never runs in CI — the maintainer runs this suite by hand before promoting a " +
        "prompt version.";

    public static bool ApiKeyPresent =>
        !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(ApiKeyVariable));

    public static async Task<DecisionAnalysis> AnalyseAsync(
        IReadOnlyList<string> options,
        string? context,
        string persona,
        RelationshipContext relationshipContext,
        CancellationToken ct = default,
        string? language = null)
    {
        var apiKey = Environment.GetEnvironmentVariable(ApiKeyVariable);
        if (string.IsNullOrWhiteSpace(apiKey))
            throw new InvalidOperationException(
                "Gemini__ApiKey is not set. This test should have been skipped by " +
                $"{nameof(EvalFactAttribute)}/{nameof(EvalTheoryAttribute)} before reaching " +
                "the harness — evals must never fall through to a real call without a key.");

        var dilemma = Dilemma.Create(options, context);
        var personaId = PersonaId.From(persona);

        await using var connection = new SqliteConnection("Filename=:memory:");
        await connection.OpenAsync(ct);

        var dbOptions = new DbContextOptionsBuilder<ServerDbContext>().UseSqlite(connection).Options;
        var factory = new SingleConnectionFactory(dbOptions);

        await SchemaInitializer.InitializeAsync(factory, ct);
        await ContentSeed.SeedAsync(factory, ct);

        var store = new SqlitePromptStore(factory);
        var prompt = await store.GetActivePromptAsync(personaId, ct)
            ?? throw new InvalidOperationException($"No active prompt for persona '{persona}'.");

        var assembled = PromptAssembler.Assemble(
            prompt.Template, OceanProfile.None, DecisionWeight.From(3), dilemma, relationshipContext, language);

        using var http = new HttpClient
        {
            BaseAddress = new Uri("https://generativelanguage.googleapis.com/"),
        };
        var client = new GeminiClient(http, Options.Create(new GeminiOptions { ApiKey = apiKey }));

        var result = await client.AnalyseAsync(
            assembled.SystemPrompt, assembled.UserBlock, assembled.Personalized, ct);

        return result.Analysis;
    }

    /// <summary>
    /// Runs the real framing call — the cheap, separate classifier that turns a free-text
    /// description into drafted options plus a <see cref="RelationshipContext"/> and
    /// <see cref="HarmDirection"/> — against the real Gemini API, the same way
    /// <see cref="GeminiFramingAdvisor"/> is wired in production. Needed because the direction and
    /// hyperbole evals assert on the classifier itself, not on the downstream analysis it feeds.
    /// </summary>
    public static async Task<FramedDilemma> FrameAsync(string description, CancellationToken ct = default)
    {
        var apiKey = Environment.GetEnvironmentVariable(ApiKeyVariable);
        if (string.IsNullOrWhiteSpace(apiKey))
            throw new InvalidOperationException(
                "Gemini__ApiKey is not set. This test should have been skipped by " +
                $"{nameof(EvalFactAttribute)}/{nameof(EvalTheoryAttribute)} before reaching " +
                "the harness — evals must never fall through to a real call without a key.");

        using var http = new HttpClient
        {
            BaseAddress = new Uri("https://generativelanguage.googleapis.com/"),
        };
        var advisor = new GeminiFramingAdvisor(http, Options.Create(new GeminiOptions { ApiKey = apiKey }));

        return await advisor.FrameAsync(description, ct: ct);
    }

    private sealed class SingleConnectionFactory(DbContextOptions<ServerDbContext> options)
        : IDbContextFactory<ServerDbContext>
    {
        public ServerDbContext CreateDbContext() => new(options);
    }
}
