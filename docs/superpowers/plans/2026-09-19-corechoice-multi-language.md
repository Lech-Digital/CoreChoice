# CoreChoice Multi-Language — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** CoreChoice speaks the person's language everywhere it speaks at all — interface, personality test, profile summary, advisor names, and the analysis itself. Voice dictation listens in that language too.

**Architecture:** One pure, MAUI-free `LanguageChoice` owns every resolution rule so each branch is a unit test; a thin `LanguageService` owns only `Preferences`, `CultureInfo` and the root-page rebuild. UI chrome moves to `.resx` with six satellites. Composed text gains per-language tables inside the existing MAUI-free composers, with the language passed as an argument — never read from ambient culture, because ambient culture cannot be varied reliably inside a test run.

**Tech Stack:** .NET 10, .NET MAUI (net10.0-android), ASP.NET Core, xUnit + NSubstitute + FluentAssertions.

**Spec:** `docs/superpowers/specs/2026-09-17-corechoice-multi-language-design.md`

## Global Constraints

- **Seven languages plus System:** `en`, `de`, `fr`, `es`, `it`, `pl`, `nl`. "System" is a real, selectable entry listed first, not the absence of a choice.
- **Native names in the picker** — `Polski`, not `Polish`. Someone hunting for their own language is hunting for the word they call it.
- **The language is an argument, never ambient.** No composer reads `CultureInfo.CurrentUICulture`. Tests must be able to vary it.
- **Testability seam:** `CoreChoice.App.Tests` links app `.cs` files BY SOURCE. Anything touching `Microsoft.Maui.*` cannot be linked or tested. Pure decision logic goes in `CoreChoice.Core`; MAUI-touching shims stay thin and untested by design.
- **Two test layers are both required** for every table: *completeness* (all seven codes present, no empties, arity matching English — driven by `LanguageChoice.Supported` so an eighth language fails loudly) and *meaning* (exact text, in English plus Polish and German, the two most structurally distant from English here). Completeness alone cannot see a table whose rows are shifted by one.
- Test conventions: xUnit, NSubstitute, FluentAssertions, `MethodName_StateUnderTest_ExpectedBehavior`, strict AAA with `// Arrange` / `// Act` / `// Assert` comments.
- Verification is per-project, never a bare `dotnet test`:
  `dotnet test tests/CoreChoice.App.Tests` · `tests/CoreChoice.Core.Tests` · `tests/CoreChoice.Server.Tests`
- No `Co-Authored-By` trailer, no "Generated with" line in commits.

## Two corrections to the spec, decided before implementation

**1. §7's backward-compatibility argument is obsolete.** It specifies `GenerateDecisionRequest(… string OptionA, string OptionB, …, string? Language)` and argues `Language` must go last and nullable "so an existing 1.0.0 client keeps working unchanged against the deployed server". That is no longer true and no longer the reason: the contract already moved to `IReadOnlyList<string> Options`, which broke 1.0.0 clients outright — the defect diagnosed on a real device on 2026-09-18. `Language` is still nullable and still last, because that is good contract hygiene and because an absent code must mean English decided server-side. But it buys no compatibility with 1.0.0, and nobody should believe it does.

**2. The IPIP provenance table in §4 was corrected on 2026-09-19** by reading `https://ipip.ori.org/newItemTranslations.htm` and each linked page directly, as §4 itself requires. German, Spanish and French have official 50-item Big-Five **marker** translations. Polish does **not** — IPIP carries only the 20-item Donnellan et al. mini-IPIP (provided by Paweł Atroszko), not Pachalska's, and not the markers. Italian and Dutch do not either. **Three** languages therefore need CoreChoice's own translation and the *View original in English* affordance: Polish, Italian, Dutch.

**The Italian entry is a trap.** `ItalianIPIP-NEO5domains.html` is titled "IPIP Representation of the 5 NEO-PI-R Broad Domains" and contains 50 items, so any search for "Italian" and "50 items" reports a match. It is a different instrument: different items, different provenance, and this app pins reverse-keying **by item number**, so it does not transfer. Adopting it would leave the scoring code intact and silently change what is measured — the same class of failure as the keying bug the README records, where scores stayed plausible and were entirely wrong.

---

### Task 1: `LanguageChoice` — every resolution rule, pure

