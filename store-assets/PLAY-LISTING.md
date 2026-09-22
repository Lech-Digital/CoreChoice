# Play Console — copy & paste for 1.4.0

Everything below is ready to paste. Character counts are Play's limits, already checked.

---

## 1. Store listing → App details

### App name — 25 / 30

```
CoreChoice: Big Five Test
```

### Short description — 70 / 80

```
Your full Big Five result, free. Then advice shaped by how you decide.
```

### Full description — 2,566 / 4,000

```
Your full Big Five result, free. Then advice written for how you actually decide.

CoreChoice starts with the real inventory — IPIP-50, fifty statements, about ten
minutes. At the end you get every trait and every score, permanently. No paywall, no
email, no account. If the result is all you came for, take it and keep it.

Most personality apps stop there. This one uses it.

Bring CoreChoice a decision you have been turning over — not because it is hard, but
because you have run out of ways to think about it alone. The answer comes back written
for you: the traits that will pull you toward one option, and the ones that will quietly
talk you out of the other.

WHAT YOU GET

• The full Big Five (OCEAN) result — openness, conscientiousness, extraversion,
  agreeableness, neuroticism — free and permanent, with what the research does and does
  not actually support for each score.
• A straight answer. One recommendation, how strong the case is, and why — not a wall of
  considerations to weigh up yourself.
• Six advisors. A pragmatist, a devil's advocate, warm support, pure logic, the long
  view, and a gut check. One is suggested for your decision; the rest are a tap away.
• It tells you what would change its mind. Every answer ends with the questions it could
  not answer for you — and you can answer them and have it reconsider, free.
• Both sides, on request: the strengths and risks of each option, in full.
• Weigh it. A five-point slider tells CoreChoice whether this is a small call or one you
  will live with for years — and that changes who answers.
• Say it out loud, if a dilemma is easier spoken than typed.
• Three colour palettes, dark and light.

WHAT IT DOES NOT DO

• No account. No email address. No ads. No tracking.
• Your fifty answers, your profile and every decision you have ever asked about stay on
  your phone. They are never sent anywhere, and device backup is switched off so they are
  not copied to the cloud either.
• Nothing you type is kept on the server once your answer comes back.
• It only knows what you tell it. When someone else is involved, it has still only heard
  one side — yours — and it says so rather than pretending otherwise.
• When a decision is about someone's safety, it stops advising and offers real support
  lines instead. That is never charged for.

Five analyses to start, and five more the first time you finish the test. After that,
analyses are paid for with coins bought in the app. No subscription. Nothing renews.

Privacy policy: https://lechdigital.nl/projects/corechoice/privacy/
```

---

## 2. Store listing → Graphics

Upload in this order. The order is the carousel order, and it is deliberate: the free result
first, because it is the strongest thing this app offers a stranger; then what produces it; then
what it is actually for.

| Slot | File | Size |
|------|------|------|
| App icon | `store-assets/icon-512.png` | 512 × 512 |
| Feature graphic | `store-assets/feature-1024x500.png` | 1024 × 500 |
| Phone screenshot 1 | `store-assets/phone/phone-1-result.png` | 1080 × 1920 |
| Phone screenshot 2 | `store-assets/phone/phone-2-test.png` | 1080 × 1920 |
| Phone screenshot 3 | `store-assets/phone/phone-3-ask.png` | 1080 × 1920 |
| Phone screenshot 4 | `store-assets/phone/phone-4-answer.png` | 1080 × 1920 |
| Phone screenshot 5 | `store-assets/phone/phone-5-followup.png` | 1080 × 1920 |

What each one says, so you can sanity-check the order in the Console preview:

1. **Your Big Five result. / Free, and it stays free.** — the profile screen
2. **Fifty questions. / About ten minutes.** — the test
3. **Then bring it / something you are stuck on.** — the ask screen
4. **Advice that knows / who is asking.** — the answer
5. **It tells you what / would change its mind.** — the follow-up questions

Tablet screenshots are not generated. You only need them to be *listed* as tablet-optimised.

---

## 3. Release → App bundle

| Slot | File |
|------|------|
| App bundle | `dist/corechoice-1.4.0-5.aab` |
| Native debug symbols | `dist/corechoice-1.4.0-5-native-debug-symbols.zip` |

Symbols go in **App bundle explorer → (pick version 5) → Downloads → Native debug symbols →
Upload**, not on the release page. That clears the "you've not uploaded debug symbols" warning.

### Release notes — 474 / 500

```
New: when an answer depends on something CoreChoice doesn't know, it now asks. Answer a couple of
short questions and get the answer again — free, and it often changes the recommendation.

"Both sides" opens in a window of its own instead of unfolding down the page.

The keyboard no longer covers the button you were reaching for.

CoreChoice speaks in the first person now, and the microphone says when it is listening.

Running out of coins is explained where it happens.
```

---

## 4. Monetise → In-app products

Product icons are optional. If you upload them, Play requires no text, promotion or branding on
them, which is why the tier is carried only by how many coins are in the frame:

| Product | File |
|---------|------|
| 10 analyses | `store-assets/product-icons/analyses-10.png` |
| 30 analyses | `store-assets/product-icons/analyses-30.png` |
| 100 analyses | `store-assets/product-icons/analyses-100.png` |

IDs, names and descriptions to paste: `store-assets/product-icons/PRODUCTS.md`.

---

## Why the name leads on "Big Five"

The name field is the heaviest ranking signal Play gives you, and it only really wins one
category. "Decision maker" is a thin, vague search term with weak intent. People do search for the
Big Five and for personality tests, and CoreChoice has a genuine advantage there — most of those
tests paywall the scores at the end, and this one never does. The short description carries the
decision promise, so somebody arriving on the test keyword still learns what the app is for before
they install.

## Claims checked against the shipped build

Every claim above was verified in 1.4.0 rather than carried over from the old listing: six
advisors, three palettes, `allowBackup=false` in the built manifest, the free revision, and the
safety path.

Two claims from the previous listing were **wrong and have been removed**:

- *"Finishing adds five analyses"* was stated unconditionally. The server grants that once per
  device, so it was untrue for anyone retaking. It now reads "the first time you finish the test".
- Screenshot 5 carried *"It will be here in the morning"* — the line deleted from the app itself,
  because it assumes someone deciding at night, in a crisis.
