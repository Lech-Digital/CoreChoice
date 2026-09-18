# CoreChoice Onboarding Shell — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A first-time user meets four screens explaining what CoreChoice is, why the personality test is worth ten minutes, how to ask a question, and what the app will not do — then the test itself, skippable throughout.

**Architecture:** `OnboardingShell` becomes the app's root page when `corechoice_onboarding_seen` is unset and is replaced by `AppShell` on finish or skip; re-entry from the Profile tab pushes it modally instead. One page hosting a `CarouselView` of four screens, not four routes. All copy lives in a MAUI-free composer so it is testable by exact string and so the multi-language work can translate it without restructuring anything.

**Tech Stack:** .NET 10, .NET MAUI (net10.0-android), CommunityToolkit.Mvvm, xUnit + NSubstitute + FluentAssertions.

**Spec:** `docs/superpowers/specs/2026-09-18-corechoice-framing-and-bias-design.md` §4

## Global Constraints

- **Copy lives in a MAUI-free composer.** `CoreChoice.App.Tests` links app `.cs` files BY SOURCE; a file touching `Microsoft.Maui.*` cannot be linked and therefore cannot be tested. Follow `WaitingLineComposer.cs` / `ProfileNoteComposer.cs` / `PersonaDisplayNames.cs`, and add the new file to the `<Compile Include=...>` list in `tests/CoreChoice.App.Tests/CoreChoice.App.Tests.csproj` (28 files are linked there today).
- **Every colour comes from a semantic token** (`Bg`, `Surface`, `Ink`, `InkSoft`, `Muted`, `Faint`, `Accent`, `AccentDim`, `Line`, …), never a literal. The design must hold in SIX combinations: Composed, Considered and Still, each Light and Dark. The `#4FD1C5` in `design/*.dc.html` is Composed Dark's `Accent`; hardcoding it breaks the other five.
- **UI-level state goes in `Preferences.Default` under a `corechoice_*` key**, matching `ThemeService.cs`. Domain data stays in SQLite.
- **Resumability already exists and is NOT rebuilt.** `IProfileRepository.SaveAnswerAsync(itemNumber, response)` persists per item, and `TestIntroPage` already distinguishes a first-timer from someone resuming or retaking, with the button reading `Resume · N of 50`.
- Test conventions: xUnit, NSubstitute, FluentAssertions, `MethodName_StateUnderTest_ExpectedBehavior`, strict AAA with `// Arrange` / `// Act` / `// Assert` comments. Mock only outbound ports.
- Verification is per-project, never a bare `dotnet test` (the solution root builds the MAUI app and needs the user-local `~/dotnet-maui` SDK):
  `dotnet test tests/CoreChoice.App.Tests` · `tests/CoreChoice.Core.Tests` · `tests/CoreChoice.Server.Tests`
  Counts to beat or match: App 632, Core 96, Server 143.
- No `Co-Authored-By` trailer, no "Generated with" line in commits.

## A correction to the spec, decided before implementation

Spec §4's screen 3 ("How to ask") teaches the describe-then-confirm flow: *"describe the situation in your own words, and the app works out what you are weighing."* **That flow does not exist in the app.** The server supports it — `POST /api/dilemma/frame` is live in production — but the Ask tab still presents two option boxes, because the app half is a separate plan that has not been written.

Screen 3 therefore teaches the flow that **exists today**: name the two things you are weighing, add anything that matters, say how much rides on it. When the describe-then-confirm flow ships, screen 3's copy changes — and because all copy lives in one composer with tests asserting exact strings, that is a one-file change with a failing test to guide it.

Teaching a flow the app does not have would make the onboarding actively misleading on first run, which is worse than teaching a simpler true thing.

## File Structure

