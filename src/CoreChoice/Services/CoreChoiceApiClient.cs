using System.Net.Http.Json;
using System.Text.Json;
using CoreChoice.Application;
using CoreChoice.Domain;
using Microsoft.Extensions.Options;
using CoreChoice.Localization;
using CoreChoice.Presentation;

namespace CoreChoice.Services;

/// <summary>
/// The MAUI app's only route to the backend. Implements the outbound ports the app needs
/// (<see cref="IDecisionClient"/>, <see cref="ICoinLedgerClient"/>, <see cref="IPersonaCatalog"/>)
/// because all three are the same HTTP conversation with the same device id, and translates every
/// failure the server can return into the application exceptions the view models already
/// understand — a screen should never see a bare <see cref="HttpRequestException"/> or status code.
/// </summary>
internal sealed class CoreChoiceApiClient(HttpClient http, IDeviceIdentity deviceIdentity, IOptions<ApiOptions> options)
    : IDecisionClient, ICoinLedgerClient, IPersonaCatalog, IFramingClient
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<CoinBalance> GetBalanceAsync(CancellationToken ct = default)
    {
        var deviceId = await deviceIdentity.GetOrCreateAsync(ct);
        var response = await SendAsync(HttpMethod.Get, $"api/coins/{deviceId}", body: null, ct);
        var dto = await ReadAsync<BalanceDto>(response, ct);
        return new CoinBalance(dto.Balance);
    }

    public async Task<CoinBalance> EnsureSeededAsync(CancellationToken ct = default)
    {
        var deviceId = await deviceIdentity.GetOrCreateAsync(ct);
        var response = await SendAsync(HttpMethod.Post, "api/coins/ensure", new { deviceId }, ct);
        var dto = await ReadAsync<BalanceDto>(response, ct);
        return new CoinBalance(dto.Balance);
    }

    public async Task<GrantResult> ClaimProfileGrantAsync(CancellationToken ct = default)
    {
        var deviceId = await deviceIdentity.GetOrCreateAsync(ct);
        var response = await SendAsync(HttpMethod.Post, "api/coins/profile-grant", new { deviceId }, ct);
        var dto = await ReadAsync<GrantDto>(response, ct);
        return new GrantResult(dto.Granted, dto.Balance, dto.Reason);
    }

    /// <summary>
    /// Calls <c>POST /api/billing/redeem</c>, which validates the purchase against the Google Play
    /// Developer API and grants the catalog's coin count for the pack once Google confirms it. A
    /// refusal (an unrecognised, cancelled, pending or already-consumed purchase; a token already
    /// redeemed elsewhere; an unknown product) comes back as an ordinary 200 with
    /// <c>GrantDto.Granted</c> false and a machine <c>Reason</c> token — not an exception — which
    /// <c>CoinsViewModel.BuyAsync</c> translates into the sentence shown on screen. A genuine
    /// transport failure still surfaces as an <see cref="HttpRequestException"/>, which
    /// <c>BuyAsync</c> treats as "purchase not completed, nothing consumed".
    /// </summary>
    public async Task<GrantResult> RedeemPurchaseAsync(PurchaseTicket ticket, CancellationToken ct = default)
    {
        var deviceId = await deviceIdentity.GetOrCreateAsync(ct);
        var response = await SendAsync(HttpMethod.Post, "api/billing/redeem", new
        {
            deviceId,
            productId = ticket.ProductId,
            purchaseToken = ticket.PurchaseToken,
        }, ct);
        var dto = await ReadAsync<GrantDto>(response, ct);
        return new GrantResult(dto.Granted, dto.Balance, dto.Reason);
    }

    /// <summary>
    /// Calls <c>POST /api/promo/redeem</c>. Redemption outcomes are expected results the caller
    /// must tell apart, not exceptions: a revoked, expired, unknown or already-redeemed code is a
    /// normal answer from the server, so this reads the status code itself via
    /// <see cref="SendRawAsync"/> instead of going through <see cref="SendAsync"/>'s automatic
    /// throw-on-failure. Anything the server can return that is not one of those expected shapes
    /// (e.g. 429 from the endpoint's own rate limit, or the server being unreachable) still comes
    /// out as the usual exceptions via <see cref="ThrowForFailureAsync"/>.
    /// </summary>
    public async Task<PromoRedemptionResult> RedeemPromoCodeAsync(string code, CancellationToken ct = default)
    {
        var deviceId = await deviceIdentity.GetOrCreateAsync(ct);
        var response = await SendRawAsync(HttpMethod.Post, "api/promo/redeem", new { deviceId, code }, ct);

        switch ((int)response.StatusCode)
        {
            case 200:
                var dto = await ReadAsync<PromoRedeemDto>(response, ct);
                return PromoRedemptionResult.Redeemed(dto.CoinsGranted, dto.Balance);

            case 404:
                return PromoRedemptionResult.Failed(PromoRedemptionOutcome.InvalidCode);

            case 409:
                return PromoRedemptionResult.Failed(PromoRedemptionOutcome.AlreadyRedeemed);

            case 400:
                var error = await ReadErrorFieldAsync(response, ct);
                return error switch
                {
                    "revoked_code" => PromoRedemptionResult.Failed(PromoRedemptionOutcome.RevokedCode),
                    "expired_code" => PromoRedemptionResult.Failed(PromoRedemptionOutcome.ExpiredCode),
                    _ => PromoRedemptionResult.Failed(PromoRedemptionOutcome.Malformed, error),
                };

            default:
                await ThrowForFailureAsync(response, ct);
                // ThrowForFailureAsync always throws for a status code that reaches its default
                // branch (EnsureSuccessStatusCode); this is unreachable but keeps the compiler happy.
                throw new MalformedAdvisorResponseException(
                    $"unexpected status {(int)response.StatusCode} from promo redemption");
        }
    }

    /// <summary>
    /// Calls <c>POST /api/dilemma/frame</c>. The description leaves the device only in this one
    /// request body — never logged, never sent anywhere else, and never echoed back by the
    /// server's response, which is why <see cref="FramingResult"/> has no field for it.
    /// </summary>
    public async Task<FramingResult> FrameAsync(string description, CancellationToken ct = default)
    {
        var deviceId = await deviceIdentity.GetOrCreateAsync(ct);
        // The app's language travels with every request that makes the model write something, so
        // the answer comes back in the language the person reads the app in — whatever language
        // they typed in. Older servers ignore the extra field.
        var response = await SendAsync(
            HttpMethod.Post, "api/dilemma/frame", new { deviceId, description, language = Lang.Code }, ct);
        var dto = await ReadAsync<FramingResponseDto>(response, ct);

        // The cheap short-circuit: refused before the person has even picked a persona. Routed
        // here, not just at analysis time, so this path never quietly falls through to an ordinary
        // "framing" result with an empty options list.
        //
        // The kind alone decides this, deliberately: a refusal whose "support" object failed to
        // deserialize — renamed, truncated, a shape this build does not know — must still be a
        // refusal. Requiring both would drop such a response through to an ordinary framing with
        // no options at all, which is the one outcome that must never happen here. Both parsers
        // below already default an absent or unreadable value to the most cautious reading
        // (Harm with an Unclear direction), which shows the refusal and 112 and no guessed-at
        // helpline.
        if (dto.Kind == "support")
        {
            return new FramingResult(
                Guid.Empty, [], Interpersonal: true, ContextThin: false, ContextPrompt: null, dto.Balance,
                new SupportOutcome(
                    dto.Support?.Kind ?? string.Empty,
                    RelationshipContexts.ParseDirection(dto.Support?.Direction)));
        }

        return new FramingResult(dto.FramingId, dto.Options, dto.Interpersonal, dto.ContextThin, dto.ContextPrompt, dto.Balance);
    }

    public async Task<IReadOnlyList<PersonaSummary>> GetPersonasAsync(CancellationToken ct = default)
    {
        var language = Lang.Code;
        var response = await SendAsync(HttpMethod.Get, $"api/personas?lang={language}", body: null, ct);
        var dtos = await ReadAsync<List<PersonaDto>>(response, ct);

        // A server that predates persona translations answers in English whatever was asked. The
        // names are the one part of that answer the app can put right on its own, so an English
        // name in a Polish app is replaced by the local Polish one rather than shown as is.
        return dtos.Select(d => new PersonaSummary(
                d.Id,
                language != "en" && PersonaDisplayNames.IsEnglishName(d.Id, d.DisplayName)
                    ? PersonaDisplayNames.DisplayName(d.Id)
                    : d.DisplayName,
                d.Description))
            .ToList();
    }

    public async Task<AnalysedDecision> AnalyseAsync(
        DecisionRequest request, Guid? framingId = null, bool followUpAnswered = false, CancellationToken ct = default)
    {
        var deviceId = await deviceIdentity.GetOrCreateAsync(ct);

        var body = new
        {
            deviceId,
            options = request.Dilemma.Options,
            context = request.Dilemma.Context,
            persona = request.Persona.Value,
            weight = request.Weight.Value,
            // The server decides whether an analysis is personalized, not the client: sending a
            // null profile is what makes the answer unpersonalized, regardless of whether the
            // person has ever taken the test.
            profile = BuildProfileDto(request.Profile),
            // The receipt from a successful framing (null for a manual ask, which has none): the
            // server charged one coin when it drafted the options, and redeems that same coin here
            // rather than charging a second one for the analysis it already paid for. Sending null
            // is what makes this an ordinary, full-price analysis — exactly like a manual ask.
            // followUpAnswered is NOT inert the way a missing framingId is: a true value here would
            // never be able to raise the confidence ceiling either way, by design — the ceiling only
            // rises on what Dilemma.Context actually holds, never on a client-supplied claim about
            // it having been extended by a follow-up.
            framingId,
            followUpAnswered,
            language = Lang.Code,
        };

        var response = await SendAsync(HttpMethod.Post, "api/decisions", body, ct);
        return await MapDecisionResponseAsync(response, ct);
    }

    /// <summary>
    /// Calls <c>POST /api/decisions/revise</c>, which redeems <see cref="AnalysedDecision.RevisionToken"/>
    /// for one free revision. Uses <see cref="SendRawAsync"/>, not <see cref="SendAsync"/> — like
    /// <see cref="RedeemPromoCodeAsync"/>, a spent token (409) and an unreachable advisor (502, the
    /// token left untouched) are expected results the caller must tell apart, not exceptions. Any
    /// other status this endpoint can return (a 400 the client's own gating should have prevented, a
    /// genuinely unreachable server) still falls through to <see cref="ThrowForFailureAsync"/>.
    /// </summary>
    public async Task<RevisionOutcome> ReviseAsync(RevisionRequest request, CancellationToken ct = default)
    {
        var deviceId = await deviceIdentity.GetOrCreateAsync(ct);
        var dilemma = request.Request.Dilemma;

        var body = new
        {
            deviceId,
            revisionToken = request.RevisionToken,
            options = dilemma.Options,
            context = dilemma.Context,
            persona = request.Request.Persona.Value,
            weight = request.Request.Weight.Value,
            profile = BuildProfileDto(request.Request.Profile),
            originalRecommendation = request.OriginalRecommendation,
            answers = request.Answers.Select(a => new { question = a.Question, answer = a.Answer }),
            language = Lang.Code,
        };

        var response = await SendRawAsync(HttpMethod.Post, "api/decisions/revise", body, ct);

        switch ((int)response.StatusCode)
        {
            case 200:
                return RevisionOutcome.Success(await MapDecisionResponseAsync(response, ct));

            case 409:
                return RevisionOutcome.Failed(RevisionFailure.TokenUnavailable);

            case 502:
                return RevisionOutcome.Failed(RevisionFailure.ModelUnavailable);

            default:
                await ThrowForFailureAsync(response, ct);
                // ThrowForFailureAsync always throws for a status code that reaches its default
                // branch (EnsureSuccessStatusCode); this is unreachable but keeps the compiler happy.
                throw new MalformedAdvisorResponseException(
                    $"unexpected status {(int)response.StatusCode} from revision");
        }
    }

    /// <summary>The wire shape a personalized request's profile takes — null makes the analysis
    /// unpersonalized regardless of whether the person has ever taken the test. Shared by
    /// <see cref="AnalyseAsync"/> and <see cref="ReviseAsync"/> so the two never drift apart.</summary>
    private static object? BuildProfileDto(OceanProfile profile) =>
        profile.IsPresent
            ? new
            {
                openness = profile.Openness.Value,
                conscientiousness = profile.Conscientiousness.Value,
                extraversion = profile.Extraversion.Value,
                agreeableness = profile.Agreeableness.Value,
                neuroticism = profile.Neuroticism.Value,
            }
            : null;

    /// <summary>
    /// Parses a 200 from either <see cref="AnalyseAsync"/> or <see cref="ReviseAsync"/> — both
    /// answer with the same <see cref="DecisionResponseDto"/> shape, discriminated by
    /// <c>Kind</c> exactly the same way.
    ///
    /// A refusal at analysis (or revision) time. Every analysis field on the wire is empty by
    /// construction (see DecisionResponse.Refusal on the server) — routed here, before any of it is
    /// read, rather than built into a DecisionAnalysis with nothing in it.
    ///
    /// The kind alone decides this, for the same reason FrameAsync's branch does, and it matters
    /// more here: falling through with an unreadable "support" object would build an all-empty
    /// DecisionAnalysis, and that one DOES get written to the device's permanent decision history.
    /// See SupportOutcome for the defaults both parsers fall back to.
    /// </summary>
    private static async Task<AnalysedDecision> MapDecisionResponseAsync(HttpResponseMessage response, CancellationToken ct)
    {
        var dto = await ReadAsync<DecisionResponseDto>(response, ct);

        if (dto.Kind == "support")
        {
            return new AnalysedDecision(
                Analysis: null,
                dto.Balance,
                new SupportOutcome(
                    dto.Support?.Kind ?? string.Empty,
                    RelationshipContexts.ParseDirection(dto.Support?.Direction)));
        }

        // Parsed, not inferred. RelationshipContexts.Parse resolves an absent, unrecognised or
        // truncated value to DeepEntanglement — the most cautious value that still describes an
        // analysis — so a response this build cannot fully read never reads as "no one else is
        // involved". HarmDirection is Unclear on every analysis by construction: a classification
        // that carries a direction is one the server refused, and a refusal arrives as
        // kind = "support" with no analysis in it at all.
        var analysis = new DecisionAnalysis(
            dto.Recommendation,
            dto.Confidence,
            dto.Reasoning,
            dto.Options.Select(o => new OptionAssessment(o.Option, o.Strengths, o.Risks)).ToList(),
            dto.PersonalityNote,
            dto.Personalized,
            dto.LimitsNote,
            RelationshipContexts.Parse(dto.RelationshipContext),
            HarmDirection.Unclear,
            dto.OpenQuestions ?? []);

        return new AnalysedDecision(analysis, dto.Balance, RevisionToken: dto.RevisionToken);
    }

    private async Task<HttpResponseMessage> SendAsync(
        HttpMethod method, string path, object? body, CancellationToken ct)
    {
        var response = await SendRawAsync(method, path, body, ct);

        if (!response.IsSuccessStatusCode)
            await ThrowForFailureAsync(response, ct);

        return response;
    }

    /// <summary>
    /// Sends the request and translates genuine transport failures (unreachable server, timeout)
    /// into <see cref="DecisionUnavailableException"/>, but returns whatever status code the server
    /// answered with rather than throwing for it — <see cref="SendAsync"/> layers that throw-on-
    /// failure behaviour on top for every caller except <see cref="RedeemPromoCodeAsync"/>, which
    /// needs to read expected non-2xx outcomes (404/400/409) itself.
    /// </summary>
    private async Task<HttpResponseMessage> SendRawAsync(
        HttpMethod method, string path, object? body, CancellationToken ct)
    {
        // Defensive: the composition root is expected to set the typed HttpClient's BaseAddress
        // from ApiOptions.BaseUrl, but a client built without that step (e.g. constructed by hand)
        // still works rather than throwing on a relative-URI request.
        var requestUri = http.BaseAddress is null
            ? new Uri(new Uri(options.Value.BaseUrl), path)
            : new Uri(path, UriKind.Relative);
        using var request = new HttpRequestMessage(method, requestUri);
        if (body is not null)
            request.Content = JsonContent.Create(body, options: JsonOptions);

        try
        {
            return await http.SendAsync(request, ct);
        }
        catch (HttpRequestException ex)
        {
            throw new DecisionUnavailableException(AppResources.Get("ErrorServerUnreachable"), ex);
        }
        catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
        {
            // The typed client's own Timeout fired (surfaced as TaskCanceledException wrapping a
            // TimeoutException), not the caller's token — a genuine failure, not a cancellation.
            // When ct itself was cancelled (the caller navigated away, etc.) this filter is false
            // and the exception propagates unchanged as the cancellation it is.
            throw new DecisionUnavailableException(AppResources.Get("ErrorTimedOut"), ex);
        }
    }

    /// <summary>
    /// Translates the wire failures the backend can return rather than letting them leak: a
    /// screen that sees a bare transport exception cannot tell "you're out of coins" from
    /// "the model is down" from "you're being rate-limited", and shows the same unhelpful error
    /// for all three.
    /// </summary>
    private static async Task ThrowForFailureAsync(HttpResponseMessage response, CancellationToken ct)
    {
        switch ((int)response.StatusCode)
        {
            case 402:
                var (required, available) = await ReadCoinShortfallAsync(response, ct);
                throw new InsufficientCoinsException(required, available);

            case 502:
                throw new MalformedAdvisorResponseException(
                    $"the server rejected the advisor's response: {await SafeReadBodyAsync(response, ct)}");

            case 503:
                throw new DecisionUnavailableException(AppResources.Get("ErrorAdvisorUnavailable"));

            case 429:
                throw new DecisionUnavailableException(AppResources.Get("ErrorTooManyRequests"));

            default:
                // A status code with no dedicated case above (a 400 validation failure is the
                // realistic one) still carries the server's own plain-text explanation in its
                // `error` field. EnsureSuccessStatusCode()'s own message never reads the body, so
                // without this a legible reason the server already gave in plain text — e.g. "An
                // option cannot be empty. (Parameter 'optionA')" — was thrown away, and diagnosing
                // it meant reading server logs and reproducing the call by hand. When there is no
                // such field (a route that returns no body at all), fall back to the framework's
                // own message rather than inventing one.
                var detail = await ReadErrorFieldAsync(response, ct);
                if (detail is not null)
                    throw new HttpRequestException(detail, null, response.StatusCode);

                response.EnsureSuccessStatusCode();
                break;
        }
    }

    private static async Task<(int Required, int Available)> ReadCoinShortfallAsync(
        HttpResponseMessage response, CancellationToken ct)
    {
        try
        {
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            var required = doc.RootElement.TryGetProperty("required", out var r) ? r.GetInt32() : 0;
            var balance = doc.RootElement.TryGetProperty("balance", out var b) ? b.GetInt32() : 0;
            return (required, balance);
        }
        catch (JsonException)
        {
            return (0, 0);
        }
    }

    private static async Task<string?> ReadErrorFieldAsync(HttpResponseMessage response, CancellationToken ct)
    {
        try
        {
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            return doc.RootElement.TryGetProperty("error", out var e) ? e.GetString() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static async Task<string> SafeReadBodyAsync(HttpResponseMessage response, CancellationToken ct)
    {
        try
        {
            return await response.Content.ReadAsStringAsync(ct);
        }
        catch (HttpRequestException)
        {
            return string.Empty;
        }
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, CancellationToken ct)
    {
        T? value;
        try
        {
            value = await response.Content.ReadFromJsonAsync<T>(JsonOptions, ct);
        }
        catch (JsonException ex)
        {
            // A 2xx carrying a body that is not the JSON we expect. The realistic cause on a phone
            // is a captive portal or proxy answering with its own HTML page, not our server.
            throw new MalformedAdvisorResponseException($"the response body was not valid JSON: {ex.Message}");
        }
        catch (NotSupportedException ex)
        {
            // Same situation, caught earlier: the content type is not JSON at all.
            throw new MalformedAdvisorResponseException($"the response was not JSON: {ex.Message}");
        }

        return value ?? throw new MalformedAdvisorResponseException("the response body was empty or null.");
    }

    private sealed record BalanceDto(Guid DeviceId, int Balance);

    private sealed record GrantDto(Guid DeviceId, int Balance, bool Granted, string? Reason);

    private sealed record PromoRedeemDto(int CoinsGranted, int Balance);

    private sealed record PersonaDto(string Id, string DisplayName, string Description);

    /// <summary>
    /// <c>Kind</c> and <c>Support</c> are read back here so a refusal at framing time — the cheap
    /// short-circuit, before the person has even picked a persona — is never silently dropped.
    /// Before this, only <see cref="DecisionResponseDto"/> read these fields, which meant the
    /// framing endpoint's own refusal reached this client as an ordinary "framing" result with an
    /// empty options list rather than as the support outcome it actually was.
    /// </summary>
    private sealed record FramingResponseDto(
        Guid FramingId,
        IReadOnlyList<string> Options,
        bool Interpersonal,
        bool ContextThin,
        string? ContextPrompt,
        string? Kind,
        SupportPayloadDto? Support,
        int Balance);

    private sealed record OptionAssessmentDto(
        string Option, IReadOnlyList<string> Strengths, IReadOnlyList<string> Risks);

    /// <summary>
    /// The analysis half of POST /api/decisions (and the same shape POST /api/decisions/revise
    /// answers with). <c>Kind</c> and <c>Support</c> are on the wire already and read back here so
    /// nothing silently drops them; routing a "support" response to the support screen is
    /// <see cref="MapDecisionResponseAsync"/>'s job. <c>OpenQuestions</c> and <c>RevisionToken</c>
    /// carry the free-revision offer this analysis earns — see <see cref="DecisionAnalysis.OpenQuestions"/>
    /// and <see cref="AnalysedDecision.RevisionToken"/>.
    /// </summary>
    private sealed record DecisionResponseDto(
        string Recommendation,
        int Confidence,
        IReadOnlyList<string> Reasoning,
        IReadOnlyList<OptionAssessmentDto> Options,
        string PersonalityNote,
        bool Personalized,
        string LimitsNote,
        string? RelationshipContext,
        string? Kind,
        SupportPayloadDto? Support,
        int Balance,
        IReadOnlyList<string>? OpenQuestions,
        Guid? RevisionToken);

    private sealed record SupportPayloadDto(string Kind, string? Direction);
}
