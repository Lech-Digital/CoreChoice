# Follow-up Questions Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Let someone answer the two or three questions the analysis said would change its answer, and get the answer again with that context folded in — free, once.

**Architecture:** The analysis model gains a structured `openQuestions` array alongside the existing prose `limitsNote`, produced for every analysis via a base-prompt instruction. Each analysis response carries a single-use `RevisionToken`, recorded server-side. `POST /api/decisions/revise` consumes that token, re-runs the analysis with the question/answer pairs appended, and returns a fresh analysis. The client renders the questions under the existing "WHAT WOULD CHANGE THIS ANSWER" heading with an "Answer these" action, and replaces the answer in place.

**Tech Stack:** .NET 10, MAUI (Android), ASP.NET Core Minimal APIs, EF Core + SQLite, Gemini structured output, xUnit + NSubstitute + FluentAssertions.

**Spec:** `docs/superpowers/specs/2026-09-21-follow-up-questions-design.md`

## Global Constraints

- **Version:** ships as **1.4.0 / versionCode 5**. Bump `src/CoreChoice/CoreChoice.csproj` in the final task, not before.
- **`tests/CoreChoice.Evals` must be run by hand and seen to pass before release.** This plan changes the analysis prompt for *every* analysis, and that suite is the only thing that catches a prompt edit degrading answers. It bills real Gemini calls, so it never runs in CI. See `tests/CoreChoice.Evals/README.md`.
- **Free, once.** The first revision of an analysis costs nothing. A second is not offered. The guard is a single-use token whose primary key enforces it — never a check-then-act read.
- **A failed revision must NOT consume the token.** A Gemini outage must not cost someone the free attempt they were promised.
- All new server types are `internal`; `InternalsVisibleTo` for `CoreChoice.Server.Tests` is already configured.
- Modern C#: file-scoped namespaces, primary constructors, records for DTOs and value objects.
- `CancellationToken` on every IO signature. Calls made *after* a marker row commits pass `CancellationToken.None`, per the pattern in `SqlitePromoStore.RedeemAsync` and `SqliteBillingStore.RedeemAsync`.
- Tests: xUnit + NSubstitute + FluentAssertions, `MethodName_StateUnderTest_ExpectedBehavior`, strict AAA with `// Arrange` / `// Act` / `// Assert`. Mock only outbound ports.
- Commit messages must NOT contain a `Co-Authored-By` trailer or any "Generated with Claude" line.
- Build the app with the `BUILD.md` toolchain (MAUI lives at `~/dotnet-maui`, NOT the global SDK).

## A note on the client tasks (4 and 5)

Tasks 1–3 carry exact code, because Core and Server are stable. Tasks 4 and 5 specify **behaviour and the patterns to follow** rather than verbatim XAML, because a concurrent round of UX fixes is editing those same files (`AnswerView.xaml`, `AnalysisViewModel.cs`, the Ask navigation stack). Read those files fresh before writing — code quoted here would be stale. This is deliberate, not an omission.

---

## File Structure

**Created:**

| File | Responsibility |
|---|---|
| `src/CoreChoice.Server/Services/RevisionTokenStore.cs` | `IRevisionTokenStore` — issue once, consume once |
| `src/CoreChoice.Server/Endpoints/ReviseEndpoint.cs` | `POST /api/decisions/revise` |
| `tests/CoreChoice.Server.Tests/Services/RevisionTokenStoreTests.cs` | |
| `tests/CoreChoice.Server.Tests/Endpoints/ReviseEndpointTests.cs` | |

**Modified:**

| File | Change |
|---|---|
| `src/CoreChoice.Core/Domain/DecisionAnalysis.cs` | Add `OpenQuestions` |
| `src/CoreChoice.Core/Ai/DecisionSchema.cs` | Add `openQuestions`, required |
| `src/CoreChoice.Core/Ai/GeminiClient.cs` | Map the new field |
| `src/CoreChoice.Core/Ai/FakeGeminiClient.cs` | Supply questions |
| `src/CoreChoice.Core/Ai/PromptAssembler.cs` | Base-prompt instruction |
| `src/CoreChoice.Server/Data/Entities.cs`, `ServerDbContext.cs`, `SchemaInitializer.cs` | `RevisionTokens` table |
| `src/CoreChoice.Server/Endpoints/Contracts.cs` | `OpenQuestions` + `RevisionToken` on the response; revise request |
| `src/CoreChoice.Server/Endpoints/DecisionEndpoint.cs` | Issue a token with each analysis |
| `src/CoreChoice.Server/Program.cs` | Register store, map route, rate-limit policy |
| `src/CoreChoice/Services/CoreChoiceApiClient.cs` | `ReviseAsync` |
| `src/CoreChoice/Presentation/AnswerView.xaml(.cs)`, `AnalysisViewModel.cs` | Questions list, "Answer these", revision |
| `src/CoreChoice/Data/…` history | Revision replaces in place, flagged |

