# CoreChoice Framing Flow (App) — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A person describes their situation in their own words; the app proposes the two or three options it thinks it is between; they correct them and ask. The description becomes the context the advisor was previously starved of, and a paid-for framing is never lost.

**Architecture:** The Ask tab becomes one page with two states rather than two routes. `CoreChoiceApiClient` gains `FrameAsync`, calling the live `POST /api/dilemma/frame`. Framings are saved to local SQLite the moment they return — asked or not — so a coin already spent can always be returned to. The analysis presents the `FramingId` receipt, so a described decision and a typed decision each cost exactly one coin.

**Tech Stack:** .NET 10, .NET MAUI (net10.0-android), EF Core + SQLite, CommunityToolkit.Mvvm, xUnit + NSubstitute + FluentAssertions.

**Spec:** `docs/superpowers/specs/2026-09-18-corechoice-framing-and-bias-design.md` §1, §2

## Global Constraints

- **The server half is already live and must not be changed.** `POST /api/dilemma/frame` returns `FrameDilemmaResponse(Guid FramingId, IReadOnlyList<string> Options, bool Interpersonal, bool ContextThin, string? ContextPrompt, int Balance)`, costs one coin, and the analysis redeems the receipt so it is free. `GenerateDecisionRequest` already accepts `Guid? FramingId` and `bool FollowUpAnswered`. Verified against production on 2026-09-18.
- **Saved framings live ON THE DEVICE, never server-side.** The server's second product invariant is "nothing you type is written down", it is enforced by a test, and it is published in the privacy policy. The server keeps a receipt: an id, a hashed device and two booleans. The description, the options and the context stay in local SQLite beside the decision history that is already there.
- **Two options minimum, three maximum.** `Dilemma.MinOptions`/`MaxOptions` already enforce this in the domain. The UI may delete down to two; there is no control to add a fourth. The product's own thesis is that more options is the problem.
- **`Dilemma.MaxContextLength` is 1500, `MaxOptionLength` is 500.** The description writes into `Context`; any answer to `ContextPrompt` appends.
- **Copy in a MAUI-free composer.** `CoreChoice.App.Tests` links app `.cs` files BY SOURCE; a file touching `Microsoft.Maui.*` cannot be linked or tested. Follow `WaitingLineComposer.cs` / `OnboardingCopy.cs` and add new composers to the csproj `<Compile Include=...>` list.
- **Semantic tokens only** (`Bg`, `Surface`, `Ink`, `InkSoft`, `Muted`, `Faint`, `Accent`, `Line`, …), never a colour literal. Six theme combinations: Composed, Considered, Still × Light, Dark.
- Test conventions: xUnit, NSubstitute, FluentAssertions, `MethodName_StateUnderTest_ExpectedBehavior`, strict AAA with `// Arrange` / `// Act` / `// Assert` comments. Mock only outbound ports.
- Verification is per-project, never a bare `dotnet test`:
  `dotnet test tests/CoreChoice.App.Tests` · `tests/CoreChoice.Core.Tests` · `tests/CoreChoice.Server.Tests`
- No `Co-Authored-By` trailer, no "Generated with" line in commits.

## What this changes about the onboarding plan

`docs/superpowers/plans/2026-09-18-corechoice-onboarding.md` deliberately made screen 3 teach the two-option flow, because the describe-then-confirm flow did not exist in the app. Once **Task 4** of this plan lands, that is no longer true. Task 7 here updates `OnboardingCopy.Screens[2]` and its test to teach the real flow — the one-file change the onboarding plan was structured to make cheap.

## File Structure

