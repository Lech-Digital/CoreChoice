# Release notes — 1.3.0 (versionCode 4)

Previous Play build: 1.1.0 / versionCode 2. **Note 1.2.0 / versionCode 3 was never uploaded** — it
was built and sideloaded during development only, so 1.3.0 is the first Play build since 1.1.0 and
its notes need to cover both releases' user-visible changes.

Play allows 500 characters per language.

---

## Option A — for Play (recommended, 491 chars)

```
You can now buy analysis packs in the app. Every purchase is verified with Google before your
analyses are added.

CoreChoice now recognises when a decision involves someone's safety and offers support and
helplines instead of weighing it up. Your analysis isn't used when that happens.

Retaking the personality test now properly updates your profile. The test also lets you go back
to change an answer.

Fixed: a crash when closing the app, the back button, and answer times showing in the wrong
timezone.
```

## Option B — fixes only, if you'd rather not re-announce 1.2.0's features (327 chars)

```
Retaking the personality test now properly updates your profile — previously your new answers
were saved but never used.

The test lets you go back to change an answer.

Fixed: a crash when closing the app, the back button exiting mid-question, and answer times
showing two hours out.
```

---

## What actually changed, for your own reference

**From 1.2.0 (built but never shipped to Play):**
- In-app purchasing, validated server-side against the Google Play Developer API before analyses
  are granted
- The safety path: decisions involving harm, coercion or self-harm return support resources and
  helplines instead of an analysis, and the analysis is not charged for
- Advisors keep their own voice on personal decisions rather than converging on one hedging tone
- Onboarding reduced from four screens to three

**New in 1.3.0 — eight fixes, all found by using the app on a real device:**
1. **Retaking the test silently discarded your answers.** The profile was only ever scored when
   none existed, so a completed retake stored fifty new answers and then ignored them forever.
   This one mattered beyond the test screen: the profile drives the personalisation on every
   analysis.
2. "Retake the test" in Settings never opened the test — it replayed the intro and returned you
   to Settings.
3. The test had no way back to the previous three questions, so a mis-tap could not be corrected.
4. The test's progress counter did not follow back-navigation (showed "7 of 50" while displaying
   questions 1–3).
5. The app crashed every time you closed it (an upstream MAUI 10.0.0 issue, intercepted here).
6. The hardware back button exited the app mid-question instead of going back a step.
7. Answer times were shown in UTC, so every answer looked two hours old.
8. The "How to answer" help was Android's stock dialog and cut off its last sentence; it is now
   the app's own, and complete.

Also: "Both sides" now says whether it is open, and settling a decision no longer drops you back
onto the question you just finished.

---

## Before uploading

Same approach as PurePrep: **closed testing for distribution, redeem codes for analyses.** Testers
do not buy — they redeem a code, so nobody is charged and the purchase path is not on their
critical path.

Mint codes with `./deploy/promo.sh`:

```sh
./deploy/promo.sh create --analyses 50 --days 30   # random 5-char code
./deploy/promo.sh list                              # codes + redemption counts
./deploy/promo.sh revoke CODE                       # kill one
```

One redemption per device, many devices per code, so a single code can seed every tester. Verified
working on a real device tonight: `Added 50 analyses. Balance is now 50.`

**Purchasing itself is still unverified end-to-end**, and cannot be verified any other way than
from a Play track — Google refuses billing for any build it did not distribute, so a sideloaded
APK always fails with "This version of the application is not configured for billing through
Google Play". The server side IS deployed and proven (a forged token is correctly refused by the
real Play Developer API), but the client → Play → server round trip has never run. PurePrep has
the same item still open.

The three products must be Active in Play Console.
