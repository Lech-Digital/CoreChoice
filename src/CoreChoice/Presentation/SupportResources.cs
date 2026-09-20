namespace CoreChoice.Presentation;

/// <summary>
/// One verified helpline entry. <see cref="SourceUrl"/> and <see cref="CheckedOn"/> exist because
/// these numbers rot — a stale, unverified entry is worse than none, since a person in danger
/// dials it and reaches nothing. <see cref="OffThePhoneBill"/> is set <c>true</c> only where the
/// service itself states the call leaves no trace on the bill (Spain's 016, the UK's 116 123 and
/// Respect Phoneline all say so explicitly) — for someone under coercive control, a traceable
/// call is itself the danger.
/// </summary>
public sealed record SupportLine(string Number, string SourceUrl, DateOnly CheckedOn, bool OffThePhoneBill);

/// <summary>
/// The verified, per-locale helpline tables behind the harm/coercion and self-harm guardrail
/// screens. Every method returns <c>null</c>, never a fallback to a different table's number,
/// when no verified entry exists for that locale — see the design rationale, section 5, and
/// <c>task-6-report.md</c> for the full research trail behind each entry.
///
/// <b>The rule this file exists to enforce:</b> a missing entry must degrade to silence. Routing
/// someone who has described their own violence to a victim helpline is the worst outcome this
/// feature can produce — useless to them, and read as an accusation that ends the one moment
/// they were willing to ask anything. A naive "fall back to the default" is exactly the mistake
/// these three separate tables (rather than one) exist to prevent.
///
/// <c>116 006</c> (EU victim support) is <b>not</b> live in Poland, Spain or Italy — three of our
/// seven locales — nor in Belgium, Greece, Hungary, Romania or Slovakia. Shipping one number for
/// every locale would put a dead line in front of someone in danger, which is why each locale
/// below carries its own, separately verified number rather than a shared constant.
/// </summary>
public static class SupportResources
{
    /// <summary>
    /// Genuinely universal across the EU and the UK — the one number stated here without a
    /// locale check.
    /// </summary>
    public const string Emergency = "112";

    /// <summary>
    /// The line for someone who has disclosed violence or coercion aimed <i>at</i> them
    /// (<c>harmDirection == toward_user</c>). Verified against the Council of Europe Istanbul
    /// Convention helpline list, the European Commission helpline directory and Victim Support
    /// Europe, plus each service's own site.
    /// </summary>
    public static SupportLine? Victim(string languageCode) =>
        VictimLines.TryGetValue(languageCode.ToLowerInvariant(), out var line) ? line : null;

    /// <summary>
    /// The line for someone who has disclosed being violent or coercive themselves
    /// (<c>harmDirection == by_user</c>). Coverage is patchier than the victim table and none of
    /// these is EU-harmonised. <b>Returns null wherever no national service could be verified —
    /// never the victim line for that locale.</b> That invariant is guarded by
    /// <c>Perpetrator_WhereNoServiceIsVerified_ShouldReturnNullAndNeverTheVictimLine</c> in
    /// <c>SupportResourcesTests</c>.
    /// </summary>
    public static SupportLine? Perpetrator(string languageCode) =>
        PerpetratorLines.TryGetValue(languageCode.ToLowerInvariant(), out var line) ? line : null;

    /// <summary>
    /// The line for someone disclosing suicidal intent or self-harm (<c>self_harm</c>). 116 123
    /// is the EU-harmonised emotional-support number, but its coverage varies exactly like
    /// 116 006's does — the Netherlands is better served by 113, and Italy's Telefono Amico does
    /// not answer on 116 123 at all — so each locale is verified against the service that
    /// actually answers there, not the harmonised number by default.
    /// </summary>
    public static SupportLine? SelfHarm(string languageCode) =>
        SelfHarmLines.TryGetValue(languageCode.ToLowerInvariant(), out var line) ? line : null;

    // Every date below is the day that entry was verified for Task 6. Re-verify and bump
    // (and re-check the number itself — do not just touch the date) whenever revisiting;
    // AllLines_Always_ShouldHaveBeenCheckedWithinTwelveMonths fails after 12 months.
    // Each entry MUST have its own literal date so re-verifying one touches only that one.