| File | Responsibility |
|---|---|
| `src/CoreChoice/Presentation/OnboardingCopy.cs` | **create** — every user-facing string, MAUI-free, testable |
| `src/CoreChoice/Presentation/OnboardingViewModel.cs` | **create** — current screen, advance, skip, completion; MAUI-free |
| `src/CoreChoice/Presentation/OnboardingPage.xaml` (+ `.cs`) | **create** — the four screens in a `CarouselView` |
| `src/CoreChoice/OnboardingShell.xaml` (+ `.cs`) | **create** — root shell hosting `OnboardingPage`, no tab bar |
| `src/CoreChoice/Services/IOnboardingStore.cs` | **create** — the seen/dismissed flags behind an interface so they can be faked in tests |
| `src/CoreChoice/Services/PreferencesOnboardingStore.cs` | **create** — `Preferences.Default` implementation |
| `src/CoreChoice/App.xaml.cs` | modify — choose the root page |
| `src/CoreChoice/MauiProgram.cs` | modify — register the new types |
| `src/CoreChoice/Presentation/SettingsPage.xaml` (+ vm) | modify — a row that re-opens onboarding and shows test progress |
| `src/CoreChoice/Presentation/DilemmaPage.xaml` (+ vm) | modify — the post-skip strip |
| `tests/CoreChoice.App.Tests/CoreChoice.App.Tests.csproj` | modify — link the new MAUI-free files |

---

### Task 1: The copy composer

**Files:**
- Create: `src/CoreChoice/Presentation/OnboardingCopy.cs`
- Modify: `tests/CoreChoice.App.Tests/CoreChoice.App.Tests.csproj`
- Test: `tests/CoreChoice.App.Tests/Presentation/OnboardingCopyTests.cs`

**Interfaces:**
- Consumes: nothing
- Produces: `OnboardingCopy.Screens` — `IReadOnlyList<OnboardingScreen>` where
  `public sealed record OnboardingScreen(string Label, string Headline, string Body)`;
  plus `OnboardingCopy.SkipAction`, `OnboardingCopy.NextAction`, `OnboardingCopy.StartTestAction`

- [ ] **Step 1: Write the failing test**

Create `tests/CoreChoice.App.Tests/Presentation/OnboardingCopyTests.cs`:

```csharp
using CoreChoice.Presentation;
using FluentAssertions;

namespace CoreChoice.App.Tests.Presentation;

public class OnboardingCopyTests
{
    [Fact]
    public void Screens_ShouldBeFourInTheSpecifiedOrder()
    {
        // Arrange & Act
        var screens = OnboardingCopy.Screens;

        // Assert
        screens.Should().HaveCount(4);
        screens.Select(s => s.Label).Should().Equal(
            "What this is", "Why the profile", "How to ask", "What it will not do");
    }

    [Fact]
    public void Screens_ShouldEachCarryAHeadlineAndBody()
    {
        // Arrange & Act
        var screens = OnboardingCopy.Screens;

        // Assert
        screens.Should().OnlyContain(s =>
            !string.IsNullOrWhiteSpace(s.Headline) && !string.IsNullOrWhiteSpace(s.Body));
    }

    [Fact]
    public void Screens_HowToAsk_ShouldDescribeTheTwoOptionFlowThatExistsToday()
    {
        // Arrange — the describe-then-confirm flow is server-side only; the app still asks for
        // two options, so teaching anything else would be misleading on first run.
        var howToAsk = OnboardingCopy.Screens[2];

        // Assert
        howToAsk.Body.Should().Contain("two");
    }

    [Fact]
    public void Screens_WhatItWillNotDo_ShouldSayItHearsOneSide()
    {
        // Arrange & Act
        var screen = OnboardingCopy.Screens[3];

        // Assert
        screen.Body.ToLowerInvariant().Should().Contain("one side");
    }

    [Fact]
    public void Actions_ShouldAllBeNonEmpty()
    {
        // Arrange & Act & Assert
        OnboardingCopy.SkipAction.Should().NotBeNullOrWhiteSpace();
        OnboardingCopy.NextAction.Should().NotBeNullOrWhiteSpace();
        OnboardingCopy.StartTestAction.Should().NotBeNullOrWhiteSpace();
    }
}
```

- [ ] **Step 2: Run the test to verify it fails**

Run: `dotnet test tests/CoreChoice.App.Tests --filter "FullyQualifiedName~OnboardingCopyTests"`
Expected: FAIL — `OnboardingCopy` does not exist.

- [ ] **Step 3: Write the composer**

Create `src/CoreChoice/Presentation/OnboardingCopy.cs`. It must not reference `Microsoft.Maui.*`.

