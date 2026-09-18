using CoreChoice.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace CoreChoice.App.Tests;

/// <summary>
/// A schema-initialized in-memory <see cref="LocalDbContext"/> for tests that want a real SQLite
/// database without reaching for a temp file. Mirrors CoreChoice.Server.Tests' own TestDb.
///
/// The connection is kept open for the factory's lifetime because an in-memory SQLite database is
/// destroyed the moment its last connection closes.
/// </summary>
internal sealed class TestDb : IAsyncDisposable
{
    private readonly SqliteConnection _connection;

    public IDbContextFactory<LocalDbContext> Factory { get; }

    private TestDb(SqliteConnection connection, IDbContextFactory<LocalDbContext> factory)
    {
        _connection = connection;
        Factory = factory;
    }

    public static async Task<TestDb> CreateAsync()
    {
        var connection = new SqliteConnection("Filename=:memory:");
        connection.Open();

        var options = new DbContextOptionsBuilder<LocalDbContext>().UseSqlite(connection).Options;
        IDbContextFactory<LocalDbContext> factory = new SingleConnectionFactory(options);

        await using var db = await factory.CreateDbContextAsync();
        LocalSchemaInitializer.Initialize(db);

        return new TestDb(connection, factory);
    }

    public ValueTask DisposeAsync()
    {
        _connection.Dispose();
        return ValueTask.CompletedTask;
    }

    private sealed class SingleConnectionFactory(DbContextOptions<LocalDbContext> options)
        : IDbContextFactory<LocalDbContext>
    {
        public LocalDbContext CreateDbContext() => new(options);
    }
}
