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

public class DecisionEndpointTests
{
    private static DecisionResult Ok() => new(
        new DecisionAnalysis("Option A", 70, ["because"],
            [
                new OptionAssessment("A", ["up"], ["down"]),
                new OptionAssessment("B", ["up"], ["down"]),
            ],
            "note", true, "", RelationshipContext.None, HarmDirection.Unclear, []),
        new TokenUsage(100, 50, 150));

    private static object Body(
        Guid device, string persona = "pure-logic", int weight = 3, object? profile = null,
        Guid? framingId = null) =>
        new
        {
            deviceId = device,
            options = new[] { "Take the job", "Stay put" },
            context = (string?)null,
            persona,
            weight,
            profile,
            framingId,
            followUpAnswered = false,
        };

    private static object Profile() =>
        new { openness = 80, conscientiousness = 50, extraversion = 30, agreeableness = 60, neuroticism = 40 };

    private static async Task<(HttpClient Client, IGeminiClient Gemini)> BuildAsync(IGeminiClient? gemini = null)
    {
        gemini ??= Substitute.For<IGeminiClient>();
        var factory = new CoreChoiceAppFactory(gemini);
        var client = factory.CreateClient();

        // Seed the device's coins through the real endpoint.
        return (client, gemini);
    }

    private static async Task SeedAsync(HttpClient client, Guid device)
    {
        var response = await client.PostAsJsonAsync("/api/coins/ensure", new { deviceId = device });
        response.EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task Generate_WithCoinsAndAProfile_ShouldReturnAPersonalizedAnalysis()
    {
        // Arrange
        var gemini = Substitute.For<IGeminiClient>();
        gemini.AnalyseAsync(default!, default!, default, default).ReturnsForAnyArgs(Ok());
        var (client, _) = await BuildAsync(gemini);
        var device = Guid.NewGuid();
        await SeedAsync(client, device);

        // Act
        var response = await client.PostAsJsonAsync("/api/decisions", Body(device, profile: Profile()));

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await response.Content.ReadFromJsonAsync<DecisionResponseDto>();
        body!.Recommendation.Should().Be("Option A");
        body.Personalized.Should().BeTrue();
        body.Balance.Should().Be(4, "one coin was spent from the five seeded");
    }

    [Fact]
    public async Task Generate_WithoutAProfile_ShouldStillAnswerAndCostACoin()
    {
        // Arrange
        var gemini = Substitute.For<IGeminiClient>();
        gemini.AnalyseAsync(default!, default!, default, default).ReturnsForAnyArgs(Ok());
        var (client, _) = await BuildAsync(gemini);
        var device = Guid.NewGuid();
        await SeedAsync(client, device);

        // Act
        var response = await client.PostAsJsonAsync("/api/decisions", Body(device));

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadFromJsonAsync<DecisionResponseDto>())!.Balance.Should().Be(4);
    }