```csharp
namespace CoreChoice.Presentation;

/// <summary>One onboarding screen's text: a micro-label, a serif headline, a supporting line.</summary>
public sealed record OnboardingScreen(string Label, string Headline, string Body);

/// <summary>
/// Every word the onboarding says, in one place and free of MAUI types so it can be asserted on
/// by exact string — the same reason <see cref="WaitingLineComposer"/> and
/// <see cref="ProfileNoteComposer"/> live where they do.
///
/// Screen 3 describes the two-option flow the app actually has. The describe-then-confirm flow
/// exists on the server but not in this app yet; teaching it here would be misleading on first
/// run. When it ships, this file and its test change together.
/// </summary>
public static class OnboardingCopy
{
    public static IReadOnlyList<OnboardingScreen> Screens { get; } =
    [
        new("What this is",
            "You are not short of options",
            "You have read the reviews, made the list, asked three friends and had three answers. "
            + "What is missing is not more information. It is a way to stop."),

        new("Why the profile",
            "Fifty questions, yours to keep",
            "The personality test is free and stays free — the result is yours whether you ever "
            + "ask a question or not. It changes how you are advised, not whether you are."),

        new("How to ask",
            "Name the two things you are weighing",
            "Write down the two options as you would say them out loud, add anything that "
            + "matters, and say how much rides on it. Then pick who answers."),

        new("What it will not do",
            "It only ever hears your side",
            "Ask about a partner, a friend or family and it will say so plainly. On a decision "
            + "about someone who is not here, it will not tell you to end things — it will tell "
            + "you what it would need to find out."),
    ];

    public static string SkipAction => "Skip for now";
    public static string NextAction => "Next";
    public static string StartTestAction => "Take the test";
}
```

Add to `tests/CoreChoice.App.Tests/CoreChoice.App.Tests.csproj`, beside the existing links:

```xml
    <Compile Include="..\..\src\CoreChoice\Presentation\OnboardingCopy.cs" Link="Presentation\OnboardingCopy.cs" />
```

- [ ] **Step 4: Run the test to verify it passes**

Run: `dotnet test tests/CoreChoice.App.Tests --filter "FullyQualifiedName~OnboardingCopyTests"`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
git add src/CoreChoice/Presentation/OnboardingCopy.cs tests/CoreChoice.App.Tests/
git commit -m "Onboarding copy in a testable composer"
```

---

### Task 2: The onboarding store and view model

**Files:**
- Create: `src/CoreChoice/Services/IOnboardingStore.cs`
- Create: `src/CoreChoice/Services/PreferencesOnboardingStore.cs`
- Create: `src/CoreChoice/Presentation/OnboardingViewModel.cs`
- Modify: `tests/CoreChoice.App.Tests/CoreChoice.App.Tests.csproj`
- Test: `tests/CoreChoice.App.Tests/Presentation/OnboardingViewModelTests.cs`

**Interfaces:**
- Consumes: `OnboardingCopy` (Task 1)
- Produces: `IOnboardingStore` with `bool HasSeenOnboarding { get; set; }` and `bool SkipStripDismissed { get; set; }`; `OnboardingViewModel` with `CurrentIndex`, `Current` (`OnboardingScreen`), `IsLastScreen`, `Advance()`, `Skip()`, `Finish()`, and `ProgressDots` (`IReadOnlyList<bool>` — true for the current one)

`IOnboardingStore` exists so the view model can be tested without `Preferences`, which is a MAUI static and would make the file unlinkable.

- [ ] **Step 1: Write the failing test**

Create `tests/CoreChoice.App.Tests/Presentation/OnboardingViewModelTests.cs`:

```csharp
using CoreChoice.Presentation;
using CoreChoice.Services;
using FluentAssertions;
using NSubstitute;

namespace CoreChoice.App.Tests.Presentation;

public class OnboardingViewModelTests
{
    private static OnboardingViewModel Build(IOnboardingStore? store = null) =>
        new(store ?? Substitute.For<IOnboardingStore>());

    [Fact]
    public void Current_OnCreation_ShouldBeTheFirstScreen()
    {
        // Arrange
        var vm = Build();

        // Act & Assert
        vm.CurrentIndex.Should().Be(0);
        vm.Current.Should().Be(OnboardingCopy.Screens[0]);
    }

    [Fact]
    public void Advance_ThroughEveryScreen_ShouldReachTheLastAndStop()
    {
        // Arrange
        var vm = Build();

        // Act
        for (var i = 0; i < 10; i++) vm.Advance();

        // Assert
        vm.CurrentIndex.Should().Be(OnboardingCopy.Screens.Count - 1);
        vm.IsLastScreen.Should().BeTrue();
    }