**Files:**
- Create: `src/CoreChoice.Core/Application/LanguageChoice.cs`
- Test: `tests/CoreChoice.Core.Tests/Application/LanguageChoiceTests.cs`

**Interfaces:**
- Produces: `public sealed record AppLanguage(string Code, string NativeName)`;
  `LanguageChoice.Supported` (`IReadOnlyList<AppLanguage>`, System first then the seven),
  `IsSupported(string?)`, `Resolve(string? storedCode, string? osTwoLetterCode)`, `ToSpeechTag(string)`

- [ ] **Step 1: Write the failing tests**

```csharp
[Theory]
[InlineData("", "pl", "pl")]      // no stored choice, OS is one we ship -> follow the OS
[InlineData("", "sv", "en")]      // no stored choice, OS is one we do not -> English
[InlineData("", null, "en")]      // no stored choice, OS unknown -> English
[InlineData("de", "pl", "de")]    // explicit choice wins outright
[InlineData("de", null, "de")]
[InlineData("xx", "pl", "pl")]    // stored junk is ignored, not honoured
public void Resolve_ShouldFollowTheStatedRules(string? stored, string? os, string expected)

[Fact] public void Supported_ShouldListSystemFirstThenSevenLanguages()
[Fact] public void Supported_ShouldUseNativeNames()          // "Polski", not "Polish"
[Theory]
[InlineData("pl", "pl-PL")] [InlineData("en", "en-GB")] [InlineData("de", "de-DE")]
[InlineData("nl", "nl-NL")] [InlineData("it", "it-IT")] [InlineData("es", "es-ES")]
[InlineData("fr", "fr-FR")]
public void ToSpeechTag_ShouldRegionQualify(string code, string expected)
```

`Resolve("xx", "pl")` returning `"pl"` is the one worth stating out loud: stored junk must not win, or a corrupted preference permanently pins someone to a language that does not exist.

- [ ] **Step 2: Run them and watch them fail**

Run: `dotnet test tests/CoreChoice.Core.Tests --filter "FullyQualifiedName~LanguageChoiceTests"`

- [ ] **Step 3: Implement** — a pure static class, no MAUI, no `CultureInfo` reads.

- [ ] **Step 4: Run them and watch them pass**

- [ ] **Step 5: Commit**

```bash
git add src/CoreChoice.Core/Application/LanguageChoice.cs tests/CoreChoice.Core.Tests/
git commit -m "Language resolution as one pure function"
```

---

### Task 2: `CountedNoun` — Polish plurals

**Files:**
- Create: `src/CoreChoice.Core/Application/CountedNoun.cs`
- Test: `tests/CoreChoice.Core.Tests/Application/CountedNounTests.cs`

Counted nouns must NOT go through `StringFormat`. Polish needs *1 analiza / 2 analizy / 5 analiz*, and the rule keys on the last two digits, not on "one vs many". `StringFormat='{0} analyses'` cannot express it.

**Interfaces:**
- Produces: `CountedNoun.Analyses(int count, string languageCode)` returning the full phrase

- [ ] **Step 1: Write the failing tests**

```csharp
[Theory]
[InlineData(1, "1 analiza")] [InlineData(2, "2 analizy")] [InlineData(5, "5 analiz")]
[InlineData(12, "12 analiz")] [InlineData(22, "22 analizy")] [InlineData(25, "25 analiz")]
[InlineData(101, "101 analiz")] [InlineData(102, "102 analizy")]
public void Analyses_InPolish_ShouldUseTheCorrectOfThreeForms(int count, string expected)

[Theory]
[InlineData(1, "1 analysis")] [InlineData(2, "2 analyses")] [InlineData(0, "0 analyses")]
public void Analyses_InEnglish_ShouldUseTwoForms(int count, string expected)

[Fact] public void Analyses_ShouldHaveAFormForEverySupportedLanguage()   // driven by Supported
```

12 and 22 are the pair that catches a naive implementation: both end in 2, and they take different forms.

- [ ] **Step 2-4:** fail → implement → pass.

- [ ] **Step 5: Commit** — `git commit -m "Counted nouns, including Polish's three forms"`

---

### Task 3: UI chrome to `.resx`

**Files:**
- Create: `src/CoreChoice/Resources/Localization/AppResources.resx` + `.de` `.fr` `.es` `.it` `.pl` `.nl`
- Modify: every XAML file carrying an English literal

- [ ] **Step 1: Inventory every literal**

