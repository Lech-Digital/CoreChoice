using CoreChoice.Domain;
using CoreChoice.Localization;

namespace CoreChoice.Presentation;

/// <summary>
/// Builds the one piece of local commentary on the result screen: which trait pulls hardest away
/// from the middle, which trait pulls hardest the other way, and what that pairing tends to cost.
///
/// This runs entirely against the profile already sitting on the phone — no network call, no
/// server round trip — because the result screen has to render with no signal at all. The test
/// result is free and unconditional; that promise would break the moment the one sentence that
/// makes the result feel earned depended on a request that could fail.
///
/// Deterministic: the same five scores always produce the same note, since the only inputs are
/// the scores themselves and fixed, hand-written phrase tables below.
/// </summary>
public static class ProfileNoteComposer
{
    /// <summary>
    /// A trait counts as pulling away from the middle once it is off-centre by this much — the
    /// same 15-point distance that separates "Moderate" from "Low"/"High" in <see cref="TraitDisplayBand"/>.
    /// </summary>
    private const int SalientDeviation = 15;

    private static readonly Trait[] AllTraits =
    [
        Trait.Openness, Trait.Conscientiousness, Trait.Extraversion, Trait.Agreeableness, Trait.Neuroticism,
    ];

    public static string Compose(OceanProfile profile)
    {
        var deviations = AllTraits
            .Select(t => (Trait: t, Dev: profile[t].Value - 50))
            .OrderByDescending(d => Math.Abs(d.Dev))
            .ToArray();

        var primary = deviations[0];

        if (Math.Abs(primary.Dev) < SalientDeviation)
        {
            return Lang.Pick(
                "No trait here pulls far from the middle. That is an even profile, which tends "
                + "to make you adaptable rather than predictable in any one direction.",
                "Żadna cecha nie odbiega tu daleko od środka. To wyrównany profil, dzięki któremu "
                + "łatwiej się dostosowujesz, zamiast reagować przewidywalnie w jedną stronę.");
        }

        var primaryIsHigh = primary.Dev > 0;
        var polish = Lang.IsPolish;
        var lead = primaryIsHigh
            ? (polish ? PlHighLead : HighLead)[primary.Trait]
            : (polish ? PlLowLead : LowLead)[primary.Trait];

        var secondary = deviations
            .Skip(1)
            .Where(d => Math.Sign(d.Dev) == (primaryIsHigh ? -1 : 1) && Math.Abs(d.Dev) >= SalientDeviation)
            .FirstOrDefault();

        if (secondary == default)
            return polish
                ? $"{lead}. Reszta twojego profilu pozostaje blisko środka."
                : $"{lead}. The rest of your profile stays close to the middle.";

        var secondaryIsHigh = secondary.Dev > 0;
        var trail = secondaryIsHigh
            ? (polish ? PlHighTrail : HighTrail)[secondary.Trait]
            : (polish ? PlLowTrail : LowTrail)[secondary.Trait];
        var consequence = primaryIsHigh
            ? (polish ? PlHighConsequence : HighConsequence)[primary.Trait]
            : (polish ? PlLowConsequence : LowConsequence)[primary.Trait];

        return $"{lead}, {trail}. {consequence}";
    }

    // Leads open the sentence: "{Lead}, {trail}." — used for whichever trait deviates furthest
    // from the middle, in the direction it actually deviates.
    private static readonly Dictionary<Trait, string> HighLead = new()
    {
        [Trait.Openness] = "You are drawn to what is new and possible",
        [Trait.Conscientiousness] = "You are drawn to finishing what you start",
        [Trait.Extraversion] = "You are energized by people and noise",
        [Trait.Agreeableness] = "You are quick to give others the benefit of the doubt",
        [Trait.Neuroticism] = "You feel things sharply",
    };

    private static readonly Dictionary<Trait, string> LowLead = new()
    {
        [Trait.Openness] = "You favor the tried and the already-understood",
        [Trait.Conscientiousness] = "You start more than you finish",
        [Trait.Extraversion] = "You keep your own company",
        [Trait.Agreeableness] = "You say what you think, even when it costs you the room",
        [Trait.Neuroticism] = "You stay steady under pressure",
    };

    // Trails close the sentence, attached after the lead — used for the trait pulling the
    // opposite way from the lead trait, phrased as what it costs or neglects.
    private static readonly Dictionary<Trait, string> HighTrail = new()
    {
        [Trait.Openness] = "and give real weight to ideas that haven't proven themselves yet",
        [Trait.Conscientiousness] = "and less comfortable leaving things loose or unresolved",
        [Trait.Extraversion] = "and less at ease with long stretches of solitude",
        [Trait.Agreeableness] = "and slower to say the blunt thing a situation actually calls for",
        [Trait.Neuroticism] = "and less able to shrug off a setback and move on",
    };

    private static readonly Dictionary<Trait, string> LowTrail = new()
    {
        [Trait.Openness] = "and less drawn to the untested or the strange",
        [Trait.Conscientiousness] = "and less drawn to the systems that make new things survive",
        [Trait.Extraversion] = "and less inclined to seek out a room full of people",
        [Trait.Agreeableness] = "and less inclined to spare someone's feelings to keep the peace",
        [Trait.Neuroticism] = "and less quick to notice when something is actually wrong",
    };

