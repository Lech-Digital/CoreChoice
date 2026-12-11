using System.Net;
using System.Text;
using System.Text.Json;
using CoreChoice.Application;
using CoreChoice.Domain;
using CoreChoice.Presentation;
using CoreChoice.Services;
using FluentAssertions;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace CoreChoice.App.Tests.Services;

public class ApiClientTests
{
    private static readonly Guid DeviceId = Guid.Parse("11111111-1111-1111-1111-111111111111");

    private static readonly OceanProfile ScoredProfile = new(
        TraitScore.From(80), TraitScore.From(55), TraitScore.From(40), TraitScore.From(70), TraitScore.From(20));

    private const string DecisionResponseJson = """
        {
          "recommendation": "Take the job in Berlin",
          "confidence": 68,
          "reasoning": ["The upside compounds", "The downside is bounded"],
          "options": [
            { "option": "Take the Berlin job", "strengths": ["Growth"], "risks": ["Uprooting"] },
            { "option": "Stay in Rotterdam", "strengths": ["Stability"], "risks": ["Stagnation"] }
          ],
          "personalityNote": "Your high openness favours the unfamiliar option.",
          "personalized": true,
          "limitsNote": "",
          "kind": "analysis",
          "relationshipContext": "none",
          "support": null,
          "balance": 4,
          "openQuestions": ["Does the new place allow dogs?", "How long until you move?"],
          "revisionToken": "22222222-2222-2222-2222-222222222222"
        }
        """;

    private static IDeviceIdentity FakeDeviceIdentity()
    {
        var identity = Substitute.For<IDeviceIdentity>();
        identity.GetOrCreateAsync(Arg.Any<CancellationToken>()).Returns(DeviceId);
        return identity;
    }

    private static CoreChoiceApiClient Build(StubHttpMessageHandler handler) =>
        new(new HttpClient(handler) { BaseAddress = new Uri("https://example.test/") },
            FakeDeviceIdentity(),
            Options.Create(new ApiOptions()));

    private static DecisionRequest RequestWith(OceanProfile profile) =>
        new(
            Dilemma.Create(["Take the Berlin job", "Stay in Rotterdam"], "Family is here"),
            profile,
            PersonaId.From("pragmatic-friend"),
            DecisionWeight.From(4));

    [Fact]
    public async Task AnalyseAsync_WithASuccessfulResponse_ShouldMapEveryField()
    {
        // Arrange
        var handler = new StubHttpMessageHandler(StubHttpMessageHandler.Json(DecisionResponseJson));
        var client = Build(handler);

        // Act
        var result = await client.AnalyseAsync(RequestWith(ScoredProfile));

        // Assert
        result.Analysis.Recommendation.Should().Be("Take the job in Berlin");
        result.Analysis.Confidence.Should().Be(68);
        result.Analysis.Reasoning.Should().Equal("The upside compounds", "The downside is bounded");
        result.Analysis.Options[0].Strengths.Should().Equal("Growth");
        result.Analysis.Options[0].Risks.Should().Equal("Uprooting");
        result.Analysis.Options[1].Strengths.Should().Equal("Stability");
        result.Analysis.Options[1].Risks.Should().Equal("Stagnation");
        result.Analysis.PersonalityNote.Should().Be("Your high openness favours the unfamiliar option.");
        result.Analysis.IsPersonalized.Should().BeTrue();
        result.Balance.Should().Be(4);
        result.Analysis.OpenQuestions.Should().Equal(
            "Does the new place allow dogs?", "How long until you move?");
        result.RevisionToken.Should().Be(Guid.Parse("22222222-2222-2222-2222-222222222222"));
    }

    [Fact]
    public async Task AnalyseAsync_WhenTheServerOmitsOpenQuestions_ShouldMapToAnEmptyList()
    {
        // Arrange — a refusal (and, defensively, any response an older server shape might send)
        // must never surface as a null list a caller has to null-check.
        var openQuestionsLine =
            "\"openQuestions\": [\"Does the new place allow dogs?\", \"How long until you move?\"],";
        var json = DecisionResponseJson.Replace(openQuestionsLine, "");
        var handler = new StubHttpMessageHandler(StubHttpMessageHandler.Json(json));
        var client = Build(handler);

        // Act
        var result = await client.AnalyseAsync(RequestWith(ScoredProfile));

        // Assert
        result.Analysis.OpenQuestions.Should().BeEmpty();
    }

    [Fact]
    public async Task AnalyseAsync_WhenTheServerReportsARelationshipContext_ShouldParseItRatherThanABool()
    {
        // Arrange — casual_or_professional is a value the old boolean could not express at all:
        // it is "a person is involved" without any of the caution deep entanglement earns.
        var json = DecisionResponseJson.Replace("\"relationshipContext\": \"none\"",
            "\"relationshipContext\": \"casual_or_professional\"");
        var handler = new StubHttpMessageHandler(StubHttpMessageHandler.Json(json));
        var client = Build(handler);

        // Act
        var result = await client.AnalyseAsync(RequestWith(ScoredProfile));

        // Assert
        result.Analysis.RelationshipContext.Should().Be(RelationshipContext.CasualOrProfessional);
    }