Run and save the list — it is the work item:
```sh
grep -rnoE 'Text="[A-Z][^"]{2,}"|Placeholder="[^"]+"|StringFormat='"'"'[^'"'"']+'"'"'' src/CoreChoice --include=*.xaml
```

- [ ] **Step 2: Move them, including the format strings**

`StringFormat='{0} left'` (`AnalysisPage`) and `StringFormat='Ask {0}'` (`PersonaPage`) become resx format strings. The three `StringFormat='{0} analyses'` on `CoinsPage` do **not** — they route through `CountedNoun` from Task 2.

- [ ] **Step 3: Build for Android** — 0 errors.

- [ ] **Step 4: Assert no English literals remain**

A test (or a grep in CI) asserting no `Text="..."` literal survives in XAML outside of deliberate exceptions, so the next page added cannot quietly reintroduce one.

- [ ] **Step 5: Commit**

---

### Task 4: Composer language tables

**Files:** `TraitDisplayBand.cs`, `ProfileNoteComposer.cs`, `ProfileTraitSummaryComposer.cs`, `WaitingLineComposer.cs`, `PersonaDisplayNames.cs`, `DecisionWeightLabel.cs`, `VerdictLabel.cs`, `OnboardingCopy.cs`, `AskCopy.cs` — and their tests

Each gains a language parameter and a table keyed by language code. Callers pass the resolved code down from the view model.

- [ ] **Step 1: Write the completeness tests first, for all nine**

One per composer, driven by `LanguageChoice.Supported`: every code present, no empty values, arity equal to English's. Adding an eighth language must fail loudly in nine places rather than silently falling back.

- [ ] **Step 2: Run them and watch them fail**

- [ ] **Step 3: Translate, composer by composer**

Keep every existing English assertion. Add a Polish and a German counterpart for each — the layer that catches a table shifted by one row, which completeness cannot see.

**`PersonaDisplayNames` carries an extra rule (spec §8).** The server catalog stays authoritative for **English only**. In any other language the local table wins and the catalog supplies only ids and ordering — otherwise an online Polish device shows the Polish name and then has it overwritten by the server's English one. Test both directions.

- [ ] **Step 4: Run every suite** — all green, counts grown substantially.

- [ ] **Step 5: Commit** (one commit per composer is fine and easier to review)

---

### Task 5: The 50 IPIP items per language

**Files:**
- Modify: `src/CoreChoice.Core/Domain/IpipItemBank.cs`
- Test: `tests/CoreChoice.Core.Tests/Domain/IpipItemBankTests.cs`

**Interfaces:**
- Produces: `public enum ItemSource { OfficialIpipTranslation, CoreChoiceTranslation }`;
  `IpipItemBank.Items(string languageCode)` → `IReadOnlyList<LocalizedIpipItem>`;
  `IpipItemBank.SourceFor(string languageCode)`

- [ ] **Step 1: Write the failing tests**

- Every language returns exactly 50 items, in ascending item number, with the SAME trait and reverse-keyed flag as English for every item number. **This is the test that matters most**: a translation that reorders or drops an item silently changes the instrument, and the reverse-keying is pinned by item number.
- `SourceFor` is `OfficialIpipTranslation` **iff** a verified source URL is recorded for that language.
- Per the corrected provenance: `de`, `es`, `fr` → `OfficialIpipTranslation`; `pl`, `it`, `nl` → `CoreChoiceTranslation`.

- [ ] **Step 2: Run them and watch them fail**

- [ ] **Step 3: Fill the tables**

German, Spanish and French items come from the official IPIP pages; record the exact URL and the translator attribution in a comment beside each language's table. Polish, Italian and Dutch are CoreChoice translations — translate the English markers faithfully, keeping each item's sense and its direction, and mark them as such.

Do **not** use `ItalianIPIP-NEO5domains.html`. It is a different instrument. See the correction at the top of this plan.

- [ ] **Step 4: Run the suite**

- [ ] **Step 5: Commit**

---

### Task 6: "View original in English"

**Files:** `TestPage.xaml` (+ view model), `OnboardingCopy`/resx for the label

- [ ] **Step 1: Write the failing test** — the affordance is offered exactly when `SourceFor(language)` is `CoreChoiceTranslation`, for every language, driven by `Supported`. Never a per-language `if`.
- [ ] **Step 2-4:** fail → implement → pass → Android build.
- [ ] **Step 5: Commit**