    // The closing consequence sentence, keyed only to the lead trait: the two clauses above
    // already name the specific pairing, so this line draws out the further implication rather
    // than repeating it.
    private static readonly Dictionary<Trait, string> HighConsequence = new()
    {
        [Trait.Openness] = "That combination tends to produce a great many beginnings.",
        [Trait.Conscientiousness] = "That combination tends to produce work that outlasts the person who made it.",
        [Trait.Extraversion] = "That combination tends to fill a room faster than it settles one.",
        [Trait.Agreeableness] = "That combination tends to keep the peace at the cost of saying the hard thing.",
        [Trait.Neuroticism] = "That combination tends to turn small setbacks into long recoveries.",
    };

    private static readonly Dictionary<Trait, string> LowConsequence = new()
    {
        [Trait.Openness] = "That combination tends to produce steady ground and few surprises.",
        [Trait.Conscientiousness] = "That combination tends to leave good ideas half-built.",
        [Trait.Extraversion] = "That combination tends to produce depth in a few places rather than reach across many.",
        [Trait.Agreeableness] = "That combination tends to clear the air faster than it wins people over.",
        [Trait.Neuroticism] = "That combination tends to miss the early signal that something needs attention.",
    };

    // Polish: the same slots, written so that no word agrees with the reader's gender — the
    // sentence frame has no past-tense verb or adjective describing "you".
    private static readonly Dictionary<Trait, string> PlHighLead = new()
    {
        [Trait.Openness] = "Ciągnie cię do tego, co nowe i możliwe",
        [Trait.Conscientiousness] = "Lubisz kończyć to, co zaczynasz",
        [Trait.Extraversion] = "Ludzie i gwar dodają ci energii",
        [Trait.Agreeableness] = "Łatwo dajesz innym kredyt zaufania",
        [Trait.Neuroticism] = "Mocno przeżywasz to, co się dzieje",
    };

    private static readonly Dictionary<Trait, string> PlLowLead = new()
    {
        [Trait.Openness] = "Wolisz to, co sprawdzone i już zrozumiałe",
        [Trait.Conscientiousness] = "Więcej zaczynasz, niż kończysz",
        [Trait.Extraversion] = "Dobrze ci we własnym towarzystwie",
        [Trait.Agreeableness] = "Mówisz, co myślisz, nawet gdy zraża to innych",
        [Trait.Neuroticism] = "Pod presją zachowujesz spokój",
    };

    private static readonly Dictionary<Trait, string> PlHighTrail = new()
    {
        [Trait.Openness] = "a przy tym poważnie traktujesz pomysły, które jeszcze się nie sprawdziły",
        [Trait.Conscientiousness] = "a przy tym trudno ci zostawić sprawy niedomknięte",
        [Trait.Extraversion] = "a przy tym trudniej ci znieść długie okresy samotności",
        [Trait.Agreeableness] = "a przy tym wolniej przychodzi ci powiedzieć coś prosto z mostu, gdy sytuacja tego wymaga",
        [Trait.Neuroticism] = "a przy tym trudniej ci otrząsnąć się po porażce i iść dalej",
    };

    private static readonly Dictionary<Trait, string> PlLowTrail = new()
    {
        [Trait.Openness] = "a przy tym mniej ciągnie cię do tego, co niesprawdzone i dziwne",
        [Trait.Conscientiousness] = "a przy tym mniej pociągają cię systemy, dzięki którym nowe rzeczy przetrwają",
        [Trait.Extraversion] = "a przy tym rzadziej szukasz pokoju pełnego ludzi",
        [Trait.Agreeableness] = "a przy tym rzadziej oszczędzasz czyjeś uczucia dla świętego spokoju",
        [Trait.Neuroticism] = "a przy tym wolniej zauważasz, że coś jest naprawdę nie tak",
    };

    private static readonly Dictionary<Trait, string> PlHighConsequence = new()
    {
        [Trait.Openness] = "Takie połączenie zwykle daje mnóstwo początków.",
        [Trait.Conscientiousness] = "Takie połączenie zwykle daje pracę, która przetrwa swojego autora.",
        [Trait.Extraversion] = "Takie połączenie zwykle szybciej rozkręca towarzystwo, niż je uspokaja.",
        [Trait.Agreeableness] = "Takie połączenie zwykle utrzymuje spokój kosztem trudnych słów, które nie padają.",
        [Trait.Neuroticism] = "Takie połączenie zwykle zamienia drobne porażki w długie powroty do równowagi.",
    };

    private static readonly Dictionary<Trait, string> PlLowConsequence = new()
    {
        [Trait.Openness] = "Takie połączenie zwykle daje stabilny grunt i niewiele niespodzianek.",
        [Trait.Conscientiousness] = "Takie połączenie zwykle zostawia dobre pomysły w połowie drogi.",
        [Trait.Extraversion] = "Takie połączenie zwykle daje głębię w kilku miejscach zamiast zasięgu w wielu.",
        [Trait.Agreeableness] = "Takie połączenie zwykle szybciej oczyszcza atmosferę, niż zjednuje ludzi.",
        [Trait.Neuroticism] = "Takie połączenie zwykle przeocza wczesny sygnał, że coś wymaga uwagi.",
    };
}
