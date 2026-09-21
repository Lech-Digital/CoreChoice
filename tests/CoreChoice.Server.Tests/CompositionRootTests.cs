using CoreChoice.Server.Data;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace CoreChoice.Server.Tests;

/// <summary>
/// Guards deploy-time-only behaviour in Program.cs that no endpoint test exercises, because every
/// endpoint test runs under Development via <see cref="CoreChoiceAppFactory"/>.
/// </summary>
public class CompositionRootTests
{
    [Fact]
    public void Boot_InProduction_WithoutSalt_ShouldThrow()
    {
        // Arrange — a Production boot with no Security:IpHashSalt configured must fail fast rather
        // than silently falling back to a per-boot random salt, which would reset the free-coin
        // origin cap on every deploy.
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(Environments.Production);
            builder.ConfigureServices(services =>
            {
                services.RemoveAll(typeof(IDbContextFactory<ServerDbContext>));
                services.RemoveAll(typeof(DbContextOptions<ServerDbContext>));
                services.AddSingleton(InMemoryDb.Create());
            });
        });

        // Act
        Action act = () => _ = factory.Server;

        // Assert — the exception thrown by Program.cs's top-level statements propagates unwrapped.
        act.Should().Throw<InvalidOperationException>().WithMessage("*Security:IpHashSalt*");
    }

    [Fact]
    public void Boot_WithACorruptPlayServiceAccountKey_ShouldThrow()
    {
        // Arrange — PlayOptions.IsConfigured is satisfied by mere existence, so a key file that
        // exists but is corrupt still makes PlayValidatorSelection choose GooglePlay. DI would
        // otherwise construct AndroidPublisherLookup lazily, on the first purchase, which would let
        // a corrupt key boot cleanly and only fail as a 500 after someone has paid. The eager
        // resolution in Program.cs must catch this at startup instead.
        var keyPath = Path.Combine(Path.GetTempPath(), $"play-{Guid.NewGuid():N}.json");
        File.WriteAllText(keyPath, "{}");
        try
        {
            using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment(Environments.Development);
                // UseSetting, not ConfigureAppConfiguration: Program.cs reads Play configuration
                // from builder.Configuration before app.Build() runs, and a WithWebHostBuilder
                // ConfigureAppConfiguration source is only merged in at Build() time — too late for
                // that pre-Build read to see it. UseSetting applies before Program.cs's top-level
                // statements execute at all, the same way UseEnvironment above does.
                builder.UseSetting("Play:ServiceAccountJsonPath", keyPath);
                builder.ConfigureServices(services =>
                {
                    services.RemoveAll(typeof(IDbContextFactory<ServerDbContext>));
                    services.RemoveAll(typeof(DbContextOptions<ServerDbContext>));
                    services.AddSingleton(InMemoryDb.Create());
                });
            });

            // Act
            Action act = () => _ = factory.Server;

            // Assert — pinned to the credential-loading failure specifically (not just "some
            // exception"), so this test stays red if the eager resolution is ever deleted and some
            // unrelated boot guard happens to throw first.
            act.Should().Throw<InvalidOperationException>().WithMessage("*Unrecognized credential type*");
        }
        finally
        {
            File.Delete(keyPath);
        }
    }
}