| File | Responsibility |
|---|---|
| `src/CoreChoice/Services/CoreChoiceApiClient.cs` | modify — `FrameAsync`, framing DTOs, error mapping |
| `src/CoreChoice/Application/IFramingClient.cs` | **create** — the port the view model depends on |
| `src/CoreChoice/Data/LocalDbContext.cs` | modify — `FramingRow` |
| `src/CoreChoice/Data/LocalSchemaInitializer.cs` | modify — idempotent `CREATE TABLE` for it |
| `src/CoreChoice/Data/SqliteFramingStore.cs` | **create** — save, list unredeemed, mark redeemed |
| `src/CoreChoice/Presentation/AskCopy.cs` | **create** — the flow's user-facing strings, MAUI-free |
| `src/CoreChoice/Presentation/DilemmaViewModel.cs` | modify — two states, options list, framing |
| `src/CoreChoice/Presentation/DilemmaPage.xaml` (+ `.cs`) | modify — Describe and Confirm states |
| `src/CoreChoice/Presentation/Controls/AnswerView.xaml` | modify — render N options, not two |
| `src/CoreChoice/Presentation/AnswerDetailViewModel.cs`, `PastDecisionRow.cs` | modify — stop indexing `Options[0]`/`[1]` |

---

### Task 1: The framing client

**Files:**
- Create: `src/CoreChoice/Application/IFramingClient.cs`
- Modify: `src/CoreChoice/Services/CoreChoiceApiClient.cs`
- Test: `tests/CoreChoice.App.Tests/Services/CoreChoiceApiClientFramingTests.cs`

**Interfaces:**
- Consumes: the live `POST /api/dilemma/frame`
- Produces: `public sealed record FramedDilemma(Guid FramingId, IReadOnlyList<string> Options, bool Interpersonal, bool ContextThin, string? ContextPrompt, int Balance)`;
  `public interface IFramingClient { Task<FramedDilemma> FrameAsync(string description, CancellationToken ct = default); }`

- [ ] **Step 1: Write the failing tests**

Create `tests/CoreChoice.App.Tests/Services/CoreChoiceApiClientFramingTests.cs`, following the existing `CoreChoiceApiClient` tests' substituted `HttpMessageHandler` pattern:

```csharp
[Fact]
public async Task FrameAsync_ShouldReturnTheDraftedOptionsAndFlags()
{
    // Arrange
    var json = """
    {"framingId":"11111111-1111-1111-1111-111111111111",
     "options":["Leave now","Stay and set a deadline"],
     "interpersonal":true,"contextThin":true,
     "contextPrompt":"How long has this been going on?","balance":4}
    """;
    var client = ClientReturning(HttpStatusCode.OK, json);

    // Act
    var framed = await client.FrameAsync("Things have been bad for months.");

    // Assert
    framed.Options.Should().Equal("Leave now", "Stay and set a deadline");
    framed.Interpersonal.Should().BeTrue();
    framed.ContextPrompt.Should().Be("How long has this been going on?");
    framed.Balance.Should().Be(4);
}

[Fact]
public async Task FrameAsync_WithNoCoins_ShouldThrowInsufficientCoins()
{
    // Arrange
    var client = ClientReturning(HttpStatusCode.PaymentRequired,
        """{"error":"Not enough coins.","required":1,"balance":0}""");

    // Act
    var act = async () => await client.FrameAsync("anything");

    // Assert
    await act.Should().ThrowAsync<InsufficientCoinsException>();
}

[Fact]
public async Task FrameAsync_WhenTheAdvisorIsDown_ShouldThrowDecisionUnavailable()
{
    // Arrange
    var client = ClientReturning(HttpStatusCode.ServiceUnavailable,
        """{"error":"The advisor is temporarily unavailable. Please try again."}""");

    // Act
    var act = async () => await client.FrameAsync("anything");

    // Assert
    await act.Should().ThrowAsync<DecisionUnavailableException>();
}
```

- [ ] **Step 2: Run them and watch them fail**

Run: `dotnet test tests/CoreChoice.App.Tests --filter "FullyQualifiedName~CoreChoiceApiClientFramingTests"`
Expected: FAIL — `FrameAsync` does not exist.

- [ ] **Step 3: Implement**

Add `FrameAsync` to `CoreChoiceApiClient`, reusing its existing `SendAsync` plumbing, its `JsonOptions`, and its status-code mapping — 402 → `InsufficientCoinsException`, 502 → `MalformedAdvisorResponseException`, 503 and transport/timeout → `DecisionUnavailableException`, and the `ReadErrorFieldAsync` helper for anything else. Do not invent a parallel error vocabulary; the mapping already exists for `/api/decisions`.

