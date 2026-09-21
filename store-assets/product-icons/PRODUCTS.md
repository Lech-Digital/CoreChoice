# CoreChoice — Play Console in-app products

Three one-time **consumable** products, one per analysis pack. Enter all text in
English (United Kingdom) / en-GB.

Applies to all three:

| Field | Value |
|-------|-------|
| Product type | One-time product, consumable |
| Tax category | Digital app sales |
| Age rating | Leave default / none |
| Payment location restriction | No country/region restricted |
| Tag | `analyses` |

---

## Product 1

- **Product ID:** `corechoice.analyses.10`
- **Tag:** `analyses`
- **Name:** 10 Analyses
- **Description:** 10 analyses. Each one reads your dilemma against your own Big Five profile and answers for how you actually decide. About a month of ordinary use. They never expire.
- **Icon:** `analyses-10.png`

## Product 2

- **Product ID:** `corechoice.analyses.30`
- **Tag:** `analyses`
- **Name:** 30 Analyses
- **Description:** 30 analyses, working out at about a third less each than the 10 pack. Every one is advice shaped by your own Big Five profile, not advice in general. They never expire.
- **Icon:** `analyses-30.png`

## Product 3

- **Product ID:** `corechoice.analyses.100`
- **Tag:** `analyses`
- **Name:** 100 Analyses
- **Description:** 100 analyses, for a genuinely difficult year. Every one is advice shaped by your own Big Five profile, not advice in general. They never expire.
- **Icon:** `analyses-100.png`

---

## Purchase option

Play asks for one purchase option per one-time product, after the basic details:

- **Purchase option ID:** `buy` — only needs to be unique within its own product, so the
  same id is fine on all three.
- **Purchase type:** Buy
- **Tags:** `analyses` (optional)

## Notes

- **The product IDs are load-bearing.** They must match
  `CoreChoice.Application.AnalysisPackCatalog` character for character — that class is the
  single source of truth the coins screen and `PlayBillingService` both read from, and Play
  will not let an ID be changed once the product exists.
- **Prices are not recorded here.** The repository disagrees with itself about them
  (`design/Coins.dc.html` shows €2.99 / €5.99 / €14.99; `PlayBillingService` carries
  €0.99 / €1.99 / €4.99 as explicitly labelled offline placeholders), so setting them is a
  decision to make in the Console, not a number to copy out of this file.
- **Names are within Play's 55-character limit, descriptions within 200.**
- **The descriptions do not mention the free five analyses** that finishing the personality
  test grants. Those are not bought, and naming them on a paid product invites the reading
  that the pack is what unlocks the test result — which it is not. The test and its full
  result are free permanently.

## The icons

`analyses-10.png`, `analyses-30.png`, `analyses-100.png` — 1024×1024, 32-bit RGBA PNG,
inside Play's 512–1080 px window.

They are generated, not drawn: `node store-assets/_src/build.mjs` renders them from
`_src/parts.js` (`coinPile`) through headless Chrome, in the same palette the app ships, and
re-flattens them to 32-bit — Chrome writes 24-bit RGB, which Play rejects. Edit the source
and rebuild rather than retouching the PNGs.

Play requires a unique and accurate image per product and forbids text, promotion and
branding on it, so the tier is carried by the number of coins in the frame and nothing else:
one coin, three, and a heap of twelve. The app mark is deliberately absent — it is branding,
and a mark on a coin face reads as exactly that.
