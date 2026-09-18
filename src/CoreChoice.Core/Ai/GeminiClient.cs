using System.Text.Json;
using System.Text.Json.Serialization;
using CoreChoice.Application;
using CoreChoice.Domain;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CoreChoice.Ai;

public sealed class GeminiClient(
    HttpClient http,
    IOptions<GeminiOptions> options,
    ILogger<GeminiClient>? logger = null) : IGeminiClient
{
    private readonly GeminiOptions _options = options.Value;

    public async Task<DecisionResult> AnalyseAsync(
        string systemPrompt, string userBlock, bool personalized, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(_options.ApiKey))
            throw new InvalidOperationException("Gemini API key is not configured.");

        var request = new
        {
            systemInstruction = new { parts = new[] { new { text = systemPrompt } } },
            contents = new[] { new { role = "user", parts = new[] { new { text = userBlock } } } },
            generationConfig = new
            {
                // Both are needed. Gemini picks a random seed unless given one, so temperature 0
                // alone still lets the same dilemma come back shaped differently each time — which
                // makes a bug report describing "the answer was wrong" impossible to reproduce.
                temperature = 0.0,
                seed = 7,
                responseMimeType = "application/json",
                responseSchema = DecisionSchema.Value,
            },
        };

        var json = await GeminiTransport.SendWithRetryAsync(
            http, _options, $"v1beta/models/{_options.Model}:generateContent", request, logger, "", ct);
        return Read(json, personalized);
    }

    private DecisionResult Read(string responseJson, bool personalized)
    {
        using var doc = GeminiTransport.ParseEnvelope(responseJson);

        var usage = ReadUsage(doc.RootElement);

        var text = GeminiTransport.ExtractCandidateText(doc.RootElement);

        Payload? payload;
        try
        {
            payload = JsonSerializer.Deserialize<Payload>(text);
        }
        catch (JsonException ex)
        {
            throw new MalformedAdvisorResponseException($"analysis was not JSON: {ex.Message}");
        }

        if (payload?.Recommendation is null or "")
            throw new MalformedAdvisorResponseException("analysis did not match the schema");

        if (payload.Options is null
            || payload.Options.Count < Dilemma.MinOptions
            || payload.Options.Count > Dilemma.MaxOptions)
            throw new MalformedAdvisorResponseException(
                $"analysis returned {payload.Options?.Count ?? 0} option(s), expected " +
                $"{Dilemma.MinOptions}-{Dilemma.MaxOptions}");

        var analysis = new DecisionAnalysis(
            payload.Recommendation.Trim(),
            // The wire value is a double (see Payload.Confidence) because a real Gemini response
            // can emit "70.0" for a whole-number confidence; DecisionAnalysis.Confidence stays an
            // int, so clamp first (guarding against an out-of-range or fractional value from a
            // model that ignores the schema) and then round to the nearest whole point.
            (int)Math.Round(Math.Clamp(payload.Confidence, 0, 100), MidpointRounding.AwayFromZero),
            Clean(payload.Reasoning),
            payload.Options
                .Select(o => new OptionAssessment(
                    o.Option?.Trim() ?? string.Empty, Clean(o.Strengths), Clean(o.Risks)))
                .ToList(),
            payload.PersonalityNote?.Trim() ?? string.Empty,
            personalized,
            payload.LimitsNote?.Trim() ?? string.Empty,
            payload.Interpersonal);

        return new DecisionResult(analysis, usage);
    }

    private static IReadOnlyList<string> Clean(string[]? values) =>
        (values ?? []).Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v.Trim()).ToList();

    private static TokenUsage ReadUsage(JsonElement root)
    {
        if (!root.TryGetProperty("usageMetadata", out var usage))
            return TokenUsage.Empty;

        static int Read(JsonElement e, string name) =>
            e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n)
                ? n : 0;

        return new TokenUsage(
            Read(usage, "promptTokenCount"),
            Read(usage, "candidatesTokenCount"),
            Read(usage, "totalTokenCount"));
    }

    private sealed class Payload
    {
        [JsonPropertyName("recommendation")] public string? Recommendation { get; set; }
        [JsonPropertyName("confidence")] public double Confidence { get; set; }
        [JsonPropertyName("reasoning")] public string[]? Reasoning { get; set; }
        [JsonPropertyName("options")] public List<OptionPayload>? Options { get; set; }
        [JsonPropertyName("personalityNote")] public string? PersonalityNote { get; set; }
        [JsonPropertyName("limitsNote")] public string? LimitsNote { get; set; }
        [JsonPropertyName("interpersonal")] public bool Interpersonal { get; set; }

        internal sealed class OptionPayload
        {
            [JsonPropertyName("option")] public string? Option { get; set; }
            [JsonPropertyName("strengths")] public string[]? Strengths { get; set; }
            [JsonPropertyName("risks")] public string[]? Risks { get; set; }
        }
    }
}