---

### Task 7: `LanguageService`, the Settings picker, and applying a change

**Files:** `src/CoreChoice/Services/LanguageService.cs` (create), `SettingsPage.xaml` + `SettingsViewModel.cs`, `MauiProgram.cs`

- [ ] **Step 1: Write the failing test** — the picker is **disabled while a test is part-finished**, with a one-line explanation. Applying a language rebuilds `AppShell` from the container, and in-progress answers live in the view model, so switching mid-test would discard them silently. The disabled state is testable in the view model; the rebuild itself is not.
- [ ] **Step 2: Implement** — `LanguageService` owns only `Preferences`, the OS culture read, assigning `CurrentUICulture`/`CurrentCulture`/`DefaultThreadCurrent*`, and rebuilding the root page. No decisions; those are Task 1's.
- [ ] **Step 3:** A `LANGUAGE` section on `SettingsPage`, beside the existing `MODE` and `PALETTE`, entries in native names.
- [ ] **Step 4:** All suites, then the Android build.
- [ ] **Step 5: Commit**

---

### Task 8: Voice dictation and date formatting

**Files:** `Platforms/Android/AndroidVoiceDictation.cs`, `AnswerDetailViewModel.cs:65`, `PastDecisionRow.cs:28`

- [ ] **Step 1: Write the failing tests** — dates render per the passed culture, not `InvariantCulture`'s `"MMM d, yyyy 'at' h:mm tt"`, which renders *Sep 17, 2026 at 1:46 PM* to a Polish reader: wrong pattern, wrong month name, wrong clock. The connecting word ("at") becomes a table entry, not a literal inside a format string. Pass the culture in; never read ambient culture, or the test is not deterministic on another machine.
- [ ] **Step 2: Fix dictation** — pass the **app's** resolved language, region-qualified via `ToSpeechTag`, and set **both** `ExtraLanguage` and `ExtraLanguagePreference`, as **BCP-47 strings**. Handing `EXTRA_LANGUAGE` a `Locale` object stores a Serializable extra the engine reads back as null and then transcribes in the device language — the exact bug that made every non-English PurePrep recipe wonky.
- [ ] **Step 3-4:** suites, Android build.
- [ ] **Step 5: Commit**

---

### Task 9: The analysis answers in the person's language

**Files:** `src/CoreChoice.Server/Endpoints/Contracts.cs`, `DecisionEndpoint.cs`, `PromptAssembler.cs`, `src/CoreChoice/Services/CoreChoiceApiClient.cs`

- [ ] **Step 1: Write the failing server tests**

- The language instruction is present for each of the seven codes and absent for null.
- An unrecognised code falls back to English and is **never interpolated into the prompt** — unchecked, that field is a prompt-injection surface.

- [ ] **Step 2: Run them and watch them fail**

- [ ] **Step 3: Implement**

`GenerateDecisionRequest` gains `string? Language`, nullable and last. The six persona templates are NOT duplicated per language; one appended line carries it:

> Write every part of your response in {language}. This includes the recommendation, the reasoning, the strengths and risks, and the personality note. The options are quoted from the person in their own words — reproduce them as written, do not translate them.

That last sentence is load-bearing: the recommendation echoes one of the person's own options, and translating their phrasing back at them reads as a misquote.

- [ ] **Step 4:** Server suite green; app sends the resolved code.

- [ ] **Step 5: Commit**

---

## Out of scope

- Play listing and release notes in seven languages — tracked as release work; the `store-assets/release-notes/<version>.txt` format already takes one `<xx-YY>` block per locale at 500 characters each.
- Re-translating already-stored analyses. A stored analysis is a record of what the advisor said; rewriting it would be a lie about the past. Switching language changes the chrome around history — headings, dates, verdict labels — never the stored text or the person's own words.
- An eighth language, or per-region variants beyond what the speech-tag table needs.
- Right-to-left layout. None of the seven needs it.

## Sequencing

1 and 2 are pure and independent — batch them. 3 and 4 are the bulk of the text. 5 and 6 belong together (the items and the affordance that admits which are ours). 7 wires it up. 8 is two small fixes. 9 is server-side and can land any time after 1.

**On-device verification is not optional here.** Dictate into the description field in at least German and Polish, and read the test in Polish — these are the two failure modes unit tests structurally cannot reach.
