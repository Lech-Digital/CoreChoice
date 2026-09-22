# Release notes — 1.4.0 (versionCode 5)

Previous Play build: **1.3.0 / versionCode 4**, so 5 is the next code available. An earlier
versionCode 5 artifact was built and sideloaded during development and never uploaded; the file in
`dist/` has been replaced by this build. These notes cover everything since 1.3.0.

Play allows 500 characters per language.

---

## For Play (478 characters)

```
New: when an answer depends on something CoreChoice doesn't know, it now asks. Answer a couple of
short questions and get the answer again — free, and it often changes the recommendation.

"Both sides" opens in a window of its own instead of unfolding down the page.

The keyboard no longer covers the button you were reaching for.

CoreChoice speaks in the first person now, and the microphone says when it is listening.

Running out of coins is explained where it happens.
```

---

## What actually changed, for your own reference

**The feature**

Every analysis already ended by naming what it could not know. Those questions were rhetorical —
you read them and nothing happened. Now the answer screen offers **"Answer these"**: a sheet with
one optional field per question, submitted for a **free** revision of the same analysis. The
recommendation and the confidence may both change, and the answer is marked "Revised, now that I
know a bit more". History keeps one row per decision, flagged as revised.

Free is enforced by a single-use token recorded when the analysis is returned and consumed by
`POST /api/decisions/revise` — a primary key, not a check. A failed revision does not burn it.

**Fixes found by using the app on a real device**

1. **The keyboard covered controls across the whole app.** Going edge-to-edge switches off
   Android's automatic resize and hands the app an IME inset to apply itself; nothing did, so the
   keyboard painted over a layout that still believed it was full height and every control behind
   it measured as visible. Redeem, the Ask screen's Continue, and the follow-up sheet's own
   buttons were all unreachable.
2. The follow-up sheet's buttons could be pushed off the card once the page shrank — you could
   type but not submit or dismiss.
3. "Both sides" opened inline and is now a modal that scrolls, with Close always in place.
4. The follow-up answer fields are comfortably multi-line, and "Never mind" keeps both the
   questions and whatever was already typed.
5. Running out of coins was reported as a drafting failure, on a screen you could not proceed
   from. It is now explained on the Describe screen, with your text kept.
6. The microphone recorded with no indication whatsoever — no listening state existed. The button
   now reads "Listening…" while the session is open.
7. The test's intro promised five more analyses on finishing; the server pays that once per
   device, so on a retake it promised coins that never arrived. The row is hidden once spent.
8. The app referred to itself in the third person in five places, including a corporate "us".
9. About is a real About now, and no longer claims "one person, not a company".
10. Settings' note about palettes sat under the About paragraph, reading as part of it.

---

## Before uploading

Same as 1.3.0: **closed testing for distribution, redeem codes for analyses.** Testers redeem a
code rather than buying, so nobody is charged.

```sh
./deploy/promo.sh create --analyses 50 --days 30
```

The three products must be Active in Play Console.

**Open, and not fixed in this build:** `MaxGrantsPerOrigin` in `src/CoreChoice.Server/appsettings.json`
is still `5`, while `CoinOptions` defaults it to `20` and documents why 5 is too low (commit
`6275305`, "Stop the free-coin cap starving people who share a connection"). appsettings wins, so
that fix has never taken effect in production — only about two and a half devices per IP address
per week can receive their free grants. This is a server-side config change plus a redeploy, not
part of this APK.
