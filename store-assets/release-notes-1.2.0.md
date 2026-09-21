# Release notes — 1.2.0 (versionCode 3)

Previous Play build: 1.1.0 / versionCode 2.

Play's "What's new" field allows 500 characters per language. Option A is the one to paste.

---

## Option A — for Play (recommended, 476 chars)

```
You can now buy analysis packs in the app. Every purchase is verified with Google before
your analyses are added.

CoreChoice now recognises when a decision involves someone's safety — harm, coercion, or
thoughts of self-harm — and offers support and helplines instead of weighing it up. Your
analysis isn't used when that happens.

Advisors keep their own voice on personal decisions, instead of all sounding the same.

Onboarding is shorter, and the caveat now lives in Settings.
```

---

## Option B — shorter, if you want the safety change less prominent (243 chars)

```
You can now buy analysis packs in the app, verified with Google before your analyses are
added.

Decisions involving someone's safety now get support and helplines rather than an
analysis, and your analysis isn't used.

Advisors keep their own voice. Shorter onboarding.
```

---

## Note on the safety wording

Both options describe the refusal path in plain terms without naming abuse or violence
explicitly. That is deliberate: the Play listing is public and indexed, the phrasing
"someone's safety" covers every case the classifier refuses on, and it does not advertise
the app as a domestic-violence resource — which it is not, and should not be found as.

If you would rather say nothing at all about it publicly, the feature still works; it is
not a change anyone needs the notes to discover. But a tester reading "buy analysis packs"
and nothing else will be surprised the first time an analysis is declined, so I would keep
at least one sentence.

---

## For the closed-testing note (not public — longer, for your testers)

```
1.2.0 — please test in this order:

1. Buying. The three packs are live. You should be a licence tester, so you will not be
   charged. Buy the 10-pack and check the analyses arrive. Then force-close the app
   mid-purchase and reopen it — you should not lose the purchase or be charged twice.

2. Safety path. Describe a decision involving someone being hurt, threatened or unsafe.
   You should get support resources and helplines, not an analysis, and your analysis
   balance should be unchanged.

3. Everything else. Six advisors should still sound different from each other on a
   personal decision.

Known: the support screen renders in your device language while the rest of the app is
English. Six of the seven languages are machine translations awaiting a native pass.
```
