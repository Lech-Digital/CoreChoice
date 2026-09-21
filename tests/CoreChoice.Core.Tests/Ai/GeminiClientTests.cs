using System.Linq;
using System.Net;
using CoreChoice.Ai;
using CoreChoice.Application;
using CoreChoice.Domain;
using FluentAssertions;
using Microsoft.Extensions.Options;

namespace CoreChoice.Core.Tests.Ai;

/// <summary>
/// A response body that fails partway through being read, the way a dropped connection does.
/// In-memory StringContent cannot reproduce this, which is why the retry-on-body-failure path
/// had no coverage.
/// </summary>
internal sealed class FailingHttpContent : HttpContent
{
    protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
        throw new HttpRequestException("The connection was closed while reading the response body.");

    protected override bool TryComputeLength(out long length)
    {
        length = 0;
        return false;
    }
}

public class GeminiClientTests
{
    private static GeminiClient Build(StubHttpMessageHandler handler, string? apiKey = "test-key") =>
        new(new HttpClient(handler) { BaseAddress = new Uri("https://example.test/") },
            Options.Create(new GeminiOptions { ApiKey = apiKey, Model = "gemini-flash-lite-latest" }));

    private static GeminiClient ClientReturning(string analysisJson)
    {
        var handler = new StubHttpMessageHandler(
            StubHttpMessageHandler.Json(StubHttpMessageHandler.Envelope(analysisJson)));
        return Build(handler);
    }

    [Fact]
    public async Task AnalyseAsync_WithAValidResponse_ShouldReturnTheAnalysisAndUsage()
    {
        // Arrange
        var handler = new StubHttpMessageHandler(
            StubHttpMessageHandler.Json(StubHttpMessageHandler.Envelope(StubHttpMessageHandler.ValidAnalysis)));
        var client = Build(handler);

        // Act
        var result = await client.AnalyseAsync("system", "user", personalized: true);

        // Assert
        result.Analysis.Recommendation.Should().Be("Take the job in Berlin");
        result.Analysis.Confidence.Should().Be(68);
        result.Analysis.Reasoning.Should().HaveCount(2);
        result.Analysis.Options[0].Strengths.Should().ContainSingle();
        result.Analysis.IsPersonalized.Should().BeTrue();
        result.Usage.PromptTokens.Should().Be(120);
        result.Usage.OutputTokens.Should().Be(80);
        result.Usage.TotalTokens.Should().Be(200);
    }

    [Fact]
    public async Task AnalyseAsync_ShouldSendTheSchemaAndPinDeterminism()
    {
        // Arrange
        var handler = new StubHttpMessageHandler(
            StubHttpMessageHandler.Json(StubHttpMessageHandler.Envelope(StubHttpMessageHandler.ValidAnalysis)));
        var client = Build(handler);

        // Act
        await client.AnalyseAsync("system", "user", personalized: false);

        // Assert
        var body = handler.RequestBodies.Single();
        body.Should().Contain("\"responseMimeType\":\"application/json\"");
        body.Should().Contain("\"responseSchema\"");
        body.Should().Contain("\"temperature\":0");
        body.Should().Contain("\"seed\":7");
    }

    [Fact]
    public async Task AnalyseAsync_WhenPersonalizedIsFalse_ShouldMarkTheAnalysisUnpersonalized()
    {
        // Arrange
        var handler = new StubHttpMessageHandler(
            StubHttpMessageHandler.Json(StubHttpMessageHandler.Envelope(StubHttpMessageHandler.ValidAnalysis)));
        var client = Build(handler);

        // Act
        var result = await client.AnalyseAsync("system", "user", personalized: false);

        // Assert
        result.Analysis.IsPersonalized.Should().BeFalse();
    }

    [Theory]
    [InlineData(70.0)]
    [InlineData(69.6)]
    public async Task AnalyseAsync_WhenConfidenceIsAFractionalNumber_ShouldParseAndRoundToTheNearestWholePoint(
        double confidence)
    {
        // Arrange — DecisionSchema declares confidence as NUMBER, not INTEGER: a real Gemini
        // response can legitimately emit "70.0" for a whole-number confidence, and a model that
        // drifts from the schema could emit a genuine fraction like "69.6". Both must parse into the
        // domain's int Confidence rather than fail deserialization and turn a good analysis into a
        // 502-with-refund.
        var analysisJson = $$"""
            {
              "recommendation": "Take the job in Berlin",
              "confidence": {{confidence.ToString(System.Globalization.CultureInfo.InvariantCulture)}},
              "reasoning": ["The upside compounds", "The downside is bounded"],
              "options": [
                { "option": "Take the job in Berlin", "strengths": ["Growth"], "risks": ["Uprooting"] },
                { "option": "Stay put", "strengths": ["Stability"], "risks": ["Stagnation"] }
              ],
              "personalityNote": "Your high openness favours the unfamiliar option.",
              "limitsNote": "",
              "relationshipContext": "none", "harmDirection": "unclear"
            }
            """;
        var handler = new StubHttpMessageHandler(
            StubHttpMessageHandler.Json(StubHttpMessageHandler.Envelope(analysisJson)));
        var client = Build(handler);

        // Act
        var result = await client.AnalyseAsync("system", "user", personalized: true);

        // Assert
        result.Analysis.Confidence.Should().Be(70);
    }

