namespace CoreChoice.Application;

/// <summary>
/// The one counted phrase (analyses) already tied to a fixed count in the coins screen —
/// "10 analyses", "30 analyses" — spelled correctly in every shipped language. This must not go
/// through <c>StringFormat='{0} analyses'</c>: Polish needs three distinct forms —
/// <em>1 analiza / 2 analizy / 5 analiz</em> — and which form applies keys on the count's last
/// two digits, not on "one versus many" (12 and 22 both end in 2, yet take different forms).
/// Pure and MAUI-free like <see cref="LanguageChoice"/>, for the same reason: the language is
/// always an argument, never read from ambient culture.
/// </summary>
public static class CountedNoun
{
    /// <summary>Renders "{count} {word}" with the correct plural form for <paramref name="languageCode"/>.</summary>
    public static string Analyses(int count, string languageCode)
    {
        var code = LanguageChoice.IsSupported(languageCode)
            ? languageCode.ToLowerInvariant()
            : LanguageChoice.Fallback;

        return $"{count} {AnalysesWord(count, code)}";
    }

    private static string AnalysesWord(int count, string code) => code switch
    {
        "pl" => PolishAnalysesWord(count),
        "de" => count == 1 ? "Analyse" : "Analysen",
        "fr" => count == 1 ? "analyse" : "analyses",
        "nl" => count == 1 ? "analyse" : "analyses",
        "es" => "análisis",   // invariable in Spanish: same word, singular or plural
        "it" => "analisi",    // invariable in Italian: same word, singular or plural
        _ => count == 1 ? "analysis" : "analyses",   // English, and the fallback
    };

    /// <summary>
    /// Polish's three plural forms, keyed on the count's last two digits per the standard
    /// Polish plural rule — not on "one versus many":
    /// <list type="bullet">
    /// <item><description><b>one</b>: exactly 1 -> "analiza"</description></item>
    /// <item><description><b>few</b>: last digit 2-4, unless the last two digits are 12-14
    /// -> "analizy"</description></item>
    /// <item><description><b>many</b>: everything else (0, 5-21, 22-24 is few again via the
    /// last-digit rule, 25-31, ...) -> "analiz"</description></item>
    /// </list>
    /// 12 and 22 both end in 2 but land in different forms: 12's last two digits (12) fall in
    /// the 12-14 exception, so it takes "many"; 22's last two digits (22) do not, so it takes
    /// "few" from its last digit (2).
    /// </summary>
    private static string PolishAnalysesWord(int count)
    {
        var lastDigit = count % 10;
        var lastTwoDigits = count % 100;

        if (count == 1)
            return "analiza";

        if (lastDigit is >= 2 and <= 4 && lastTwoDigits is < 12 or > 14)
            return "analizy";

        return "analiz";
    }
}
