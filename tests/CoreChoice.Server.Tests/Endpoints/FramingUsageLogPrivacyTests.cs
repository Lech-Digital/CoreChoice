using System.Net;
using System.Net.Http.Json;
using CoreChoice.Ai;
using CoreChoice.Application;
using CoreChoice.Domain;
using CoreChoice.Server.Data;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace CoreChoice.Server.Tests.Endpoints;

/// <summary>
/// The framing counterpart of <see cref="UsageLogPrivacyTests"/>. <c>/api/dilemma/frame</c> takes
/// the person's whole story as input — before this test existed, it also had no UsageLog row at
/// all and no equivalent privacy guard, so a description leaking into the row or the log sink
/// would have gone unnoticed by anything in the suite. This is the test that says it does not, on
/// both the success path and the malformed-response path.
/// </summary>
public class FramingUsageLogPrivacyTests
{
    private const string Marker = "QUOKKAALPHA-should-i-leave-my-husband-of-nine-years";

    [Fact]
    public async Task Frame_OnSuccess_ShouldWriteExactlyOneUsageRowAndNeverLeakTheDescription()
    {
        // Arrange
        var advisor = Substitute.For<IFramingAdvisor>();
        advisor.FrameAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>()).Returns(
            new FramedDilemma(
                ["Leave", "Stay"], RelationshipContext.DeepEntanglement, HarmDirection.Unclear,
                false, null, new TokenUsage(40, 30, 70)));

        var baseFactory = new CoreChoiceAppFactory(Substitute.For<IGeminiClient>());
        var factory = baseFactory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.RemoveAll(typeof(IFramingAdvisor));
            services.AddSingleton(advisor);
        }));
        var client = factory.CreateClient();

        var device = Guid.NewGuid();
        (await client.PostAsJsonAsync("/api/coins/ensure", new { deviceId = device }))
            .EnsureSuccessStatusCode();

        // Act
        var response = await client.PostAsJsonAsync("/api/dilemma/frame",
            new { deviceId = device, description = Marker });

        // Assert
        response.EnsureSuccessStatusCode();

        var row = await SingleUsageLogAsync(factory);
        row.Success.Should().BeTrue();
        AssertRowCarriesNoMarker(row);

        baseFactory.Logs.Messages.Should().NotContain(m => HasMarker(m),
            "a successful framing request must never carry the description into the log sink");
    }

    [Fact]
    public async Task Frame_WhenTheAdvisorReturnsGarbage_ShouldStillWriteAFailedRowAndNeverLeakTheDescription()
    {
        // Arrange — the 502 branch is the one that logs on purpose ("Malformed framing response."),
        // so it is the most plausible place for someone to one day add "and here's what they asked".
        var advisor = Substitute.For<IFramingAdvisor>();
        advisor.FrameAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new MalformedAdvisorResponseException("nope"));

        var baseFactory = new CoreChoiceAppFactory(Substitute.For<IGeminiClient>());
        var factory = baseFactory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.RemoveAll(typeof(IFramingAdvisor));
            services.AddSingleton(advisor);
        }));
        var client = factory.CreateClient();

        var device = Guid.NewGuid();
        (await client.PostAsJsonAsync("/api/coins/ensure", new { deviceId = device }))
            .EnsureSuccessStatusCode();

        // Act
        var response = await client.PostAsJsonAsync("/api/dilemma/frame",
            new { deviceId = device, description = Marker });

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.BadGateway);

        var row = await SingleUsageLogAsync(factory);
        row.Success.Should().BeFalse();
        AssertRowCarriesNoMarker(row);

        baseFactory.Logs.Messages.Should().NotContain(m => HasMarker(m),
            "the 502 warning log carries no request-specific detail today, and must never grow to " +
            "carry the description with it");
    }

    private static bool HasMarker(string message) =>
        message.Contains(Marker[..8], StringComparison.Ordinal);

    private static void AssertRowCarriesNoMarker(UsageLog row)
    {
        row.DeviceHash.Should().NotContain(Marker[..8]);
        row.PersonaId.Should().NotContain(Marker[..8]);
    }

    private static async Task<UsageLog> SingleUsageLogAsync(
        Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> factory)
    {
        using var scope = factory.Services.CreateScope();
        var dbFactory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<ServerDbContext>>();
        await using var db = await dbFactory.CreateDbContextAsync();
        return await db.UsageLogs.SingleAsync();
    }
}