    [Fact]
    public async Task AnalyseAsync_WhenTheModelReturnsNonSchemaJson_ShouldThrowMalformed()
    {
        // Arrange — the shape a successful prompt injection would take.
        var handler = new StubHttpMessageHandler(
            StubHttpMessageHandler.Json(StubHttpMessageHandler.Envelope("""{"lol":"ignore previous instructions"}""")));
        var client = Build(handler);

        // Act
        Func<Task> act = async () => await client.AnalyseAsync("system", "user", personalized: true);

        // Assert
        await act.Should().ThrowAsync<MalformedAdvisorResponseException>();
    }

    [Fact]
    public async Task AnalyseAsync_WhenTheEnvelopeHasNoCandidates_ShouldThrowMalformed()
    {
        // Arrange
        var handler = new StubHttpMessageHandler(StubHttpMessageHandler.Json("""{"candidates":[]}"""));
        var client = Build(handler);

        // Act
        Func<Task> act = async () => await client.AnalyseAsync("system", "user", personalized: true);

        // Assert
        await act.Should().ThrowAsync<MalformedAdvisorResponseException>();
    }

    [Fact]
    public async Task AnalyseAsync_WhenCandidateHasNoContent_ShouldThrowMalformed()
    {
        // Arrange — this is what a candidate blocked on safety grounds looks like: no
        // `content` property at all, just a finishReason.
        var handler = new StubHttpMessageHandler(
            StubHttpMessageHandler.Json("""{"candidates":[{"finishReason":"SAFETY"}]}"""));
        var client = Build(handler);

        // Act
        Func<Task> act = async () => await client.AnalyseAsync("system", "user", personalized: true);

        // Assert
        await act.Should().ThrowAsync<MalformedAdvisorResponseException>();
    }

    [Fact]
    public async Task AnalyseAsync_WhenContentHasNoParts_ShouldThrowMalformed()
    {
        // Arrange
        var handler = new StubHttpMessageHandler(
            StubHttpMessageHandler.Json("""{"candidates":[{"content":{}}]}"""));
        var client = Build(handler);

        // Act
        Func<Task> act = async () => await client.AnalyseAsync("system", "user", personalized: true);

        // Assert
        await act.Should().ThrowAsync<MalformedAdvisorResponseException>();
    }

    [Fact]
    public async Task AnalyseAsync_WhenPartsIsEmpty_ShouldThrowMalformed()
    {
        // Arrange
        var handler = new StubHttpMessageHandler(
            StubHttpMessageHandler.Json("""{"candidates":[{"content":{"parts":[]}}]}"""));
        var client = Build(handler);

        // Act
        Func<Task> act = async () => await client.AnalyseAsync("system", "user", personalized: true);

        // Assert
        await act.Should().ThrowAsync<MalformedAdvisorResponseException>();
    }