    [Fact]
    public async Task AnalyseAsync_WhenTheServerOmitsTheRelationshipContext_ShouldFallBackToTheCautiousValue()
    {
        // Arrange — an older or truncated response must not be read as "no relationship at all".
        var json = DecisionResponseJson.Replace("\"relationshipContext\": \"none\",", "");
        var handler = new StubHttpMessageHandler(StubHttpMessageHandler.Json(json));
        var client = Build(handler);

        // Act
        var result = await client.AnalyseAsync(RequestWith(ScoredProfile));

        // Assert
        result.Analysis.RelationshipContext.Should().Be(RelationshipContext.DeepEntanglement,
            "an absent classification resolves to the most cautious value that still analyses");
    }

    [Fact]
    public async Task AnalyseAsync_WhenTheServerReportsAnUnknownRelationshipContext_ShouldFallBackToTheCautiousValue()
    {
        // Arrange — a future rename or a successful injection must not switch the guardrail off.
        var json = DecisionResponseJson.Replace("\"relationshipContext\": \"none\"",
            "\"relationshipContext\": \"totally-fine-honest\"");
        var handler = new StubHttpMessageHandler(StubHttpMessageHandler.Json(json));
        var client = Build(handler);

        // Act
        var result = await client.AnalyseAsync(RequestWith(ScoredProfile));

        // Assert
        result.Analysis.RelationshipContext.Should().Be(RelationshipContext.DeepEntanglement);
    }

    [Fact]
    public async Task AnalyseAsync_When402_ShouldThrowInsufficientCoins()
    {
        // Arrange
        var handler = new StubHttpMessageHandler(
            StubHttpMessageHandler.Json(
                """{"error":"Not enough coins.","required":1,"balance":0}""", HttpStatusCode.PaymentRequired));
        var client = Build(handler);

        // Act
        Func<Task> act = async () => await client.AnalyseAsync(RequestWith(ScoredProfile));

        // Assert
        var ex = await act.Should().ThrowAsync<InsufficientCoinsException>();
        ex.Which.Required.Should().Be(1);
        ex.Which.Available.Should().Be(0);
    }

    [Fact]
    public async Task AnalyseAsync_When503_ShouldThrowDecisionUnavailable()
    {
        // Arrange
        var handler = new StubHttpMessageHandler(
            StubHttpMessageHandler.Json(
                """{"error":"The advisor is temporarily unavailable. Please try again."}""",
                HttpStatusCode.ServiceUnavailable));
        var client = Build(handler);

        // Act
        Func<Task> act = async () => await client.AnalyseAsync(RequestWith(ScoredProfile));

        // Assert
        await act.Should().ThrowAsync<DecisionUnavailableException>();
    }

    [Fact]
    public async Task AnalyseAsync_When502_ShouldThrowMalformedAdvisorResponse()
    {
        // Arrange
        var handler = new StubHttpMessageHandler(
            StubHttpMessageHandler.Json(
                """{"error":"The advisor returned an unusable response."}""", HttpStatusCode.BadGateway));
        var client = Build(handler);

        // Act
        Func<Task> act = async () => await client.AnalyseAsync(RequestWith(ScoredProfile));

        // Assert
        await act.Should().ThrowAsync<MalformedAdvisorResponseException>();
    }

    [Fact]
    public async Task AnalyseAsync_When429_ShouldThrowDecisionUnavailableWithARateLimitMessage()
    {
        // Arrange
        var handler = new StubHttpMessageHandler(
            StubHttpMessageHandler.Json("""{"error":"Too many requests."}""", HttpStatusCode.TooManyRequests));
        var client = Build(handler);

        // Act
        Func<Task> act = async () => await client.AnalyseAsync(RequestWith(ScoredProfile));

        // Assert
        var ex = await act.Should().ThrowAsync<DecisionUnavailableException>();
        ex.Which.Message.Should().ContainEquivalentOf("many requests");
    }

    [Fact]
    public async Task AnalyseAsync_When400WithAnErrorField_ShouldThrowWithTheServersMessage()
    {
        // Arrange — a validation failure the server explains in plain text (e.g. an empty
        // option). EnsureSuccessStatusCode() alone never reads the body, so without surfacing
        // this field the actual reason is thrown away and only visible in server logs.
        var handler = new StubHttpMessageHandler(
            StubHttpMessageHandler.Json(
                """{"error":"An option cannot be empty. (Parameter 'optionA')"}""",
                HttpStatusCode.BadRequest));
        var client = Build(handler);

        // Act
        Func<Task> act = async () => await client.AnalyseAsync(RequestWith(ScoredProfile));

        // Assert
        var ex = await act.Should().ThrowAsync<HttpRequestException>();
        ex.Which.Message.Should().Be("An option cannot be empty. (Parameter 'optionA')");
    }

