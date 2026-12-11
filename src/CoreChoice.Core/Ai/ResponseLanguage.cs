using CoreChoice.Application;

namespace CoreChoice.Ai;

/// <summary>
/// The one instruction that tells the model which language to answer in, for the analysis, the
/// revision and the framing call alike.
///
/// The code arrives from the client, so it is never interpolated: only a code
/// <see cref="LanguageChoice"/> recognises selects one of the fixed sentences below, and anything
/// else (absent, blank, unknown, an attempted injection) selects nothing at all. Nothing is the
/// behaviour every client had before this existed, which is what an app that does not send a
/// language still gets.
///
/// The person's own words are the exception, and the instruction says so explicitly: the options
/// they typed are quoted back to them, and translating their own phrasing reads as a misquote.
/// relationshipContext and harmDirection are machine codes that the server parses; a model that
/// localised them ("brak", "przemoc") would silently fall through to the cautious default.
/// </summary>
public static class ResponseLanguage
{
    private static readonly IReadOnlyDictionary<string, string> Names = new Dictionary<string, string>
    {
        ["en"] = "English",
        ["pl"] = "Polish (polski)",
    };

    /// <summary>The supported, lower-case code, or null when <paramref name="code"/> selects no instruction.</summary>
    public static string? Normalize(string? code) =>
        LanguageChoice.IsSupported(code) && Names.ContainsKey(code!.Trim().ToLowerInvariant())
            ? code.Trim().ToLowerInvariant()
            : null;

    /// <summary>Appended to an analysis or revision system prompt. Null means: add nothing.</summary>
    public static string? AnalysisInstruction(string? code)
    {
        var normalized = Normalize(code);
        if (normalized is null) return null;
        var name = Names[normalized];

        return $"""
                Language: write every user-facing field of your response in {name}: the
                recommendation, every reasoning point, every strength and risk, personalityNote,
                limitsNote and every openQuestion. Do this whatever language the person wrote their
                options or context in{PolishRegister(normalized)}.

                The one exception is the person's own words. In each options entry, copy the option
                text exactly as they wrote it, in its original language, and whenever you name one of
                their options, quote it exactly as written. Never translate their options.

                relationshipContext and harmDirection are machine-readable codes, not prose: always
                use the exact English values listed above, whatever language the rest is in.
                """;
    }

    /// <summary>Appended to the framing system prompt. Null means: add nothing.</summary>
    public static string? FramingInstruction(string? code)
    {
        var normalized = Normalize(code);
        if (normalized is null) return null;
        var name = Names[normalized];

        return $"""
                Language: write the options and contextPrompt in {name}, whatever language the
                description is in{PolishRegister(normalized)}. Where the person used a name or a
                phrase of their own, keep it as they wrote it.

                relationshipContext and harmDirection are machine-readable codes, not prose: always
                use the exact English values listed above.
                """;
    }

    private static string PolishRegister(string code) =>
        code == "pl"
            ? ". Write natural, idiomatic Polish, addressing the person directly with the informal \"ty\""
            : string.Empty;
}
