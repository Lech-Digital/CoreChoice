using System.Globalization;
using CoreChoice.Application;

namespace CoreChoice.Localization;

/// <summary>
/// Which of the shipped languages is in effect right now, for every piece of code that has to
/// choose words. MAUI-free, so it is linked by source into <c>CoreChoice.App.Tests</c>.
///
/// In the app the answer comes from <see cref="CultureInfo.CurrentUICulture"/>, which
/// <c>LanguageService</c> sets at startup and on every switch. A test never touches that ambient
/// culture: it wraps its Act in <see cref="Use"/>, an <see cref="AsyncLocal{T}"/> override that
/// flows through awaits and cannot leak into a test running in parallel. That is what keeps "the
/// language is an argument" true for tests without threading a language code through every
/// view model and composer.
/// </summary>
public static class Lang
{
    private static readonly AsyncLocal<string?> Override = new();

    /// <summary>"en" or "pl" — never anything else, never empty.</summary>
    public static string Code =>
        Override.Value
        ?? LanguageChoice.Resolve(storedCode: null, CultureInfo.CurrentUICulture.TwoLetterISOLanguageName);

    public static bool IsPolish => Code == "pl";

    /// <summary>The culture resource lookups and number/date formatting use for <see cref="Code"/>.</summary>
    public static CultureInfo Culture => CultureFor(Code);

    /// <summary>The words for the language in effect.</summary>
    public static string Pick(string en, string pl) => IsPolish ? pl : en;

    /// <summary>The culture a shipped language code formats with. English is en-GB, matching the
    /// app's British spelling; anything unrecognised is English.</summary>
    public static CultureInfo CultureFor(string? code) =>
        string.Equals(code, "pl", StringComparison.OrdinalIgnoreCase)
            ? CultureInfo.GetCultureInfo("pl-PL")
            : CultureInfo.GetCultureInfo("en-GB");

    /// <summary>Runs everything until disposal as if <paramref name="code"/> were the app's
    /// language. For tests, and for nothing else.</summary>
    public static IDisposable Use(string code)
    {
        var previous = Override.Value;
        Override.Value = LanguageChoice.Resolve(code, null);
        return new Restore(previous);
    }

    private sealed class Restore(string? previous) : IDisposable
    {
        public void Dispose() => Override.Value = previous;
    }
}
