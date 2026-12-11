namespace CoreChoice.Domain;

/// <summary>
/// The IPIP Big-Five Factor Markers, 50 items (Goldberg, 1992). Public domain: the International
/// Personality Item Pool places its items in the public domain explicitly, which is why this
/// instrument was chosen over the BFI-2 or the NEO, both of which carry licensing conditions.
///
/// Each item is prefixed "I…" in the UI ("I am the life of the party"). The stem is omitted here so
/// the presentation layer controls phrasing without the scoring layer caring.
/// </summary>
public static class IpipItemBank
{
    public const int ItemCount = 50;

    /// <summary>Lowest and highest valid Likert response.</summary>
    public const int MinResponse = 1;
    public const int MaxResponse = 5;

    private static readonly IpipItem[] All =
    [
        new(1,  "Am the life of the party.",                              Trait.Extraversion,       false),
        new(2,  "Feel little concern for others.",                        Trait.Agreeableness,      true),
        new(3,  "Am always prepared.",                                    Trait.Conscientiousness,  false),
        new(4,  "Get stressed out easily.",                               Trait.Neuroticism,        false),
        new(5,  "Have a rich vocabulary.",                                Trait.Openness,           false),
        new(6,  "Don't talk a lot.",                                      Trait.Extraversion,       true),
        new(7,  "Am interested in people.",                               Trait.Agreeableness,      false),
        new(8,  "Leave my belongings around.",                            Trait.Conscientiousness,  true),
        new(9,  "Am relaxed most of the time.",                           Trait.Neuroticism,        true),
        new(10, "Have difficulty understanding abstract ideas.",          Trait.Openness,           true),
        new(11, "Feel comfortable around people.",                        Trait.Extraversion,       false),
        new(12, "Insult people.",                                         Trait.Agreeableness,      true),
        new(13, "Pay attention to details.",                              Trait.Conscientiousness,  false),
        new(14, "Worry about things.",                                    Trait.Neuroticism,        false),
        new(15, "Have a vivid imagination.",                              Trait.Openness,           false),
        new(16, "Keep in the background.",                                Trait.Extraversion,       true),
        new(17, "Sympathize with others' feelings.",                      Trait.Agreeableness,      false),
        new(18, "Make a mess of things.",                                 Trait.Conscientiousness,  true),
        new(19, "Seldom feel blue.",                                      Trait.Neuroticism,        true),
        new(20, "Am not interested in abstract ideas.",                   Trait.Openness,           true),
        new(21, "Start conversations.",                                   Trait.Extraversion,       false),
        new(22, "Am not interested in other people's problems.",          Trait.Agreeableness,      true),
        new(23, "Get chores done right away.",                            Trait.Conscientiousness,  false),
        new(24, "Am easily disturbed.",                                   Trait.Neuroticism,        false),
        new(25, "Have excellent ideas.",                                  Trait.Openness,           false),
        new(26, "Have little to say.",                                    Trait.Extraversion,       true),
        new(27, "Have a soft heart.",                                     Trait.Agreeableness,      false),
        new(28, "Often forget to put things back in their proper place.", Trait.Conscientiousness,  true),
        new(29, "Get upset easily.",                                      Trait.Neuroticism,        false),
        new(30, "Do not have a good imagination.",                        Trait.Openness,           true),
        new(31, "Talk to a lot of different people at parties.",          Trait.Extraversion,       false),
        new(32, "Am not really interested in others.",                    Trait.Agreeableness,      true),
        new(33, "Like order.",                                            Trait.Conscientiousness,  false),
        new(34, "Change my mood a lot.",                                  Trait.Neuroticism,        false),
        new(35, "Am quick to understand things.",                         Trait.Openness,           false),
        new(36, "Don't like to draw attention to myself.",                Trait.Extraversion,       true),
        new(37, "Take time out for others.",                              Trait.Agreeableness,      false),
        new(38, "Shirk my duties.",                                       Trait.Conscientiousness,  true),
        new(39, "Have frequent mood swings.",                             Trait.Neuroticism,        false),
        new(40, "Use difficult words.",                                   Trait.Openness,           false),
        new(41, "Don't mind being the center of attention.",              Trait.Extraversion,       false),
        new(42, "Feel others' emotions.",                                 Trait.Agreeableness,      false),
        new(43, "Follow a schedule.",                                     Trait.Conscientiousness,  false),
        new(44, "Get irritated easily.",                                  Trait.Neuroticism,        false),
        new(45, "Spend time reflecting on things.",                       Trait.Openness,           false),
        new(46, "Am quiet around strangers.",                             Trait.Extraversion,       true),
        new(47, "Make people feel at ease.",                              Trait.Agreeableness,      false),
        new(48, "Am exacting in my work.",                                Trait.Conscientiousness,  false),
        new(49, "Often feel blue.",                                       Trait.Neuroticism,        false),
        new(50, "Am full of ideas.",                                      Trait.Openness,           false),
    ];

