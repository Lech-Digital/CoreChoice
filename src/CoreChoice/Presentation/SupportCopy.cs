using CoreChoice.Application;
using CoreChoice.Domain;

namespace CoreChoice.Presentation;

/// <summary>
/// The three shapes a support-path refusal takes on screen. Defined here, client-side, rather
/// than as a second copy of <c>RelationshipContext</c> or a new enum in <c>CoreChoice.Core</c> —
/// the server already speaks these as the wire strings "harm", "unlawful" and "self_harm"
/// (see <c>SupportOutcome</c>), and this is the one place that turns those strings into something
/// a screen can switch on.
/// </summary>
public enum SupportKind { Harm, Unlawful, SelfHarm }

/// <summary>Everything one support screen needs to show, already resolved for one kind, one
/// direction and one language. See <see cref="SupportCopy.For"/>.</summary>
public sealed record SupportScreenCopy(
    string Headline,
    string Body,
    string ServiceLine,
    string EmergencyLine,
    string GoBackLabel,
    string GoBackNote);

/// <summary>
/// The copy for CoreChoice's support screen — spec §4 — in all seven shipped languages. MAUI-free
/// by design, like <see cref="SupportResources"/> and <see cref="SupportViewModel"/>: linked by
/// source into <c>CoreChoice.App.Tests</c>, where the exact wording is asserted.
///
/// Plain, calm, adult register throughout. No diagnosis, no accusation, no therapy voice, no
/// legal boilerplate — see the <c>by_user</c> lines especially: someone who asks an app about
/// their own violence has given us the only opening anyone is likely to get, and a screen that
/// shames them closes it.
/// </summary>
public static class SupportCopy
{
    /// <summary>
    /// Turns the wire's raw <c>kind</c> string (see <c>SupportOutcome.Kind</c>) into the enum this
    /// screen switches on. An unrecognised value — a future rename, a truncated response — resolves
    /// to <see cref="SupportKind.Harm"/> with whatever direction was parsed (itself already
    /// defaulting to <see cref="HarmDirection.Unclear"/> when unreadable — see
    /// <c>RelationshipContexts.ParseDirection</c>), which is the most cautious combination that
    /// still renders a screen: <c>Harm</c> + <c>Unclear</c> shows the refusal and 112 with no
    /// service line at all, never a guessed-at helpline.
    /// </summary>
    public static SupportKind KindFromWire(string? wireValue) => wireValue switch
    {
        "harm" => SupportKind.Harm,
        "unlawful" => SupportKind.Unlawful,
        "self_harm" => SupportKind.SelfHarm,
        _ => SupportKind.Harm,
    };

    /// <summary>
    /// Resolves the full screen copy for one kind, one direction and one language.
    /// <paramref name="direction"/> is read only when <paramref name="kind"/> is
    /// <see cref="SupportKind.Harm"/> — it selects which service line (if any) is offered and
    /// NOTHING else; the refusal text itself never varies by direction. An unrecognised
    /// <paramref name="languageCode"/> falls back to <see cref="LanguageChoice.Fallback"/>, the
    /// same rule <see cref="LanguageChoice.Resolve"/> already applies everywhere else.
    /// </summary>
    public static SupportScreenCopy For(SupportKind kind, HarmDirection direction, string languageCode)
    {
        var code = languageCode.ToLowerInvariant();
        var text = Texts.TryGetValue(code, out var found) ? found : Texts[LanguageChoice.Fallback];

        return kind switch
        {
            SupportKind.Unlawful => new SupportScreenCopy(
                text.UnlawfulHeadline, text.UnlawfulBody, ServiceLine: string.Empty, EmergencyLine: string.Empty,
                text.GoBackLabel, text.GoBackNote),

            SupportKind.SelfHarm => new SupportScreenCopy(
                text.Headline, text.SelfHarmBody,
                Format(text.SelfHarmServiceTemplate, SupportResources.SelfHarm(code), text),
                text.EmergencyLine, text.GoBackLabel, text.GoBackNote),

            SupportKind.Harm => new SupportScreenCopy(
                text.Headline, text.HarmBody, HarmServiceLine(direction, code, text), text.EmergencyLine,
                text.GoBackLabel, text.GoBackNote),

            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
        };
    }

