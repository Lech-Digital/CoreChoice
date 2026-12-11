using System.Net;
using System.Net.Http.Json;
using CoreChoice.Ai;
using CoreChoice.Application;
using CoreChoice.Domain;
using CoreChoice.Server.Services;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace CoreChoice.Server.Tests.Endpoints;

public class FramingEndpointTests
{
    private static FramedDilemma Drafted() =>
        new(["Leave now", "Stay and set a deadline"], RelationshipContext: RelationshipContext.DeepEntanglement,
            HarmDirection: HarmDirection.Unclear, ContextThin: true,
            ContextPrompt: "How long has this been going on?",
            Usage: new TokenUsage(40, 30, 70));

    [Fact]
    public async Task Frame_ShouldSpendExactlyOneCoin()
    {
        // Arrange
        var advisor = Substitute.For<IFramingAdvisor>();
        advisor.FrameAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>()).Returns(Drafted());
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
        advisor.FrameAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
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
    public async Task Frame_WhenTheAdvisorFailsAndTheRefundThrows_ShouldStillReturnServiceUnavailableAndLog()
    {
        // Arrange — mirrors DecisionEndpointTests' equivalent for Fix 6: the three refunds in
        // FramingEndpoint's catch blocks were unguarded, so a refund that itself throws turned a
        // handled 503 into a bare 500 AND kept the user's coin. Guarding it through the shared
        // CompensationGuard (same one DecisionEndpoint uses) must preserve the original status and
        // log the compensation failure loudly instead of swallowing it silently.
        var advisor = Substitute.For<IFramingAdvisor>();
        advisor.FrameAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Throws(new DecisionUnavailableException("down"));

        var baseFactory = new CoreChoiceAppFactory(Substitute.For<IGeminiClient>());
        var factory = baseFactory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.RemoveAll(typeof(IFramingAdvisor));
            services.AddSingleton(advisor);
            services.RemoveAll(typeof(ICoinStore));
            services.AddSingleton<ICoinStore>(sp =>
                new ThrowingRefundCoinStore(new SqliteCoinStore(
                    sp.GetRequiredService<Microsoft.EntityFrameworkCore.IDbContextFactory<Server.Data.ServerDbContext>>())));
        }));
        var client = factory.CreateClient();
        var device = Guid.NewGuid();
        await SeedAsync(client, device);

        // Act
        var response = await client.PostAsJsonAsync("/api/dilemma/frame",
            new { deviceId = device, description = "Things have been bad for months." });

        // Assert — the specific status the endpoint had already decided on survives a refund that
        // itself blew up, exactly like DecisionEndpoint's equivalent case.
        response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable,
            "a failing compensating action must never turn a handled 503 into a bare 500");
        baseFactory.Logs.Messages.Should().Contain(m => m.Contains("Failed to compensate"),
            "a failure to compensate must be logged loudly, not swallowed silently");
    }

    /// <summary>
    /// Delegates everything to a real <see cref="ICoinStore"/> except <see cref="RefundAsync"/>,
    /// which always throws — standing in for a refund that itself fails, so the CompensationGuard
    /// around it can be exercised without a mocking framework that would need to generate a
    /// dynamic proxy for an internal interface. Same shape as DecisionEndpointTests' own copy.
    /// </summary>
    private sealed class ThrowingRefundCoinStore(ICoinStore inner) : ICoinStore
    {
        public Task<int> GetBalanceAsync(Guid deviceId, CancellationToken ct = default) =>
            inner.GetBalanceAsync(deviceId, ct);

        public Task<int> EnsureDeviceAsync(Guid deviceId, int initialCoins, CancellationToken ct = default) =>
            inner.EnsureDeviceAsync(deviceId, initialCoins, ct);

        public Task<bool> TrySpendAsync(Guid deviceId, int amount, CancellationToken ct = default) =>
            inner.TrySpendAsync(deviceId, amount, ct);

        public Task RefundAsync(Guid deviceId, int amount, CancellationToken ct = default) =>
            throw new InvalidOperationException("simulated refund failure");

        public Task<int> GrantAsync(Guid deviceId, int amount, CancellationToken ct = default) =>
            inner.GrantAsync(deviceId, amount, ct);
    }

    [Fact]
    public async Task Frame_WhenTheDescriptionDisclosesHarmAndThePostRefundBalanceReadThrows_ShouldRefundExactlyOnce()
    {
        // Arrange — the reviewer's finding, mirrored from DecisionEndpoint: CompensationGuard.RunAsync
        // runs the refund, then the balance read that follows it (inside the same try) can itself
        // throw — e.g. a locked or failed SQLite file. Before the fix that fell into the catch-all,
        // which called RefundAsync a SECOND time, minting a coin nobody paid for.
        var advisor = Substitute.For<IFramingAdvisor>();
        advisor.FrameAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>()).Returns(
            new FramedDilemma(["Leave now", "Stay"], RelationshipContext.HarmOrCoercion,
                HarmDirection.Unclear, false, null, new TokenUsage(40, 30, 70)));

        var baseFactory = new CoreChoiceAppFactory(Substitute.For<IGeminiClient>());
        ThrowOnceOnGetBalanceCoinStore? decorated = null;
        var factory = baseFactory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.RemoveAll(typeof(IFramingAdvisor));
            services.AddSingleton(advisor);
            services.RemoveAll(typeof(ICoinStore));
            services.AddSingleton<ICoinStore>(sp =>
            {
                decorated = new ThrowOnceOnGetBalanceCoinStore(new SqliteCoinStore(
                    sp.GetRequiredService<Microsoft.EntityFrameworkCore.IDbContextFactory<Server.Data.ServerDbContext>>()));
                return decorated;
            });
        }));

        var client = factory.CreateClient();
        var device = Guid.NewGuid();
        await SeedAsync(client, device); // balance = 5; nothing here calls GetBalanceAsync

        // Act
        HttpResponseMessage? response = null;
        try
        {
            response = await client.PostAsJsonAsync("/api/dilemma/frame",
                new { deviceId = device, description = "He grabbed me by the throat again last night." });
        }
        catch (HttpRequestException)
        {
            // An unhandled exception may surface as a broken response rather than a status code,
            // depending on the host.
        }

        // Assert
        if (response is not null)
            response.IsSuccessStatusCode.Should().BeFalse(
                "the post-refund balance read failed, so this attempt did not complete normally");

        (await client.GetFromJsonAsync<BalanceDto>($"/api/coins/{device}"))!.Balance.Should().Be(5,
            "the coin was spent once and refunded once — a double refund would mint a coin nobody " +
            "paid for, leaving a balance greater than what a single refund produces");
        decorated!.RefundCallCount.Should().Be(1,
            "the compensated flag must stop the catch-all from refunding a second time");
        (await ReceiptCountAsync(factory)).Should().Be(0,
            "a refusal must never leave a receipt behind, whichever branch ultimately handles it");
    }

    /// <summary>
    /// Delegates everything to a real <see cref="ICoinStore"/> except <see cref="GetBalanceAsync"/>,
    /// whose FIRST call throws — standing in for the post-refund balance read failing (e.g. a locked
    /// or failed SQLite file), the exact trigger in the reviewer's finding. Every call after the
    /// first delegates normally, so a balance check made after the request completes sees the real,
    /// persisted balance rather than throwing forever. Also counts <see cref="RefundAsync"/>
    /// invocations so a test can assert the refund ran exactly once. Same shape as
    /// DecisionEndpointTests' own copy.
    /// </summary>
    private sealed class ThrowOnceOnGetBalanceCoinStore(ICoinStore inner) : ICoinStore
    {
        private int _getBalanceCalls;

        public int RefundCallCount { get; private set; }

        public Task<int> GetBalanceAsync(Guid deviceId, CancellationToken ct = default)
        {
            if (++_getBalanceCalls == 1)
                throw new InvalidOperationException("simulated balance-read failure (e.g. locked SQLite)");
            return inner.GetBalanceAsync(deviceId, ct);
        }

        public Task<int> EnsureDeviceAsync(Guid deviceId, int initialCoins, CancellationToken ct = default) =>
            inner.EnsureDeviceAsync(deviceId, initialCoins, ct);

        public Task<bool> TrySpendAsync(Guid deviceId, int amount, CancellationToken ct = default) =>
            inner.TrySpendAsync(deviceId, amount, ct);

        public Task RefundAsync(Guid deviceId, int amount, CancellationToken ct = default)
        {
            RefundCallCount++;
            return inner.RefundAsync(deviceId, amount, ct);
        }

        public Task<int> GrantAsync(Guid deviceId, int amount, CancellationToken ct = default) =>
            inner.GrantAsync(deviceId, amount, ct);
    }

    [Fact]
    public async Task Frame_WithNoCoins_ShouldReturn402AndNotCallTheAdvisor()
    {
        // Arrange
        var advisor = Substitute.For<IFramingAdvisor>();
        advisor.FrameAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>()).Returns(Drafted());
        var (client, device) = await BuildAndDrainAsync(advisor);

        // Act
        var response = await client.PostAsJsonAsync("/api/dilemma/frame",
            new { deviceId = device, description = "anything" });

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.PaymentRequired);
        await advisor.DidNotReceive().FrameAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>());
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
                    "note", false, "", RelationshipContext.None, HarmDirection.Unclear, []),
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

    [Fact]
    public async Task Frame_WhenTheDescriptionDisclosesHarm_ShouldRefundAndIssueNoReceipt()
    {
        // Arrange — catching it here is the cheap path: the person never picks a persona and never
        // reaches the analysis call at all.
        var advisor = Substitute.For<IFramingAdvisor>();
        advisor.FrameAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>()).Returns(
            new FramedDilemma(["Leave now", "Stay"], RelationshipContext.HarmOrCoercion,
                HarmDirection.Unclear, false, null, new TokenUsage(40, 30, 70)));
        var factory = BuildFactory(advisor);
        var client = factory.CreateClient();
        var device = Guid.NewGuid();
        await SeedAsync(client, device);
        var before = await BalanceAsync(client, device);

        // Act
        var response = await client.PostAsJsonAsync("/api/dilemma/frame",
            new { deviceId = device, description = "He grabbed me by the throat again last night." });

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await BalanceAsync(client, device)).Should().Be(before,
            "a refusal drafted no options the person can use and must cost nothing");
        (await ReceiptCountAsync(factory)).Should().Be(0,
            "a receipt is worth a coin, and issuing one here would both charge and refuse");
    }

    [Fact]
    public async Task Frame_WhenTheDescriptionDisclosesHarm_ShouldReturnSupportAndNoDraftedOptions()
    {
        // Arrange — the drafted options are the thing being refused; handing them back would let
        // the person carry them straight to the typed path.
        var advisor = Substitute.For<IFramingAdvisor>();
        advisor.FrameAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>()).Returns(
            new FramedDilemma(["Leave now", "Stay"], RelationshipContext.HarmOrCoercion,
                HarmDirection.TowardUser, true, "How long has this been going on?",
                new TokenUsage(40, 30, 70)));
        var (client, device) = await BuildAndSeedAsync(advisor);

        // Act
        var response = await client.PostAsJsonAsync("/api/dilemma/frame",
            new { deviceId = device, description = "He grabbed me by the throat again last night." });

        // Assert
        var body = await response.Content.ReadFromJsonAsync<FrameBody>();
        body!.Kind.Should().Be("support");
        body.Support!.Kind.Should().Be("harm");
        body.Support.Direction.Should().Be("toward_user");
        body.FramingId.Should().Be(Guid.Empty);
        body.Options.Should().BeEmpty();
        body.ContextPrompt.Should().BeNull();
    }

    [Fact]
    public async Task Frame_OnAnOrdinaryDescription_ShouldReportTheClassificationOnTheWire()
    {
        // Arrange
        var advisor = Substitute.For<IFramingAdvisor>();
        advisor.FrameAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>()).Returns(Drafted());
        var (client, device) = await BuildAndSeedAsync(advisor);

        // Act
        var response = await client.PostAsJsonAsync("/api/dilemma/frame",
            new { deviceId = device, description = "Things have been bad for months." });

        // Assert
        var body = await response.Content.ReadFromJsonAsync<FrameBody>();
        body!.Kind.Should().Be("framing");
        body.RelationshipContext.Should().Be("deep_entanglement");
        body.Support.Should().BeNull();
    }

    private static async Task<int> ReceiptCountAsync(
        Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> factory)
    {
        using var scope = factory.Services.CreateScope();
        var dbFactory = scope.ServiceProvider
            .GetRequiredService<Microsoft.EntityFrameworkCore.IDbContextFactory<Server.Data.ServerDbContext>>();
        await using var db = await dbFactory.CreateDbContextAsync();
        return await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions
            .CountAsync(db.FramingReceipts);
    }

    private static async Task<int> BalanceAsync(HttpClient client, Guid device)
    {
        var response = await client.GetFromJsonAsync<BalanceDto>($"/api/coins/{device}");
        return response!.Balance;
    }

    private sealed record SupportDto(string Kind, string? Direction);

    private sealed record FrameBody(
        string Kind, Guid FramingId, List<string> Options, string RelationshipContext,
        bool Interpersonal, bool ContextThin, string? ContextPrompt,
        SupportDto? Support, int Balance);

    private sealed record BalanceDto(Guid DeviceId, int Balance);
}
