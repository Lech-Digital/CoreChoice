using CoreChoice.Server.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace CoreChoice.Server.Tests;

/// <summary>
/// A schema-initialized in-memory database for tests that seed and query content directly, rather
/// than through a service. Wraps the InMemoryDb + SchemaInitializer pair every such test would
/// otherwise repeat by hand.
/// </summary>
internal sealed class TestDb : IAsyncDisposable
{
    public IDbContextFactory<ServerDbContext> Factory { get; }

    private TestDb(IDbContextFactory<ServerDbContext> factory)
    {
        Factory = factory;
    }

    public static async Task<TestDb> CreateAsync(params IInterceptor[] interceptors)
    {
        var factory = InMemoryDb.Create(interceptors);
        await SchemaInitializer.InitializeAsync(factory);
        return new TestDb(factory);
    }

    /// <summary>Every active PromptTemplate's Template text.</summary>
    public static async Task<IReadOnlyList<string>> ActiveTemplatesAsync(
        IDbContextFactory<ServerDbContext> factory, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.PromptTemplates.AsNoTracking()
            .Where(t => t.IsActive)
            .Select(t => t.Template)
            .ToListAsync(ct);
    }

    /// <summary>Every active PromptTemplate's Template text, keyed by PersonaId.</summary>
    public static async Task<IReadOnlyDictionary<string, string>> ActiveTemplatesByPersonaAsync(
        IDbContextFactory<ServerDbContext> factory, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.PromptTemplates.AsNoTracking()
            .Where(t => t.IsActive)
            .ToDictionaryAsync(t => t.PersonaId, t => t.Template, ct);
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
