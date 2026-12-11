using CoreChoice.Localization;

namespace CoreChoice.Presentation;

/// <summary>One onboarding screen's text: a micro-label, a serif headline, a supporting line.</summary>
public sealed record OnboardingScreen(string Label, string Headline, string Body);

/// <summary>
/// Every word the onboarding says, in one place and free of MAUI types so it can be asserted on
/// by exact string — the same reason <see cref="WaitingLineComposer"/> and
/// <see cref="ProfileNoteComposer"/> live where they do.
///
/// Screen 3 describes the two-option flow the app actually has. The describe-then-confirm flow
/// exists on the server but not in this app yet; teaching it here would be misleading on first
/// run. When it ships, this file and its test change together.
/// </summary>
public static class OnboardingCopy
{
    // Computed on every read, not stored: a language switch rebuilds the pages, and a list
    // captured once at type initialisation would keep the first language forever.
    public static IReadOnlyList<OnboardingScreen> Screens => Lang.IsPolish ? Polish : English;

    private static readonly IReadOnlyList<OnboardingScreen> English =
    [
        new("What this is",
            "You are not short of options",
            "You have read the reviews, made the list, asked three friends and had three answers. "
            + "What is missing is not more information. It is a way to stop."),

        new("Why the profile",
            "Fifty questions, yours to keep",
            "The personality test is free and stays free — the result is yours whether you ever "
            + "ask a question or not. It changes how you are advised, not whether you are."),

        new("How to ask",
            "Name the two things it's between",
            "Write down the two options as you would say them out loud, add anything that "
            + "matters, and say how much rides on it. Then pick who answers."),
    ];

    private static readonly IReadOnlyList<OnboardingScreen> Polish =
    [
        new("Czym to jest",
            "Opcji ci nie brakuje",
            "Opinie przeczytane, lista spisana, trzech znajomych zapytanych i trzy różne odpowiedzi. "
            + "Brakuje nie kolejnych informacji, tylko sposobu, żeby przestać się wahać."),

        new("Po co profil",
            "Pięćdziesiąt pytań, wynik zostaje u ciebie",
            "Test osobowości jest bezpłatny i taki zostanie — wynik należy do ciebie, niezależnie od "
            + "tego, czy kiedykolwiek o coś zapytasz. Zmienia to, jak ci doradzam, a nie to, czy w ogóle doradzam."),

        new("Jak pytać",
            "Nazwij dwie rzeczy, między którymi wybierasz",
            "Zapisz obie opcje tak, jak mówisz o nich na głos, dodaj, co ważne, "
            + "i określ, ile od tego zależy. Potem wybierz, kto ma odpowiedzieć."),
    ];

    public static string SkipAction => Lang.Pick("Skip for now", "Na razie pomiń");
    public static string NextAction => Lang.Pick("Next", "Dalej");
    public static string StartTestAction => Lang.Pick("Take the test", "Zrób test");
}