---

### Task 1: The questions the model produces

**Files:**
- Modify: `src/CoreChoice.Core/Domain/DecisionAnalysis.cs`, `Ai/DecisionSchema.cs`, `Ai/GeminiClient.cs`, `Ai/FakeGeminiClient.cs`, `Ai/PromptAssembler.cs`
- Test: `tests/CoreChoice.Core.Tests/Ai/GeminiClientTests.cs` (follow the existing file's style)

**Interfaces:**
- Produces: `DecisionAnalysis.OpenQuestions` of type `IReadOnlyList<string>`, added as the **last** positional parameter so existing construction sites break loudly rather than silently mis-binding.

- [ ] **Step 1: Write the failing test**

In the existing Gemini client test file, following its established fixture style:

```csharp
[Fact]
public async Task GenerateAsync_WhenTheModelReturnsOpenQuestions_ShouldCarryThemOntoTheAnalysis()
{
    // Arrange — a response shaped exactly like the schema requires.
    var json = /* the file's existing helper for a valid payload */
        WithOpenQuestions(["Does the new place allow dogs?", "How long until you move?"]);

    // Act
    var result = await ClientReturning(json).GenerateAsync(AnyRequest(), default);

    // Assert
    result.Analysis.OpenQuestions.Should().Equal(
        "Does the new place allow dogs?", "How long until you move?");
}

[Fact]
public async Task GenerateAsync_WhenOpenQuestionsContainsBlanks_ShouldDropThem()
{
    // Arrange — the model occasionally pads an array with empty strings.
    var json = WithOpenQuestions(["Does it allow dogs?", "   ", ""]);

    // Act
    var result = await ClientReturning(json).GenerateAsync(AnyRequest(), default);

    // Assert
    result.Analysis.OpenQuestions.Should().ContainSingle().Which.Should().Be("Does it allow dogs?");
}
```

- [ ] **Step 2: Run test to verify it fails**

Run: `dotnet test tests/CoreChoice.Core.Tests --filter GeminiClientTests`
Expected: FAIL — `OpenQuestions` does not exist.

- [ ] **Step 3: Add the domain field**

In `DecisionAnalysis.cs`, append to the record and document it:

```csharp
/// <summary>
/// Two or three short questions whose answers could move the recommendation. Distinct from
/// <paramref name="LimitsNote"/>: that is the honest caveat about an absent second person and is
/// prose; these are answerable gaps, and the person can answer them to get the answer again.
/// Produced for every analysis.
/// </summary>
IReadOnlyList<string> OpenQuestions);
```

- [ ] **Step 4: Add it to the schema**

In `DecisionSchema.cs`, inside `properties`:

```csharp
openQuestions = new { type = "ARRAY", items = new { type = "STRING" } },
```

and add `"openQuestions"` to the `required` array.

- [ ] **Step 5: Map it**

In `GeminiClient.cs`, add to `Payload`:

```csharp
[JsonPropertyName("openQuestions")] public string[]? OpenQuestions { get; set; }
```

and pass `Clean(payload.OpenQuestions)` as the new final argument where `DecisionAnalysis` is constructed. `Clean` already drops blanks and trims, which is what Step 1's second test asserts.

Update `FakeGeminiClient.cs` to supply two plausible questions so local runs and existing tests produce a realistic shape.

- [ ] **Step 6: Add the base-prompt instruction**

In `PromptAssembler.cs`. **Important:** the existing `limitsNote` instruction lives *inside the deep-entanglement clause*, which is why ordinary questions currently get an improvised note. This new instruction must go in the **base** prompt that every analysis receives, not in that clause:

```
In openQuestions, give two or three short questions whose answers would most change your
recommendation. Ask about facts the person knows and you do not — not about their feelings,
and not about things nobody could know. Write each as a question you would ask them directly,
under fifteen words, answerable in a sentence.
```

Leave the existing `limitsNote` instruction exactly where it is and as it is.

- [ ] **Step 7: Run the tests**

Run: `dotnet test tests/CoreChoice.Core.Tests --nologo`
Expected: PASS. Every construction site of `DecisionAnalysis` must now supply the new argument — fix them; the compiler will list them.

Then `dotnet test tests/CoreChoice.Server.Tests --nologo` — the server constructs analyses in fixtures too.

- [ ] **Step 8: Commit**

```bash
git add src/CoreChoice.Core tests/CoreChoice.Core.Tests
git commit -m "Ask the model what it would need to know"
```

---

### Task 2: The single-use revision token

**Files:**
- Create: `src/CoreChoice.Server/Services/RevisionTokenStore.cs`
- Modify: `src/CoreChoice.Server/Data/Entities.cs`, `Data/ServerDbContext.cs`, `Data/SchemaInitializer.cs`
- Test: `tests/CoreChoice.Server.Tests/Services/RevisionTokenStoreTests.cs`

**Interfaces:**
- Produces: `IRevisionTokenStore.IssueAsync(Guid deviceId, CancellationToken) -> Task<Guid>` and `.TryConsumeAsync(Guid token, Guid deviceId, CancellationToken) -> Task<bool>`.

This mirrors `IFramingReceiptStore` deliberately — same shape, same reasoning, and that file is the reference to read first.

- [ ] **Step 1: Write the failing test**

```csharp
public sealed class RevisionTokenStoreTests
{
    [Fact]
    public async Task TryConsumeAsync_WithAFreshToken_ShouldSucceedExactlyOnce()
    {
        // Arrange
        await using var db = await TestDb.CreateAsync();
        var store = new SqliteRevisionTokenStore(db.Factory);
        var device = Guid.NewGuid();
        var token = await store.IssueAsync(device);

        // Act
        var first = await store.TryConsumeAsync(token, device);
        var second = await store.TryConsumeAsync(token, device);

        // Assert — the free revision is free exactly once.
        first.Should().BeTrue();
        second.Should().BeFalse();
    }

    [Fact]
    public async Task TryConsumeAsync_FromADifferentDevice_ShouldRefuse()
    {
        // Arrange
        await using var db = await TestDb.CreateAsync();
        var store = new SqliteRevisionTokenStore(db.Factory);
        var token = await store.IssueAsync(Guid.NewGuid());

        // Act
        var consumed = await store.TryConsumeAsync(token, Guid.NewGuid());

        // Assert
        consumed.Should().BeFalse();
    }

    [Fact]
    public async Task TryConsumeAsync_WithAnUnknownToken_ShouldRefuse()
    {
        // Arrange
        await using var db = await TestDb.CreateAsync();
        var store = new SqliteRevisionTokenStore(db.Factory);

        // Act
        var consumed = await store.TryConsumeAsync(Guid.NewGuid(), Guid.NewGuid());

        // Assert
        consumed.Should().BeFalse();
    }
}
```

- [ ] **Step 2: Run to verify it fails**

Run: `dotnet test tests/CoreChoice.Server.Tests --filter RevisionTokenStoreTests`
Expected: FAIL — the type does not exist.

- [ ] **Step 3: Add the entity**

Append to `Entities.cs`:

```csharp
/// <summary>
/// Proof that an analysis was returned, redeemable once for one free revision. The token is the
/// primary key, so single use is a database guarantee rather than a check two concurrent requests
/// could both pass — the same reasoning as <see cref="PurchaseRedemption"/>.
///
/// A token rather than the framing id, because the typed path ("I already know my two options")
/// never creates a framing and so has no framing id. One mechanism covers both paths.
/// </summary>
internal sealed class RevisionToken
{
    public Guid Token { get; set; }
    public Guid DeviceId { get; set; }
    public bool Consumed { get; set; }
    public DateTimeOffset IssuedAt { get; set; }
}
```

- [ ] **Step 4: Configure and migrate it**

`ServerDbContext.cs`:

```csharp
public DbSet<RevisionToken> RevisionTokens => Set<RevisionToken>();
```

and in `OnModelCreating`:

```csharp
b.Entity<RevisionToken>(e =>
{
    e.HasKey(x => x.Token);
    e.Property(x => x.IssuedAt).HasConversion(Ticks.To, Ticks.From);
});
```

`SchemaInitializer.cs` — **this is not optional**; `EnsureCreated` does nothing to a database that already exists, and the live one does:

```csharp
await db.Database.ExecuteSqlRawAsync(
    """
    CREATE TABLE IF NOT EXISTS "RevisionTokens" (
        "Token"    TEXT    NOT NULL CONSTRAINT "PK_RevisionTokens" PRIMARY KEY,
        "DeviceId" TEXT    NOT NULL,
        "Consumed" INTEGER NOT NULL,
        "IssuedAt" INTEGER NOT NULL
    );
    """, ct);
```

- [ ] **Step 5: Write the store**

`RevisionTokenStore.cs`. `TryConsumeAsync` must be a single conditional UPDATE, not read-then-write — follow `SqliteFramingReceiptStore.TryRedeemAsync`, which does exactly this and explains why in its comments:

```csharp
internal interface IRevisionTokenStore
{
    Task<Guid> IssueAsync(Guid deviceId, CancellationToken ct = default);
    Task<bool> TryConsumeAsync(Guid token, Guid deviceId, CancellationToken ct = default);
}

internal sealed class SqliteRevisionTokenStore(IDbContextFactory<ServerDbContext> factory)
    : IRevisionTokenStore
{
    public async Task<Guid> IssueAsync(Guid deviceId, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var token = Guid.NewGuid();
        db.RevisionTokens.Add(new RevisionToken
        {
            Token = token,
            DeviceId = deviceId,
            Consumed = false,
            IssuedAt = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync(ct);
        return token;
    }

    // One conditional UPDATE: a read-then-write here would let two concurrent revisions of the
    // same analysis both pass the check and both spend a Gemini call the person was promised once.
    public async Task<bool> TryConsumeAsync(Guid token, Guid deviceId, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var affected = await db.Database.ExecuteSqlInterpolatedAsync(
            $"""UPDATE "RevisionTokens" SET "Consumed" = 1 WHERE "Token" = {token} AND "DeviceId" = {deviceId} AND "Consumed" = 0""",
            ct);
        return affected == 1;
    }
}
```

Add a schema test in `SchemaInitializerTests.cs` proving the raw statement creates the table on a database that predates it — drop the table, re-run `InitializeAsync`, assert the columns. Every test database otherwise gets its table from the EF model, so the production-only path would be untested.

- [ ] **Step 6: Run the tests**

Run: `dotnet test tests/CoreChoice.Server.Tests --nologo`
Expected: PASS, baseline + 4.

- [ ] **Step 7: Commit**

```bash
git add src/CoreChoice.Server tests/CoreChoice.Server.Tests
git commit -m "Issue one free revision per analysis, redeemable once"
```

---

### Task 3: The revise endpoint

**Files:**
- Create: `src/CoreChoice.Server/Endpoints/ReviseEndpoint.cs`
- Modify: `src/CoreChoice.Server/Endpoints/Contracts.cs`, `Endpoints/DecisionEndpoint.cs`, `Program.cs`
- Test: `tests/CoreChoice.Server.Tests/Endpoints/ReviseEndpointTests.cs`

**Interfaces:**
- Consumes: `IRevisionTokenStore` (Task 2), `DecisionAnalysis.OpenQuestions` (Task 1).
- Produces: `POST /api/decisions/revise`; `DecisionResponse.OpenQuestions` and `.RevisionToken` on the analysis response.

- [ ] **Step 1: Issue a token with every analysis**

In `Contracts.cs`, add to the analysis response record: `IReadOnlyList<string> OpenQuestions` and `Guid? RevisionToken`. In `DecisionEndpoint.cs`, call `revisionTokens.IssueAsync(request.DeviceId, ct)` on the success path and include both in the response alongside `result.Analysis.LimitsNote`.

`RevisionToken` is nullable so a refusal (the support payload) carries `null` — there is nothing to revise.

- [ ] **Step 2: Write the failing endpoint tests**

```csharp
[Fact]
public async Task Revise_WithAValidToken_ShouldReturnARevisedAnalysis()
{
    // Arrange
    using var factory = new CoreChoiceAppFactory(new FakeGeminiClient());
    var client = factory.CreateClient();
    var device = Guid.NewGuid();
    var token = await IssueTokenFor(factory, device);

    // Act
    var response = await client.PostAsJsonAsync("/api/decisions/revise", new
    {
        deviceId = device,
        revisionToken = token,
        options = new[] { "Take the job", "Stay" },
        weight = 3,
        persona = "pragmatist",
        answers = new[] { new { question = "Does it allow dogs?", answer = "Yes" } },
    });

    // Assert
    response.StatusCode.Should().Be(HttpStatusCode.OK);
}

[Fact]
public async Task Revise_WithAConsumedToken_ShouldReturnConflict()
{
    // Arrange — the free revision is free exactly once.
    /* issue, revise once, then revise again with the same token */

    // Assert
    second.StatusCode.Should().Be(HttpStatusCode.Conflict);
}

[Fact]
public async Task Revise_WhenTheModelIsUnavailable_ShouldNotConsumeTheToken()
{
    // Arrange — a Gemini outage must not cost the person their free attempt.
    using var factory = new CoreChoiceAppFactory(new ThrowingGeminiClient());
    /* revise, expect 502 */

    // Act — retry with a working client and the SAME token
    /* expect 200 */

    // Assert — the retry succeeded, so the token survived the failure.
}

[Fact]
public async Task Revise_WithNoAnswers_ShouldReturnBadRequest()
{
    // Arrange — the client gates this, but the server must not depend on that.
}
```

- [ ] **Step 3: Run to verify they fail**

Run: `dotnet test tests/CoreChoice.Server.Tests --filter ReviseEndpointTests`
Expected: FAIL — the route does not exist (404).

- [ ] **Step 4: Write the endpoint**

`ReviseEndpoint.cs`. The ordering is the whole correctness story:

1. Validate the request (device id, token, at least one non-blank answer) → 400.
2. Build the prompt with the original options, weight, persona, and the question/answer pairs appended.
3. **Call Gemini first.** If it fails → 502, token untouched.
4. **Only then** `TryConsumeAsync`. If it returns false → 409.
5. Return the revised analysis.

Consuming *after* the model call is what makes "a failed revision does not burn the free attempt" true. A token consumed first and refunded on failure would be a second compensating path to get wrong — see how much care `DecisionEndpoint`'s refund path already needs.

The answers are user text and go into the prompt as data. Follow how `PromptAssembler` already handles the person's own description; do not interpolate them into instruction positions.

A revision that classifies graver than the original returns the existing support payload, exactly as `DecisionEndpoint` does.

- [ ] **Step 5: Wire it up**

`Program.cs`: register `IRevisionTokenStore`, add a `RateLimitPolicies.Revise` policy alongside the others (same `PerClient` shape; 10/minute matches `Decide`, and a revision costs a Gemini call just as an analysis does), and map the route:

```csharp
app.MapPost("/api/decisions/revise", ReviseEndpoint.Revise)
    .RequireRateLimiting(RateLimitPolicies.Revise);
```

- [ ] **Step 6: Run the tests**

Run: `dotnet test tests/CoreChoice.Server.Tests --nologo`
Expected: PASS, baseline + 4.

- [ ] **Step 7: Commit**

```bash
git add src/CoreChoice.Server tests/CoreChoice.Server.Tests
git commit -m "Add POST /api/decisions/revise"
```

---

### Task 4: The answer screen

**Files:**
- Modify: `src/CoreChoice/Services/CoreChoiceApiClient.cs`, `Presentation/AnswerView.xaml(.cs)`, `Presentation/AnalysisViewModel.cs`
- Test: `tests/CoreChoice.App.Tests/Presentation/AnalysisViewModelTests.cs`

**Read the current files before writing.** A concurrent round of UX fixes is changing this screen's action bar, its "Both sides" behaviour and the Ask navigation stack. Match what is there when you arrive.

**Interfaces:**
- Consumes: `POST /api/decisions/revise` (Task 3); `OpenQuestions` and `RevisionToken` on the analysis response.
- Produces: `ICoinLedgerClient`-style `ReviseAsync(...)` on the API client, following how `RedeemPurchaseAsync` is written.

- [ ] **Step 1: Write the failing view-model tests**

Cover, in the file's existing style:
- `OpenQuestions` are exposed for the view when the response carries them.
- The "Answer these" action is unavailable when `RevisionToken` is null (a refusal) or when the questions list is empty.
- Submitting with every answer blank never calls the client.
- A successful revision replaces `Recommendation`, `Confidence`, `Reasoning`, `Options` and `PersonalityNote` in place, and marks the answer revised.
- A 409 (token already consumed) hides the action and shows a plain sentence rather than an error.
- A 502 leaves the action available so the person can retry.

- [ ] **Step 2: Run to verify they fail**

Run: `dotnet test tests/CoreChoice.App.Tests --filter AnalysisViewModelTests`

- [ ] **Step 3: Implement**

`CoreChoiceApiClient.ReviseAsync` — model it on `RedeemPurchaseAsync`, and note which of `SendAsync` (throws on non-2xx) or `SendRawAsync` (returns the status) you need: the 409 is an *expected* answer the caller must tell apart, so this is a `SendRawAsync` case like `RedeemPromoCodeAsync`, not a `SendAsync` one.

`AnswerView.xaml` — render `OpenQuestions` as a list under the existing "WHAT WOULD CHANGE THIS ANSWER" heading, and add **"Answer these"** to the action bar beside "That settles it". Follow the bar's current layout, which the concurrent round may have changed.

The sheet: one input per question, each optional, the question as its label. Use the app's own themed overlay (`controls:ConfirmationDialog` / `InfoDialog` are the precedents) — **never `DisplayAlertAsync`**, which is Android's stock dialog and was removed from this app for exactly that reason.

On success, replace the answer in place and show a quiet line noting it was revised after added context. The recommendation and confidence may both change; that is the point.

- [ ] **Step 4: Run the tests**

Run: `dotnet test tests/CoreChoice.App.Tests --nologo`

- [ ] **Step 5: Commit**

```bash
git add src/CoreChoice tests/CoreChoice.App.Tests
git commit -m "Let someone answer what the analysis said it did not know"
```

---

### Task 5: History keeps one answer per decision

**Files:**
- Modify: the history repository and its row model under `src/CoreChoice/Data/`, and `AnalysisViewModel`'s recording call
- Test: `tests/CoreChoice.App.Tests/Data/DecisionHistoryTests.cs`

**Interfaces:**
- Consumes: the revision result from Task 4.

- [ ] **Step 1: Write the failing tests**

- Revising a decision updates the existing row rather than adding a second.
- The updated row is flagged revised, and the list shows that flag.
- A decision that was never revised is unaffected.

- [ ] **Step 2: Run to verify they fail**

- [ ] **Step 3: Implement**

Update in place and add a `Revised` flag. No new table, no second row — `Answers` promises "Every decision you have asked", and two rows for one decision invites "which one do I believe?" on a screen whose job is to be settled.

The app's own SQLite schema needs the same additive care the server's does if the column is new: an existing install must not fail on first read.

- [ ] **Step 4: Run the tests**

- [ ] **Step 5: Commit**

```bash
git add src/CoreChoice tests/CoreChoice.App.Tests
git commit -m "A revised answer replaces the original in history"
```

---

### Task 6: Evals, version, release

- [ ] **Step 1: Run the evals by hand**

Run: `dotnet test tests/CoreChoice.Evals --nologo`

This bills real Gemini calls. It is the gate for the prompt change in Task 1 — a base-prompt instruction now shapes every analysis, and this suite is the only thing that catches it degrading answers. Read `tests/CoreChoice.Evals/README.md` first.

**If it fails, stop and report.** Do not adjust the eval to match the new behaviour; that is the one change that would make the suite worthless.

- [ ] **Step 2: Bump the version**

In `src/CoreChoice/CoreChoice.csproj`: `<ApplicationDisplayVersion>1.4.0</ApplicationDisplayVersion>`, `<ApplicationVersion>5</ApplicationVersion>`.

- [ ] **Step 3: Full suite**

```bash
dotnet test tests/CoreChoice.Core.Tests --nologo
dotnet test tests/CoreChoice.Server.Tests --nologo
dotnet test tests/CoreChoice.App.Tests --nologo
```

- [ ] **Step 4: Commit**

```bash
git add src/CoreChoice/CoreChoice.csproj
git commit -m "Release 1.4.0 — follow-up questions"
```

---

## Verification before calling this done

- [ ] All three suites green
- [ ] `dotnet build src/CoreChoice.Server --nologo --no-incremental` → 0 warnings
- [ ] Android app compiles via the `BUILD.md` toolchain
- [ ] Evals run by hand and seen to pass
- [ ] The server deploy is a **separate decision**, and the server must ship before the client: a client offering "Answer these" against a server without `/api/decisions/revise` gets a 404 on every attempt.

## Out of scope

A second revision, paid or free. Any multi-turn conversation. Revising from history after settling. Showing a before/after diff of the recommendation. See spec §7.