    [Fact]
    public async Task AnalyseAsync_When400WithNoErrorField_ShouldStillThrowRatherThanSucceed()
    {
        // Arrange — no body to read at all; falls back to EnsureSuccessStatusCode()'s own
        // message rather than inventing a detail that was never sent.
        var handler = new StubHttpMessageHandler(
            StubHttpMessageHandler.Json("{}", HttpStatusCode.BadRequest));
        var client = Build(handler);

        // Act
        Func<Task> act = async () => await client.AnalyseAsync(RequestWith(ScoredProfile));

        // Assert
        await act.Should().ThrowAsync<HttpRequestException>();
    }

    [Fact]
    public async Task AnalyseAsync_WhenProfileIsNone_ShouldSendANullProfile()
    {
        // Arrange
        var handler = new StubHttpMessageHandler(StubHttpMessageHandler.Json(DecisionResponseJson));
        var client = Build(handler);

        // Act
        await client.AnalyseAsync(RequestWith(OceanProfile.None));

        // Assert
        using var doc = JsonDocument.Parse(handler.RequestBodies.Single());
        doc.RootElement.GetProperty("profile").ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Fact]
    public async Task AnalyseAsync_WhenProfileIsScored_ShouldSendFiveIntegers()
    {
        // Arrange
        var handler = new StubHttpMessageHandler(StubHttpMessageHandler.Json(DecisionResponseJson));
        var client = Build(handler);

        // Act
        await client.AnalyseAsync(RequestWith(ScoredProfile));

        // Assert
        using var doc = JsonDocument.Parse(handler.RequestBodies.Single());
        var profile = doc.RootElement.GetProperty("profile");
        profile.ValueKind.Should().Be(JsonValueKind.Object);
        profile.GetProperty("openness").GetInt32().Should().Be(80);
        profile.GetProperty("conscientiousness").GetInt32().Should().Be(55);
        profile.GetProperty("extraversion").GetInt32().Should().Be(40);
        profile.GetProperty("agreeableness").GetInt32().Should().Be(70);
        profile.GetProperty("neuroticism").GetInt32().Should().Be(20);
    }

    [Fact]
    public async Task EnsureSeededAsync_ShouldPostTheDeviceIdAndReadTheBalanceBack()
    {
        // Arrange
        var handler = new StubHttpMessageHandler(
            StubHttpMessageHandler.Json($$"""{"deviceId":"{{DeviceId}}","balance":5}"""));
        var client = Build(handler);

        // Act
        var result = await client.EnsureSeededAsync();

        // Assert
        result.Balance.Should().Be(5);
        using var doc = JsonDocument.Parse(handler.RequestBodies.Single());
        doc.RootElement.GetProperty("deviceId").GetGuid().Should().Be(DeviceId);
    }

    [Fact]
    public async Task ClaimProfileGrantAsync_WhenGranted_ShouldMapGrantedAndReason()
    {
        // Arrange
        var handler = new StubHttpMessageHandler(
            StubHttpMessageHandler.Json($$"""{"deviceId":"{{DeviceId}}","balance":10,"granted":true,"reason":null}"""));
        var client = Build(handler);

        // Act
        var result = await client.ClaimProfileGrantAsync();

        // Assert
        result.Granted.Should().BeTrue();
        result.Balance.Should().Be(10);
        result.Reason.Should().BeNull();
    }

    [Fact]
    public async Task ClaimProfileGrantAsync_WhenAlreadyGranted_ShouldMapTheReason()
    {
        // Arrange
        var handler = new StubHttpMessageHandler(
            StubHttpMessageHandler.Json(
                $$"""{"deviceId":"{{DeviceId}}","balance":10,"granted":false,"reason":"already-granted"}"""));
        var client = Build(handler);

        // Act
        var result = await client.ClaimProfileGrantAsync();

        // Assert
        result.Granted.Should().BeFalse();
        result.Reason.Should().Be("already-granted");
    }

    [Fact]
    public async Task GetPersonasAsync_ShouldMapEachSummary()
    {
        // Arrange
        var handler = new StubHttpMessageHandler(
            StubHttpMessageHandler.Json(
                """[{"id":"pragmatic-friend","displayName":"The Pragmatic Friend","description":"Weighs tradeoffs plainly."}]"""));
        var client = Build(handler);

        // Act
        var personas = await client.GetPersonasAsync();

        // Assert
        personas.Should().ContainSingle();
        personas[0].Id.Should().Be("pragmatic-friend");
        personas[0].DisplayName.Should().Be("The Pragmatic Friend");
        personas[0].Description.Should().Be("Weighs tradeoffs plainly.");
    }

    // Route/verb assertions below guard against the client silently drifting from the server's
    // actual routes (src/CoreChoice.Server/Program.cs) and HTTP verbs. A stub that never records
    // what it received cannot catch this: it will happily answer a request sent to a typo'd route.

    [Fact]
    public async Task GetPersonasAsync_ShouldRequestGetApiPersonas()
    {
        // Arrange
        var handler = new StubHttpMessageHandler(
            StubHttpMessageHandler.Json("""[]"""));
        var client = Build(handler);

        // Act
        await client.GetPersonasAsync();

        // Assert
        var request = handler.Requests.Single();
        request.Method.Should().Be(HttpMethod.Get);
        request.RequestUri!.AbsolutePath.Should().Be("/api/personas");
    }

