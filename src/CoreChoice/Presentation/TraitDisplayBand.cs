using CoreChoice.Domain;
using CoreChoice.Localization;

namespace CoreChoice.Presentation;

/// <summary>
/// The five-level band the result screen shows next to each trait row ("Very high" down to
/// "Very low"). This is display-only: <see cref="TraitScore.Band"/> stays the coarse three-level
/// band the server's prompt assembly depends on, and nothing here feeds that path — a screen and
/// a prompt are allowed to want different resolutions of the same number.
///
/// Boundaries are symmetric around the midpoint (50): 15 and 85 mark the outer step away from the
/// centre, 35 and 65 the inner one. The same 15-point distance is what <see cref="ProfileNoteComposer"/>
/// treats as "meaningfully far from the middle" — a trait is non-"Moderate" here exactly when it
/// is salient there.
/// </summary>
public static class TraitDisplayBand
{
    public static string DisplayBand(this TraitScore score) => score.Value switch
    {
        <= 15 => Lang.Pick("Very low", "Bardzo niski"),
        <= 35 => Lang.Pick("Low", "Niski"),
        <= 65 => Lang.Pick("Moderate", "Umiarkowany"),
        <= 85 => Lang.Pick("High", "Wysoki"),
        _ => Lang.Pick("Very high", "Bardzo wysoki"),
    };
}

/// <summary>
/// The five trait names and the coarse "Openness high" summary line, in the language in effect.
/// The summary uses <see cref="TraitScore.Band"/>'s three levels, the same cut the prompt uses.
/// </summary>
public static class TraitNames
{
    public static string Display(Trait trait) => trait switch
    {
        Trait.Openness => Lang.Pick("Openness", "Otwartość"),
        Trait.Conscientiousness => Lang.Pick("Conscientiousness", "Sumienność"),
        Trait.Extraversion => Lang.Pick("Extraversion", "Ekstrawersja"),
        Trait.Agreeableness => Lang.Pick("Agreeableness", "Ugodowość"),
        Trait.Neuroticism => Lang.Pick("Neuroticism", "Neurotyczność"),
        _ => trait.ToString(),
    };

    /// <summary>"low", "moderate" or "high"; in Polish the feminine form, agreeing with every trait
    /// name above.</summary>
    public static string CoarseBand(TraitScore score) => score.Band switch
    {
        "low" => Lang.Pick("low", "niska"),
        "moderate" => Lang.Pick("moderate", "umiarkowana"),
        _ => Lang.Pick("high", "wysoka"),
    };

    /// <summary>"Openness high · Conscientiousness low · …", every trait in the fixed order.</summary>
    public static string Summary(OceanProfile profile) => string.Join(" · ",
        new[] { Trait.Openness, Trait.Conscientiousness, Trait.Extraversion, Trait.Agreeableness, Trait.Neuroticism }
            .Select(t => $"{Display(t)} {CoarseBand(profile[t])}"));
}