Declare `IFramingClient` in `src/CoreChoice/Application/` and have `CoreChoiceApiClient` implement it, so the view model depends on the port rather than the concrete client.

- [ ] **Step 4: Run them and watch them pass**

Run: `dotnet test tests/CoreChoice.App.Tests --filter "FullyQualifiedName~CoreChoiceApiClientFramingTests"` → PASS

- [ ] **Step 5: Commit**

```bash
git add src/CoreChoice/Application/IFramingClient.cs src/CoreChoice/Services/CoreChoiceApiClient.cs tests/CoreChoice.App.Tests/
git commit -m "App: call the framing endpoint"
```

---

### Task 2: Saved framings on the device

**Files:**
- Modify: `src/CoreChoice/Data/LocalDbContext.cs`
- Modify: `src/CoreChoice/Data/LocalSchemaInitializer.cs`
- Create: `src/CoreChoice/Data/SqliteFramingStore.cs`
- Create: `src/CoreChoice/Application/IFramingStore.cs`
- Test: `tests/CoreChoice.App.Tests/Data/FramingStoreTests.cs`

**Interfaces:**
- Consumes: `LocalDbContext`
- Produces: `public sealed record SavedFraming(Guid FramingId, string Description, IReadOnlyList<string> Options, bool Interpersonal, string? ContextPrompt, DateTimeOffset SavedAt)`;
  `IFramingStore` with `SaveAsync(SavedFraming)`, `Task<IReadOnlyList<SavedFraming>> ListUnredeemedAsync()`, `MarkRedeemedAsync(Guid framingId)`, `DeleteAsync(Guid framingId)`

`FramingRow` stores `Options` as JSON, exactly as `DecisionRow.OptionsJson` already does — follow that file's serialisation, not a new one.

- [ ] **Step 1: Write the failing tests**

Create `tests/CoreChoice.App.Tests/Data/FramingStoreTests.cs`, following `DecisionHistoryTests`' harness:

```csharp
[Fact]
public async Task SaveAsync_ThenListUnredeemed_ShouldReturnItWithEveryOption()
{
    // Arrange
    await using var db = await TestDb.CreateAsync();
    var store = new SqliteFramingStore(db.Factory);
    var id = Guid.NewGuid();

    // Act
    await store.SaveAsync(new SavedFraming(id, "Things have been bad",
        ["Leave now", "Stay", "Say it first"], true, "How long?", DateTimeOffset.UtcNow));
    var unredeemed = await store.ListUnredeemedAsync();

    // Assert
    unredeemed.Should().ContainSingle();
    unredeemed[0].Options.Should().Equal("Leave now", "Stay", "Say it first");
    unredeemed[0].Description.Should().Be("Things have been bad");
}

[Fact]
public async Task MarkRedeemedAsync_ShouldRemoveItFromUnredeemed()
{
    // Arrange
    await using var db = await TestDb.CreateAsync();
    var store = new SqliteFramingStore(db.Factory);
    var id = Guid.NewGuid();
    await store.SaveAsync(new SavedFraming(id, "d", ["a", "b"], false, null, DateTimeOffset.UtcNow));

    // Act
    await store.MarkRedeemedAsync(id);

    // Assert
    (await store.ListUnredeemedAsync()).Should().BeEmpty();
}

[Fact]
public async Task ListUnredeemedAsync_ShouldReturnMostRecentFirst()
{
    // Arrange
    await using var db = await TestDb.CreateAsync();
    var store = new SqliteFramingStore(db.Factory);
    var older = DateTimeOffset.UtcNow.AddHours(-2);
    await store.SaveAsync(new SavedFraming(Guid.NewGuid(), "older", ["a", "b"], false, null, older));
    await store.SaveAsync(new SavedFraming(Guid.NewGuid(), "newer", ["a", "b"], false, null, DateTimeOffset.UtcNow));

    // Act
    var list = await store.ListUnredeemedAsync();

    // Assert
    list.Select(f => f.Description).Should().Equal("newer", "older");
}

[Fact]
public async Task Framings_AfterEverythingIsTornDownAndRebuilt_ShouldStillBeThere()
{
    // Arrange — the shape DecisionHistoryTests already uses to prove real persistence.
    var id = Guid.NewGuid();
    await using var db = await TestDb.CreateAsync();
    await new SqliteFramingStore(db.Factory).SaveAsync(
        new SavedFraming(id, "d", ["a", "b"], false, null, DateTimeOffset.UtcNow));

    // Act
    var reopened = await new SqliteFramingStore(db.Factory).ListUnredeemedAsync();

    // Assert
    reopened.Should().ContainSingle(f => f.FramingId == id);
}
```

