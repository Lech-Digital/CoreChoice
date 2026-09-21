using System.Net;
using System.Net.Http.Json;
using CoreChoice.Ai;
using CoreChoice.Application;
using CoreChoice.Domain;
using FluentAssertions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace CoreChoice.Server.Tests.Endpoints;

public class ReviseEndpointTests
{
    private static DecisionResult Ok(string recommendation = "Take the job", int confidence = 70) => new(
        new DecisionAnalysis(recommendation, confidence, ["because"],
            [
                new OptionAssessment("Take the job", ["up"], ["down"]),
                new OptionAssessment("Stay", ["up"], ["down"]),
            ],
            "note", false, "", RelationshipContext.None, HarmDirection.Unclear,
            ["Does it allow dogs?", "How long until you move?"]),
        new TokenUsage(100, 50, 150));

    /// <summary>A DecisionResult whose own classification requires the support path — mirrors
    /// DecisionEndpointTests.GeminiReporting, the existing mechanism for driving a fake client to a
    /// grave classification.</summary>
    private static DecisionResult Refused(RelationshipContext context, HarmDirection direction) => new(
        new DecisionAnalysis("Leave him", 90, ["he hit you"],
            [
                new OptionAssessment("Leave", ["safe"], ["hard"]),
                new OptionAssessment("Stay", ["familiar"], ["dangerous"]),
            ],
            "note", false, "you have only told me your side", context, direction, []),
        new TokenUsage(100, 50, 150));

    private static object ReviseBody(Guid device, Guid token, string persona = "pure-logic", int weight = 3) =>
        new
        {
            deviceId = device,
            revisionToken = token,
            options = new[] { "Take the job", "Stay" },
            context = (string?)null,
            persona,
            weight,
            profile = (object?)null,
            originalRecommendation = "Take the job",
            answers = new[] { new { question = "Does it allow dogs?", answer = "Yes" } },
        };

    /// <summary>Runs a real /api/decisions call so the revision token under test is one the system actually issued.</summary>
    private static async Task<(HttpClient Client, Guid Device, Guid Token)> SeededWithATokenAsync(IGeminiClient gemini)
    {
        var factory = new CoreChoiceAppFactory(gemini);
        var client = factory.CreateClient();
        var device = Guid.NewGuid();
        (await client.PostAsJsonAsync("/api/coins/ensure", new { deviceId = device })).EnsureSuccessStatusCode();

        var response = await client.PostAsJsonAsync("/api/decisions", new
        {
            deviceId = device,
            options = new[] { "Take the job", "Stay" },
            context = (string?)null,
            persona = "pure-logic",
            weight = 3,
            profile = (object?)null,
            framingId = (Guid?)null,
            followUpAnswered = false,
        });
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<DecisionBody>();
        body!.RevisionToken.Should().NotBeNull("an analysis always issues a revision token");
        return (client, device, body.RevisionToken!.Value);
    }

    [Fact]
    public async Task Revise_WithAValidToken_ShouldReturnARevisedAnalysis()
    {
        // Arrange
        var gemini = Substitute.For<IGeminiClient>();
        gemini.AnalyseAsync(default!, default!, default, default).ReturnsForAnyArgs(Ok());
        var (client, device, token) = await SeededWithATokenAsync(gemini);

        // Act
        var response = await client.PostAsJsonAsync("/api/decisions/revise", ReviseBody(device, token));

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await response.Content.ReadFromJsonAsync<DecisionBody>();
        body!.Recommendation.Should().Be("Take the job");
    }