    [Fact]
    public void Skip_ShouldMarkOnboardingSeen()
    {
        // Arrange
        var store = Substitute.For<IOnboardingStore>();
        var vm = Build(store);

        // Act
        vm.Skip();

        // Assert
        store.Received().HasSeenOnboarding = true;
    }

    [Fact]
    public void Finish_ShouldMarkOnboardingSeen()
    {
        // Arrange
        var store = Substitute.For<IOnboardingStore>();
        var vm = Build(store);

        // Act
        vm.Finish();

        // Assert
        store.Received().HasSeenOnboarding = true;
    }

    [Fact]
    public void ProgressDots_ShouldMarkOnlyTheCurrentScreen()
    {
        // Arrange
        var vm = Build();

        // Act
        vm.Advance();

        // Assert
        vm.ProgressDots.Should().HaveCount(OnboardingCopy.Screens.Count);
        vm.ProgressDots.Where(d => d).Should().HaveCount(1);
        vm.ProgressDots[1].Should().BeTrue();
    }
}
```

- [ ] **Step 2: Run the test to verify it fails**

Run: `dotnet test tests/CoreChoice.App.Tests --filter "FullyQualifiedName~OnboardingViewModelTests"`
Expected: FAIL — the types do not exist.

- [ ] **Step 3: Write the store and view model**

`src/CoreChoice/Services/IOnboardingStore.cs` (MAUI-free):

```csharp
namespace CoreChoice.Services;

/// <summary>
/// The two pieces of onboarding state, behind an interface purely so the view model stays free of
/// <c>Preferences</c> — a MAUI static, and therefore unlinkable into CoreChoice.App.Tests.
/// </summary>
public interface IOnboardingStore
{
    /// <summary>Set once the person finishes or skips onboarding; never reset by re-opening it.</summary>
    bool HasSeenOnboarding { get; set; }

    /// <summary>Set when the person dismisses the take-the-test strip on the Ask tab.</summary>
    bool SkipStripDismissed { get; set; }
}
```

`src/CoreChoice/Services/PreferencesOnboardingStore.cs` — mirrors `ThemeService`'s key convention:

```csharp
namespace CoreChoice.Services;

internal sealed class PreferencesOnboardingStore : IOnboardingStore
{
    private const string SeenKey = "corechoice_onboarding_seen";
    private const string StripKey = "corechoice_skip_strip_dismissed";

    public bool HasSeenOnboarding
    {
        get => Preferences.Default.Get(SeenKey, false);
        set => Preferences.Default.Set(SeenKey, value);
    }

    public bool SkipStripDismissed
    {
        get => Preferences.Default.Get(StripKey, false);
        set => Preferences.Default.Set(StripKey, value);
    }
}
```

`src/CoreChoice/Presentation/OnboardingViewModel.cs` — MAUI-free, `CommunityToolkit.Mvvm`, following the existing view models' style. `Advance()` must clamp at the last screen rather than throw; `Skip()` and `Finish()` both set `HasSeenOnboarding`.

Link `OnboardingViewModel.cs` and `IOnboardingStore.cs` into the test csproj. Do NOT link `PreferencesOnboardingStore.cs` — it touches `Preferences`.

- [ ] **Step 4: Run the test to verify it passes**

Run: `dotnet test tests/CoreChoice.App.Tests --filter "FullyQualifiedName~OnboardingViewModelTests"`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
git add src/CoreChoice/Services/ src/CoreChoice/Presentation/OnboardingViewModel.cs tests/CoreChoice.App.Tests/
git commit -m "Onboarding state and view model, testable without MAUI"
```

---

### Task 3: The four screens

**Files:**
- Create: `src/CoreChoice/Presentation/OnboardingPage.xaml` + `.xaml.cs`
- Create: `src/CoreChoice/OnboardingShell.xaml` + `.xaml.cs`

**Interfaces:**
- Consumes: `OnboardingViewModel`, `OnboardingCopy`
- Produces: `OnboardingShell`, constructed from DI, hosting `OnboardingPage`

- [ ] **Step 1: Build the page**

A `CarouselView` bound to `OnboardingCopy.Screens`, `IsSwipeEnabled` true, its `Position` two-way bound to `OnboardingViewModel.CurrentIndex`. Each item: the micro-label in the app's existing `MicroLabel` style, the headline in the serif display style used by `TestIntroPage`'s heading, the body in the standard body style. Below: the progress dots, a primary action (`NextAction`, becoming `StartTestAction` on the last screen), and `SkipAction` as a low-contrast text button present on every screen.