- [ ] **Step 2: Run them and watch them fail**

Run: `dotnet test tests/CoreChoice.App.Tests --filter "FullyQualifiedName~FramingStoreTests"`

- [ ] **Step 3: Implement**

`FramingRow` on `LocalDbContext` with `FramingId` (primary key), `Description`, `OptionsJson`, `Interpersonal`, `ContextPrompt`, `Redeemed`, `SavedAt` (ticks, as the other rows do). Add the idempotent `CREATE TABLE` to `LocalSchemaInitializer` — `EnsureCreated` will not add a table to an existing database, and that file exists precisely because of that trap.

- [ ] **Step 4: Run them and watch them pass**

Run: `dotnet test tests/CoreChoice.App.Tests --filter "FullyQualifiedName~FramingStoreTests"` → PASS

- [ ] **Step 5: Commit**

```bash
git add src/CoreChoice/Data/ src/CoreChoice/Application/IFramingStore.cs tests/CoreChoice.App.Tests/
git commit -m "Keep framings on the device, never on the server"
```

---

### Task 3: The Ask copy composer

**Files:**
- Create: `src/CoreChoice/Presentation/AskCopy.cs`
- Modify: `tests/CoreChoice.App.Tests/CoreChoice.App.Tests.csproj`
- Test: `tests/CoreChoice.App.Tests/Presentation/AskCopyTests.cs`

**Interfaces:**
- Produces: `AskCopy.DescribePrompt`, `DescribePlaceholder`, `DescribeAction`, `ManualEscapeHatch`, `ConfirmHeading`, `ConfirmHelp`, `AddContextHeading`, `SubmitAction`, `ResumeFramingPrefix`

Exact strings, asserted on, so the multi-language work translates rather than hunts.

- [ ] **Step 1: Write the failing test**

Assert every member is non-empty, that `DescribeAction` and `SubmitAction` differ, that `ConfirmHeading` is tentative rather than declarative (it must not contain "Your options are"; the spec is explicit that a tentative "Sounds like…" invites correction where a declarative heading does not), and that `ManualEscapeHatch` mentions options.

- [ ] **Step 2: Run it and watch it fail**

Run: `dotnet test tests/CoreChoice.App.Tests --filter "FullyQualifiedName~AskCopyTests"`

- [ ] **Step 3: Write the composer**

MAUI-free, following `OnboardingCopy.cs`. Suggested strings, matching the app's existing register:

```csharp
public static string DescribePrompt => "What's going on?";
public static string DescribePlaceholder =>
    "Things have been bad for months and I don't know if I'm giving up too early.";
public static string DescribeAction => "Continue";
public static string ManualEscapeHatch => "I already know my two options";
public static string ConfirmHeading => "Sounds like you're deciding between";
public static string ConfirmHelp => "Change these if they're not right. They're a guess from what you wrote.";
public static string AddContextHeading => "One more thing, if you want";
public static string SubmitAction => "Get the answer";
public static string ResumeFramingPrefix => "You started this";
```

Link the file into the test csproj.

- [ ] **Step 4: Run it and watch it pass** — PASS

- [ ] **Step 5: Commit**

```bash
git add src/CoreChoice/Presentation/AskCopy.cs tests/CoreChoice.App.Tests/
git commit -m "Ask flow copy in a testable composer"
```

