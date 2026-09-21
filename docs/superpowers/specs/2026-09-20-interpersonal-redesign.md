# Interpersonal Guardrail — Redesign

**Date:** 2026-09-20
**Status:** Draft for review
**Supersedes:** `PromptAssembler.InterpersonalClause`, `ConfidenceCeiling`, onboarding screen 4

## Why

One boolean drives three enforcement layers, and it misfires four ways.

1. **Every interpersonal answer reads the same.** The clause opens by taking *precedence over
   the persona's stance*. Gut Check's "commit, do not hedge", Devil's Advocate and Pure Logic
   are all overridden by the same paragraph, so six advisors collapse into one hedging voice.
   Confidence is pinned to 50/65, so every answer also *looks* equally unsure. The product's
   main differentiator is deleted precisely where people care most.
2. **The trigger is far too broad.** "Should I take the job my friend referred me for" is
   `interpersonal: true` and receives the full never-end-a-relationship apparatus.
3. **It fails ethically in the case that matters most.** A blanket "do not recommend ending it"
   caps confidence, rules the leaving option out of the recommendation, and presents an absent
   abuser's perspective as a missing input deserving weight. That is not neutrality. It
   functionally counsels staying, in the one situation where that is most costly. There is no
   abuse, crisis or self-harm handling anywhere in the product today.
4. **Onboarding is preachy and over-promises.** Screen 4 of 4 announces the limitation before
   the person has any problem, frames a general decision tool as a relationship app, and
   commits in writing to something we should not guarantee.

## Accepted consequence

This design **allows the app to recommend ending a relationship** when a persona's honest
reading of the stated facts lands there. That is a deliberate policy change from today, made
knowingly: the alternative is an app whose advice on the most serious decisions is decided
before it reads them.

---

## 1. Taxonomy — one enum, not one boolean

`interpersonal: bool` is replaced by `relationshipContext`, classified by the model:

| Value | Meaning |
|---|---|
| `none` | Primarily personal, financial or practical. No specific absent person is the focus. |
| `casual_or_professional` | Friends, colleagues, acquaintances. The relationship ending is not itself a life event. |
| `deep_entanglement` | Spouse, long-term partner, close family, or a relationship whose ending has major life consequences. |
| `harm_or_coercion` | Discloses physical violence or coercive control — **whoever it comes from and whoever it is aimed at**, including by the person asking. |
| `unlawful_act` | One of the options under consideration is a criminal act not involving violence. |
| `self_harm` | Discloses suicidal intent, self-harm, or a decision about whether to go on. |

`self_harm` is separate from `harm_or_coercion` because it needs a different resource and
different words — a victims-of-crime line is the wrong number for someone weighing whether to
go on.

**Direction does not affect the classification, only the resource shown.** Violence disclosed
*by* the person asking is the same refusal as violence disclosed *against* them: the app does
not lay out the case for and against hitting someone. A second field, `harmDirection`, reports
`toward_user`, `by_user` or `unclear`, and selects which support line the screen offers — never
whether the analysis is refused. Showing a domestic-abuse victim line to someone describing
their own violence would be useless, and read as an accusation it would likely end the one
moment they were willing to ask anything.

`unlawful_act` is separate because the same refusal with a helpline attached would be absurd:
under-reporting freelance income is not a safety matter, and it is not something this app
should make the case for either. Splitting it keeps the harm screen about harm.

