namespace CoreChoice.Ai;

/// <summary>
/// The response schema every analysis must match.
///
/// This is a security control as much as a formatting one: constrained decoding means a successful
/// prompt injection cannot produce prose in place of the analysis — it produces a response that
/// fails to parse, which is a handled error rather than an escape.
/// </summary>
internal static class DecisionSchema
{
    private static object OptionSchema => new
    {
        type = "OBJECT",
        properties = new
        {
            option = new { type = "STRING" },
            strengths = new { type = "ARRAY", items = new { type = "STRING" } },
            risks = new { type = "ARRAY", items = new { type = "STRING" } },
        },
        required = new[] { "option", "strengths", "risks" },
    };

    public static object Value => new
    {
        type = "OBJECT",
        properties = new
        {
            recommendation = new { type = "STRING" },
            // NUMBER, not INTEGER: the spec describes confidence as a number, and a real Gemini
            // response can legitimately emit "70.0" for a whole-number confidence. Declaring this
            // INTEGER makes that a schema violation the model never actually commits, but a "70.0"
            // that slips through as a bare JSON number still fails a strict int deserialization on
            // our side — see GeminiClient.Payload.Confidence, which is a double for the same reason.
            confidence = new { type = "NUMBER" },
            reasoning = new { type = "ARRAY", items = new { type = "STRING" } },
            options = new { type = "ARRAY", items = OptionSchema },
            personalityNote = new { type = "STRING" },
            limitsNote = new { type = "STRING" },
            relationshipContext = new { type = "STRING" },
            harmDirection = new { type = "STRING" },
            openQuestions = new { type = "ARRAY", items = new { type = "STRING" } },
        },
        required = new[]
        {
            "recommendation", "confidence", "reasoning", "options",
            "personalityNote", "limitsNote", "relationshipContext", "harmDirection", "openQuestions",
        },
    };
}
