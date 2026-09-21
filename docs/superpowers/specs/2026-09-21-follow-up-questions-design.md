# Follow-up Questions — Revising an Answer With More Context

**Date:** 2026-09-21
**Status:** Draft for review
**Builds on:** `DecisionAnalysis.LimitsNote`, `FramingReceipt`
**Ships in:** 1.4.0 (versionCode 5) — after 1.3.0 ships the device-testing fixes

## Why

Every analysis already ends by naming what it could not know. `DecisionAnalysis.LimitsNote`
carries it, and its own doc comment records the intent:

> what the analysis could not know, written as **the questions that would change the answer**
> rather than as a disclaimer … a future second-person feature would use these questions as its
> prompt, and boilerplate would be a dead end where open questions are a seam.

Today those questions are rhetorical: the person reads them and nothing happens.

**Corrected and then resolved, 2026-09-21.** An earlier draft claimed `LimitsNote` is empty unless
the situation is at least `DeepEntanglement`, taken from its own doc comment. The device
contradicted that — ordinary "adopt a dog or wait" and "contract role or stay permanent" questions
both returned a populated "WHAT WOULD CHANGE THIS ANSWER". The code explains why:

- `limitsNote` is a **required** field in `DecisionSchema` (`DecisionSchema.cs:46`), so the model
  must return it for every analysis.
- The **instruction** describing what to put there lives only inside the deep-entanglement clause
  of `PromptAssembler` ("name two things the person is assuming about the other person…").

So every analysis carries a `limitsNote`, but only entangled ones are *guided*; everywhere else the
model improvises. That is why the dog question's note reads as a generic observation about missing
context rather than as answerable questions.

**Consequence for this feature:** it is a prompt change as well as a schema change. A base-prompt
instruction is needed so every analysis produces genuinely answerable questions, not improvised
prose. The evals caveat below therefore stands.

This makes them answerable. The person tells the app the two or three things it said it did not
know, and gets the answer again with that context folded in.

## What it is not

Not a chat. Not a thread. One question, one revision, then it is settled. The product's whole
claim is that it gives you a straight answer rather than more to read; an open-ended conversation
would undo that.

## 1. The questions

`DecisionAnalysis.LimitsNote` (a prose string) is joined by
`IReadOnlyList<string> OpenQuestions` — two or three short questions, produced by the model for
**every** analysis, not only entangled ones. `DecisionSchema` and the analysis prompt both change
to require them.

`LimitsNote` keeps its existing role and its deep-entanglement condition. The two are different
things: `LimitsNote` is the honest caveat about an absent second person; `OpenQuestions` are
answerable gaps. Folding them together would lose the caveat where it matters most.

**This is a prompt change on the paid path.** `tests/CoreChoice.Evals` must be run by hand and seen
to pass before this ships — the suite bills real Gemini calls and is the only thing that catches a
prompt edit degrading answers. See `tests/CoreChoice.Evals/README.md`.

## 2. Free, once — and how that is enforced

The first revision of an analysis is free. The coin the person already spent covers it.

Free needs a guard or it is an unlimited Gemini tap against a URL that ships in the APK. The
codebase already has the right shape in `FramingReceipt`: proof, issued once, redeemable once,
enforced by a primary key rather than a check.

So every analysis response carries a **`RevisionToken`** (a GUID), recorded server-side when the
analysis is returned. `POST /api/decisions/revise` consumes it. The token's primary key is the
once-only rule, exactly as `PurchaseRedemptions.PurchaseToken` is.

A token rather than the framing id, because the typed path — "I already know my two options" —
never creates a framing and so has no framing id. A token covers both paths with one mechanism.

A second revision of the same decision is not offered. If it is ever wanted, it costs a coin and
gets its own spec.

## 3. The endpoint

`POST /api/decisions/revise`, separate from `POST /api/decisions`.

Separate because the rules differ: free, once, and only after a prior analysis. Folding three
conditional payment paths into the endpoint that charges money is how a refund bug gets written.
The paid path is left untouched.

Request carries what the model needs to answer again — the options, stakes, persona, the original
recommendation, and the question/answer pairs — plus the `RevisionToken`. The server stores no
conversation: the client already holds everything, and keeping the server stateless here avoids a
second place where someone's situation lives.

Answers are optional per question. Answering one of three is allowed and is the common case.
Answering none is refused client-side before a request is made.

### Failure behaviour

| Condition | Answer |
|---|---|
| Token unknown or already consumed | 409, and the client hides the button |
| Gemini unavailable or malformed | 502/503, token **not** consumed, retry works |
| Refusal (`RelationshipContext` graver than before) | The existing support payload, and the token is returned unconsumed |

The middle row matters: a revision that fails must not burn the free attempt, or a Gemini blip
costs the person something they were promised.

## 4. The screen

`AnswerView` renders `OpenQuestions` under the existing "WHAT WOULD CHANGE THIS ANSWER" heading.
The sticky bar gains **"Answer these"** beside "That settles it" — the first affordance on that bar
that leads somewhere rather than ending the flow.

Tapping opens a sheet: one input per question, each optional, with the question as its label.
Submitting shows the existing loading treatment, then replaces the answer in place with a quiet
line noting it was revised after added context.

The recommendation may change, and so may the confidence. That is the point, and it is worth
showing plainly rather than hiding — a recommendation that moved because the person supplied a
fact is the most honest thing this product does.

## 5. History

The existing row is updated in place and flagged revised. One decision, one answer — which is what
`Answers` already promises ("Every decision you have asked, kept on this phone"). No new table, no
second row.

The original answer is not kept. Keeping both was considered and rejected: it doubles storage,
needs new UI, and invites "which one do I believe?" on a screen whose job is to be settled.

## 6. Testing

- `OpenQuestions` is populated for every analysis, including non-interpersonal ones (the gap today).
- A revision with a valid token returns a revised analysis and consumes the token.
- A replayed token is refused, and the client stops offering the button.
- A failed revision (Gemini unavailable) leaves the token unconsumed, so the retry succeeds.
- Answering a subset of questions is accepted; answering none never reaches the server.
- A revision that classifies graver than the original returns the support payload and refunds
  nothing, because nothing was charged.
- History shows one row, flagged revised, after a revision.
- Evals: run by hand, seen to pass, before release.

## 7. Out of scope

- A second revision, paid or free.
- Any multi-turn conversation.
- Revising an answer from history, after the flow was settled.
- Showing the before/after diff of the recommendation.