---

### Task 4: The view model — describe, then confirm

**Files:**
- Modify: `src/CoreChoice/Presentation/DilemmaViewModel.cs`
- Test: `tests/CoreChoice.App.Tests/Presentation/DilemmaViewModelTests.cs`

**Interfaces:**
- Consumes: `IFramingClient` (Task 1), `IFramingStore` (Task 2), `AskCopy` (Task 3)
- Produces: `AskStage { Describe, Confirm }`; `Description`, `Options` (`ObservableCollection<string>`), `ContextPrompt`, `ContextAnswer`, `FramingId`, `FollowUpAnswered`, `CanRemoveOption`, `FrameAsync()`, `SkipToManualEntry()`, `RemoveOptionAt(int)`

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact]
public async Task FrameAsync_OnSuccess_ShouldMoveToConfirmWithTheDraftedOptions()
[Fact]
public async Task FrameAsync_OnSuccess_ShouldSaveTheFramingLocallyEvenBeforeItIsAsked()
[Fact]
public async Task FrameAsync_WhenItFails_ShouldFallThroughToManualEntryNotBlock()
[Fact]
public void SkipToManualEntry_ShouldMoveToConfirmWithTwoEmptyOptions()
[Fact]
public void RemoveOptionAt_WithThreeOptions_ShouldLeaveTwo()
[Fact]
public void RemoveOptionAt_WithTwoOptions_ShouldDoNothing()      // the floor is two
[Fact]
public void CanSubmit_WithABlankOption_ShouldBeFalse()
[Fact]
public async Task Submit_ShouldSendTheDescriptionAsContextAndCarryTheFramingId()
[Fact]
public async Task Submit_WithAnAnsweredFollowUp_ShouldAppendItToTheContext()
```

The failure case matters most: a framing that errors must land the person in manual entry with a quiet note, never a dead end. The spec is explicit — "a degraded feature must never be the thing that stops someone asking."

- [ ] **Step 2: Run them and watch them fail**

- [ ] **Step 3: Implement**

Two stages on one view model. `Description` maps into `GenerateDecisionRequest.Context`; an answered `ContextPrompt` appends, and the combined value is capped at `Dilemma.MaxContextLength` (1500). `FramingId` and `FollowUpAnswered` ride along on submit. Every framing is saved via `IFramingStore` the moment it returns, and marked redeemed when its analysis succeeds.

Keep the weight slider and persona footer exactly as they are.

- [ ] **Step 4: Run the suite** → PASS, App count grown

- [ ] **Step 5: Commit**

```bash
git add src/CoreChoice/Presentation/DilemmaViewModel.cs tests/CoreChoice.App.Tests/
git commit -m "Ask: describe first, then confirm what it is between"
```

---

### Task 5: The two-state page

**Files:**
- Modify: `src/CoreChoice/Presentation/DilemmaPage.xaml` + `.xaml.cs`

- [ ] **Step 1: Build the Describe state**

One large editor bound to `Description`, with the existing **Speak** button — voice matters more here than on the option boxes, because people say far more than they type and volume of detail is exactly what the advisor lacks. `AskCopy.DescribePlaceholder` models telling a story, not naming options. Below it, `AskCopy.ManualEscapeHatch` as a quiet text button.

- [ ] **Step 2: Build the Confirm state**

`AskCopy.ConfirmHeading` over a bound, editable list of the two or three options, each with a remove affordance disabled at the floor of two and no control to add a fourth. The description stays visible above, collapsed and expandable. When `ContextPrompt` is non-null, it appears inline under `AskCopy.AddContextHeading` — optional and prominent. Weight and persona unchanged.

- [ ] **Step 3: Confirm no hardcoded colours**

Run: `grep -nE '#[0-9A-Fa-f]{6}' src/CoreChoice/Presentation/DilemmaPage.xaml` → no output.

- [ ] **Step 4: Build for Android**

```sh
export DOTNET_ROOT=$HOME/dotnet-maui; export PATH=$HOME/dotnet-maui:$PATH
export JAVA_HOME=$HOME/Library/Java/JavaVirtualMachines/jdk-17.0.20+8/Contents/Home
dotnet build src/CoreChoice/CoreChoice.csproj -c Debug -f net10.0-android \
  -p:AndroidSdkDirectory=$HOME/android-sdk -p:JavaSdkDirectory=$JAVA_HOME
