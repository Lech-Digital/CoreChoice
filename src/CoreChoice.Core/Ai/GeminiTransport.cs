using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CoreChoice.Application;
using CoreChoice.Domain;
using Microsoft.Extensions.Logging;

namespace CoreChoice.Ai;

/// <summary>
/// The retry/backoff loop and candidate-envelope unwrapping shared by every Gemini caller
/// (<see cref="GeminiClient"/>, <see cref="GeminiFramingAdvisor"/>). Each caller keeps its own
/// system prompt, request payload, response schema and payload-to-domain mapping — only the
/// genuinely identical mechanism, sending the request with retries and pulling the model's raw
/// text out of the candidate envelope, lives here, so a future fix to the retry logic or the
/// envelope shape reaches both callers instead of just one.
/// </summary>
internal static class GeminiTransport
{
    /// <summary>
    /// Posts <paramref name="request"/> to <paramref name="url"/>, retrying transient failures up
    /// to <see cref="GeminiOptions.MaxAttempts"/> times, and returns the raw response body.
    /// <paramref name="logSuffix"/> lets a caller distinguish its own log lines (e.g. " while
    /// framing") without duplicating the loop.
    /// </summary>
    public static async Task<string> SendWithRetryAsync(
        HttpClient http,
        GeminiOptions options,
        string url,
        object request,
        ILogger? logger,
        string logSuffix,
        CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            using var httpRequest = new HttpRequestMessage(HttpMethod.Post, url)
            {
                Content = JsonContent.Create(request),
            };
            httpRequest.Headers.Add("X-goog-api-key", options.ApiKey);

            HttpResponseMessage response;
            try
            {
                response = await http.SendAsync(httpRequest, HttpCompletionOption.ResponseHeadersRead, ct);
            }
            catch (HttpRequestException ex)
            {
                if (attempt >= options.MaxAttempts)
                    throw new DecisionUnavailableException("The advisor could not be reached.", ex);
                await BackoffAsync(attempt, ct);
                continue;
            }

            using (response)
            {
                if (response.IsSuccessStatusCode)
                {
                    try
                    {
                        return await response.Content.ReadAsStringAsync(ct);
                    }
                    catch (HttpRequestException ex)
                    {
                        if (attempt >= options.MaxAttempts)
                            throw new DecisionUnavailableException("The advisor could not be reached.", ex);
                        await BackoffAsync(attempt, ct);
                        continue;
                    }
                }

                var retryable = response.StatusCode
                    is HttpStatusCode.TooManyRequests
                    or HttpStatusCode.ServiceUnavailable
                    or HttpStatusCode.InternalServerError;

                if (!retryable || attempt >= options.MaxAttempts)
                {
                    logger?.LogWarning("Gemini returned {Status} after {Attempts} attempt(s){Suffix}.",
                        (int)response.StatusCode, attempt, logSuffix);
                    throw new DecisionUnavailableException(
                        $"The advisor returned {(int)response.StatusCode}.");
                }
            }

            await BackoffAsync(attempt, ct);
        }
    }

    private static Task BackoffAsync(int attempt, CancellationToken ct) =>
        Task.Delay(TimeSpan.FromMilliseconds(200 * Math.Pow(2, attempt - 1)), ct);

    /// <summary>
    /// Parses the raw Gemini response envelope, throwing the same
    /// <see cref="MalformedAdvisorResponseException"/> a caller would have thrown by hand.
    /// </summary>
    public static JsonDocument ParseEnvelope(string responseJson)
    {
        try
        {
            return JsonDocument.Parse(responseJson);
        }
        catch (JsonException ex)
        {
            throw new MalformedAdvisorResponseException($"envelope was not JSON: {ex.Message}");
        }
    }

    /// <summary>
    /// Unwraps a parsed envelope down to the first candidate's raw text. This is the part that is
    /// identical across every schema — the schema only shapes what is inside that text — so
    /// callers deserialize <c>text</c> into their own Payload type afterwards and raise their own
    /// error message on failure (kept as-is: "analysis was not JSON" vs. "framing was not JSON").
    /// </summary>
    public static string ExtractCandidateText(JsonElement root)
    {
        if (!root.TryGetProperty("candidates", out var candidates)
            || candidates.ValueKind != JsonValueKind.Array
            || candidates.GetArrayLength() == 0)
            throw new MalformedAdvisorResponseException("no candidates returned");

        var candidate = candidates[0];

        if (!candidate.TryGetProperty("content", out var content))
            throw new MalformedAdvisorResponseException(
                "candidate has no content (this is what a safety-blocked candidate looks like)");

        if (!content.TryGetProperty("parts", out var parts))
            throw new MalformedAdvisorResponseException("content has no parts");

        if (parts.ValueKind != JsonValueKind.Array || parts.GetArrayLength() == 0)
            throw new MalformedAdvisorResponseException("parts was empty");

        if (!parts[0].TryGetProperty("text", out var textElement))
            throw new MalformedAdvisorResponseException("parts[0] has no text");

        var text = textElement.GetString();

        if (string.IsNullOrWhiteSpace(text))
            throw new MalformedAdvisorResponseException("empty candidate text");

        return text;
    }

    /// <summary>
    /// Reads Gemini's <c>usageMetadata</c> block, shared by both callers so a framing call's cost
    /// can be recorded exactly the same way an analysis call's already was. Missing or malformed
    /// fields read as zero rather than throwing — a lost token count is not a reason to fail a
    /// response that otherwise parsed.
    /// </summary>
    public static TokenUsage ReadUsage(JsonElement root)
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
}