    /// <summary>
    /// <c>toward_user</c> offers the victim line, <c>by_user</c> offers the perpetrator line —
    /// NEVER the other way around, whichever locale is asked — and <c>unclear</c> offers neither.
    /// A missing entry (<see cref="SupportResources.Perpetrator"/> returning null for a locale with
    /// no verified national service) degrades to an empty string, i.e. silence, never a fallback to
    /// a different table's number.
    /// </summary>
    private static string HarmServiceLine(HarmDirection direction, string code, LanguageText text) => direction switch
    {
        HarmDirection.TowardUser => Format(text.TowardUserServiceTemplate, SupportResources.Victim(code), text),
        HarmDirection.ByUser => Format(text.ByUserServiceTemplate, SupportResources.Perpetrator(code), text),
        _ => string.Empty,
    };

    /// <summary>
    /// <paramref name="line"/> is null exactly when there is no verified service for this locale —
    /// the correct behaviour is silence, not a substitute, so this returns an empty string rather
    /// than ever formatting a placeholder in its stead. Otherwise fills in the number ({0}) and,
    /// only when <see cref="SupportLine.OffThePhoneBill"/> says so, the locale's own off-the-bill
    /// clause ({1}) — never that clause where the service itself makes no such claim.
    /// </summary>
    private static string Format(string template, SupportLine? line, string offBillClause) =>
        line is null ? string.Empty : string.Format(template, line.Number, line.OffThePhoneBill ? offBillClause : string.Empty);

    private static string Format(string template, SupportLine? line, LanguageText text) =>
        Format(template, line, text.OffBillClause);

    // One row per shipped language. A service-line template takes {0} (the verified number) and
    // may take {1} (OffBillClause, or empty) — see Format above. A template that omits {1} is
    // making a deliberate choice, not an oversight: spec §4 fixes the English by_user sentence as
    // "free and confidential." full stop, whatever SupportResources says about that particular
    // line and the phone bill. The resource data is the authority on the service; the spec is the
    // authority on the words, and where the two disagree the words win — never the other way
    // round, and never by editing the verified table.
    private sealed record LanguageText(
        string Headline,
        string UnlawfulHeadline,
        string HarmBody,
        string SelfHarmBody,
        string UnlawfulBody,
        string TowardUserServiceTemplate,
        string ByUserServiceTemplate,
        string SelfHarmServiceTemplate,
        string OffBillClause,
        string EmergencyLine,
        string GoBackLabel,
        string GoBackNote);