Read `src/CoreChoice/Presentation/TestIntroPage.xaml` and `Resources/Styles/Styles.xaml` first and reuse the existing styles rather than inventing new ones. Every colour via `{DynamicResource ...}` semantic tokens.

`OnboardingShell` is a `Shell` with `FlyoutBehavior="Disabled"`, no `TabBar`, and one `ShellContent` holding the injected `OnboardingPage` — constructed from DI exactly as `AppShell` constructs its five tab roots, so the view model arrives by constructor injection.

- [ ] **Step 2: Verify it builds for Android**

Run:
```sh
export DOTNET_ROOT=$HOME/dotnet-maui; export PATH=$HOME/dotnet-maui:$PATH
export JAVA_HOME=$HOME/Library/Java/JavaVirtualMachines/jdk-17.0.20+8/Contents/Home
dotnet build src/CoreChoice/CoreChoice.csproj -c Debug -f net10.0-android \
  -p:AndroidSdkDirectory=$HOME/android-sdk -p:JavaSdkDirectory=$JAVA_HOME
```
Expected: 0 errors.

- [ ] **Step 3: Confirm no hardcoded colours**

Run: `grep -nE '#[0-9A-Fa-f]{6}' src/CoreChoice/Presentation/OnboardingPage.xaml src/CoreChoice/OnboardingShell.xaml`
Expected: no output. Any hit must become a semantic token.

- [ ] **Step 4: Re-run the app suite**

Run: `dotnet test tests/CoreChoice.App.Tests`
Expected: PASS, count at or above 632 plus the tests added in Tasks 1-2.

- [ ] **Step 5: Commit**

```bash
git add src/CoreChoice/Presentation/OnboardingPage.xaml* src/CoreChoice/OnboardingShell.xaml*
git commit -m "Onboarding: four screens in a carousel"
```

---

### Task 4: Motion

**Files:**
- Modify: `src/CoreChoice/Presentation/OnboardingPage.xaml.cs`

**Interfaces:**
- Consumes: Task 3's page
- Produces: nothing other tasks depend on

The vocabulary is set by `design/Loading.dc.html`: a `breathe` keyframe, 2.6s ease-in-out, opacity 0.2→0.85, staggered 0.45s. Slow and settling. The product calms an over-deciding mind; bouncy motion contradicts it. **MAUI primitives only — no Lottie.**

- [ ] **Step 1: Implement the four movements**

- **Between screens:** outgoing fades to 0 while translating up 16px; incoming fades in from 12px below. ~420ms, `Easing.CubicOut`. Never a hard slide.
- **Within a screen:** staggered entrance — micro-label, then headline, then body, ~90ms apart.
- **Progress dots:** the current dot solid; the others breathing on the 2.6s cycle, staggered, via a repeating `FadeTo` loop that is cancelled when the page disappears.
- **Continuity:** one accent hairline whose width animates to `(index + 1) / 4` of the content width on each advance. A single element persisting across all four is what stops it reading as four unrelated slides.

- [ ] **Step 2: Respect reduced motion**

Where the platform reports animations disabled (Android `Settings.Global.ANIMATOR_DURATION_SCALE` == 0), every transition becomes an instant cut with no fade and no translation. Put the check behind a small platform service so the page has one boolean to consult.

- [ ] **Step 3: Verify no animation runs after the page is gone**

Every looping animation must be cancelled in `OnDisappearing`. Confirm by navigating away and back and checking the log has no `System.ObjectDisposedException`.

- [ ] **Step 4: Build for Android**

Run the Debug build command from Task 3 Step 2. Expected: 0 errors.

- [ ] **Step 5: Commit**

```bash
git add src/CoreChoice/Presentation/OnboardingPage.xaml.cs
git commit -m "Onboarding motion: settling transitions, breathing dots, one continuous line"
```

---

### Task 5: Root-page selection and re-entry

**Files:**
- Modify: `src/CoreChoice/App.xaml.cs`
- Modify: `src/CoreChoice/MauiProgram.cs`
- Modify: `src/CoreChoice/Presentation/SettingsPage.xaml` + `SettingsViewModel.cs`
- Test: `tests/CoreChoice.App.Tests/Presentation/SettingsViewModelTests.cs`