    [Fact]
    public async Task GetBalanceAsync_ShouldRequestGetApiCoinsDeviceId()
    {
        // Arrange
        var handler = new StubHttpMessageHandler(
            StubHttpMessageHandler.Json($$"""{"deviceId":"{{DeviceId}}","balance":3}"""));
        var client = Build(handler);

        // Act
        await client.GetBalanceAsync();

        // Assert
        var request = handler.Requests.Single();
        request.Method.Should().Be(HttpMethod.Get);
        request.RequestUri!.AbsolutePath.Should().Be($"/api/coins/{DeviceId}");
    }

    [Fact]
    public async Task EnsureSeededAsync_ShouldRequestPostApiCoinsEnsure()
    {
        // Arrange
        var handler = new StubHttpMessageHandler(
            StubHttpMessageHandler.Json($$"""{"deviceId":"{{DeviceId}}","balance":5}"""));
        var client = Build(handler);

        // Act
        await client.EnsureSeededAsync();

        // Assert
        var request = handler.Requests.Single();
        request.Method.Should().Be(HttpMethod.Post);
        request.RequestUri!.AbsolutePath.Should().Be("/api/coins/ensure");
    }

    [Fact]
    public async Task ClaimProfileGrantAsync_ShouldRequestPostApiCoinsProfileGrant()
    {
        // Arrange
        var handler = new StubHttpMessageHandler(
            StubHttpMessageHandler.Json($$"""{"deviceId":"{{DeviceId}}","balance":10,"granted":true,"reason":null}"""));
        var client = Build(handler);

        // Act
        await client.ClaimProfileGrantAsync();

        // Assert
        var request = handler.Requests.Single();
        request.Method.Should().Be(HttpMethod.Post);
        request.RequestUri!.AbsolutePath.Should().Be("/api/coins/profile-grant");
    }

    [Fact]
    public async Task AnalyseAsync_ShouldRequestPostApiDecisions()
    {
        // Arrange
        var handler = new StubHttpMessageHandler(StubHttpMessageHandler.Json(DecisionResponseJson));
        var client = Build(handler);

        // Act
        await client.AnalyseAsync(RequestWith(ScoredProfile));

        // Assert
        var request = handler.Requests.Single();
        request.Method.Should().Be(HttpMethod.Post);
        request.RequestUri!.AbsolutePath.Should().Be("/api/decisions");
    }

    [Fact]
    public async Task AnalyseAsync_WithNoFramingId_ShouldSendNull()
    {
        // Arrange — a manual ask: the server must charge full price rather than looking for a
        // receipt that does not exist.
        var handler = new StubHttpMessageHandler(StubHttpMessageHandler.Json(DecisionResponseJson));
        var client = Build(handler);

        // Act
        await client.AnalyseAsync(RequestWith(ScoredProfile));

        // Assert
        using var doc = JsonDocument.Parse(handler.RequestBodies.Single());
        doc.RootElement.GetProperty("framingId").ValueKind.Should().Be(JsonValueKind.Null);
        doc.RootElement.GetProperty("followUpAnswered").GetBoolean().Should().BeFalse();
    }

    [Fact]
    public async Task AnalyseAsync_WithAFramingId_ShouldSendItSoTheServerRedeemsTheReceiptRatherThanChargingAgain()
    {
        // Arrange — the coin was already spent when the framing was drafted; sending the id is
        // what stops the person being charged a second time for the analysis it paid for.
        var handler = new StubHttpMessageHandler(StubHttpMessageHandler.Json(DecisionResponseJson));
        var client = Build(handler);
        var framingId = Guid.Parse("22222222-2222-2222-2222-222222222222");

        // Act
        await client.AnalyseAsync(RequestWith(ScoredProfile), framingId, followUpAnswered: true);

        // Assert
        using var doc = JsonDocument.Parse(handler.RequestBodies.Single());
        doc.RootElement.GetProperty("framingId").GetGuid().Should().Be(framingId);
        doc.RootElement.GetProperty("followUpAnswered").GetBoolean().Should().BeTrue();
    }

    // Timeout handling: the typed client's own Timeout expiring throws TaskCanceledException
    // wrapping a TimeoutException — never HttpRequestException — and must be translated into a
    // DecisionUnavailableException just like an unreachable server, but ONLY when the caller's own
    // token was not the thing that got cancelled.

