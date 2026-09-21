using CoreChoice.Ai;
using CoreChoice.Server.Data;
using CoreChoice.Server.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace CoreChoice.Server.Tests;

/// <summary>
/// Hosts the real application over an in-memory SQLite database and a caller-supplied Gemini client.
/// Real routing, real DI, real middleware: an endpoint test that stubs the host proves only that the
/// handler compiles.
/// </summary>
internal sealed class CoreChoiceAppFactory(IGeminiClient gemini, params IInterceptor[] dbInterceptors)
    : WebApplicationFactory<Program>
{
    private readonly SqliteConnection _connection = new("Filename=:memory:");

    /// <summary>Every message logged by the host during this factory's lifetime.</summary>
    public InMemoryLoggerProvider Logs { get; } = new();

    /// <summary>Replaces the Play validator, so an endpoint test can choose Google's answer.</summary>
    public IPlayPurchaseValidator? PlayValidator { get; init; }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(Environments.Development);

        builder.ConfigureLogging(logging => logging.AddProvider(Logs));

        builder.ConfigureServices(services =>
        {
            _connection.Open();

            services.RemoveAll(typeof(IDbContextFactory<ServerDbContext>));
            services.RemoveAll(typeof(DbContextOptions<ServerDbContext>));
            services.AddDbContextFactory<ServerDbContext>(o =>
            {
                o.UseSqlite(_connection);
                if (dbInterceptors.Length > 0) o.AddInterceptors(dbInterceptors);
            });

            services.RemoveAll(typeof(IGeminiClient));
            services.AddSingleton(gemini);

            if (PlayValidator is not null)
            {
                services.RemoveAll(typeof(IPlayPurchaseValidator));
                services.AddSingleton(PlayValidator);
            }
        });
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing) _connection.Dispose();
    }
}
