namespace CoreChoice.Application;

/// <summary>The grammatical number a counted noun takes. English uses One and Many only.</summary>
public enum PluralForm
{
    One,
    Few,
    Many,
}

/// <summary>
/// Counted phrases ("10 analyses", "3 questions") spelled correctly in every shipped language.
/// These must not go through <c>StringFormat='{0} analyses'</c>: Polish needs three distinct
/// forms — <em>1 analiza / 2 analizy / 5 analiz</em> — and which form applies keys on the count's
/// last two digits, not on "one versus many" (12 and 22 both end in 2, yet take different forms).
/// Pure and MAUI-free like <see cref="LanguageChoice"/>, for the same reason: the language is
/// always an argument, never read from ambient culture.
/// </summary>
public static class CountedNoun
{
    /// <summary>Renders "{count} {word}" with the correct plural form for <paramref name="languageCode"/>.</summary>
    public static string Analyses(int count, string languageCode) =>
        $"{count} {Pick(count, languageCode, en: ("analysis", "analyses"), pl: ("analiza", "analizy", "analiz"))}";

    /// <summary>
    /// The plural form <paramref name="count"/> takes in <paramref name="languageCode"/>. An
    /// unsupported code is treated as English, the same fallback <see cref="LanguageChoice.Resolve"/>
    /// applies everywhere else.
    /// </summary>
    public static PluralForm FormFor(int count, string? languageCode) =>
        Normalise(languageCode) == "pl"
            ? PolishForm(count)
            : (count == 1 ? PluralForm.One : PluralForm.Many);

    /// <summary>
    /// Picks the word for <paramref name="count"/>: English from its two forms, Polish from its
    /// three. The count itself is not included, so callers can place it wherever the sentence
    /// needs it.
    /// </summary>
    public static string Pick(
        int count, string? languageCode, (string One, string Many) en, (string One, string Few, string Many) pl)
    {
        var form = FormFor(count, languageCode);
        if (Normalise(languageCode) == "pl")
        {
            return form switch
            {
                PluralForm.One => pl.One,
                PluralForm.Few => pl.Few,
                _ => pl.Many,
            };
        }

        return form == PluralForm.One ? en.One : en.Many;
    }

    private static string Normalise(string? languageCode) =>
        LanguageChoice.IsSupported(languageCode) ? languageCode!.ToLowerInvariant() : LanguageChoice.Fallback;

    /// <summary>
    /// Polish's three plural forms, keyed on the count's last two digits per the standard
    /// Polish plural rule — not on "one versus many":
    /// <list type="bullet">
    /// <item><description><b>one</b>: exactly 1 -> "analiza"</description></item>
    /// <item><description><b>few</b>: last digit 2-4, unless the last two digits are 12-14
    /// -> "analizy"</description></item>
    /// <item><description><b>many</b>: everything else (0, 5-21, 25-31, ...) -> "analiz"</description></item>
    /// </list>
    /// 12 and 22 both end in 2 but land in different forms: 12's last two digits (12) fall in
    /// the 12-14 exception, so it takes "many"; 22's last two digits (22) do not, so it takes
    /// "few" from its last digit (2).
    /// </summary>
    private static PluralForm PolishForm(int count)
    {
        var lastDigit = Math.Abs(count) % 10;
        var lastTwoDigits = Math.Abs(count) % 100;

        if (count == 1)
            return PluralForm.One;

        if (lastDigit is >= 2 and <= 4 && lastTwoDigits is < 12 or > 14)
            return PluralForm.Few;

        return PluralForm.Many;
    }
}
