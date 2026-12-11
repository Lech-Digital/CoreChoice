using System.Text;
using CoreChoice.Ai;
using CoreChoice.Application;
using CoreChoice.Domain;
using CoreChoice.Server.Services;

namespace CoreChoice.Server.Endpoints;

/// <summary>
/// <c>POST /api/decisions/revise</c>, separate from <c>POST /api/decisions</c> because the rules
/// differ: free, once, and only after a prior analysis. Folding this into the endpoint that charges
/// money is how a refund bug gets written — see <see cref="DecisionEndpoint"/>'s own compensation
/// paths for how much care that already needs.
///
/// The ordering below is the whole correctness story: Gemini is called BEFORE the token is
/// consumed, never after. A token consumed first and refunded on failure would be a second
/// compensating path to get wrong, on top of the one <see cref="DecisionEndpoint"/> already has.
/// </summary>
internal static class ReviseEndpoint
{
    public static async Task<IResult> Revise(
        ReviseDecisionRequest request,
        IPromptStore prompts,
        IGeminiClient gemini,
        IRevisionTokenStore revisionTokens,
        ICoinStore coins,
        ILogger<Program> logger,
        CancellationToken ct)
    {
        // ---- 1. Validate — nothing here spends the token or calls Gemini -----------------------
        if (request.DeviceId == Guid.Empty)
            return Results.BadRequest(new { error = "deviceId is required." });

        if (request.RevisionToken == Guid.Empty)
            return Results.BadRequest(new { error = "revisionToken is required." });

        if (!PersonaId.TryFrom(request.Persona, out var persona))
            return Results.BadRequest(new { error = "persona is not a valid identifier." });

        // Answering a subset of the questions is the common case, and answering none is refused
        // client-side before a request is even made — but the server must not depend on that.
        var answers = (request.Answers ?? [])
            .Where(a => !string.IsNullOrWhiteSpace(a.Answer))
            .ToList();
        if (answers.Count == 0)
            return Results.BadRequest(new { error = "At least one answer is required." });

        Dilemma dilemma;
        DecisionWeight weight;
        OceanProfile profile;
        try
        {
            var followUpContext = BuildFollowUpContext(request.Context, request.OriginalRecommendation, answers);
            dilemma = Dilemma.Create(request.Options, followUpContext);
            weight = DecisionWeight.From(request.Weight);
            profile = DecisionEndpoint.MapProfile(request.Profile);
        }
        catch (Exception ex) when (ex is ArgumentException or ArgumentOutOfRangeException)
        {
            return Results.BadRequest(new { error = ex.Message });
        }

        var prompt = await prompts.GetActivePromptAsync(persona, ct);
        if (prompt is null)
            return Results.BadRequest(new { error = $"Unknown persona '{persona.Value}'." });

        // No framing receipt exists for a revision — there is no coin path here at all, prepaid or
        // otherwise — so the prompt is assembled the same way the typed path's is: with no prior
        // classification. The analysis model's own report is the only classification there is.
        var assembled = PromptAssembler.Assemble(
            prompt.Template, profile, weight, dilemma, RelationshipContext.None, request.Language);

        // ---- 2. Call Gemini FIRST. The token is not touched until this returns. -----------------
        DecisionResult result;
        try
        {
            result = await gemini.AnalyseAsync(
                assembled.SystemPrompt, assembled.UserBlock, assembled.Personalized, ct);
        }
        catch (Exception ex) when (ex is MalformedAdvisorResponseException or DecisionUnavailableException
            or OperationCanceledException or HttpRequestException)
        {
            // Nothing was consumed. The person keeps the free revision they were promised, and a
            // retry with the same token can succeed.
            logger.LogWarning(ex,
                "Revision failed for persona {Persona}; the revision token was not touched.", persona.Value);
            return Results.Json(new { error = "The advisor is temporarily unavailable. Please try again." },
                statusCode: StatusCodes.Status502BadGateway);
        }

        var effective = result.Analysis.RelationshipContext;

        if (effective.RequiresSupportPath())
        {
            // A revision that classifies graver than the original returns the existing support
            // payload, exactly as DecisionEndpoint does — and, exactly as DecisionEndpoint's prepaid
            // path leaves the receipt unspent on a refusal, the token here is left unconsumed. The
            // person was promised a free revision, not a free look at whether asking would be
            // refused.
            //
            // The balance is read-only here, purely to fill DecisionResponse's shape — a revision
            // never spends or refunds a coin, so this is never a charge.
            var refusalBalance = await coins.GetBalanceAsync(request.DeviceId, ct);
            return Results.Ok(DecisionResponse.Refusal(effective, result.Analysis.HarmDirection, refusalBalance));
        }

        // ---- 3. Only now: consume the token. ----------------------------------------------------
        var consumed = await revisionTokens.TryConsumeAsync(request.RevisionToken, request.DeviceId, ct);
        if (!consumed)
            return Results.Json(new { error = "This revision has already been used." },
                statusCode: StatusCodes.Status409Conflict);

        // Read-only, same as the refusal branch above: carried for DecisionResponse shape-
        // compatibility with the client's existing parsing, never a charge — a revision is free.
        var balance = await coins.GetBalanceAsync(request.DeviceId, ct);

        var clampCeiling = ConfidenceCeiling.For(effective);
        var confidence = clampCeiling is { } cap
            ? Math.Min(result.Analysis.Confidence, cap)
            : result.Analysis.Confidence;

        // No second revision is offered, so no new token is issued — RevisionToken is null.
        return Results.Ok(DecisionResponse.Analysis(
            result.Analysis.Recommendation,
            confidence,
            result.Analysis.Reasoning,
            [.. result.Analysis.Options.Select(o => new OptionAssessmentDto(o.Option, o.Strengths, o.Risks))],
            result.Analysis.PersonalityNote,
            result.Analysis.IsPersonalized,
            result.Analysis.LimitsNote,
            effective,
            balance,
            openQuestions: [],
            revisionToken: null));
    }

    /// <summary>
    /// Folds the original context, the original recommendation and the answered questions into one
    /// block of free text, which flows into <see cref="Dilemma.Context"/> exactly the way the
    /// person's own description already does — fenced and XML-escaped in
    /// <see cref="PromptAssembler"/>'s user block, never interpolated into an instruction position.
    /// The answers are user text; this is what keeps them data.
    /// </summary>
    private static string BuildFollowUpContext(
        string? originalContext, string? originalRecommendation, IReadOnlyList<QuestionAnswerDto> answers)
    {
        var sb = new StringBuilder();

        if (!string.IsNullOrWhiteSpace(originalContext))
            sb.AppendLine(originalContext.Trim());

        if (!string.IsNullOrWhiteSpace(originalRecommendation))
        {
            if (sb.Length > 0) sb.AppendLine();
            sb.AppendLine($"An earlier pass recommended: {originalRecommendation.Trim()}");
        }

        if (sb.Length > 0) sb.AppendLine();
        sb.AppendLine("The person has since answered some of the questions that could change this recommendation:");
        foreach (var qa in answers)
            sb.AppendLine($"Q: {qa.Question.Trim()} A: {qa.Answer!.Trim()}");

        return sb.ToString();
    }
}