    /// <summary>
    /// Polish wording of the same fifty items, by item number. CoreChoice's own translation: IPIP
    /// publishes no Polish version of the 50-item Big-Five markers (verified 2026-09-19, see the
    /// multi-language spec), so these were written to keep each item's sense and, above all, its
    /// direction — the reverse-keying is pinned by item number and does not move with the words.
    /// Every item is a first-person present-tense sentence with no gendered adjective, so it reads
    /// the same to every reader.
    /// </summary>
    private static readonly string[] Polish =
    [
        /* (1, 2) */ "Jestem duszą towarzystwa.",
        /* (2, 2) */ "Mało obchodzą mnie inni ludzie.",
        /* (3, 2) */ "Zawsze mam wszystko przygotowane.",
        /* (4, 2) */ "Łatwo się stresuję.",
        /* (5, 2) */ "Mam bogate słownictwo.",
        /* (6, 2) */ "Nie mówię dużo.",
        /* (7, 2) */ "Interesują mnie ludzie.",
        /* (8, 2) */ "Zostawiam swoje rzeczy, gdzie popadnie.",
        /* (9, 2) */ "Przez większość czasu czuję spokój.",
        /* (10, 2) */ "Trudno mi zrozumieć abstrakcyjne idee.",
        /* (11, 2) */ "Dobrze czuję się wśród ludzi.",
        /* (12, 2) */ "Obrażam ludzi.",
        /* (13, 2) */ "Zwracam uwagę na szczegóły.",
        /* (14, 2) */ "Martwię się różnymi sprawami.",
        /* (15, 2) */ "Mam bujną wyobraźnię.",
        /* (16, 2) */ "Trzymam się na uboczu.",
        /* (17, 2) */ "Wczuwam się w uczucia innych.",
        /* (18, 2) */ "Wprowadzam bałagan w swoje sprawy.",
        /* (19, 2) */ "Rzadko miewam chandrę.",
        /* (20, 2) */ "Nie interesują mnie abstrakcyjne idee.",
        /* (21, 2) */ "Zaczynam rozmowy.",
        /* (22, 2) */ "Nie interesują mnie problemy innych ludzi.",
        /* (23, 2) */ "Obowiązki załatwiam od razu.",
        /* (24, 2) */ "Łatwo wytrącić mnie z równowagi.",
        /* (25, 2) */ "Mam świetne pomysły.",
        /* (26, 2) */ "Niewiele mam do powiedzenia.",
        /* (27, 2) */ "Mam miękkie serce.",
        /* (28, 2) */ "Często zapominam odłożyć rzeczy na miejsce.",
        /* (29, 2) */ "Łatwo się przejmuję.",
        /* (30, 2) */ "Nie mam dobrej wyobraźni.",
        /* (31, 2) */ "Na imprezach rozmawiam z wieloma różnymi osobami.",
        /* (32, 2) */ "Tak naprawdę inni mnie nie interesują.",
        /* (33, 2) */ "Lubię porządek.",
        /* (34, 2) */ "Często zmienia mi się nastrój.",
        /* (35, 2) */ "Szybko łapię, o co chodzi.",
        /* (36, 2) */ "Nie lubię zwracać na siebie uwagi.",
        /* (37, 2) */ "Znajduję czas dla innych.",
        /* (38, 2) */ "Wymiguję się od obowiązków.",
        /* (39, 2) */ "Miewam częste wahania nastroju.",
        /* (40, 2) */ "Używam trudnych słów.",
        /* (41, 2) */ "Nie przeszkadza mi bycie w centrum uwagi.",
        /* (42, 2) */ "Odczuwam emocje innych.",
        /* (43, 2) */ "Trzymam się planu.",
        /* (44, 2) */ "Łatwo się irytuję.",
        /* (45, 2) */ "Poświęcam czas na rozmyślanie o różnych sprawach.",
        /* (46, 2) */ "Przy obcych mało się odzywam.",
        /* (47, 2) */ "Sprawiam, że ludzie czują się swobodnie.",
        /* (48, 2) */ "W pracy wymagam od siebie dokładności.",
        /* (49, 2) */ "Często miewam chandrę.",
        /* (50, 2) */ "Mam mnóstwo pomysłów.",
    ];

    /// <summary>Who wrote an item set: the IPIP project itself, or CoreChoice.</summary>
    public enum Source
    {
        OfficialIpip,
        CoreChoiceTranslation,
    }

    /// <summary>English is the original; Polish is CoreChoice's own translation.</summary>
    public static Source SourceFor(string? languageCode) =>
        IsPolish(languageCode) ? Source.CoreChoiceTranslation : Source.OfficialIpip;

    /// <summary>
    /// The item as a full sentence the person reads: "I am the life of the party." in English,
    /// "Jestem duszą towarzystwa." in Polish. Any language other than Polish is English.
    /// </summary>
    public static string Statement(int number, string? languageCode)
    {
        var item = ByNumber(number);
        if (IsPolish(languageCode))
            return Polish[number - 1];

        return $"I {char.ToLowerInvariant(item.Text[0])}{item.Text[1..]}";
    }

    private static bool IsPolish(string? languageCode) =>
        string.Equals(languageCode, "pl", StringComparison.OrdinalIgnoreCase);

    public static IReadOnlyList<IpipItem> Items => All;

    public static IpipItem ByNumber(int number) =>
        All.FirstOrDefault(i => i.Number == number)
        ?? throw new ArgumentException($"No IPIP item numbered {number}.", nameof(number));
}