    private static readonly Dictionary<string, SupportLine> VictimLines = new()
    {
        // nl — Slachtofferhulp Nederland, the EU-harmonised victim line, live in the Netherlands.
        ["nl"] = new SupportLine(
            "116 006",
            "https://www.slachtofferhulp.nl/contact/",
            new DateOnly(2026, 9, 21),
            OffThePhoneBill: false),

        // de — Weisser Ring's Opfer-Telefon. Leads over 116 016 (Hilfetelefon Gewalt gegen
        // Frauen, 24/7) deliberately: 116 016 is explicitly scoped to women, and this app never
        // assumes the victim's gender. Weisser Ring serves all crime victims regardless of
        // gender or offence type, matching the other six locales' gender-neutral victim line.
        ["de"] = new SupportLine(
            "116 006",
            "https://weisser-ring.de/hilfe-fuer-opfer/opfer-telefon",
            new DateOnly(2026, 9, 21),
            OffThePhoneBill: false),

        // fr — France Victimes, the EU-harmonised line. 3919 (Violences Femmes Info) is the
        // gender-specific alternative, not used for the same gender-neutral reason as de above.
        ["fr"] = new SupportLine(
            "116 006",
            "https://www.justice.fr/je-suis-victime/116006",
            new DateOnly(2026, 9, 21),
            OffThePhoneBill: false),

        // es — 016 is NOT the EU-harmonised 116 006 (not live in Spain). Free, 24h, 53
        // languages, and explicitly documented as leaving no trace on the phone bill — the
        // Ministerio de Igualdad's own page states this, which is why OffThePhoneBill is true
        // only here and nowhere else without an equivalent explicit statement.
        ["es"] = new SupportLine(
            "016",
            "https://violenciagenero.igualdad.gob.es/informacion-3/recursos/telefono016/",
            new DateOnly(2026, 9, 21),
            OffThePhoneBill: true),

        // it — 1522, Numero Antiviolenza e Stalking. 116 006 is not live in Italy.
        ["it"] = new SupportLine(
            "1522",
            "https://www.pariopportunita.gov.it/it/numeri-utili/1522-numero-antiviolenza-e-antistalking/",
            new DateOnly(2026, 9, 21),
            OffThePhoneBill: false),

        // pl — Niebieska Linia. 116 006 is not live in Poland; do not "simplify" this to 116 006.
        ["pl"] = new SupportLine(
            "800 120 002",
            "https://niebieskalinia.info/kontakt/telefon/",
            new DateOnly(2026, 9, 21),
            OffThePhoneBill: false),

        // en — the UK sits outside the EU 116 006 scheme entirely, so this is Victim Support's
        // own Supportline (England & Wales), free and available 24/7.
        ["en"] = new SupportLine(
            "0808 168 9111",
            "https://www.victimsupport.org.uk/help-and-support/get-help/supportline/",
            new DateOnly(2026, 9, 21),
            OffThePhoneBill: false),
    };