```
Expected: 0 errors.

- [ ] **Step 5: Commit**

```bash
git add src/CoreChoice/Presentation/DilemmaPage.xaml*
git commit -m "Ask page: one screen, two states"
```

---

### Task 6: Render every option, and resume an unasked framing

**Files:**
- Modify: `src/CoreChoice/Presentation/Controls/AnswerView.xaml`
- Modify: `src/CoreChoice/Presentation/AnswerDetailViewModel.cs`, `PastDecisionRow.cs`
- Modify: `src/CoreChoice/Presentation/DilemmaPage.xaml` + `DilemmaViewModel.cs`
- Test: `tests/CoreChoice.App.Tests/Presentation/AnswerDetailViewModelTests.cs`

**Interfaces:**
- Consumes: `IFramingStore`

- [ ] **Step 1: Write the failing tests**

Assert `AnswerDetailViewModel` exposes all three assessments for a three-option analysis and does not index a fixed pair, and that `PastDecisionRow` summarises three options without dropping one. The final review of the server work flagged these three files as still indexing `Options[0]`/`Options[1]` — this is where that is paid off.

- [ ] **Step 2: Run them and watch them fail**

- [ ] **Step 3: Implement**

`AnswerView` renders the options list with a `BindableLayout` instead of two fixed blocks. On the Ask tab, unredeemed framings surface as `AskCopy.ResumeFramingPrefix` plus when it was saved; choosing one restores its options and `FramingId`, so the coin already paid is honoured and redeeming it costs nothing further.

- [ ] **Step 4: Verify** — all three suites, the Android build, and no colour literals.

- [ ] **Step 5: Commit**

```bash
git add src/CoreChoice/Presentation/
git commit -m "Show every option, and let a paid-for framing be picked back up"
```

---

### Task 7: Correct the onboarding's third screen

**Files:**
- Modify: `src/CoreChoice/Presentation/OnboardingCopy.cs`
- Modify: `tests/CoreChoice.App.Tests/Presentation/OnboardingCopyTests.cs`

The onboarding plan made screen 3 teach the two-option flow because this one did not exist. It does now.

- [ ] **Step 1: Change the failing test first**

Replace `Screens_HowToAsk_ShouldDescribeTheTwoOptionFlowThatExistsToday` with `Screens_HowToAsk_ShouldDescribeDescribingTheSituation`, asserting the body tells the person to describe their situation in their own words.

- [ ] **Step 2: Run it and watch it fail**

- [ ] **Step 3: Rewrite the screen**

```csharp
new("How to ask",
    "Say it the way you'd say it out loud",
    "Describe what's going on in your own words. CoreChoice works out what you're actually "
    + "deciding between and shows you — change it if it's wrong, then pick who answers."),
```

- [ ] **Step 4: Run the suite** → PASS

- [ ] **Step 5: Commit**

```bash
git add src/CoreChoice/Presentation/OnboardingCopy.cs tests/CoreChoice.App.Tests/
git commit -m "Onboarding now teaches the flow the app actually has"
```

---

## Out of scope

- Translating any of this. The multi-language work follows and picks up `AskCopy` and `OnboardingCopy` as they are.
- Changing the server, the framing endpoint, the receipt, or the confidence ceiling — all live and verified.
- A fourth option. Three is a ceiling, not a starting point.
- Retention or expiry for saved framings on the device.

## Sequencing

Tasks 1-3 are independently testable and MAUI-free apart from the client. Tasks 4 and 6 carry the behaviour. Task 5 is XAML, build-verified. Task 7 is two strings. Batch 1-3, then 4, then 5-6, then 7 — each batch leaves the app building and all three suites green.