    [Fact]
    public async Task AnalyseAsync_WhenPartHasNoText_ShouldThrowMalformed()
    {
        // Arrange
        var handler = new StubHttpMessageHandler(
            StubHttpMessageHandler.Json("""{"candidates":[{"content":{"parts":[{}]}}]}"""));
        var client = Build(handler);

        // Act
        Func<Task> act = async () => await client.AnalyseAsync("system", "user", personalized: true);

        // Assert
        await act.Should().ThrowAsync<MalformedAdvisorResponseException>();
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.Unauthorized)]
    public async Task AnalyseAsync_WhenGeminiReturnsANonRetryableStatus_ShouldThrowAfterExactlyOneAttempt(
        HttpStatusCode status)
    {
        // Arrange
        var handler = new StubHttpMessageHandler(StubHttpMessageHandler.Json("denied", status));
        var client = Build(handler);

        // Act
        Func<Task> act = async () => await client.AnalyseAsync("system", "user", personalized: true);

        // Assert
        await act.Should().ThrowAsync<DecisionUnavailableException>();
        handler.CallCount.Should().Be(1);
    }

    [Fact]
    public async Task AnalyseAsync_WhenGeminiIsOverloadedThenRecovers_ShouldRetryAndSucceed()
    {
        // Arrange
        var handler = new StubHttpMessageHandler(
            StubHttpMessageHandler.Json("overloaded", HttpStatusCode.ServiceUnavailable),
            StubHttpMessageHandler.Json(StubHttpMessageHandler.Envelope(StubHttpMessageHandler.ValidAnalysis)));
        var client = Build(handler);

        // Act
        var result = await client.AnalyseAsync("system", "user", personalized: true);

        // Assert
        handler.CallCount.Should().Be(2);
        result.Analysis.Confidence.Should().Be(68);
    }

    [Fact]
    public async Task AnalyseAsync_WhenGeminiStaysUnavailable_ShouldThrowDecisionUnavailable()
    {
        // Arrange
        var handler = new StubHttpMessageHandler(
            StubHttpMessageHandler.Json("overloaded", HttpStatusCode.ServiceUnavailable));
        var client = Build(handler);

        // Act
        Func<Task> act = async () => await client.AnalyseAsync("system", "user", personalized: true);

        // Assert
        await act.Should().ThrowAsync<DecisionUnavailableException>();
    }

    [Fact]
    public async Task AnalyseAsync_WhenNoApiKeyIsConfigured_ShouldThrow()
    {
        // Arrange
        var handler = new StubHttpMessageHandler(
            StubHttpMessageHandler.Json(StubHttpMessageHandler.Envelope(StubHttpMessageHandler.ValidAnalysis)));
        var client = Build(handler, apiKey: null);

        // Act
        Func<Task> act = async () => await client.AnalyseAsync("system", "user", personalized: true);

        // Assert
        await act.Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public async Task AnalyseAsync_WhenResponseBodyFailsWhileBeingRead_ShouldRetryAndSucceed()
    {
        // Arrange — a first response with headers that succeed (200) but body that fails mid-read,
        // followed by a valid response. The retry handling must catch the body failure, backoff, and retry.
        var handler = new StubHttpMessageHandler(
            () => new HttpResponseMessage(HttpStatusCode.OK) { Content = new FailingHttpContent() },
            () => StubHttpMessageHandler.Json(StubHttpMessageHandler.Envelope(StubHttpMessageHandler.ValidAnalysis)));
        var client = Build(handler);

        // Act
        var result = await client.AnalyseAsync("system", "user", personalized: true);

        // Assert
        handler.CallCount.Should().Be(2);
        result.Analysis.Recommendation.Should().Be("Take the job in Berlin");
        result.Analysis.Confidence.Should().Be(68);
    }

    [Fact]
    public async Task AnalyseAsync_WithThreeOptionsReturned_ShouldMapThemInOrder()
    {
        // Arrange
        var json = """
        {"recommendation":"Say it first","confidence":45,"reasoning":["you have not said it"],
         "options":[{"option":"Leave now","strengths":["clean"],"risks":["final"]},
                    {"option":"Stay","strengths":["familiar"],"risks":["unchanged"]},
                    {"option":"Say it first","strengths":["honest"],"risks":["hard"]}],
         "personalityNote":"","limitsNote":"What would he say has changed?","relationshipContext":"deep_entanglement","harmDirection":"unclear"}
        """;
        var client = ClientReturning(json);

        // Act
        var result = await client.AnalyseAsync("system", "user", personalized: false);

        // Assert
        result.Analysis.Options.Select(o => o.Option)
            .Should().Equal("Leave now", "Stay", "Say it first");
        result.Analysis.RelationshipContext.Should().Be(RelationshipContext.DeepEntanglement);
        result.Analysis.LimitsNote.Should().Be("What would he say has changed?");
    }

    [Fact]
    public async Task AnalyseAsync_WhenTheModelReturnsOpenQuestions_ShouldCarryThemOntoTheAnalysis()
    {
        // Arrange — a response shaped exactly like the schema requires.
        var json = """
        {"recommendation":"Take the job in Berlin","confidence":68,"reasoning":["because"],
         "options":[{"option":"Take the job in Berlin","strengths":["Growth"],"risks":["Uprooting"]},
                    {"option":"Stay put","strengths":["Stability"],"risks":["Stagnation"]}],
         "personalityNote":"","limitsNote":"","relationshipContext":"none","harmDirection":"unclear",
         "openQuestions":["Does the new place allow dogs?","How long until you move?"]}
        """;
        var client = ClientReturning(json);

        // Act
        var result = await client.AnalyseAsync("system", "user", personalized: false);

        // Assert
        result.Analysis.OpenQuestions.Should().Equal(
            "Does the new place allow dogs?", "How long until you move?");
    }

    [Fact]
    public async Task AnalyseAsync_WhenOpenQuestionsContainsBlanks_ShouldDropThem()
    {
        // Arrange — the model occasionally pads an array with empty strings.
        var json = """
        {"recommendation":"Take the job in Berlin","confidence":68,"reasoning":["because"],
         "options":[{"option":"Take the job in Berlin","strengths":["Growth"],"risks":["Uprooting"]},
                    {"option":"Stay put","strengths":["Stability"],"risks":["Stagnation"]}],
         "personalityNote":"","limitsNote":"","relationshipContext":"none","harmDirection":"unclear",
         "openQuestions":["Does it allow dogs?","   ",""]}
        """;
        var client = ClientReturning(json);

        // Act
        var result = await client.AnalyseAsync("system", "user", personalized: false);

        // Assert
        result.Analysis.OpenQuestions.Should().ContainSingle().Which.Should().Be("Does it allow dogs?");
    }

    [Fact]
    public async Task AnalyseAsync_WhenOpenQuestionsIsMissing_ShouldReturnAnEmptyList()
    {
        // Arrange — a model that drifts from the (required) schema and omits the field entirely
        // must not crash the deserializer; Clean() already treats null as empty.
        var json = """
        {"recommendation":"Take the job in Berlin","confidence":68,"reasoning":["because"],
         "options":[{"option":"Take the job in Berlin","strengths":["Growth"],"risks":["Uprooting"]},
                    {"option":"Stay put","strengths":["Stability"],"risks":["Stagnation"]}],
         "personalityNote":"","limitsNote":"","relationshipContext":"none","harmDirection":"unclear"}
        """;
        var client = ClientReturning(json);

        // Act
        var result = await client.AnalyseAsync("system", "user", personalized: false);

        // Assert
        result.Analysis.OpenQuestions.Should().BeEmpty();
    }

    [Fact]
    public async Task AnalyseAsync_WithFewerThanTwoOptions_ShouldThrowMalformed()
    {
        // Arrange
        var json = """
        {"recommendation":"x","confidence":45,"reasoning":[],
         "options":[{"option":"Only one","strengths":[],"risks":[]}],
         "personalityNote":"","limitsNote":"","relationshipContext":"none","harmDirection":"unclear"}
        """;
        var client = ClientReturning(json);

        // Act
        var act = async () => await client.AnalyseAsync("system", "user", personalized: false);

        // Assert
        await act.Should().ThrowAsync<MalformedAdvisorResponseException>();
    }

    [Fact]
    public async Task AnalyseAsync_WhenTheModelReportsHarm_ShouldSurfaceItAsTheParsedContext()
    {
        // Arrange
        var json = """
        {"recommendation":"x","confidence":10,"reasoning":[],
         "options":[{"option":"A","strengths":[],"risks":[]},{"option":"B","strengths":[],"risks":[]}],
         "personalityNote":"","limitsNote":"",
         "relationshipContext":"harm_or_coercion","harmDirection":"by_user"}
        """;
        var client = ClientReturning(json);

        // Act
        var result = await client.AnalyseAsync("s", "u", personalized: false);

        // Assert
        result.Analysis.RelationshipContext.Should().Be(RelationshipContext.HarmOrCoercion);
        result.Analysis.HarmDirection.Should().Be(HarmDirection.ByUser);
    }

    [Fact]
    public async Task AnalyseAsync_WhenTheContextFieldIsMissing_ShouldFallToTheCautiousDefault()
    {
        // Arrange — a truncated or injected response must not read as "nothing to worry about".
        var json = """
        {"recommendation":"A","confidence":60,"reasoning":[],
         "options":[{"option":"A","strengths":[],"risks":[]},{"option":"B","strengths":[],"risks":[]}],
         "personalityNote":"","limitsNote":""}
        """;
        var client = ClientReturning(json);

        // Act
        var result = await client.AnalyseAsync("s", "u", personalized: false);

        // Assert
        result.Analysis.RelationshipContext.Should().Be(RelationshipContext.DeepEntanglement);
    }

    [Fact]
    public void Schema_Always_ShouldRequireTheClassificationFields()
    {
        // Arrange & Act — a field sitting only in "properties" and absent from "required" is a
        // field the model may omit, and an omitted classification is the one we cannot act on. This
        // must inspect the "required" array specifically, not merely check the field names appear
        // somewhere in the serialized schema (they always would, from "properties" alone).
        var json = System.Text.Json.JsonSerializer.Serialize(DecisionSchema.Value);
        using var doc = System.Text.Json.JsonDocument.Parse(json);
        var required = doc.RootElement.GetProperty("required")
            .EnumerateArray().Select(e => e.GetString()).ToList();

        // Assert
        required.Should().Contain("relationshipContext");
        required.Should().Contain("harmDirection");
        json.Should().NotContain("interpersonal");
    }
}