    [Fact]
    public async Task Revise_WithAConsumedToken_ShouldReturnConflict()
    {
        // Arrange — the free revision is free exactly once.
        var gemini = Substitute.For<IGeminiClient>();
        gemini.AnalyseAsync(default!, default!, default, default).ReturnsForAnyArgs(Ok());
        var (client, device, token) = await SeededWithATokenAsync(gemini);
        (await client.PostAsJsonAsync("/api/decisions/revise", ReviseBody(device, token)))
            .EnsureSuccessStatusCode();

        // Act
        var second = await client.PostAsJsonAsync("/api/decisions/revise", ReviseBody(device, token));

        // Assert
        second.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Revise_WhenTheModelIsUnavailable_ShouldNotConsumeTheToken()
    {
        // Arrange — a Gemini outage must not cost the person their free attempt.
        var gemini = Substitute.For<IGeminiClient>();
        gemini.AnalyseAsync(default!, default!, default, default).ReturnsForAnyArgs(Ok());
        var (client, device, token) = await SeededWithATokenAsync(gemini);

        gemini.AnalyseAsync(default!, default!, default, default)
            .ThrowsAsyncForAnyArgs(new DecisionUnavailableException("down"));

        // Act
        var failed = await client.PostAsJsonAsync("/api/decisions/revise", ReviseBody(device, token));

        // Assert
        failed.StatusCode.Should().Be(HttpStatusCode.BadGateway);

        // Act — retry with a working client and the SAME token
        gemini.AnalyseAsync(default!, default!, default, default).ReturnsForAnyArgs(Ok());
        var retried = await client.PostAsJsonAsync("/api/decisions/revise", ReviseBody(device, token));

        // Assert — the retry succeeded, so the token survived the failure.
        retried.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Revise_WhenTheRevisionIsRefused_ShouldNotConsumeTheToken()
    {
        // Arrange — the revision call's own report is grave enough to require the support path.
        // Someone who discloses something serious mid-revision should not also lose the free
        // revision they were promised: they got support, not an answer.
        var gemini = Substitute.For<IGeminiClient>();
        gemini.AnalyseAsync(default!, default!, default, default).ReturnsForAnyArgs(Ok());
        var (client, device, token) = await SeededWithATokenAsync(gemini);

        gemini.AnalyseAsync(default!, default!, default, default).ReturnsForAnyArgs(
            Refused(RelationshipContext.HarmOrCoercion, HarmDirection.TowardUser));

        // Act
        var refused = await client.PostAsJsonAsync("/api/decisions/revise", ReviseBody(device, token));

        // Assert — the support payload, not an analysis.
        refused.StatusCode.Should().Be(HttpStatusCode.OK);
        (await refused.Content.ReadFromJsonAsync<DecisionBody>())!.Kind.Should().Be("support");

        // Act — the SAME token, again, this time with a normal response. Asserting only on the
        // first response would pass even if the token had been consumed; only a second successful
        // call with the same token proves it survived the refusal.
        gemini.AnalyseAsync(default!, default!, default, default).ReturnsForAnyArgs(Ok());
        var retried = await client.PostAsJsonAsync("/api/decisions/revise", ReviseBody(device, token));

        // Assert
        retried.StatusCode.Should().Be(HttpStatusCode.OK);
        (await retried.Content.ReadFromJsonAsync<DecisionBody>())!.Kind.Should().Be("analysis");
    }

    [Fact]
    public async Task Revise_WithNoAnswers_ShouldReturnBadRequest()
    {
        // Arrange — the client gates this, but the server must not depend on that.
        var gemini = Substitute.For<IGeminiClient>();
        gemini.AnalyseAsync(default!, default!, default, default).ReturnsForAnyArgs(Ok());
        var (client, device, token) = await SeededWithATokenAsync(gemini);

        // Act
        var response = await client.PostAsJsonAsync("/api/decisions/revise", new
        {
            deviceId = device,
            revisionToken = token,
            options = new[] { "Take the job", "Stay" },
            context = (string?)null,
            persona = "pure-logic",
            weight = 3,
            profile = (object?)null,
            originalRecommendation = "Take the job",
            answers = Array.Empty<object>(),
        });

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Revise_WithAllAnswersBlank_ShouldReturnBadRequest()
    {
        // Arrange — every question offered but none actually answered.
        var gemini = Substitute.For<IGeminiClient>();
        gemini.AnalyseAsync(default!, default!, default, default).ReturnsForAnyArgs(Ok());
        var (client, device, token) = await SeededWithATokenAsync(gemini);

        // Act
        var response = await client.PostAsJsonAsync("/api/decisions/revise", new
        {
            deviceId = device,
            revisionToken = token,
            options = new[] { "Take the job", "Stay" },
            context = (string?)null,
            persona = "pure-logic",
            weight = 3,
            profile = (object?)null,
            originalRecommendation = "Take the job",
            answers = new[] { new { question = "Does it allow dogs?", answer = "   " } },
        });

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Revise_WithAnUnknownToken_ShouldReturnConflict()
    {
        // Arrange — a token that was never issued (typo, replay from another install, tampering)
        // must be refused exactly like a spent one, not crash or silently succeed.
        var gemini = Substitute.For<IGeminiClient>();
        gemini.AnalyseAsync(default!, default!, default, default).ReturnsForAnyArgs(Ok());
        var (client, device, _) = await SeededWithATokenAsync(gemini);

        // Act
        var response = await client.PostAsJsonAsync(
            "/api/decisions/revise", ReviseBody(device, Guid.NewGuid()));

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Revise_FromADifferentDevice_ShouldReturnConflict()
    {
        // Arrange — a token belongs to the device it was issued to, exactly like a framing receipt.
        var gemini = Substitute.For<IGeminiClient>();
        gemini.AnalyseAsync(default!, default!, default, default).ReturnsForAnyArgs(Ok());
        var (client, _, token) = await SeededWithATokenAsync(gemini);
        var otherDevice = Guid.NewGuid();

        // Act
        var response = await client.PostAsJsonAsync(
            "/api/decisions/revise", ReviseBody(otherDevice, token));

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Revise_DoesNotOfferASecondRevision()
    {
        // Arrange — out of scope by design: a revision never issues its own revision token.
        var gemini = Substitute.For<IGeminiClient>();
        gemini.AnalyseAsync(default!, default!, default, default).ReturnsForAnyArgs(Ok());
        var (client, device, token) = await SeededWithATokenAsync(gemini);

        // Act
        var response = await client.PostAsJsonAsync("/api/decisions/revise", ReviseBody(device, token));

        // Assert
        var body = await response.Content.ReadFromJsonAsync<DecisionBody>();
        body!.RevisionToken.Should().BeNull();
    }

    private sealed record SupportDto(string Kind, string? Direction);

    private sealed record DecisionBody(
        string Kind, string Recommendation, int Confidence, IReadOnlyList<string> Reasoning,
        IReadOnlyList<object> Options, string PersonalityNote, bool Personalized,
        string LimitsNote, string RelationshipContext, bool Interpersonal,
        SupportDto? Support, int Balance, IReadOnlyList<string> OpenQuestions, Guid? RevisionToken);
}
