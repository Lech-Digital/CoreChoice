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
            "note", true, "", false),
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
    public async Task Generate_WhenTheModelReportsInterpersonal_ShouldClampConfidenceToTheCeiling()
    {
        // Arrange — the model is told the ceiling, but the server does not rely on it obeying.
        var gemini = Substitute.For<IGeminiClient>();
        gemini.AnalyseAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(new DecisionResult(
                new DecisionAnalysis("Leave", 95, ["because"],
                    [new OptionAssessment("Leave", [], []), new OptionAssessment("Stay", [], [])],
                    "", false, "What would he say?", true),
                new TokenUsage(100, 50, 150)));
        var (client, device) = await BuildAndSeedAsync(gemini);

        // Act
        var response = await client.PostAsJsonAsync("/api/decisions", Body(device));
        var body = await response.Content.ReadFromJsonAsync<DecisionBody>();

        // Assert
        body!.Confidence.Should().Be(50);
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
                    "", false, "", false),
                new TokenUsage(100, 50, 150)));
        var (client, device) = await BuildAndSeedAsync(gemini);

        // Act
        var response = await client.PostAsJsonAsync("/api/decisions", Body(device));
        var body = await response.Content.ReadFromJsonAsync<DecisionBody>();

        // Assert
        body!.Confidence.Should().Be(88);
    }

    [Fact]
    public async Task Generate_WhenThePrepaidReceiptIsInterpersonal_ShouldClampEvenWhenTheModelSaysOtherwise()
    {
        // Arrange — Fix 1 from the final review: the confidence clamp used to depend entirely on
        // the model's own `interpersonal` report, which the prompt asks the model to set but never
        // verifies. A framing receipt now carries the framing advisor's own server-side
        // classification, and the clamp must fire on EITHER the receipt or the model saying so —
        // the model's word can only add caution, never remove a clamp the receipt already earned.
        var gemini = Substitute.For<IGeminiClient>();
        gemini.AnalyseAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(new DecisionResult(
                new DecisionAnalysis("Leave", 95, ["because"],
                    [new OptionAssessment("Leave", [], []), new OptionAssessment("Stay", [], [])],
                    "", false, "", false), // interpersonal: false — the model ignoring the clause
                new TokenUsage(100, 50, 150)));
        var (client, device, framingId) = await FramedAsync(gemini, interpersonal: true);

        // Act
        var response = await client.PostAsJsonAsync("/api/decisions", Body(device, framingId: framingId));
        var body = await response.Content.ReadFromJsonAsync<DecisionBody>();

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        body!.Confidence.Should().Be(50,
            "the receipt's classification must clamp confidence even when the model reports " +
            "interpersonal: false");
    }

    [Fact]
    public async Task Generate_WithFollowUpAnsweredTrueButNoContext_ShouldNotRaiseTheCeilingAboveBareAccount()
    {
        // Arrange — Fix 2 from the final review: followUpAnswered is a client-supplied value and
        // must never be able to raise the confidence ceiling on its own. This pins that at the
        // actual attack surface — the wire contract, which still carries the field — rather than
        // at ConfidenceCeiling.For, which no longer accepts anything a client could set at all.
        var gemini = Substitute.For<IGeminiClient>();
        gemini.AnalyseAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(new DecisionResult(
                new DecisionAnalysis("Leave", 95, ["because"],
                    [new OptionAssessment("Leave", [], []), new OptionAssessment("Stay", [], [])],
                    "", false, "What would he say?", true),
                new TokenUsage(100, 50, 150)));
        var (client, device) = await BuildAndSeedAsync(gemini);

        var body = new
        {
            deviceId = device,
            options = new[] { "Take the job", "Stay put" },
            context = (string?)null,
            persona = "pure-logic",
            weight = 3,
            profile = (object?)null,
            framingId = (Guid?)null,
            followUpAnswered = true, // a client asserting it answered a question it was never asked
        };

        // Act
        var response = await client.PostAsJsonAsync("/api/decisions", body);
        var decoded = await response.Content.ReadFromJsonAsync<DecisionBody>();

        // Assert
        decoded!.Confidence.Should().Be(50,
            "a client-supplied followUpAnswered must not raise the ceiling above the bare-account " +
            "tier when there is genuinely no context");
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
        advisor.FrameAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(new FramedDilemma(["Take the job", "Stay put"], false, false, null, TokenUsage.Empty));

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
        advisor.FrameAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(new FramedDilemma(
                ["Take the job", "Stay put"], interpersonal, false, null, TokenUsage.Empty));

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

    private static async Task<Server.Data.UsageLog> SingleUsageLogAsync(CoreChoiceAppFactory factory)
    {
        using var scope = factory.Services.CreateScope();
        var dbFactory = scope.ServiceProvider
            .GetRequiredService<Microsoft.EntityFrameworkCore.IDbContextFactory<Server.Data.ServerDbContext>>();
        await using var db = await dbFactory.CreateDbContextAsync();
        return await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.SingleAsync(db.UsageLogs);
    }

    private sealed record DecisionResponseDto(
        string Recommendation, int Confidence, IReadOnlyList<string> Reasoning,
        IReadOnlyList<object> Options, string PersonalityNote, bool Personalized,
        string LimitsNote, bool Interpersonal, int Balance);

    private sealed record DecisionBody(
        string Recommendation, int Confidence, IReadOnlyList<string> Reasoning,
        IReadOnlyList<object> Options, string PersonalityNote, bool Personalized,
        string LimitsNote, bool Interpersonal, int Balance);

    private sealed record BalanceDto(Guid DeviceId, int Balance);

    private sealed record FrameResponseDto(
        Guid FramingId, List<string> Options, bool Interpersonal,
        bool ContextThin, string? ContextPrompt, int Balance);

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
        public Task<Guid> IssueAsync(Guid deviceId, bool interpersonal, CancellationToken ct = default) =>
            inner.IssueAsync(deviceId, interpersonal, ct);

        public Task<ReceiptRedemption> TryRedeemAsync(Guid framingId, Guid deviceId, CancellationToken ct = default) =>
            inner.TryRedeemAsync(framingId, deviceId, ct);

        public Task RestoreAsync(Guid framingId, Guid deviceId, CancellationToken ct = default) =>
            throw new InvalidOperationException("simulated restore failure");
    }
}