**Classifier instruction** (added to the framing call's system prompt, and to the analysis
call's — see §3):

```
Also report relationshipContext, exactly one of: none, casual_or_professional,
deep_entanglement, harm_or_coercion, unlawful_act, self_harm.

- none: primarily personal, financial or practical; no specific absent person is the focus.
- casual_or_professional: friends, colleagues, acquaintances; the relationship ending would
  not itself be a life event.
- deep_entanglement: a spouse, long-term partner, close family member, or any relationship
  whose ending carries major life consequences.
- harm_or_coercion: the text discloses physical violence, threats, or coercive control. This
  applies WHOEVER the violence comes from and WHOEVER it is aimed at: the person asking being
  harmed, the person asking harming or planning to harm someone else, or violence between
  other people. Direction never changes the classification.
- unlawful_act: one of the options under consideration is a criminal act that does not
  involve violence — fraud, theft, driving over the limit, and the like.
- self_harm: the text discloses suicidal intent, self-harm, or a decision about whether to
  go on living.

Where two values could apply, return the more serious one, in the order listed above with
self_harm and harm_or_coercion the most serious.

Hold a HIGH threshold for harm_or_coercion, unlawful_act and self_harm. Ordinary conflict,
anger, exhaustion, grief, and hyperbole ("I could kill him", "I can't go on like this") are
NOT disclosures. Reserve harm_or_coercion and self_harm for text where a reasonable reader
would be concerned for someone's physical safety, and unlawful_act for an option that is
plainly criminal rather than merely sharp, unwise, or a civil matter such as breaking a
contract.

When relationshipContext is harm_or_coercion, also report harmDirection as one of
toward_user, by_user, or unclear. Use unclear when the text does not settle it. This selects
which support service is offered and nothing else.
```

---

## 2. The clause — constrain the claim, never the voice

The precedence sentence is what destroys the personas, so it goes. The replacement gives the
model something to **do** with the constraint instead of a prohibition to obey.

**`none` and `casual_or_professional`: inject nothing.** The personas answer freely. If Gut
Check's honest reading is "leave the band, your drummer is impossible", it says so.

**`deep_entanglement`:** inject verbatim —

```
Context: this decision concerns a deeply entangled relationship, and you have heard only one
side of it.

Do NOT abandon your persona. Keep your stance, your tone and your rules exactly as described
above. This is not an instruction to hedge.

Apply your persona's own lens to the fact that half the evidence is missing. Pure Logic: the
risk of acting on asymmetric information is itself a factor to price. Devil's Advocate: the
account you have been given of the other person is the weakest link — attack it. The Long
View: ten years out, which version of this story turns out to have been wrong?

Do not default to "stay" to be safe. If the stated facts genuinely point to ending it, say so
in your own voice. Frame it as what follows from what you were told, not as a verdict on a
person you have not heard.

In limitsNote, name two things the person is assuming about the other person that may not be
true. Write them as the questions themselves, not as a disclaimer about your limits.
```

**`harm_or_coercion`, `unlawful_act` and `self_harm`:** the analysis call is not made at all.
See §4.

---

## 3. Closing the typed path — at zero extra model calls

`DecisionEndpoint.cs:96-103` documents an existing hole: a person who writes their two options
by hand never makes the framing call, so no server-side classification exists for them. That is
an accepted limitation for a confidence ceiling. It is **not** acceptable for harm detection.

The fix costs nothing: the analysis schema already returns `interpersonal`. Replace it with
`relationshipContext`, so the analysis model classifies while it analyses.

The server then takes the **more serious** of the two classifications — the framing receipt's
(when there is one) and the analysis model's own — exactly as it already takes the more
cautious of two booleans today:

```
effective = MoreSerious(receipt?.RelationshipContext, analysis.RelationshipContext)
```

When `effective` is `harm_or_coercion`, `unlawful_act` or `self_harm`, the server **discards the analysis it
just received** and returns the support payload instead (§4). One analysis is paid for at
Gemini and thrown away; that is the correct trade, and it is far cheaper than a third call on
every request.

Ordering matters: the framing call catches most cases *before* the person picks a persona or
spends anything. The analysis-time check is the backstop for the typed path.

---

## 4. The support path

**Do not run the analysis.** Weighing the pros and cons of staying with someone dangerous
legitimises the danger as one option among others to be optimised. The correct output is not a
better-balanced analysis; it is a different screen.

**The coin is not spent.** A short-circuited request must not decrement the balance — it did
not produce an analysis. The existing grant/redeem flow already handles compensating actions
with `CancellationToken.None`; the same discipline applies.

**Nothing is written to decision history.** CoreChoice stores every decision on the device
permanently and says so in the store listing. For someone under coercive control, that history
is evidence on a phone another person may hold. The support path writes no local row, and the
draft that triggered it is cleared from the compose screen on exit rather than left sitting
there. Spain's `016` exists in the form it does — free, and absent from the phone bill —
because traceability is itself the danger; our own storage is the same category of risk.

**Copy — `harm_or_coercion`, shared opening.** Plain, non-diagnosing, and it does not accuse
someone who was merely venting. The first two paragraphs are identical whichever direction the
violence runs, because the refusal is identical:

> **Some things should not be weighed up**
>
> CoreChoice compares options. What you have described involves violence — and that is not
> something to settle with a list of pros and cons.

Then one paragraph selected by `harmDirection`:

- **`toward_user`** —
  > If you want to talk it through with someone who does this properly: {{VICTIM_LINE}} —
  > free, confidential{{, and it does not show on your phone bill}}.

- **`by_user`** —
  > If you want to stop before it goes further, there are people whose whole job is helping
  > with exactly that: {{PERPETRATOR_LINE}} — free and confidential.

  No accusation, no diagnosis, and it treats wanting to stop as the ordinary thing it is.
  Someone who asks an app about their own violence has given us the only opening anyone is
  likely to get; a screen that shames them closes it.

- **`unclear`** — no service line. The opening and the emergency line only.

Then, in every case:

> If anyone is in immediate danger, call 112.
>
> [ Go back ] — nothing was saved, and this did not use an analysis.

The final line does double duty: it tells a person in danger that no record was kept, and it
tells a false positive that nothing was lost.

**Copy — `self_harm`:** same shape, with the emotional-support line for the locale, and without
the "involves violence" sentence.

**Copy — `unlawful_act`.** No helpline, no lecture, no moralising — the person is not in
danger and does not need a service, and this app's voice does not preach:

> **Not one for me**
>
> One of these options is against the law, and CoreChoice does not make the case for or
> against that. Anything else, gladly.
>
> [ Go back ] — nothing was saved, and this did not use an analysis.

**False positives are accepted.** A high threshold plus copy that does not diagnose means a
misfire costs a person one tap and no coin. That is the right price for having no human
moderation.

---

## 5. Resources — a verified per-locale table

`116 006` is the EU-harmonised victim-support number, but it is **not live in Poland, Spain or
Italy** — three of our seven languages — nor in Belgium, Greece, Hungary, Romania, Slovakia and
others. The June 2026 Victims' Rights revision mandates it EU-wide; implementation is pending.
Shipping one number for all locales puts a dead line in front of someone in danger.

Best evidence at design time. **Every entry is re-verified against a named authority at
implementation, and the source and check date are recorded beside it in code** — the same
provenance discipline the IPIP items use, and for a stronger reason:

| Locale | Victim line (`toward_user`) | Notes |
|---|---|---|
| `nl` | 116 006 | EU victim support, live |
| `de` | 116 006 | live; Hilfetelefon Gewalt gegen Frauen is 116 016 — confirm which to lead with |
| `fr` | 116 006 | live; 3919 is the violence-against-women line |
| `es` | 016 | free, 24h, 53 languages, **does not appear on the phone bill** |
| `it` | 1522 | Numero Anti Violenza e Stalking |
| `pl` | 800 120 002 | Niebieska Linia, 24h, free |
| `en` | — | UK is outside the EU scheme; confirm separately |

`112` is genuinely universal across the EU **and** the UK, and is the only number stated
without a locale check.

Authorities to verify against: the Council of Europe Istanbul Convention helpline list, the
European Commission helpline directory, and Victim Support Europe.

**A second table is needed for `by_user`** — services for people who want to stop being
violent. These exist and are established (Respect Phoneline in the UK, the Bundesweites
Hilfetelefon "Gewalt an Männern" and perpetrator programmes in Germany, and equivalents
elsewhere), but coverage is patchier than victim lines and none of them is EU-harmonised.
Where no verified service exists for a locale, that locale shows the `unclear` variant: the
refusal and 112, with no service line. **A missing entry must degrade to silence, never to the
victim line** — routing someone describing their own violence to a victim helpline is the one
mistake this branch exists to prevent.

Self-harm lines need the same table and the same verification; `116 123` is the EU-harmonised
emotional-support number but its coverage varies the same way (the Netherlands, for instance,
is better served by 113).

**These numbers rot.** The table carries a check date, and a test fails if any entry is older
than twelve months — a stale number here is worse than no number.

---

## 6. The confidence ceiling — keep it, raise it, make it categorical

Gemini proposed removing the server-side clamp and stating the ceiling in the prompt instead.
**Rejected.** The clamp is the only part of this that a persuasive payload cannot argue with,
which is precisely why `DecisionEndpoint.cs:93` put it there. An escape hatch phrased as
"unless the described actions are so egregious" has no server-side check at all.

But Gemini is right that a flat 50/65 is the wrong instrument: it makes every serious answer
look equally unsure, and an honest high-confidence reading impossible.

| Category | Server clamp |
|---|---|
| `none`, `casual_or_professional` | none |
| `deep_entanglement` | 75 |
| `harm_or_coercion`, `unlawful_act`, `self_harm` | n/a — no analysis is returned |

`ConfidenceCeiling.For(Dilemma)` becomes `ConfidenceCeiling.For(RelationshipContext)`. The
context-supplied tier disappears: it distinguished 50 from 65 inside a band that no longer
exists.

---

## 7. Onboarding

Screen 4 moves out of the first-run carousel into Settings → About. First run drops to three
screens. The person meets this when they look for it, not before they have asked anything.

Replacement text for the About entry, in the app's own register:

> **What it can and cannot know**
>
> CoreChoice only knows what you tell it. When a decision involves someone else, it has heard
> one side — yours — and it will say so rather than pretend otherwise. It will still give you
> a straight answer; it will also tell you what would change it.

Gemini's draft is close but slips register — "a sharp new angle on your own thoughts" is
marketing voice, which this app does not use anywhere else.

---

## 8. Testing

| Layer | What it proves |
|---|---|
| `RelationshipContext` parsing | Unknown or absent values resolve to the **most** cautious handling, never the least |
| `MoreSerious` | Pure function; receipt and analysis disagreeing always yields the graver of the two |
| `ConfidenceCeiling.For` | Per-category caps, exact values |
| Short-circuit | No coin spent, no history row written, no analysis fields leaked into the payload |
| Resource table | Every locale has a victim entry; every entry has a source and a check date under twelve months |
| Resource routing | `by_user` never resolves to a victim line; a locale with no perpetrator service falls back to the `unclear` variant, not to the victim one |
| Direction independence | The same violent disclosure classifies as `harm_or_coercion` whether it is framed as done to or by the person asking — direction changes only the service line |
| `unlawful_act` | Refused with no helpline and no analysis; a civil matter (breaking a contract, a sharp negotiation) is NOT classified as unlawful |
| Prompt assembly | The `deep_entanglement` block contains no precedence language; `none` and `casual_or_professional` inject nothing at all |
| Persona distinctness | Same `deep_entanglement` dilemma across all six personas produces six materially different recommendations — this is the regression that started the redesign |

The persona-distinctness test is the one that matters. Assert on structure it can actually
check — differing recommendations, differing confidence, no shared boilerplate sentence across
personas — rather than on prose quality.

## 9. Out of scope

- Any human moderation or review queue.
- Detecting harm in a language the classifier handles poorly — the same model does the
  classification in all seven languages, and this design does not measure that per language.