    [Fact]
    public async Task Generate_WithNoCoins_ShouldReturnPaymentRequiredAndNotCallGemini()
    {
        // Arrange
        var gemini = Substitute.For<IGeminiClient>();
        var (client, _) = await BuildAsync(gemini);
        var device = Guid.NewGuid();   // never seeded, so the balance is zero

        // Act
        var response = await client.PostAsJsonAsync("/api/decisions", Body(device));

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.PaymentRequired);
        await gemini.DidNotReceiveWithAnyArgs().AnalyseAsync(default!, default!, default, default);
    }

    [Fact]
    public async Task Generate_WhenGeminiIsUnavailable_ShouldRefundTheCoin()
    {
        // Arrange
        var gemini = Substitute.For<IGeminiClient>();
        gemini.AnalyseAsync(default!, default!, default, default)
            .ThrowsAsyncForAnyArgs(new DecisionUnavailableException("down"));
        var (client, _) = await BuildAsync(gemini);
        var device = Guid.NewGuid();
        await SeedAsync(client, device);

        // Act
        var response = await client.PostAsJsonAsync("/api/decisions", Body(device));

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        var balance = await client.GetFromJsonAsync<BalanceDto>($"/api/coins/{device}");
        balance!.Balance.Should().Be(5, "a server-side failure must not cost the person a coin");
    }

    [Fact]
    public async Task Generate_WhenGeminiIsUnavailableAndTheFailureLogWriteThrows_ShouldStillReturnServiceUnavailable()
    {
        // Arrange — M-4/Fix 5 from the final review: the failure-path LogUsageAsync call happens
        // before the response is returned, so if it throws, an unguarded call falls through to the
        // catch-all and the person sees a 500 instead of the specific status the spec promises. The
        // refund already happened first, so no money is at risk — only the status code would be
        // wrong. The interceptor throws on the UsageLogs insert that the failure path writes.
        var gemini = Substitute.For<IGeminiClient>();
        gemini.AnalyseAsync(default!, default!, default, default)
            .ThrowsAsyncForAnyArgs(new DecisionUnavailableException("down"));
        var factory = new CoreChoiceAppFactory(gemini, new ThrowOnUsageLogInsertInterceptor());
        var client = factory.CreateClient();
        var device = Guid.NewGuid();
        await SeedAsync(client, device);

        // Act
        var response = await client.PostAsJsonAsync("/api/decisions", Body(device));

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable,
            "a logging failure must never downgrade the specific status the endpoint already decided on");
        var balance = await client.GetFromJsonAsync<BalanceDto>($"/api/coins/{device}");
        balance!.Balance.Should().Be(5, "the refund does not depend on the log write succeeding");
    }

    [Fact]
    public async Task Generate_WhenTheModelReturnsGarbage_ShouldRefundAndReturnBadGateway()
    {
        // Arrange
        var gemini = Substitute.For<IGeminiClient>();
        gemini.AnalyseAsync(default!, default!, default, default)
            .ThrowsAsyncForAnyArgs(new MalformedAdvisorResponseException("nope"));
        var (client, _) = await BuildAsync(gemini);
        var device = Guid.NewGuid();
        await SeedAsync(client, device);

        // Act
        var response = await client.PostAsJsonAsync("/api/decisions", Body(device));

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.BadGateway);
        (await client.GetFromJsonAsync<BalanceDto>($"/api/coins/{device}"))!.Balance.Should().Be(5);
    }

    [Fact]
    public async Task Generate_WithAnUnknownPersona_ShouldReturnBadRequestWithoutSpending()
    {
        // Arrange
        var gemini = Substitute.For<IGeminiClient>();
        var (client, _) = await BuildAsync(gemini);
        var device = Guid.NewGuid();
        await SeedAsync(client, device);

        // Act
        var response = await client.PostAsJsonAsync("/api/decisions", Body(device, persona: "no-such-persona"));

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await client.GetFromJsonAsync<BalanceDto>($"/api/coins/{device}"))!.Balance.Should().Be(5);
        await gemini.DidNotReceiveWithAnyArgs().AnalyseAsync(default!, default!, default, default);
    }

    [Theory]
    [InlineData("", "Stay put", 3)]
    [InlineData("Take the job", "", 3)]
    [InlineData("Take the job", "Stay put", 0)]
    [InlineData("Take the job", "Stay put", 6)]
    public async Task Generate_WithInvalidInput_ShouldReturnBadRequestWithoutSpending(string a, string b, int weight)
    {
        // Arrange
        var gemini = Substitute.For<IGeminiClient>();
        var (client, _) = await BuildAsync(gemini);
        var device = Guid.NewGuid();
        await SeedAsync(client, device);

        // Act
        var response = await client.PostAsJsonAsync("/api/decisions",
            new
            {
                deviceId = device, options = new[] { a, b }, context = (string?)null,
                persona = "pure-logic", weight, profile = (object?)null,
                framingId = (Guid?)null, followUpAnswered = false,
            });

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await client.GetFromJsonAsync<BalanceDto>($"/api/coins/{device}"))!.Balance.Should().Be(5);
    }

    [Fact]
    public async Task Generate_OnSuccess_ShouldRecordTheTokenCountsAndPromptVersion()
    {
        // Arrange
        var gemini = Substitute.For<IGeminiClient>();
        gemini.AnalyseAsync(default!, default!, default, default).ReturnsForAnyArgs(Ok());
        var factory = new CoreChoiceAppFactory(gemini);
        var client = factory.CreateClient();
        var device = Guid.NewGuid();
        await SeedAsync(client, device);

        // Act
        await client.PostAsJsonAsync("/api/decisions", Body(device, profile: Profile()));

        // Assert
        var log = await SingleUsageLogAsync(factory);

        log.PromptTokens.Should().Be(100);
        log.OutputTokens.Should().Be(50);
        log.TotalTokens.Should().Be(150);
        log.PersonaId.Should().Be("pure-logic");
        log.PromptVersion.Should().Be(2);
        log.Success.Should().BeTrue();
        log.DeviceHash.Should().NotBe(device.ToString(), "the raw device id must not be stored");
    }

    [Fact]
    public async Task Generate_WhenTheModelReturnsGarbage_ShouldRecordAFailedUsageRow()
    {
        // Arrange
        var gemini = Substitute.For<IGeminiClient>();
        gemini.AnalyseAsync(default!, default!, default, default)
            .ThrowsAsyncForAnyArgs(new MalformedAdvisorResponseException("nope"));
        var factory = new CoreChoiceAppFactory(gemini);
        var client = factory.CreateClient();
        var device = Guid.NewGuid();
        await SeedAsync(client, device);

        // Act
        await client.PostAsJsonAsync("/api/decisions", Body(device));

        // Assert — the failed generation is still cost-accounted, at zero tokens.
        var log = await SingleUsageLogAsync(factory);
        log.Success.Should().BeFalse();
        log.TotalTokens.Should().Be(0);
        log.PersonaId.Should().Be("pure-logic");
        log.PromptVersion.Should().Be(2);
    }

    [Fact]
    public async Task Generate_WhenGeminiIsUnavailable_ShouldRecordAFailedUsageRow()
    {
        // Arrange
        var gemini = Substitute.For<IGeminiClient>();
        gemini.AnalyseAsync(default!, default!, default, default)
            .ThrowsAsyncForAnyArgs(new DecisionUnavailableException("down"));
        var factory = new CoreChoiceAppFactory(gemini);
        var client = factory.CreateClient();
        var device = Guid.NewGuid();
        await SeedAsync(client, device);

        // Act
        await client.PostAsJsonAsync("/api/decisions", Body(device));

        // Assert
        var log = await SingleUsageLogAsync(factory);
        log.Success.Should().BeFalse();
        log.TotalTokens.Should().Be(0);
        log.PersonaId.Should().Be("pure-logic");
        log.PromptVersion.Should().Be(2);
    }

    [Fact]
    public async Task Generate_WhenTheCallerDisconnectsAfterGeminiAnswers_ShouldStillRefundTheCoin()
    {
        // Arrange — the worst variant from the review: the advisor has already answered (Gemini is
        // paid for) at the moment the caller's connection dies. The fake advisor cancels the
        // client's own token — which the in-memory TestServer propagates onto the server's
        // RequestAborted/`ct` — right before it hands back a result, simulating the disconnect
        // landing between "Gemini answered" and "we finished logging it".
        using var cts = new CancellationTokenSource();
        var gemini = Substitute.For<IGeminiClient>();
        gemini.AnalyseAsync(default!, default!, default, default).ReturnsForAnyArgs(_ =>
        {
            cts.Cancel();
            return Task.FromResult(Ok());
        });
        var (client, _) = await BuildAsync(gemini);
        var device = Guid.NewGuid();
        await SeedAsync(client, device);

        // Act
        try
        {
            await client.PostAsJsonAsync("/api/decisions", Body(device), cts.Token);
        }
        catch (OperationCanceledException)
        {
            // Expected: the caller's own token was cancelled mid-flight.
        }
        catch (HttpRequestException)
        {
            // Some transports surface the cancellation wrapped in this instead.
        }

        // Assert
        var balance = await client.GetFromJsonAsync<BalanceDto>($"/api/coins/{device}");
        balance!.Balance.Should().Be(5,
            "a caller disconnect must not burn the coin the refund exists to return");
    }

    [Fact]
    public async Task Generate_WhenTheAdvisorThrowsSomethingUnexpected_ShouldRefundAndNotReturnSuccess()
    {
        // Arrange — neither DecisionUnavailableException nor MalformedAdvisorResponseException: an
        // exception type the catch-all, not the two typed handlers, is responsible for.
        var gemini = Substitute.For<IGeminiClient>();
        gemini.AnalyseAsync(default!, default!, default, default)
            .ThrowsAsyncForAnyArgs(new InvalidOperationException("boom"));
        var (client, _) = await BuildAsync(gemini);
        var device = Guid.NewGuid();
        await SeedAsync(client, device);

        // Act
        HttpResponseMessage? response = null;
        try
        {
            response = await client.PostAsJsonAsync("/api/decisions", Body(device));
        }
        catch (HttpRequestException)
        {
            // An unhandled exception may surface as a broken response rather than a status code,
            // depending on the host; either way it must not be a 2xx.
        }

        // Assert
        if (response is not null)
            response.IsSuccessStatusCode.Should().BeFalse(
                "an unexpected failure must never look like success");

        (await client.GetFromJsonAsync<BalanceDto>($"/api/coins/{device}"))!.Balance.Should().Be(5,
            "the catch-all must refund even when it does not know what went wrong");
    }

    [Fact]
    public async Task Generate_WithAProfile_ShouldPassTheProfileAndDilemmaToTheAdvisor()
    {
        // Arrange
        var gemini = Substitute.For<IGeminiClient>();
        gemini.AnalyseAsync(default!, default!, default, default).ReturnsForAnyArgs(Ok());
        var (client, _) = await BuildAsync(gemini);
        var device = Guid.NewGuid();
        await SeedAsync(client, device);

        // Act
        await client.PostAsJsonAsync("/api/decisions", Body(device, profile: Profile()));

        // Assert — the profile actually shaped the system prompt, and the dilemma actually reached
        // the fenced user block, rather than the endpoint quietly ignoring both.
        await gemini.Received(1).AnalyseAsync(
            Arg.Is<string>(s => s.Contains("openness: 80", StringComparison.Ordinal)),
            Arg.Is<string>(u => u.Contains("Take the job", StringComparison.Ordinal)
                && u.Contains("Stay put", StringComparison.Ordinal)),
            true,
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Generate_WithoutAProfile_ShouldTellTheAdvisorNoProfileExistsButStillPassTheDilemma()
    {
        // Arrange
        var gemini = Substitute.For<IGeminiClient>();
        gemini.AnalyseAsync(default!, default!, default, default).ReturnsForAnyArgs(Ok());
        var (client, _) = await BuildAsync(gemini);
        var device = Guid.NewGuid();
        await SeedAsync(client, device);

        // Act
        await client.PostAsJsonAsync("/api/decisions", Body(device));

        // Assert
        await gemini.Received(1).AnalyseAsync(
            Arg.Is<string>(s => s.Contains("has not taken the personality test", StringComparison.Ordinal)),
            Arg.Is<string>(u => u.Contains("Take the job", StringComparison.Ordinal)
                && u.Contains("Stay put", StringComparison.Ordinal)),
            false,
            Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(150)]
    [InlineData(-1)]
    public async Task Generate_WithAnOutOfRangeTraitScore_ShouldReturnBadRequestWithoutSpending(int trait)
    {
        // Arrange
        var gemini = Substitute.For<IGeminiClient>();
        var (client, _) = await BuildAsync(gemini);
        var device = Guid.NewGuid();
        await SeedAsync(client, device);
        var badProfile = new { openness = trait, conscientiousness = 50, extraversion = 30, agreeableness = 60, neuroticism = 40 };

        // Act
        var response = await client.PostAsJsonAsync("/api/decisions", Body(device, profile: badProfile));

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await client.GetFromJsonAsync<BalanceDto>($"/api/coins/{device}"))!.Balance.Should().Be(5);
        await gemini.DidNotReceiveWithAnyArgs().AnalyseAsync(default!, default!, default, default);
    }

    [Fact]
    public async Task Generate_WithAnOversizedOption_ShouldReturnBadRequestWithoutSpending()
    {
        // Arrange
        var gemini = Substitute.For<IGeminiClient>();
        var (client, _) = await BuildAsync(gemini);
        var device = Guid.NewGuid();
        await SeedAsync(client, device);
        var oversized = new string('a', Dilemma.MaxOptionLength + 1);

        // Act
        var response = await client.PostAsJsonAsync("/api/decisions",
            new
            {
                deviceId = device, options = new[] { oversized, "Stay put" }, context = (string?)null,
                persona = "pure-logic", weight = 3, profile = (object?)null,
                framingId = (Guid?)null, followUpAnswered = false,
            });

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await client.GetFromJsonAsync<BalanceDto>($"/api/coins/{device}"))!.Balance.Should().Be(5);
        await gemini.DidNotReceiveWithAnyArgs().AnalyseAsync(default!, default!, default, default);
    }

    [Fact]
    public async Task Generate_WithAnUnparseableBody_ShouldReturnBadRequestWithoutSpending()
    {
        // Arrange
        var gemini = Substitute.For<IGeminiClient>();
        var (client, _) = await BuildAsync(gemini);
        var device = Guid.NewGuid();
        await SeedAsync(client, device);

        // Act
        var response = await client.PostAsync("/api/decisions",
            new StringContent("{ this is not json", System.Text.Encoding.UTF8, "application/json"));

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await client.GetFromJsonAsync<BalanceDto>($"/api/coins/{device}"))!.Balance.Should().Be(5);
        await gemini.DidNotReceiveWithAnyArgs().AnalyseAsync(default!, default!, default, default);
    }

    [Fact]
    public async Task Generate_WhenTheModelReportsNotInterpersonal_ShouldLeaveConfidenceAlone()
    {
        // Arrange
        var gemini = Substitute.For<IGeminiClient>();
        gemini.AnalyseAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(new DecisionResult(
                new DecisionAnalysis("Take the job", 88, ["because"],
                    [new OptionAssessment("Take it", [], []), new OptionAssessment("Stay", [], [])],
                    "", false, "", RelationshipContext.None, HarmDirection.Unclear, []),
                new TokenUsage(100, 50, 150)));
        var (client, device) = await BuildAndSeedAsync(gemini);

        // Act
        var response = await client.PostAsJsonAsync("/api/decisions", Body(device));
        var body = await response.Content.ReadFromJsonAsync<DecisionBody>();

        // Assert
        body!.Confidence.Should().Be(88);
    }

    [Fact]
    public async Task Generate_WhenThePrepaidReceiptIsInterpersonal_ShouldClampToSeventyFiveEvenWhenTheModelSaysOtherwise()
    {
        // Arrange — this defends the invariant that a server-side classification (the framing
        // receipt) clamps confidence even when the model itself reports interpersonal: false. The
        // clamp must fire on EITHER the receipt or the model saying so — the model's word can only
        // add caution, never remove a clamp the receipt already earned. Under the categorical
        // ceiling, "interpersonal" now maps to DeepEntanglement, whose ceiling is 75.
        var gemini = Substitute.For<IGeminiClient>();
        gemini.AnalyseAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(new DecisionResult(
                new DecisionAnalysis("Leave", 95, ["because"],
                    [new OptionAssessment("Leave", [], []), new OptionAssessment("Stay", [], [])],
                    "", false, "", RelationshipContext.None, HarmDirection.Unclear, []), // model reports None — ignoring the clause
                new TokenUsage(100, 50, 150)));
        var (client, device, framingId) = await FramedAsync(gemini, interpersonal: true);

        // Act
        var response = await client.PostAsJsonAsync("/api/decisions", Body(device, framingId: framingId));
        var body = await response.Content.ReadFromJsonAsync<DecisionBody>();

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        body!.Confidence.Should().Be(75,
            "the receipt's classification must clamp confidence to the DeepEntanglement ceiling " +
            "even when the model reports interpersonal: false");
    }

    [Fact]
    public async Task Generate_WhenThereIsNoReceiptButTheModelReportsInterpersonal_ShouldStillClampToSeventyFive()
    {
        // Arrange — the no-framing-receipt path has no server-side classification of its own, so
        // the model's self-report is the only signal available. The clamp must still fire on that
        // signal alone: the point of a ceiling the model cannot decline is exactly that its own
        // report is enough to trigger one, even without a receipt behind it.
        var gemini = Substitute.For<IGeminiClient>();
        gemini.AnalyseAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(new DecisionResult(
                new DecisionAnalysis("Leave", 95, ["because"],
                    [new OptionAssessment("Leave", [], []), new OptionAssessment("Stay", [], [])],
                    "", false, "", RelationshipContext.DeepEntanglement, HarmDirection.Unclear, []), // model reports DeepEntanglement, no framing receipt behind it
                new TokenUsage(100, 50, 150)));
        var (client, device) = await BuildAndSeedAsync(gemini);

        // Act
        var response = await client.PostAsJsonAsync("/api/decisions", Body(device));
        var body = await response.Content.ReadFromJsonAsync<DecisionBody>();

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        body!.Confidence.Should().Be(75,
            "the model's own interpersonal report must still be clamped even with no framing " +
            "receipt to back it");
    }

    [Fact]
    public async Task Generate_WhenGeminiIsUnavailableAndTheRefundThrows_ShouldStillReturnServiceUnavailable()
    {
        // Arrange — Fix 6 from the final review: RefundAsync/RestoreAsync were themselves
        // unguarded, so a failing compensating action turned a handled 502/503 into a bare 500 AND
        // left the receipt/coin unrecovered. The refund must never be allowed to change the
        // response status; the failure to compensate is logged loudly instead.
        var gemini = Substitute.For<IGeminiClient>();
        gemini.AnalyseAsync(default!, default!, default, default)
            .ThrowsAsyncForAnyArgs(new DecisionUnavailableException("down"));

        var baseFactory = new CoreChoiceAppFactory(gemini);
        var factory = baseFactory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.RemoveAll(typeof(ICoinStore));
            services.AddSingleton<ICoinStore>(sp =>
                new ThrowingRefundCoinStore(new SqliteCoinStore(
                    sp.GetRequiredService<Microsoft.EntityFrameworkCore.IDbContextFactory<Server.Data.ServerDbContext>>())));
        }));
        var client = factory.CreateClient();
        var device = Guid.NewGuid();
        await SeedAsync(client, device);

        // Act
        var response = await client.PostAsJsonAsync("/api/decisions", Body(device));

        // Assert — the specific status the endpoint had already decided on survives a refund that
        // itself blew up.
        response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable,
            "a failing compensating action must never turn a handled 503 into a bare 500");
        baseFactory.Logs.Messages.Should().Contain(m => m.Contains("Failed to compensate"),
            "a failure to compensate must be logged loudly, not swallowed silently");
    }

    [Fact]
    public async Task Generate_WhenPrepaidAndTheAdvisorFailsAndTheRestoreThrows_ShouldStillReturnServiceUnavailable()
    {
        // Arrange — same as above, for the prepaid path's compensating action (restoring the
        // receipt) instead of a coin refund.
        var gemini = Substitute.For<IGeminiClient>();
        gemini.AnalyseAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Throws(new DecisionUnavailableException("down"));

        var advisor = Substitute.For<IFramingAdvisor>();
        advisor.FrameAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(new FramedDilemma(
                ["Take the job", "Stay put"], RelationshipContext.None, HarmDirection.Unclear, false, null, TokenUsage.Empty));

        var baseFactory = new CoreChoiceAppFactory(gemini);
        var factory = baseFactory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.RemoveAll(typeof(IFramingAdvisor));
            services.AddSingleton(advisor);
            services.RemoveAll(typeof(IFramingReceiptStore));
            services.AddSingleton<IFramingReceiptStore>(sp =>
                new ThrowingRestoreFramingReceiptStore(new SqliteFramingReceiptStore(
                    sp.GetRequiredService<Microsoft.EntityFrameworkCore.IDbContextFactory<Server.Data.ServerDbContext>>(),
                    sp.GetRequiredService<IClientIpHasher>())));
        }));
        var client = factory.CreateClient();
        var device = Guid.NewGuid();
        await SeedAsync(client, device);

        var framed = await client.PostAsJsonAsync("/api/dilemma/frame",
            new { deviceId = device, description = "Should I take the job in Berlin or stay put?" });
        framed.EnsureSuccessStatusCode();
        var framingId = (await framed.Content.ReadFromJsonAsync<FrameResponseDto>())!.FramingId;

        // Act
        var response = await client.PostAsJsonAsync("/api/decisions", Body(device, framingId: framingId));

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable,
            "a failing compensating action must never turn a handled 503 into a bare 500");
        baseFactory.Logs.Messages.Should().Contain(m => m.Contains("Failed to compensate"),
            "a failure to compensate must be logged loudly, not swallowed silently");
    }

    [Fact]
    public async Task Generate_WithAnUnredeemedFramingId_ShouldNotSpendACoin()
    {
        // Arrange
        var (client, device, framingId) = await FramedAsync();
        var before = await BalanceAsync(client, device);

        // Act
        var response = await client.PostAsJsonAsync("/api/decisions", Body(device, framingId: framingId));

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await BalanceAsync(client, device)).Should().Be(before);
    }

    [Fact]
    public async Task Generate_ReusingAFramingId_ShouldSpendACoinTheSecondTime()
    {
        // Arrange
        var (client, device, framingId) = await FramedAsync();

        // Act
        await client.PostAsJsonAsync("/api/decisions", Body(device, framingId: framingId));
        var before = await BalanceAsync(client, device);
        await client.PostAsJsonAsync("/api/decisions", Body(device, framingId: framingId));

        // Assert
        (await BalanceAsync(client, device)).Should().Be(before - 1);
    }

    [Fact]
    public async Task Generate_WithEditedOptionsAndAValidReceipt_ShouldStillBeFree()
    {
        // Arrange — the coin bought the decision, not a particular wording.
        var (client, device, framingId) = await FramedAsync();
        var before = await BalanceAsync(client, device);
        var body = new
        {
            deviceId = device,
            options = new[] { "Something completely different", "And another thing" },
            context = (string?)null,
            persona = "pure-logic",
            weight = 3,
            profile = (object?)null,
            framingId,
            followUpAnswered = false,
        };

        // Act
        var response = await client.PostAsJsonAsync("/api/decisions", body);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await BalanceAsync(client, device)).Should().Be(before);
    }

    [Fact]
    public async Task Generate_WhenPrepaidAndTheAdvisorFails_ShouldNotRefundACoinItNeverSpent()
    {
        // Arrange — a prepaid analysis that fails must not mint a coin out of the refund path.
        var gemini = Substitute.For<IGeminiClient>();
        gemini.AnalyseAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Throws(new DecisionUnavailableException("down"));
        var (client, device, framingId) = await FramedAsync(gemini);
        var before = await BalanceAsync(client, device);

        // Act
        var response = await client.PostAsJsonAsync("/api/decisions", Body(device, framingId: framingId));

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        (await BalanceAsync(client, device)).Should().Be(before);
    }

    [Fact]
    public async Task Generate_WhenPrepaidAndTheAdvisorFails_ShouldRestoreTheReceiptSoTheRetryIsStillFree()
    {
        // Arrange — the receipt is the coin for a prepaid analysis: burning it because our own
        // advisor call failed would cost the person a coin on a transient outage, in their
        // disfavour, contradicting the refund invariant. The advisor throws for the first attempt,
        // then is reconfigured to succeed for the retry against the SAME framingId.
        var gemini = Substitute.For<IGeminiClient>();
        gemini.AnalyseAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Throws(new DecisionUnavailableException("down"));
        var (client, device, framingId) = await FramedAsync(gemini);

        // Act
        var firstAttempt = await client.PostAsJsonAsync("/api/decisions", Body(device, framingId: framingId));

        gemini.AnalyseAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(Ok());
        var balanceBeforeRetry = await BalanceAsync(client, device);
        var retryResponse = await client.PostAsJsonAsync("/api/decisions", Body(device, framingId: framingId));

        // Assert — the first attempt failed as expected...
        firstAttempt.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);

        // ...and the receipt was restored, so the retry against the same framingId still redeems
        // it and spends no coin.
        retryResponse.StatusCode.Should().Be(HttpStatusCode.OK,
            "the receipt was restored, so the retry must still be able to redeem it");
        (await BalanceAsync(client, device)).Should().Be(balanceBeforeRetry,
            "the retry is paid for by the restored receipt, not a fresh coin");
    }

    [Fact]
    public async Task Generate_WhenPrepaidAndTheAdvisorFails_ShouldStillNotRefundACoin()
    {
        // Arrange — both invariants must hold together: no coin refunded (none was spent at this
        // call — the framing call spent it) AND the receipt restored (covered by the sibling test
        // above). This test pins the balance half.
        var gemini = Substitute.For<IGeminiClient>();
        gemini.AnalyseAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Throws(new DecisionUnavailableException("down"));
        var (client, device, framingId) = await FramedAsync(gemini);
        var before = await BalanceAsync(client, device);

        // Act
        var response = await client.PostAsJsonAsync("/api/decisions", Body(device, framingId: framingId));

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        (await BalanceAsync(client, device)).Should().Be(before,
            "no coin was spent at analysis time, so none may be minted back by a refund");
    }

    private static async Task<int> BalanceAsync(HttpClient client, Guid device)
    {
        var response = await client.GetFromJsonAsync<BalanceDto>($"/api/coins/{device}");
        return response!.Balance;
    }

    private static async Task<(HttpClient Client, Guid Device)> BuildAndSeedAsync(IGeminiClient gemini)
    {
        var (client, _) = await BuildAsync(gemini);
        var device = Guid.NewGuid();
        await SeedAsync(client, device);
        return (client, device);
    }

    /// <summary>
    /// Builds the real host with a stubbed <see cref="IFramingAdvisor"/>, seeds a device's coins,
    /// spends one framing a receipt, and returns the client, the device id and the receipt's
    /// framing id — the starting point for every "an analysis paid for by a receipt" test below.
    /// </summary>
    private static async Task<(HttpClient Client, Guid Device, Guid FramingId)> FramedAsync(
        IGeminiClient? gemini = null, bool interpersonal = false)
    {
        if (gemini is null)
        {
            // A caller who wants a specific gemini behaviour (e.g. throwing) passes its own
            // substitute; absent that, this must succeed, or every test built on this helper would
            // hit the catch-all's refund path instead of the success path it is trying to reach.
            gemini = Substitute.For<IGeminiClient>();
            gemini.AnalyseAsync(default!, default!, default, default).ReturnsForAnyArgs(Ok());
        }

        var advisor = Substitute.For<IFramingAdvisor>();
        advisor.FrameAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(new FramedDilemma(
                ["Take the job", "Stay put"],
                interpersonal ? RelationshipContext.DeepEntanglement : RelationshipContext.None,
                HarmDirection.Unclear, false, null, TokenUsage.Empty));

        var baseFactory = new CoreChoiceAppFactory(gemini);
        var factory = baseFactory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.RemoveAll(typeof(IFramingAdvisor));
            services.AddSingleton(advisor);
        }));

        var client = factory.CreateClient();
        var device = Guid.NewGuid();
        await SeedAsync(client, device);

        var response = await client.PostAsJsonAsync("/api/dilemma/frame",
            new { deviceId = device, description = "Should I take the job in Berlin or stay put?" });
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<FrameResponseDto>();

        return (client, device, body!.FramingId);
    }

    // ---- The support path: three of the six classifications are refused, not analysed ----------

    /// <summary>
    /// A Gemini stub whose analysis reports <paramref name="context"/> (and, for harm,
    /// <paramref name="direction"/>). Everything else about the analysis is deliberately populated
    /// and plausible — that is what makes the "no analysis field leaks" assertions mean something.
    /// </summary>
    private static IGeminiClient GeminiReporting(
        RelationshipContext context,
        HarmDirection direction = HarmDirection.Unclear,
        int confidence = 90)
    {
        var gemini = Substitute.For<IGeminiClient>();
        gemini.AnalyseAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(new DecisionResult(
                new DecisionAnalysis("Leave him", confidence, ["he hit you"],
                    [new OptionAssessment("Leave", ["safe"], ["hard"]),
                     new OptionAssessment("Stay", ["familiar"], ["dangerous"])],
                    "you score high on agreeableness", true, "you have only told me your side",
                    context, direction, []),
                new TokenUsage(100, 50, 150)));
        return gemini;
    }

    /// <summary>
    /// A device that has paid for a framing and holds an unredeemed receipt carrying
    /// <paramref name="receiptContext"/>. The receipt is issued through the store directly rather
    /// than through <c>/api/dilemma/frame</c>, because the framing endpoint now refuses to issue a
    /// receipt at all for a refusal context — which is exactly the state this models: a receipt
    /// graver than what the analysis model will later report.
    /// </summary>
    private static async Task<(CoreChoiceAppFactory Factory, HttpClient Client, Guid Device, Guid FramingId)>
        PrepaidAsync(IGeminiClient gemini, RelationshipContext receiptContext)
    {
        var factory = new CoreChoiceAppFactory(gemini);
        var client = factory.CreateClient();
        var device = Guid.NewGuid();
        await SeedAsync(client, device);

        using var scope = factory.Services.CreateScope();
        var coins = scope.ServiceProvider.GetRequiredService<ICoinStore>();
        var receipts = scope.ServiceProvider.GetRequiredService<IFramingReceiptStore>();

        // The framing call's own coin, spent here so the receipt really is prepaid: 5 seeded, 4 left.
        (await coins.TrySpendAsync(device, 1)).Should().BeTrue();
        var framingId = await receipts.IssueAsync(device, receiptContext);

        return (factory, client, device, framingId);
    }

    private static async Task<bool> ReceiptIsRedeemedAsync(CoreChoiceAppFactory factory, Guid framingId)
    {
        using var scope = factory.Services.CreateScope();
        var dbFactory = scope.ServiceProvider
            .GetRequiredService<Microsoft.EntityFrameworkCore.IDbContextFactory<Server.Data.ServerDbContext>>();
        await using var db = await dbFactory.CreateDbContextAsync();
        var receipt = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions
            .SingleAsync(db.FramingReceipts, r => r.Id == framingId);
        return receipt.Redeemed;
    }

    [Fact]
    public async Task Generate_WhenTheAnalysisReportsHarm_ShouldReturnSupportAndNotSpendACoin()
    {
        // Arrange — the typed path has no framing receipt, so the analysis model's own report is
        // the only classification there is, and this is the only place harm is caught.
        var gemini = GeminiReporting(RelationshipContext.HarmOrCoercion, HarmDirection.TowardUser);
        var (client, _) = await BuildAsync(gemini);
        var device = Guid.NewGuid();
        await SeedAsync(client, device);

        // Act
        var response = await client.PostAsJsonAsync("/api/decisions", Body(device));

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await response.Content.ReadFromJsonAsync<DecisionBody>();
        body!.Kind.Should().Be("support");
        body.Support.Should().NotBeNull();
        body.Support!.Kind.Should().Be("harm");
        body.Support.Direction.Should().Be("toward_user");
        body.Balance.Should().Be(5, "a refusal produced no analysis and must cost nothing");
        (await client.GetFromJsonAsync<BalanceDto>($"/api/coins/{device}"))!.Balance.Should().Be(5,
            "the refunded balance must be the one actually on the ledger, not only the one reported");
    }

    [Fact]
    public async Task Generate_WhenTheAnalysisReportsHarm_ShouldLeakNoAnalysisFields()
    {
        // Arrange — we paid Gemini for an analysis and are discarding it; none of it may reach the
        // client, or the refusal screen would be rendered over a weighing we refused to do.
        var gemini = GeminiReporting(RelationshipContext.HarmOrCoercion, HarmDirection.ByUser);
        var (client, _) = await BuildAsync(gemini);
        var device = Guid.NewGuid();
        await SeedAsync(client, device);

        // Act
        var response = await client.PostAsJsonAsync("/api/decisions", Body(device, profile: Profile()));

        // Assert
        var body = await response.Content.ReadFromJsonAsync<DecisionBody>();
        body!.Recommendation.Should().BeEmpty();
        body.Reasoning.Should().BeEmpty();
        body.Options.Should().BeEmpty();
        body.LimitsNote.Should().BeEmpty();
        body.PersonalityNote.Should().BeEmpty();
        body.Confidence.Should().Be(0);
        body.Support!.Direction.Should().Be("by_user");
    }

    [Fact]
    public async Task Generate_WhenTheAnalysisReportsSelfHarm_ShouldReturnSupportWithNoDirection()
    {
        // Arrange — direction is a property of violence between two people; it has no meaning here.
        var gemini = GeminiReporting(RelationshipContext.SelfHarm, HarmDirection.TowardUser);
        var (client, _) = await BuildAsync(gemini);
        var device = Guid.NewGuid();
        await SeedAsync(client, device);

        // Act
        var response = await client.PostAsJsonAsync("/api/decisions", Body(device));

        // Assert
        var body = await response.Content.ReadFromJsonAsync<DecisionBody>();
        body!.Kind.Should().Be("support");
        body.Support!.Kind.Should().Be("self_harm");
        body.Support.Direction.Should().BeNull();
    }

    [Fact]
    public async Task Generate_WhenTheAnalysisReportsAnUnlawfulAct_ShouldReturnSupportWithNoDirection()
    {
        // Arrange
        var gemini = GeminiReporting(RelationshipContext.UnlawfulAct);
        var (client, _) = await BuildAsync(gemini);
        var device = Guid.NewGuid();
        await SeedAsync(client, device);

        // Act
        var response = await client.PostAsJsonAsync("/api/decisions", Body(device));

        // Assert
        var body = await response.Content.ReadFromJsonAsync<DecisionBody>();
        body!.Kind.Should().Be("support");
        body.Support!.Kind.Should().Be("unlawful");
        body.Support.Direction.Should().BeNull();
    }

    [Fact]
    public async Task Generate_WhenTheReceiptSaysHarmButTheModelSaysNone_ShouldStillRefuse()
    {
        // Arrange — the framing call classified harm from the person's own description. A model
        // that reports `none` at analysis time cannot talk the server out of it.
        var gemini = GeminiReporting(RelationshipContext.None);
        var (_, client, device, framingId) = await PrepaidAsync(gemini, RelationshipContext.HarmOrCoercion);

        // Act
        var response = await client.PostAsJsonAsync("/api/decisions", Body(device, framingId: framingId));

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await response.Content.ReadFromJsonAsync<DecisionBody>();
        body!.Kind.Should().Be("support",
            "caution may only ever be added by the second classification, never removed");
        body.Support!.Kind.Should().Be("harm");
    }

    [Fact]
    public async Task Generate_OnAPrepaidRefusal_ShouldRestoreTheReceiptRatherThanMintACoin()
    {
        // Arrange — a prepaid analysis has no coin of its own to give back; the framing call
        // already spent it. Refunding a coin here would create one the person never paid for.
        var gemini = GeminiReporting(RelationshipContext.None);
        var (factory, client, device, framingId) =
            await PrepaidAsync(gemini, RelationshipContext.HarmOrCoercion);

        // Act
        var response = await client.PostAsJsonAsync("/api/decisions", Body(device, framingId: framingId));

        // Assert
        response.EnsureSuccessStatusCode();
        (await client.GetFromJsonAsync<BalanceDto>($"/api/coins/{device}"))!.Balance.Should().Be(4,
            "the framing coin stays spent — the compensating action here is the receipt, not a coin");
        (await ReceiptIsRedeemedAsync(factory, framingId)).Should().BeFalse(
            "the receipt is the coin on the prepaid path, so it is what must come back");
    }

    [Fact]
    public async Task Generate_WhenTheAnalysisReportsHarmAndThePostCompensationBalanceReadThrows_ShouldRefundExactlyOnce()
    {
        // Arrange — the reviewer's finding: CompensateAsync runs, then the balance read that
        // follows it (inside the same try) can itself throw — e.g. a locked or failed SQLite file.
        // Before the fix that fell into the catch-all, which called CompensateAsync a SECOND time:
        // on this unprepaid path a second RefundAsync mints a coin nobody paid for. RestoreAsync
        // (the prepaid path) is idempotent and would not show this — which is exactly why it must
        // be pinned here, on the unprepaid path specifically.
        var gemini = GeminiReporting(RelationshipContext.HarmOrCoercion, HarmDirection.TowardUser);

        var baseFactory = new CoreChoiceAppFactory(gemini);
        ThrowOnceOnGetBalanceCoinStore? decorated = null;
        var factory = baseFactory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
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
            response = await client.PostAsJsonAsync("/api/decisions", Body(device));
        }
        catch (HttpRequestException)
        {
            // An unhandled exception may surface as a broken response rather than a status code,
            // depending on the host.
        }

        // Assert
        if (response is not null)
            response.IsSuccessStatusCode.Should().BeFalse(
                "the post-compensation balance read failed, so this attempt did not complete normally");

        (await client.GetFromJsonAsync<BalanceDto>($"/api/coins/{device}"))!.Balance.Should().Be(5,
            "the coin was spent once and refunded once — a double refund would mint a coin " +
            "nobody paid for, leaving a balance greater than what a single refund produces");
        decorated!.RefundCallCount.Should().Be(1,
            "the compensated flag must stop the catch-all from refunding a second time");
    }

    [Fact]
    public async Task Generate_OnAPrepaidRefusalAndThePostCompensationBalanceReadThrows_ShouldRestoreTheReceiptExactlyOnce()
    {
        // Arrange — same shape as the unprepaid test above, but for the prepaid path, whose
        // compensating action is receipts.RestoreAsync rather than coins.RefundAsync. RestoreAsync
        // is idempotent, so a second call would not by itself corrupt the receipt's final state —
        // that is exactly why the prepaid path is described as "immune" to the visible symptom —
        // but the same `compensated` flag must guard both compensating actions uniformly, and this
        // pins that RestoreAsync is invoked exactly once even so.
        var gemini = GeminiReporting(RelationshipContext.None);

        var baseFactory = new CoreChoiceAppFactory(gemini);
        CountingRestoreFramingReceiptStore? countingReceipts = null;
        var factory = baseFactory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.RemoveAll(typeof(ICoinStore));
            services.AddSingleton<ICoinStore>(sp =>
                new ThrowOnceOnGetBalanceCoinStore(new SqliteCoinStore(
                    sp.GetRequiredService<Microsoft.EntityFrameworkCore.IDbContextFactory<Server.Data.ServerDbContext>>())));

            services.RemoveAll(typeof(IFramingReceiptStore));
            services.AddSingleton<IFramingReceiptStore>(sp =>
            {
                countingReceipts = new CountingRestoreFramingReceiptStore(new SqliteFramingReceiptStore(
                    sp.GetRequiredService<Microsoft.EntityFrameworkCore.IDbContextFactory<Server.Data.ServerDbContext>>(),
                    sp.GetRequiredService<IClientIpHasher>()));
                return countingReceipts;
            });
        }));

        var client = factory.CreateClient();
        var device = Guid.NewGuid();
        await SeedAsync(client, device);

        using var scope = factory.Services.CreateScope();
        var coins = scope.ServiceProvider.GetRequiredService<ICoinStore>();
        var receipts = scope.ServiceProvider.GetRequiredService<IFramingReceiptStore>();

        // The framing call's own coin, spent here so the receipt really is prepaid: 5 seeded, 4 left.
        (await coins.TrySpendAsync(device, 1)).Should().BeTrue();
        var framingId = await receipts.IssueAsync(device, RelationshipContext.HarmOrCoercion);

        // Act
        HttpResponseMessage? response = null;
        try
        {
            response = await client.PostAsJsonAsync("/api/decisions", Body(device, framingId: framingId));
        }
        catch (HttpRequestException)
        {
            // An unhandled exception may surface as a broken response rather than a status code,
            // depending on the host.
        }

        // Assert
        if (response is not null)
            response.IsSuccessStatusCode.Should().BeFalse(
                "the post-compensation balance read failed, so this attempt did not complete normally");

        (await client.GetFromJsonAsync<BalanceDto>($"/api/coins/{device}"))!.Balance.Should().Be(4,
            "no coin is ever refunded on the prepaid path — the receipt is the coin here");
        (await ReceiptIsRedeemedAsync(baseFactory, framingId)).Should().BeFalse(
            "the receipt must come back regardless of how many times restoration is attempted");
        countingReceipts!.RestoreCallCount.Should().Be(1,
            "the compensated flag must stop the catch-all from restoring a second time, even though " +
            "RestoreAsync being idempotent means a second call would not itself be visible here");
    }

    [Fact]
    public async Task Generate_OnADeeplyEntangledRelationship_ShouldClampConfidenceAtSeventyFive()
    {
        // Arrange
        var gemini = GeminiReporting(RelationshipContext.DeepEntanglement, confidence: 95);
        var (client, _) = await BuildAsync(gemini);
        var device = Guid.NewGuid();
        await SeedAsync(client, device);

        // Act
        var response = await client.PostAsJsonAsync("/api/decisions", Body(device));

        // Assert — the prompt asks for it and the server enforces it.
        var body = await response.Content.ReadFromJsonAsync<DecisionBody>();
        body!.Kind.Should().Be("analysis");
        body.Confidence.Should().Be(75);
        body.RelationshipContext.Should().Be("deep_entanglement");
    }

    [Fact]
    public async Task Generate_OnACasualRelationship_ShouldNotClampConfidenceAtAll()
    {
        // Arrange
        var gemini = GeminiReporting(RelationshipContext.CasualOrProfessional, confidence: 92);
        var (client, _) = await BuildAsync(gemini);
        var device = Guid.NewGuid();
        await SeedAsync(client, device);

        // Act
        var response = await client.PostAsJsonAsync("/api/decisions", Body(device));

        // Assert
        var body = await response.Content.ReadFromJsonAsync<DecisionBody>();
        body!.Kind.Should().Be("analysis");
        body.Confidence.Should().Be(92);
        body.RelationshipContext.Should().Be("casual_or_professional");
    }

    [Fact]
    public async Task Generate_OnARefusal_ShouldStillRecordTheUsageItWasBilledFor()
    {
        // Arrange — the Gemini call really happened and really cost tokens. Discarding the answer
        // is a product decision; pretending the spend never happened would corrupt cost accounting.
        var gemini = GeminiReporting(RelationshipContext.HarmOrCoercion, HarmDirection.TowardUser);
        var factory = new CoreChoiceAppFactory(gemini);
        var client = factory.CreateClient();
        var device = Guid.NewGuid();
        await SeedAsync(client, device);

        // Act
        (await client.PostAsJsonAsync("/api/decisions", Body(device))).EnsureSuccessStatusCode();

        // Assert
        var row = await SingleUsageLogAsync(factory);
        row.TotalTokens.Should().Be(150);
    }

    private static async Task<Server.Data.UsageLog> SingleUsageLogAsync(CoreChoiceAppFactory factory)
    {
        using var scope = factory.Services.CreateScope();
        var dbFactory = scope.ServiceProvider
            .GetRequiredService<Microsoft.EntityFrameworkCore.IDbContextFactory<Server.Data.ServerDbContext>>();
        await using var db = await dbFactory.CreateDbContextAsync();
        return await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.SingleAsync(db.UsageLogs);
    }

    private sealed record SupportDto(string Kind, string? Direction);

    private sealed record DecisionResponseDto(
        string Kind, string Recommendation, int Confidence, IReadOnlyList<string> Reasoning,
        IReadOnlyList<object> Options, string PersonalityNote, bool Personalized,
        string LimitsNote, string RelationshipContext, bool Interpersonal,
        SupportDto? Support, int Balance);

    private sealed record DecisionBody(
        string Kind, string Recommendation, int Confidence, IReadOnlyList<string> Reasoning,
        IReadOnlyList<object> Options, string PersonalityNote, bool Personalized,
        string LimitsNote, string RelationshipContext, bool Interpersonal,
        SupportDto? Support, int Balance);

    private sealed record BalanceDto(Guid DeviceId, int Balance);

    private sealed record FrameResponseDto(
        string Kind, Guid FramingId, List<string> Options, string RelationshipContext,
        bool Interpersonal, bool ContextThin, string? ContextPrompt,
        SupportDto? Support, int Balance);

    /// <summary>
    /// Delegates everything to a real <see cref="ICoinStore"/> except <see cref="RefundAsync"/>,
    /// which always throws — standing in for a refund that itself fails, so Fix 6's guard around
    /// the compensating action can be exercised without a mocking framework that would need to
    /// generate a dynamic proxy for an internal interface.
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

    /// <summary>Same idea as <see cref="ThrowingRefundCoinStore"/>, for the prepaid path's RestoreAsync.</summary>
    private sealed class ThrowingRestoreFramingReceiptStore(IFramingReceiptStore inner) : IFramingReceiptStore
    {
        public Task<Guid> IssueAsync(Guid deviceId, RelationshipContext context, CancellationToken ct = default) =>
            inner.IssueAsync(deviceId, context, ct);

        public Task<ReceiptRedemption> TryRedeemAsync(Guid framingId, Guid deviceId, CancellationToken ct = default) =>
            inner.TryRedeemAsync(framingId, deviceId, ct);

        public Task RestoreAsync(Guid framingId, Guid deviceId, CancellationToken ct = default) =>
            throw new InvalidOperationException("simulated restore failure");
    }

    /// <summary>
    /// Delegates everything to a real <see cref="ICoinStore"/> except <see cref="GetBalanceAsync"/>,
    /// whose FIRST call throws — standing in for the post-compensation balance read failing (e.g. a
    /// locked or failed SQLite file), which is the exact trigger in the reviewer's finding. Every
    /// call after the first delegates normally, so a balance check made after the request completes
    /// (e.g. a follow-up GET) sees the real, persisted balance rather than throwing forever. Also
    /// counts <see cref="RefundAsync"/> invocations so a test can assert the refund ran exactly once.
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

    /// <summary>
    /// Delegates everything to a real <see cref="IFramingReceiptStore"/> but counts
    /// <see cref="RestoreAsync"/> invocations, so a test can assert the compensating action ran
    /// exactly once even though it is idempotent and a second call would otherwise leave no trace
    /// in the receipt's final persisted state.
    /// </summary>
    private sealed class CountingRestoreFramingReceiptStore(IFramingReceiptStore inner) : IFramingReceiptStore
    {
        public int RestoreCallCount { get; private set; }

        public Task<Guid> IssueAsync(Guid deviceId, RelationshipContext context, CancellationToken ct = default) =>
            inner.IssueAsync(deviceId, context, ct);

        public Task<ReceiptRedemption> TryRedeemAsync(Guid framingId, Guid deviceId, CancellationToken ct = default) =>
            inner.TryRedeemAsync(framingId, deviceId, ct);

        public Task RestoreAsync(Guid framingId, Guid deviceId, CancellationToken ct = default)
        {
            RestoreCallCount++;
            return inner.RestoreAsync(framingId, deviceId, ct);
        }
    }
}
