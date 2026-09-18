using System.Net;
using System.Net.Http.Json;
using CoreChoice.Ai;
using CoreChoice.Application;
using CoreChoice.Domain;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace CoreChoice.Server.Tests.Endpoints;

public class FramingEndpointTests
{
    private static FramedDilemma Drafted() =>
        new(["Leave now", "Stay and set a deadline"], Interpersonal: true,
            ContextThin: true, ContextPrompt: "How long has this been going on?",
            Usage: new TokenUsage(40, 30, 70));

    [Fact]
    public async Task Frame_ShouldSpendExactlyOneCoin()
    {
        // Arrange
        var advisor = Substitute.For<IFramingAdvisor>();
        advisor.FrameAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Drafted());
        var (client, device) = await BuildAndSeedAsync(advisor);
        var before = await BalanceAsync(client, device);

        // Act
        var response = await client.PostAsJsonAsync("/api/dilemma/frame",
            new { deviceId = device, description = "Things have been bad for months." });

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await response.Content.ReadFromJsonAsync<FrameBody>();
        body!.Balance.Should().Be(before - 1);
    }

    [Fact]
    public async Task Frame_WhenTheAdvisorFails_ShouldRefundTheCoin()
    {
        // Arrange
        var advisor = Substitute.For<IFramingAdvisor>();
        advisor.FrameAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Throws(new DecisionUnavailableException("down"));
        var (client, device) = await BuildAndSeedAsync(advisor);
        var before = await BalanceAsync(client, device);

        // Act
        var response = await client.PostAsJsonAsync("/api/dilemma/frame",
            new { deviceId = device, description = "Things have been bad for months." });

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        (await BalanceAsync(client, device)).Should().Be(before);
    }

    [Fact]
    public async Task Frame_WithNoCoins_ShouldReturn402AndNotCallTheAdvisor()
    {
        // Arrange
        var advisor = Substitute.For<IFramingAdvisor>();
        advisor.FrameAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Drafted());
        var (client, device) = await BuildAndDrainAsync(advisor);

        // Act
        var response = await client.PostAsJsonAsync("/api/dilemma/frame",
            new { deviceId = device, description = "anything" });

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.PaymentRequired);
        await advisor.DidNotReceive().FrameAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Frame_WithAnEmptyDescription_ShouldReturn400AndSpendNothing()
    {
        // Arrange
        var advisor = Substitute.For<IFramingAdvisor>();
        var (client, device) = await BuildAndSeedAsync(advisor);
        var before = await BalanceAsync(client, device);

        // Act
        var response = await client.PostAsJsonAsync("/api/dilemma/frame",
            new { deviceId = device, description = "   " });

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await BalanceAsync(client, device)).Should().Be(before);
    }

    /// <summary>
    /// Builds the real host with a caller-supplied <see cref="IFramingAdvisor"/> substituted in
    /// place of whatever the composition root would otherwise register, using
    /// <c>WithWebHostBuilder</c> rather than a constructor parameter on <see cref="CoreChoiceAppFactory"/>
    /// so that helper's existing signature (and every test that already relies on it) stays untouched.
    /// </summary>
    private static Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> BuildFactory(
        IFramingAdvisor advisor, IGeminiClient? gemini = null)
    {
        var baseFactory = new CoreChoiceAppFactory(gemini ?? Substitute.For<IGeminiClient>());
        return baseFactory.WithWebHostBuilder(builder =>
            builder.ConfigureServices(services =>
            {
                services.RemoveAll(typeof(IFramingAdvisor));
                services.AddSingleton(advisor);
            }));
    }

    private static async Task<(HttpClient Client, Guid Device)> BuildAndSeedAsync(IFramingAdvisor advisor)
    {
        var factory = BuildFactory(advisor);
        var client = factory.CreateClient();
        var device = Guid.NewGuid();
        await SeedAsync(client, device);
        return (client, device);
    }

    /// <summary>Seeds a device, then spends its coins down to zero through the existing decision endpoint.</summary>
    private static async Task<(HttpClient Client, Guid Device)> BuildAndDrainAsync(IFramingAdvisor advisor)
    {
        var gemini = Substitute.For<IGeminiClient>();
        gemini.AnalyseAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(new DecisionResult(
                new DecisionAnalysis("Option A", 70, ["because"],
                    [
                        new OptionAssessment("A", ["up"], ["down"]),
                        new OptionAssessment("B", ["up"], ["down"]),
                    ],
                    "note", false, "", false),
                new TokenUsage(10, 10, 20)));

        var factory = BuildFactory(advisor, gemini);
        var client = factory.CreateClient();
        var device = Guid.NewGuid();
        await SeedAsync(client, device);

        int balance;
        do
        {
            var response = await client.PostAsJsonAsync("/api/decisions", new
            {
                deviceId = device,
                options = new[] { "Take the job", "Stay put" },
                context = (string?)null,
                persona = "pure-logic",
                weight = 3,
                profile = (object?)null,
                framingId = (Guid?)null,
                followUpAnswered = false,
            });
            response.EnsureSuccessStatusCode();
            balance = await BalanceAsync(client, device);
        } while (balance > 0);

        return (client, device);
    }

    private static async Task SeedAsync(HttpClient client, Guid device)
    {
        var response = await client.PostAsJsonAsync("/api/coins/ensure", new { deviceId = device });
        response.EnsureSuccessStatusCode();
    }

    private static async Task<int> BalanceAsync(HttpClient client, Guid device)
    {
        var response = await client.GetFromJsonAsync<BalanceDto>($"/api/coins/{device}");
        return response!.Balance;
    }

    private sealed record FrameBody(
        Guid FramingId, List<string> Options, bool Interpersonal,
        bool ContextThin, string? ContextPrompt, int Balance);

    private sealed record BalanceDto(Guid DeviceId, int Balance);
}
