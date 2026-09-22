# CoreChoice — Play Store listing assets

All images are generated from HTML in `_src/` via headless Chrome. To regenerate:

```bash
node store-assets/_src/build.mjs
```

The build re-flattens `icon-512.png` to 32-bit RGBA itself (needs Pillow) — Chrome
writes 24-bit RGB, which Play rejects for the icon. No manual follow-up step.

The screenshots draw from the same tokens the app ships (`_src/theme.js` — the
Considered palette, Lora + DM Sans), so the listing and the installed app match.

## Graphic assets (Play Console → Store listing → Main store listing)

| Asset | File | Size | Play requirement |
|-------|------|------|------------------|
| App icon | `icon-512.png` | 512×512, 32-bit PNG | Required |
| Feature graphic | `feature-1024x500.png` | 1024×500 | Required |
| Phone screenshots | `phone/phone-1..5-*.png` | 1080×1920 (9:16) | 2–8 required |
| 7-inch tablet | — | 1200×1920 | Not generated; only needed to list as tablet-optimised |
| 10-inch tablet | — | 1600×2560 | Not generated; only needed to list as tablet-optimised |

Screenshot rules met: min side ≥ 320 px, max side ≤ 3840 px, max ≤ 2× min.
The feature graphic is exactly 1024×500, which is its own fixed spec — the 2× rule
applies to screenshots, not to it.

The five screenshots are a headline over a **real captured app screen** in a device frame, not
typography alone — a visitor could not previously tell what the app looked like. The captures live
in `_src/shots/`, cropped only to drop Android's own status and navigation bars; everything inside
the frame is the shipped UI in the Considered palette, which is what the icon and feature graphic
use.

Order follows the listing's positioning — the free result first, because it is the strongest thing
this app offers a stranger, then what produces it, then what it is for:

1. `phone-1-result` — your Big Five result, free
2. `phone-2-test` — the fifty questions
3. `phone-3-ask` — bringing it a decision
4. `phone-4-answer` — the answer, written for you
5. `phone-5-followup` — the questions that would change it

**Re-capturing:** drive the app to the screen, `adb exec-out screencap -p > shot.png`, crop
`(0, 240)` to `(1080, 2292)`, and drop it in `_src/shots/`. Check the capture for Android system
chrome before using it — an "Used for 15m" usage pill leaked into one of these and had to be
re-shot.

## In-app product icons (Play Console → Monetise → In-app products)

| Asset | File | Size | Play requirement |
|-------|------|------|------------------|
| 10 analyses | `product-icons/analyses-10.png` | 1024×1024, 32-bit PNG | Optional, one per product |
| 30 analyses | `product-icons/analyses-30.png` | 1024×1024, 32-bit PNG | Optional, one per product |
| 100 analyses | `product-icons/analyses-100.png` | 1024×1024, 32-bit PNG | Optional, one per product |

Play's rule for these: a unique and accurate image per product, 1:1, each side between
512 and 1080 px, under 8 MB, and **no text, promotion or branding**. The tier is therefore
carried by how many coins are in the frame and nothing else. `product-icons/PRODUCTS.md`
has the product IDs, names, tags and descriptions to paste into the Console.

## Listing text

Positioned **personality test first**. The decision engine is what the app is really for, but
"decision maker" is a thin, vague search category, while people genuinely search for the Big Five —
and CoreChoice's free full result is a real advantage over the tests that paywall the scores. The
short description carries the decision promise so the install intent is still set correctly.

**App name (30 chars max) — 25:**
```
CoreChoice: Big Five Test
```

**Short description (80 chars max) — 70:**
```
Your full Big Five result, free. Then advice shaped by how you decide.
```

**Full description:**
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

That policy page is live. The `corechoice.lechdigital.nl` subdomain does NOT resolve — only
`api.corechoice.lechdigital.nl` was ever pointed at the server — so the policy URL given to Play
must be the `lechdigital.nl` path above, which is the one that answers 200.

### Claims checked against the shipped app

Every claim above was verified in 1.4.0 rather than carried over: six advisors
(`PersonaDisplayNames`), three palettes, `allowBackup=false` in the built manifest, the free
revision (`ReviseEndpoint` consumes a single-use token and charges nothing), and the safety path.

The free-coin line is deliberately worded "the first time you finish the test": the server grants
that bonus **once per device**, so the old unconditional "finishing adds five analyses" was untrue
for anyone retaking.

## Release notes

`release-notes/<version>.txt`, one file per release, in the same shape PurePrep uses: each
locale wrapped in its own `<xx-YY>` tag so the whole file can be pasted into Play's
release-notes field at once. **Play's limit is 500 characters per locale**, counted on the
text between the tags, not including them.

CoreChoice ships English only for now; add locales as whole tag blocks when there is a
translation worth shipping, never a machine-translated one.