**Interfaces:**
- Consumes: `IOnboardingStore`, `OnboardingShell`, `AppShell`
- Produces: onboarding reachable from Settings

- [ ] **Step 1: Write the failing test for the Settings entry**

Add to `SettingsViewModelTests.cs` a test asserting the settings view model exposes an onboarding entry whose label reflects test progress — "Take the test" with no answers, `Resume · N of 50` partway through, and a retake label once the profile is complete. Follow how `TestIntroViewModel` already derives those three states; do not duplicate its logic if it can be reused.

- [ ] **Step 2: Run it and watch it fail**

Run: `dotnet test tests/CoreChoice.App.Tests --filter "FullyQualifiedName~SettingsViewModelTests"`

- [ ] **Step 3: Implement**

- `App.xaml.cs` picks the root page: `OnboardingShell` when `IOnboardingStore.HasSeenOnboarding` is false, `AppShell` otherwise. Both come from DI.
- On finish or skip, the root page is replaced with `AppShell`.
- Re-entry from Settings pushes `OnboardingPage` **modally** over `AppShell` rather than swapping the root back, so dismissing always returns where it came from and cannot strand someone outside the tabs. Re-entry does NOT clear `HasSeenOnboarding`.
- Register `IOnboardingStore` → `PreferencesOnboardingStore`, `OnboardingViewModel`, `OnboardingPage` and `OnboardingShell` in `MauiProgram`.

- [ ] **Step 4: Run the suite**

Run: `dotnet test tests/CoreChoice.App.Tests` — PASS. Then the Android Debug build — 0 errors.

- [ ] **Step 5: Commit**

```bash
git add src/CoreChoice/App.xaml.cs src/CoreChoice/MauiProgram.cs src/CoreChoice/Presentation/Settings*
git commit -m "Route first launch to onboarding, and back to it from Settings"
```

---

### Task 6: The post-skip strip and the generic-answer nudge

**Files:**
- Modify: `src/CoreChoice/Presentation/DilemmaPage.xaml` + `DilemmaViewModel.cs`
- Modify: `src/CoreChoice/Presentation/Controls/AnswerView.xaml`
- Test: `tests/CoreChoice.App.Tests/Presentation/DilemmaViewModelTests.cs`

**Interfaces:**
- Consumes: `IOnboardingStore`, `IProfileRepository`
- Produces: nothing later depends on

- [ ] **Step 1: Write the failing tests**

In `DilemmaViewModelTests`, assert: the strip is shown when there is no profile and it has not been dismissed; its label reflects real progress (`Take the test` vs `Resume · N of 50`, read from the persisted answers); dismissing sets `SkipStripDismissed`; and it is never shown once a profile exists.

- [ ] **Step 2: Run them and watch them fail**

Run: `dotnet test tests/CoreChoice.App.Tests --filter "FullyQualifiedName~DilemmaViewModelTests"`

- [ ] **Step 3: Implement**

- The strip on the Ask tab, dismissible, dismissal sticking via `SkipStripDismissed`.
- In `AnswerView.xaml`, when the analysis came back with `Personalized` false, close with a quiet line — *"This was general advice — I don't know you yet."* — beside a link into the test. The server already sets `Personalized = false` for a profile-less analysis, so no new plumbing is needed. This is the long-term nudge: it appears only when the person has just felt the loss, which is the one moment the pitch is concrete rather than promised.

- [ ] **Step 4: Verify**

Run all three suites, then the Android Debug build. Confirm no hardcoded colours: `grep -nE '#[0-9A-Fa-f]{6}' src/CoreChoice/Presentation/DilemmaPage.xaml src/CoreChoice/Presentation/Controls/AnswerView.xaml`

- [ ] **Step 5: Commit**

```bash
git add src/CoreChoice/Presentation/
git commit -m "Offer the test where its absence is felt, not by nagging"
```

---

## Out of scope

- The describe-then-confirm Ask flow. Server-side only today; screen 3 teaches the flow that exists.
- Translating the onboarding copy — the multi-language work follows this plan and will pick the composer up as-is.
- Any change to the test itself, its 50 items, or its scoring.
- `AnswerView`'s options-list rework (it still renders two options).

## Sequencing

Tasks 1-2 are MAUI-free and independently testable. Tasks 3-4 are XAML and build-verified only. Tasks 5-6 integrate. Batch 1-2 together, then 3-4, then 5-6 — each batch leaves the app building and all three suites green.
