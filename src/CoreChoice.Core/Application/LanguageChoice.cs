namespace CoreChoice.Application;

/// <summary>
/// One language the app can present its interface in. <see cref="Code"/> is empty for the
/// "System" entry — "follow the OS" is a real, selectable choice in its own right, not merely
/// the absence of one.
/// </summary>
public sealed record AppLanguage(string Code, string NativeName);

/// <summary>
/// Every rule for deciding which language CoreChoice speaks, as pure functions of plain
/// strings. Lives in <c>CoreChoice.Core</c> — no MAUI types, no <see cref="System.Globalization.CultureInfo"/>
/// reads — because ambient culture cannot be varied reliably inside a test run: the language
/// must always be an argument. A thin, MAUI-aware <c>LanguageService</c> (added separately) owns
/// <c>Preferences</c> and culture assignment and makes no decisions of its own; every decision
/// lives here so it can be a unit test.
/// </summary>
public static class LanguageChoice
{
    /// <summary>The language <see cref="Resolve"/> lands on when nothing else applies.</summary>
    public const string Fallback = "en";

    /// <summary>
    /// System first (a real, selectable entry — empty <see cref="AppLanguage.Code"/> means
    /// "follow the OS"), then the shipped languages, each labelled with its own native name so a
    /// person can find the word they call their own language by.
    ///
    /// English and Polish are the languages the whole app is translated into (interface, test
    /// items, composed text, store listing). Adding a language here without its resx satellite,
    /// its composer tables and its test items would make the picker offer a half-translated app,
    /// and the completeness tests driven by this list fail loudly when that happens.
    /// </summary>
    public static IReadOnlyList<AppLanguage> Supported { get; } =
    [
        new("", "System"),
        new("en", "English"),
        new("pl", "Polski"),
    ];

    /// <summary>The real language codes, without the "System" entry.</summary>
    public static IReadOnlyList<string> Codes { get; } =
        Supported.Skip(1).Select(l => l.Code).ToList();

    /// <summary>
    /// True when <paramref name="code"/> is one of the shipped languages (case-insensitive).
    /// The empty "System" sentinel and any unrecognised code are both <c>false</c> — this checks
    /// membership in the real, resolvable set, not "is this a valid stored value".
    /// </summary>
    public static bool IsSupported(string? code) =>
        !string.IsNullOrWhiteSpace(code)
        && Codes.Contains(code.ToLowerInvariant());

    /// <summary>
    /// The language actually in effect. An explicit, recognised stored code wins outright.
    /// Otherwise — including when the stored code is junk we do not ship, which must be
    /// ignored rather than honoured, or a corrupted preference would permanently pin someone to
    /// a language that does not exist — an empty/unrecognised stored code follows the OS
    /// language when we ship it, and falls back to <see cref="Fallback"/> otherwise. Never
    /// returns anything but one of the real codes.
    /// </summary>
    public static string Resolve(string? storedCode, string? osTwoLetterCode)
    {
        if (IsSupported(storedCode))
            return storedCode!.ToLowerInvariant();

        if (IsSupported(osTwoLetterCode))
            return osTwoLetterCode!.ToLowerInvariant();

        return Fallback;
    }

    // Region-qualified because a speech recogniser matches an installed model far more
    // reliably from "pl-PL" than from a bare "pl".
    private static readonly IReadOnlyDictionary<string, string> SpeechTags = new Dictionary<string, string>
    {
        ["en"] = "en-GB",
        ["pl"] = "pl-PL",
    };

    /// <summary>Region-qualifies a shipped language code for speech recognition.</summary>
    public static string ToSpeechTag(string code) =>
        SpeechTags.TryGetValue(code.ToLowerInvariant(), out var tag)
            ? tag
            : SpeechTags[Fallback];
}