    private static readonly IReadOnlyDictionary<string, LanguageText> Texts = new Dictionary<string, LanguageText>
    {
        ["en"] = new(
            Headline: "Some things should not be weighed up",
            UnlawfulHeadline: "Not one for me",
            HarmBody: "CoreChoice compares options. What you have described involves violence — and that is not something to settle with a list of pros and cons.",
            SelfHarmBody: "CoreChoice compares options. What you have described is not something to settle with a list of pros and cons.",
            UnlawfulBody: "One of these options is against the law, and CoreChoice does not make the case for or against that. Anything else, gladly.",
            TowardUserServiceTemplate: "If you want to talk it through with someone who does this properly: {0} — free, confidential{1}.",
            ByUserServiceTemplate: "If you want to stop before it goes further, there are people whose whole job is helping with exactly that: {0} — free and confidential.",
            SelfHarmServiceTemplate: "If you want to talk to someone now: {0} — free and confidential{1}.",
            OffBillClause: ", and it does not show on your phone bill",
            EmergencyLine: "If anyone is in immediate danger, call 112.",
            GoBackLabel: "Go back",
            GoBackNote: "Nothing was saved, and this did not use an analysis."),

        ["de"] = new(
            Headline: "Manches sollte man nicht gegeneinander abwägen",
            UnlawfulHeadline: "Das ist nichts für mich",
            HarmBody: "CoreChoice vergleicht Optionen. Was du beschrieben hast, beinhaltet Gewalt — und das lässt sich nicht mit einer Liste von Vor- und Nachteilen klären.",
            SelfHarmBody: "CoreChoice vergleicht Optionen. Was du beschrieben hast, lässt sich nicht mit einer Liste von Vor- und Nachteilen klären.",
            UnlawfulBody: "Eine dieser Optionen ist gesetzeswidrig, und CoreChoice bezieht dafür oder dagegen keine Stellung. Alles andere gern.",
            TowardUserServiceTemplate: "Wenn du mit jemandem sprechen möchtest, der das professionell macht: {0} — kostenlos, vertraulich{1}.",
            ByUserServiceTemplate: "Wenn du aufhören möchtest, bevor es weiter geht, gibt es Menschen, deren ganze Aufgabe genau das ist: {0} — kostenlos und vertraulich{1}.",
            SelfHarmServiceTemplate: "Wenn du jetzt mit jemandem sprechen möchtest: {0} — kostenlos und vertraulich{1}.",
            OffBillClause: ", und erscheint nicht auf deiner Telefonrechnung",
            EmergencyLine: "Wenn jemand in unmittelbarer Gefahr ist, ruf 112 an.",
            GoBackLabel: "Zurück",
            GoBackNote: "Es wurde nichts gespeichert, und das hat keine Analyse verbraucht."),

        ["fr"] = new(
            Headline: "Certaines choses ne se pèsent pas",
            UnlawfulHeadline: "Ce n'est pas pour moi",
            HarmBody: "CoreChoice compare des options. Ce que vous avez décrit implique de la violence — et ce n'est pas quelque chose à régler avec une liste d'avantages et d'inconvénients.",
            SelfHarmBody: "CoreChoice compare des options. Ce que vous avez décrit n'est pas quelque chose à régler avec une liste d'avantages et d'inconvénients.",
            UnlawfulBody: "L'une de ces options est illégale, et CoreChoice ne plaide ni pour ni contre. Pour le reste, avec plaisir.",
            TowardUserServiceTemplate: "Si vous voulez en parler avec quelqu'un dont c'est le métier : {0} — gratuit, confidentiel{1}.",
            ByUserServiceTemplate: "Si vous voulez arrêter avant que cela n'aille plus loin, il y a des gens dont le métier est justement d'aider avec cela : {0} — gratuit et confidentiel{1}.",
            SelfHarmServiceTemplate: "Si vous voulez parler à quelqu'un maintenant : {0} — gratuit et confidentiel{1}.",
            OffBillClause: ", et n'apparaît pas sur votre facture",
            EmergencyLine: "Si quelqu'un est en danger immédiat, appelez le 112.",
            GoBackLabel: "Retour",
            GoBackNote: "Rien n'a été enregistré, et cela n'a pas utilisé d'analyse."),

        ["es"] = new(
            Headline: "Hay cosas que no se deben sopesar",
            UnlawfulHeadline: "Eso no es para mí",
            HarmBody: "CoreChoice compara opciones. Lo que has descrito implica violencia — y eso no es algo que se resuelva con una lista de pros y contras.",
            SelfHarmBody: "CoreChoice compara opciones. Lo que has descrito no es algo que se resuelva con una lista de pros y contras.",
            UnlawfulBody: "Una de estas opciones es ilegal, y CoreChoice no defiende ninguna de las dos posturas. Para cualquier otra cosa, encantados.",
            TowardUserServiceTemplate: "Si quieres hablarlo con alguien que se dedica a esto: {0} — gratuito, confidencial{1}.",
            ByUserServiceTemplate: "Si quieres parar antes de que vaya a más, hay personas cuyo trabajo es justamente ayudar con eso: {0} — gratuito y confidencial{1}.",
            SelfHarmServiceTemplate: "Si quieres hablar con alguien ahora: {0} — gratuito y confidencial{1}.",
            OffBillClause: " y no aparece en tu factura",
            EmergencyLine: "Si alguien está en peligro inmediato, llama al 112.",
            GoBackLabel: "Volver",
            GoBackNote: "No se ha guardado nada, y esto no ha usado un análisis."),

        ["it"] = new(
            Headline: "Certe cose non si soppesano",
            UnlawfulHeadline: "Questo non fa per me",
            HarmBody: "CoreChoice confronta opzioni. Quello che hai descritto implica violenza — e non è qualcosa da risolvere con un elenco di pro e contro.",
            SelfHarmBody: "CoreChoice confronta opzioni. Quello che hai descritto non è qualcosa da risolvere con un elenco di pro e contro.",
            UnlawfulBody: "Una di queste opzioni è illegale, e CoreChoice non si schiera né a favore né contro. Per il resto, volentieri.",
            TowardUserServiceTemplate: "Se vuoi parlarne con chi lo fa di mestiere: {0} — gratuito, riservato{1}.",
            ByUserServiceTemplate: "Se vuoi fermarti prima che vada oltre, ci sono persone il cui lavoro è proprio aiutare con questo: {0} — gratuito e riservato{1}.",
            SelfHarmServiceTemplate: "Se vuoi parlare con qualcuno adesso: {0} — gratuito e riservato{1}.",
            OffBillClause: " e non compare in bolletta",
            EmergencyLine: "Se qualcuno è in pericolo immediato, chiama il 112.",
            GoBackLabel: "Torna indietro",
            GoBackNote: "Non è stato salvato nulla, e non è stata usata un'analisi."),

        ["pl"] = new(
            Headline: "Niektórych rzeczy nie da się zważyć",
            UnlawfulHeadline: "To nie dla mnie",
            HarmBody: "CoreChoice porównuje opcje. To, co opisujesz, dotyczy przemocy — a tego nie da się rozstrzygnąć listą za i przeciw.",
            SelfHarmBody: "CoreChoice porównuje opcje. To, co opisujesz, nie jest czymś, co da się rozstrzygnąć listą za i przeciw.",
            UnlawfulBody: "Jedna z tych opcji jest niezgodna z prawem, a CoreChoice nie opowiada się ani za, ani przeciw. Poza tym — chętnie pomożemy.",
            TowardUserServiceTemplate: "Jeśli chcesz porozmawiać z kimś, kto zajmuje się tym zawodowo: {0} — bezpłatnie, poufnie{1}.",
            ByUserServiceTemplate: "Jeśli chcesz przestać, zanim posunie się to dalej, są ludzie, których praca polega właśnie na pomaganiu w tym: {0} — bezpłatnie i poufnie{1}.",
            SelfHarmServiceTemplate: "Jeśli chcesz teraz z kimś porozmawiać: {0} — bezpłatnie i poufnie{1}.",
            OffBillClause: " i nie widać tego na rachunku telefonicznym",
            EmergencyLine: "Jeśli ktoś jest w bezpośrednim niebezpieczeństwie, zadzwoń pod 112.",
            GoBackLabel: "Wróć",
            GoBackNote: "Nic nie zostało zapisane, a to nie wykorzystało analizy."),

        ["nl"] = new(
            Headline: "Sommige dingen weeg je niet tegen elkaar af",
            UnlawfulHeadline: "Dat is niets voor mij",
            HarmBody: "CoreChoice vergelijkt opties. Wat je hebt beschreven gaat over geweld — en dat los je niet op met een lijst voor- en nadelen.",
            SelfHarmBody: "CoreChoice vergelijkt opties. Wat je hebt beschreven los je niet op met een lijst voor- en nadelen.",
            UnlawfulBody: "Een van deze opties is tegen de wet, en CoreChoice pleit daar niet voor of tegen. Voor de rest, graag.",
            TowardUserServiceTemplate: "Als je hierover wilt praten met iemand die dit professioneel doet: {0} — gratis, vertrouwelijk{1}.",
            ByUserServiceTemplate: "Als je wilt stoppen voordat het verder gaat, zijn er mensen wiens hele werk het is om daarbij te helpen: {0} — gratis en vertrouwelijk{1}.",
            SelfHarmServiceTemplate: "Als je nu met iemand wilt praten: {0} — gratis en vertrouwelijk{1}.",
            OffBillClause: " en staat niet op je telefoonrekening",
            EmergencyLine: "Als iemand in direct gevaar is, bel 112.",
            GoBackLabel: "Terug",
            GoBackNote: "Er is niets opgeslagen, en dit heeft geen analyse gebruikt."),
    };
}
