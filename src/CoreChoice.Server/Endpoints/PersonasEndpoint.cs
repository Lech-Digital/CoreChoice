using CoreChoice.Ai;
using CoreChoice.Server.Services;

namespace CoreChoice.Server.Endpoints;

internal static class PersonasEndpoint
{
    /// <summary>
    /// The picker's contents. Returns names and descriptions only — the prompt templates are the
    /// product's actual intellectual property and have no business on the wire.
    ///
    /// <para>
    /// The language is chosen by the <c>lang</c> query parameter ("pl"), and by nothing else. A
    /// header such as Accept-Language is deliberately not consulted: the 1.4.0 app shows these
    /// names inside an English interface, and an HTTP stack that started sending the phone's
    /// language would hand it Polish names in English chrome. Only a client that asks gets a
    /// translation, and an unknown or absent code is English, field for field what it always was.
    /// </para>
    /// </summary>
    public static async Task<IResult> List(IPromptStore prompts, string? lang, CancellationToken ct)
    {
        var language = ResponseLanguage.Normalize(lang);
        var personas = language is null or "en"
            ? await prompts.GetActivePersonasAsync(ct)
            : await prompts.GetActivePersonasAsync(language, ct);

        return Results.Ok(personas
            .Select(p => new PersonaResponse(p.Id, p.DisplayName, p.Description))
            .ToList());
    }
}