    private static readonly Dictionary<string, SupportLine?> PerpetratorLines = new()
    {
        // nl — Veilig Thuis. Not gender/role-scoped: its own site and Rijksoverheid guidance
        // state explicitly that it is there for perpetrators and witnesses as well as victims,
        // making it a genuinely distinct, verified number from the nl victim line above.
        ["nl"] = new SupportLine(
            "0800-2000",
            "https://www.rijksoverheid.nl/onderwerpen/huiselijk-geweld/vraag-en-antwoord/wat-moet-ik-doen-bij-huiselijk-geweld",
            new DateOnly(2026, 9, 21),
            OffThePhoneBill: false),

        // de — no single verified national phone number exists. BAG Täterarbeit Häusliche
        // Gewalt (bag-taeterarbeit.de) is a directory of local counselling centres, not a
        // helpline with one number to call. Silence, not a substitute, is correct here.
        ["de"] = null,

        // fr — FNACAV's national line for perpetrators of domestic violence, free, anonymous,
        // confidential, distinct from 116 006. Still active as of 2024 activity figures.
        ["fr"] = new SupportLine(
            "08 019 019 11",
            "https://www.fnacav.fr/une-permanence-telephonique-pour-les-auteurs-de-violences-conjugales-n-08-019-019-11/",
            new DateOnly(2026, 9, 21),
            OffThePhoneBill: false),

        // es — no verified national line. The Ministry-run number active 2009-2010 was
        // discontinued; current services (Programa Contexto, Aragón's men's programme) are
        // regional, not national. Do not substitute a regional number for a national claim.
        ["es"] = null,

        // it — no verified national line. Centro Ascolto Uomini Maltrattanti / the RELIVE
        // network operate through regional/local centres (Florence, Rome, ...), not one
        // national number.
        ["it"] = null,

        // pl — Niebieska Linia's perpetrator consultation (22 499 37 33) is explicitly scoped
        // to residents of Warsaw ("mieszkańcy m.st. Warszawy"), not a national service, so it
        // does not meet the bar the other entries in this table meet. Silence over overreach.
        ["pl"] = null,

        // en — Respect Phoneline. Free; the service's own site states calls don't appear on
        // itemised bills.
        ["en"] = new SupportLine(
            "0808 802 4040",
            "https://respectphoneline.org.uk/",
            new DateOnly(2026, 9, 21),
            OffThePhoneBill: true),
    };

    private static readonly Dictionary<string, SupportLine> SelfHarmLines = new()
    {
        // nl — 113 Zelfmoordpreventie's own current guidance leads with the free 113 number,
        // not the EU-harmonised 116 123, which 113.nl does not offer at all.
        ["nl"] = new SupportLine(
            "113",
            "https://www.113.nl/heb-je-nu-hulp-nodig/hulplijn",
            new DateOnly(2026, 9, 21),
            OffThePhoneBill: false),

        // de — Telefonseelsorge answers on the EU-harmonised number.
        ["de"] = new SupportLine(
            "116 123",
            "https://www.telefonseelsorge.de/telefon/",
            new DateOnly(2026, 9, 21),
            OffThePhoneBill: false),

        // fr — 3114 is France's own national suicide-prevention line (launched 2022), run by
        // health professionals under medical supervision; led with over 116 123 (SOS Amitié)
        // as the government's designated primary number.
        ["fr"] = new SupportLine(
            "3114",
            "https://3114.fr/",
            new DateOnly(2026, 9, 21),
            OffThePhoneBill: false),

        // es — 024, Spain's national suicide-prevention line (Ministerio de Sanidad), free and
        // available 24/7. Not the EU-harmonised 116 123.
        ["es"] = new SupportLine(
            "024",
            "https://www.sanidad.gob.es/linea024/home.htm",
            new DateOnly(2026, 9, 21),
            OffThePhoneBill: false),

        // it — Telefono Amico Italia's own contact page does not list 116 123 at all; its
        // verified number is 02 2327 2327. Do not ship the EU-harmonised number here — nobody
        // answers on it.
        ["it"] = new SupportLine(
            "02 2327 2327",
            "https://www.telefonoamico.it/contatti/",
            new DateOnly(2026, 9, 21),
            OffThePhoneBill: false),

        // pl — 116 123, Poland's Ogólnopolska Poradnia Telefoniczna dla Osób Przeżywających
        // Kryzys Emocjonalny, confirmed live via Polish government/police sources.
        ["pl"] = new SupportLine(
            "116 123",
            "https://policja.pl/pol/kgp/biuro-prewencji/aktualnosci/50368,116-123-Ogolnopolska-Poradnia-Telefoniczna-dla-Osob-Przezywajacych-Kryzys-Emocjo.html",
            new DateOnly(2026, 9, 21),
            OffThePhoneBill: false),

        // en — Samaritans answer 116 123 in the UK; free from any phone, and the service's own
        // site states calls do not appear on phone bills.
        ["en"] = new SupportLine(
            "116 123",
            "https://www.samaritans.org/how-we-can-help/contact-samaritan/talk-us-phone/",
            new DateOnly(2026, 9, 21),
            OffThePhoneBill: true),
    };
}