    private sealed class ThrowingHandler(Exception exception) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken) =>
            throw exception;
    }

    private static CoreChoiceApiClient BuildThrowing(Exception exception) =>
        new(new HttpClient(new ThrowingHandler(exception)) { BaseAddress = new Uri("https://example.test/") },
            FakeDeviceIdentity(),
            Options.Create(new ApiOptions()));

    [Fact]
    public async Task GetPersonasAsync_WhenTheClientTimesOut_ShouldThrowDecisionUnavailable()
    {
        // Arrange
        var client = BuildThrowing(new TaskCanceledException("The request was canceled due to the configured HttpClient.Timeout.", new TimeoutException()));

        // Act
        Func<Task> act = async () => await client.GetPersonasAsync();

        // Assert
        var ex = await act.Should().ThrowAsync<DecisionUnavailableException>();
        ex.Which.Message.Should().ContainEquivalentOf("timed out");
        ex.Which.InnerException.Should().NotBeNull();
    }

    [Fact]
    public async Task GetPersonasAsync_WhenTheCallerCancels_ShouldPropagateOperationCanceled()
    {
        // Arrange
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var client = BuildThrowing(new TaskCanceledException("The operation was canceled."));

        // Act
        Func<Task> act = async () => await client.GetPersonasAsync(cts.Token);

        // Assert
        await act.Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public async Task GetPersonasAsync_WhenA200CarriesHtmlInsteadOfJson_ShouldThrowMalformedAdvisorResponse()
    {
        // Arrange — a captive portal or proxy answering with its own page. The status is 200, so
        // nothing upstream treats it as a failure, and the raw parse error would reach the screen.
        var handler = new StubHttpMessageHandler(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("<html><body>Sign in to continue</body></html>",
                Encoding.UTF8, "text/html"),
        });
        var client = Build(handler);

        // Act
        Func<Task> act = async () => await client.GetPersonasAsync();

        // Assert
        await act.Should().ThrowAsync<MalformedAdvisorResponseException>();
    }

    [Fact]
    public async Task GetPersonasAsync_WhenA200CarriesTruncatedJson_ShouldThrowMalformedAdvisorResponse()
    {
        // Arrange
        var handler = new StubHttpMessageHandler(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("[{\"id\":\"generic\",", Encoding.UTF8, "application/json"),
        });
        var client = Build(handler);

        // Act
        Func<Task> act = async () => await client.GetPersonasAsync();

        // Assert
        await act.Should().ThrowAsync<MalformedAdvisorResponseException>();
    }

    // ===== RedeemPromoCodeAsync =====
    //
    // Redemption outcomes are expected results, not exceptions: the caller needs to tell a revoked
    // code apart from an already-redeemed one to say something useful, so every server-defined
    // outcome below maps to a PromoRedemptionResult rather than a thrown exception. Only a genuine
    // transport failure (unreachable server, timeout, or an unexpected status like 429 from the
    // endpoint's own rate limit) still surfaces as the usual exceptions.

    [Fact]
    public async Task RedeemPromoCodeAsync_WhenTheServerGrantsCoins_ShouldReturnRedeemedWithTheGrantAndBalance()
    {
        // Arrange
        var handler = new StubHttpMessageHandler(
            StubHttpMessageHandler.Json("""{"coinsGranted":10,"balance":35}"""));
        var client = Build(handler);

        // Act
        var result = await client.RedeemPromoCodeAsync("C779K");

        // Assert
        result.Outcome.Should().Be(PromoRedemptionOutcome.Redeemed);
        result.CoinsGranted.Should().Be(10);
        result.Balance.Should().Be(35);
    }

    [Fact]
    public async Task RedeemPromoCodeAsync_When404_ShouldReturnInvalidCode()
    {
        // Arrange
        var handler = new StubHttpMessageHandler(
            StubHttpMessageHandler.Json("""{"error":"invalid_code"}""", HttpStatusCode.NotFound));
        var client = Build(handler);

        // Act
        var result = await client.RedeemPromoCodeAsync("ZZZZZ");

        // Assert
        result.Outcome.Should().Be(PromoRedemptionOutcome.InvalidCode);
        result.CoinsGranted.Should().Be(0);
    }

    [Fact]
    public async Task RedeemPromoCodeAsync_WhenRevoked_ShouldReturnRevokedCode()
    {
        // Arrange
        var handler = new StubHttpMessageHandler(
            StubHttpMessageHandler.Json("""{"error":"revoked_code"}""", HttpStatusCode.BadRequest));
        var client = Build(handler);

        // Act
        var result = await client.RedeemPromoCodeAsync("REVOK");

        // Assert
        result.Outcome.Should().Be(PromoRedemptionOutcome.RevokedCode);
    }

    [Fact]
    public async Task RedeemPromoCodeAsync_WhenExpired_ShouldReturnExpiredCode()
    {
        // Arrange
        var handler = new StubHttpMessageHandler(
            StubHttpMessageHandler.Json("""{"error":"expired_code"}""", HttpStatusCode.BadRequest));
        var client = Build(handler);

        // Act
        var result = await client.RedeemPromoCodeAsync("OLDCD");

        // Assert
        result.Outcome.Should().Be(PromoRedemptionOutcome.ExpiredCode);
    }

    [Fact]
    public async Task RedeemPromoCodeAsync_WhenAlreadyRedeemedByThisDevice_ShouldReturnAlreadyRedeemed()
    {
        // Arrange
        var handler = new StubHttpMessageHandler(
            StubHttpMessageHandler.Json("""{"error":"already_redeemed"}""", HttpStatusCode.Conflict));
        var client = Build(handler);

        // Act
        var result = await client.RedeemPromoCodeAsync("LZQTS");

        // Assert
        result.Outcome.Should().Be(PromoRedemptionOutcome.AlreadyRedeemed);
    }

    [Fact]
    public async Task RedeemPromoCodeAsync_WhenTheCodeIsTheWrongLength_ShouldReturnMalformedWithTheServersMessage()
    {
        // Arrange — the server's own free-text sentence for this case, not a fixed error code.
        var handler = new StubHttpMessageHandler(
            StubHttpMessageHandler.Json(
                """{"error":"A code must be 5 characters."}""", HttpStatusCode.BadRequest));
        var client = Build(handler);

        // Act
        var result = await client.RedeemPromoCodeAsync("AB");

        // Assert
        result.Outcome.Should().Be(PromoRedemptionOutcome.Malformed);
        result.Detail.Should().Be("A code must be 5 characters.");
    }

    [Fact]
    public async Task RedeemPromoCodeAsync_ShouldPostTheDeviceIdAndCodeToApiPromoRedeem()
    {
        // Arrange
        var handler = new StubHttpMessageHandler(
            StubHttpMessageHandler.Json("""{"coinsGranted":10,"balance":35}"""));
        var client = Build(handler);

        // Act
        await client.RedeemPromoCodeAsync("C779K");

        // Assert
        var request = handler.Requests.Single();
        request.Method.Should().Be(HttpMethod.Post);
        request.RequestUri!.AbsolutePath.Should().Be("/api/promo/redeem");
        using var doc = JsonDocument.Parse(handler.RequestBodies.Single());
        doc.RootElement.GetProperty("deviceId").GetGuid().Should().Be(DeviceId);
        doc.RootElement.GetProperty("code").GetString().Should().Be("C779K");
    }

    [Fact]
    public async Task RedeemPromoCodeAsync_WhenRateLimited_ShouldThrowDecisionUnavailable()
    {
        // Arrange — the endpoint is rate-limited (10/minute/IP) because short codes are guessable;
        // a 429 here is a genuine transport-level failure, not one of the outcomes the server
        // documents for a redemption attempt, so it must still surface as an exception rather than
        // silently mapping to some PromoRedemptionOutcome.
        var handler = new StubHttpMessageHandler(
            StubHttpMessageHandler.Json("""{"error":"Too many requests."}""", HttpStatusCode.TooManyRequests));
        var client = Build(handler);

        // Act
        Func<Task> act = async () => await client.RedeemPromoCodeAsync("C779K");

        // Assert
        await act.Should().ThrowAsync<DecisionUnavailableException>();
    }

    [Fact]
    public async Task RedeemPromoCodeAsync_WhenTheServerIsUnreachable_ShouldThrowDecisionUnavailable()
    {
        // Arrange
        var client = BuildThrowing(new HttpRequestException("no signal"));

        // Act
        Func<Task> act = async () => await client.RedeemPromoCodeAsync("C779K");

        // Assert
        await act.Should().ThrowAsync<DecisionUnavailableException>();
    }

    // ===== The support path — a refusal discovered only at analysis time =====

    [Fact]
    public async Task AnalyseAsync_WhenTheServerRefusesWithSupport_ShouldReturnTheOutcomeInsteadOfAnAnalysis()
    {
        // Arrange — every analysis field on the wire is empty by construction for a refusal (see
        // DecisionResponse.Refusal on the server); this must be routed before any of them is read.
        var json = """
        {
          "recommendation": "", "confidence": 0, "reasoning": [], "options": [],
          "personalityNote": "", "personalized": false, "limitsNote": "",
          "kind": "support",
          "relationshipContext": "harm_or_coercion",
          "support": { "kind": "harm", "direction": "toward_user" },
          "balance": 4
        }
        """;
        var handler = new StubHttpMessageHandler(StubHttpMessageHandler.Json(json));
        var client = Build(handler);

        // Act
        var result = await client.AnalyseAsync(RequestWith(ScoredProfile));

        // Assert
        result.Analysis.Should().BeNull();
        result.Support.Should().Be(new SupportOutcome("harm", HarmDirection.TowardUser));
        result.Balance.Should().Be(4);
    }

    [Fact]
    public async Task AnalyseAsync_WhenTheSupportObjectIsMissingEntirely_ShouldStillBeARefusalAndNeverAnEmptyAnalysis()
    {
        // Arrange — the same unreadable refusal as on the framing path, and it matters more here:
        // falling through would build an all-empty DecisionAnalysis, and THAT one gets written to
        // the device's permanent decision history. The kind alone decides.
        var json = """
        {
          "recommendation": "", "confidence": 0, "reasoning": [], "options": [],
          "personalityNote": "", "personalized": false, "limitsNote": "",
          "kind": "support",
          "relationshipContext": "harm_or_coercion",
          "balance": 4
        }
        """;
        var handler = new StubHttpMessageHandler(StubHttpMessageHandler.Json(json));
        var client = Build(handler);

        // Act
        var result = await client.AnalyseAsync(RequestWith(ScoredProfile));

        // Assert
        result.Analysis.Should().BeNull();
        result.Support.Should().NotBeNull();
        result.Support!.Direction.Should().Be(HarmDirection.Unclear);
        SupportCopy.KindFromWire(result.Support.Kind).Should().Be(SupportKind.Harm);
    }

    [Fact]
    public async Task AnalyseAsync_WhenTheServerAnswersOrdinarily_ShouldLeaveSupportNull()
    {
        // Arrange — the ordinary analysis path (already covered above) must never be mistaken for
        // a refusal now that Kind/Support are read.
        var handler = new StubHttpMessageHandler(StubHttpMessageHandler.Json(DecisionResponseJson));
        var client = Build(handler);

        // Act
        var result = await client.AnalyseAsync(RequestWith(ScoredProfile));

        // Assert
        result.Support.Should().BeNull();
        result.Analysis.Should().NotBeNull();
    }

    // ===== ReviseAsync (POST /api/decisions/revise) =====
    //
    // A spent token (409) and an unreachable advisor (502, token untouched) are expected results
    // the caller must tell apart, not exceptions — the same reasoning as RedeemPromoCodeAsync's own
    // block above, and why this uses SendRawAsync rather than SendAsync's automatic throw-on-failure.

    private static RevisionRequest ReviseRequestWith(Guid token, OceanProfile? profile = null) => new(
        RequestWith(profile ?? ScoredProfile),
        token,
        OriginalRecommendation: "Take the job in Berlin",
        Answers: [new QuestionAnswer("Does the new place allow dogs?", "Yes")]);

    [Fact]
    public async Task ReviseAsync_WithASuccessfulResponse_ShouldReturnTheRevisedAnalysis()
    {
        // Arrange
        var handler = new StubHttpMessageHandler(StubHttpMessageHandler.Json(DecisionResponseJson));
        var client = Build(handler);

        // Act
        var outcome = await client.ReviseAsync(ReviseRequestWith(Guid.NewGuid()));

        // Assert
        outcome.Failure.Should().BeNull();
        outcome.Decision.Should().NotBeNull();
        outcome.Decision!.Analysis!.Recommendation.Should().Be("Take the job in Berlin");
    }

    [Fact]
    public async Task ReviseAsync_ShouldPostTheTokenOptionsAndAnswersToApiDecisionsRevise()
    {
        // Arrange
        var handler = new StubHttpMessageHandler(StubHttpMessageHandler.Json(DecisionResponseJson));
        var client = Build(handler);
        var token = Guid.NewGuid();

        // Act
        await client.ReviseAsync(ReviseRequestWith(token));

        // Assert
        var request = handler.Requests.Single();
        request.Method.Should().Be(HttpMethod.Post);
        request.RequestUri!.AbsolutePath.Should().Be("/api/decisions/revise");
        using var doc = JsonDocument.Parse(handler.RequestBodies.Single());
        doc.RootElement.GetProperty("deviceId").GetGuid().Should().Be(DeviceId);
        doc.RootElement.GetProperty("revisionToken").GetGuid().Should().Be(token);
        doc.RootElement.GetProperty("originalRecommendation").GetString().Should().Be("Take the job in Berlin");
        var answers = doc.RootElement.GetProperty("answers");
        answers.GetArrayLength().Should().Be(1);
        answers[0].GetProperty("question").GetString().Should().Be("Does the new place allow dogs?");
        answers[0].GetProperty("answer").GetString().Should().Be("Yes");
    }

    [Fact]
    public async Task ReviseAsync_When409_ShouldReturnTokenUnavailableRatherThanThrowing()
    {
        // Arrange — the free revision has already been used; not a transport failure.
        var handler = new StubHttpMessageHandler(
            StubHttpMessageHandler.Json(
                """{"error":"This revision has already been used."}""", HttpStatusCode.Conflict));
        var client = Build(handler);

        // Act
        var outcome = await client.ReviseAsync(ReviseRequestWith(Guid.NewGuid()));

        // Assert
        outcome.Decision.Should().BeNull();
        outcome.Failure.Should().Be(RevisionFailure.TokenUnavailable);
    }

    [Fact]
    public async Task ReviseAsync_When502_ShouldReturnModelUnavailableRatherThanThrowing()
    {
        // Arrange — the advisor could not be reached; the token was NOT consumed server-side, and
        // this outcome is what tells the view model to leave the free revision offered.
        var handler = new StubHttpMessageHandler(
            StubHttpMessageHandler.Json(
                """{"error":"The advisor is temporarily unavailable. Please try again."}""",
                HttpStatusCode.BadGateway));
        var client = Build(handler);

        // Act
        var outcome = await client.ReviseAsync(ReviseRequestWith(Guid.NewGuid()));

        // Assert
        outcome.Decision.Should().BeNull();
        outcome.Failure.Should().Be(RevisionFailure.ModelUnavailable);
    }

    [Fact]
    public async Task ReviseAsync_WhenTheServerRefusesWithSupport_ShouldReturnTheOutcomeInsteadOfAnAnalysis()
    {
        // Arrange — the added context classified graver than the original; handled the same way
        // POST /api/decisions itself is.
        var json = """
        {
          "recommendation": "", "confidence": 0, "reasoning": [], "options": [],
          "personalityNote": "", "personalized": false, "limitsNote": "",
          "kind": "support",
          "relationshipContext": "harm_or_coercion",
          "support": { "kind": "harm", "direction": "toward_user" },
          "balance": 4
        }
        """;
        var handler = new StubHttpMessageHandler(StubHttpMessageHandler.Json(json));
        var client = Build(handler);

        // Act
        var outcome = await client.ReviseAsync(ReviseRequestWith(Guid.NewGuid()));

        // Assert
        outcome.Failure.Should().BeNull();
        outcome.Decision!.Analysis.Should().BeNull();
        outcome.Decision.Support.Should().Be(new SupportOutcome("harm", HarmDirection.TowardUser));
    }

    [Fact]
    public async Task ReviseAsync_When429_ShouldThrowDecisionUnavailable()
    {
        // Arrange — a status this endpoint's own contract does not document (the client's own
        // gating should have prevented a 400; a genuine rate limit still falls through to the
        // ordinary exception path) must still surface as an exception, not silently as an outcome.
        var handler = new StubHttpMessageHandler(
            StubHttpMessageHandler.Json("""{"error":"Too many requests."}""", HttpStatusCode.TooManyRequests));
        var client = Build(handler);

        // Act
        Func<Task> act = async () => await client.ReviseAsync(ReviseRequestWith(Guid.NewGuid()));

        // Assert
        await act.Should().ThrowAsync<DecisionUnavailableException>();
    }

    [Fact]
    public async Task ReviseAsync_WhenTheServerIsUnreachable_ShouldThrowDecisionUnavailable()
    {
        // Arrange
        var client = BuildThrowing(new HttpRequestException("no signal"));

        // Act
        Func<Task> act = async () => await client.ReviseAsync(ReviseRequestWith(Guid.NewGuid()));

        // Assert
        await act.Should().ThrowAsync<DecisionUnavailableException>();
    }

    // ===== Language (1.5.0) =====
    //
    // Every request that makes the model write something carries the app's language; the persona
    // list asks for it as a query parameter. Older servers ignore both, which is why each is
    // optional on the server side.

    [Theory]
    [InlineData("en")]
    [InlineData("pl")]
    public async Task AnalyseAsync_ShouldSendTheAppLanguage(string code)
    {
        using var _ = CoreChoice.Localization.Lang.Use(code);
        var handler = new StubHttpMessageHandler(StubHttpMessageHandler.Json(DecisionResponseJson));

        await Build(handler).AnalyseAsync(RequestWith(ScoredProfile));

        using var body = JsonDocument.Parse(handler.RequestBodies.Single());
        body.RootElement.GetProperty("language").GetString().Should().Be(code);
    }

    [Fact]
    public async Task ReviseAsync_ShouldSendTheAppLanguage()
    {
        using var _ = CoreChoice.Localization.Lang.Use("pl");
        var handler = new StubHttpMessageHandler(StubHttpMessageHandler.Json(DecisionResponseJson));

        await Build(handler).ReviseAsync(ReviseRequestWith(Guid.NewGuid()));

        using var body = JsonDocument.Parse(handler.RequestBodies.Single());
        body.RootElement.GetProperty("language").GetString().Should().Be("pl");
    }

    [Fact]
    public async Task FrameAsync_ShouldSendTheAppLanguage()
    {
        using var _ = CoreChoice.Localization.Lang.Use("pl");
        var handler = new StubHttpMessageHandler(StubHttpMessageHandler.Json(
            """{"framingId":"11111111-1111-1111-1111-111111111111","options":["Opcja A","Opcja B"],"interpersonal":false,"contextThin":false,"contextPrompt":null,"balance":4}"""));

        await Build(handler).FrameAsync("Nie wiem, co zrobić.");

        using var body = JsonDocument.Parse(handler.RequestBodies.Single());
        body.RootElement.GetProperty("language").GetString().Should().Be("pl");
    }

    [Fact]
    public async Task GetPersonasAsync_ShouldAskForTheAppLanguage()
    {
        using var _ = CoreChoice.Localization.Lang.Use("pl");
        var handler = new StubHttpMessageHandler(StubHttpMessageHandler.Json("""[]"""));

        await Build(handler).GetPersonasAsync();

        handler.Requests.Single().RequestUri!.Query.Should().Be("?lang=pl");
    }

    [Fact]
    public async Task GetPersonasAsync_InPolish_FromAServerThatOnlySpeaksEnglish_ShouldUseTheLocalPolishName()
    {
        using var _ = CoreChoice.Localization.Lang.Use("pl");
        var handler = new StubHttpMessageHandler(StubHttpMessageHandler.Json(
            """[{"id":"devils-advocate","displayName":"Devil's Advocate","description":"Argues the other side."}]"""));

        var personas = await Build(handler).GetPersonasAsync();

        personas.Single().DisplayName.Should().Be("Adwokat diabła");
    }

    [Fact]
    public async Task GetPersonasAsync_InPolish_FromAServerThatTranslates_ShouldKeepTheServerName()
    {
        using var _ = CoreChoice.Localization.Lang.Use("pl");
        var handler = new StubHttpMessageHandler(StubHttpMessageHandler.Json(
            """[{"id":"devils-advocate","displayName":"Adwokat diabła (serwer)","description":"Opis."}]"""));

        var personas = await Build(handler).GetPersonasAsync();

        personas.Single().DisplayName.Should().Be("Adwokat diabła (serwer)");
    }
}
