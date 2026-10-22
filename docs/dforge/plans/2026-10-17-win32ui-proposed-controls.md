# Win32UI Proposed Controls Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: the skill the **Execution:** line names — dr-superpowers:subagent-driven-development for `subagent`, dr-superpowers:executing-plans for `inline`. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Ship seven public Win32UI controls (SplitButton, Breadcrumb, CommandPalette, EmptyState, RangeSlider, HotkeyInput, FilterChip) and a core FuzzyMatcher, each with tests, a demo entry and a design-doc section.

**Architecture:** Each control is a self-contained class in `Darkraise.Win32UI.Controls`, built and tested without a window handle; shared painting is extracted into small internal painters (`SliderPainter`, `KbdCapPainter`, `HighlightPainter`) only where two controls use it. HotkeyInput's one shared change makes a recording control receive every key before the window's shortcut hooks. Factories go in per-control `View` partial files, one file per control.

**Tech Stack:** .NET 10, C# latest, Win32/Direct2D (`Darkraise.Win32UI`), xUnit v3 on the Microsoft Testing Platform, `tools/test.sh`, `tools/capture.sh`, `csharpier`.

**Spec:** docs/superpowers/specs/2026-10-17-win32ui-proposed-controls-design.md

**Execution:** subagent — `claude --model sonnet --effort high` — this repository executes plans subagent-driven (CLAUDE.md, Standing Rules), and every task gets an independent review seat.

**Plan review:** 2026-10-18 — dr-superpowers:judge-opus — executability 13 / coherence 13 / coverage 13 / assumptions 12 (round 1)

**Parallelism:** sequential — `tools/test.sh` and `tools/capture.sh` kill every darkraise process created since their run began, in any worktree, and shut the shared build servers down (`tools/lib.sh:18-28`), so two tasks' runs must never overlap.

## Global Constraints

- Target `net10.0` (core) and `net10.0-windows` (Win32UI). File-scoped namespaces, nullable enabled, collection expressions, primary constructors where the surrounding code uses them.
- `Darkraise` and `Darkraise.Win32UI` build with `TreatWarningsAsErrors` and `AnalysisLevel=latest-recommended`: a task adds no warning. Check with `tools/warnings.sh win32ui src/Darkraise.Win32UI/<path>` (or `core src/Darkraise/<path>`), which must print nothing for the task's files.
- Format every changed `.cs` file with `csharpier format <files>` (the standalone CLI; never `dotnet csharpier`).
- Comments: none unless the why is non-obvious. XML doc summaries on public types and members, matching the surrounding files.
- Tests never create a real popup or window HWND. A test that opens a `Popover`/`DropdownMenu`/`Tooltip` sets `HwndFreeOpenForTest = true` on it first. `new Window()` is HWND-free until shown and may be used.
- Tests reading theme tokens use `[Collection("ThemeManager")]` and call `ThemeManager.Initialize()` in the constructor. Tests touching `Window.AppPreviewKeyDown` or `InputState.KeyDownOverrideForTest` use `[Collection("UiZoom")]`, implement `IDisposable`, and reset both to `null` in `Dispose`.
- Tasks run one after another. Never start a build, test or capture while another task's is running: the scripts kill every darkraise process created since they began and shut the build servers down.
- Run tests only through the scripts: `tools/test.sh --project win32ui <TestClassName> --timeout 600`, or for core `tools/test.sh --project core <TestClassName> --exclude-trait Category=Corpus --timeout 600`. They build first and shut the build servers down afterwards.
- Win32UI contracts (CLAUDE.md): a visual-state setter calls `Invalidate()` for paint-only state, `InvalidateBoxStyle(animate: false)` when it feeds `ComputeBoxStyle`, and `RequestHostLayout()` when the measured size changes. Display-only children set `IsHitTestVisible = false`. Glyphs meant to be seen use `Foreground`/`ForegroundMuted`/`ForegroundSubtle`, never `Border*`/`Surface*`.
- Motion uses `ThemeTokens.MotionMicroMs` (90), `MotionStateMs` (150), `MotionOpenMs` (180); each is 0 under reduced motion, and a control with no `OwnerWindow?.FrameScheduler` snaps to its end state. Animations follow `TagChip`'s pattern: implement `IFrameTickable`, set `TickScheduler = scheduler`, `scheduler.RegisterContinuous(this)`, and `TickScheduler?.UnregisterContinuous(this); TickScheduler = null;` when settled.
- No new HWND, no Draml/XSD entries, no Win key, no consumer migration (modder, darkfoto, showcase).
- A task needing a file its **Files** block does not list stops and reports instead of editing it.
- Before running the demo or a capture, stop any running demo: `tools/app.sh demo stop`.
- A visual change is looked at before it is reported done: `tools/capture.sh --mode dark,light "<Page>"`, then open both PNGs it prints.
- Commits are local and conventional (`feat(controls): …`, `test(…)`, `docs(design): …`), subject at most 50 characters, imperative, no period. Never push.
- The range readout joins its two ends with an en dash and spaces: `"40 – 120"`.

## Contracts

- **View partial** (Task 1): `public static partial class View` in `src/Darkraise.Win32UI/Builder/View.cs`, namespace `Darkraise.Win32UI.Builder`. Each control's factory lives in `src/Darkraise.Win32UI/Builder/View.<Control>.cs` declaring `public static partial class View`.
- **FuzzyMatcher** (Task 2), namespace `Darkraise.Text.Matching`, files under `src/Darkraise/Text/Matching/`:
  - `public readonly record struct MatchSpan(int Start, int Length);`
  - `public sealed record FuzzyMatch(int Score, IReadOnlyList<MatchSpan> Spans);`
  - `public static class FuzzyMatcher { public static FuzzyMatch? Match(string query, string candidate); }` — null when unmatched; empty query gives `new FuzzyMatch(0, [])`; spans merged and ordered.
- **EmptyState** (Task 3): `public enum EmptyStateKind { Functional, Illustrative }`; `public sealed class EmptyState : Panel` with `IconKind? Icon`, `string Text`, `string? Hint`, `string? ActionText`, `EmptyStateKind Kind`, `event Action? Action`.
- **FilterChip** (Task 4): `public enum FilterChipMode { Filter, Removable, Assist, Choice, Dropdown }`; `public sealed class FilterChip : Control` with `string Text`, `IconKind? Icon`, `FilterChipMode Mode`, `bool IsSelected`, `int? Count`, `bool IsBusy`, `bool Dense`, `DropdownMenu? Menu`, events `Click` (inherited `Control.Click`), `Action? SelectedChanged`, `Action? RemoveRequested`; internal motion `void BeginEnter()` and `void BeginExit(Action onSettled)` (both settle synchronously without a frame scheduler); internal test seam `void ActivateForTest()` (the click path, honouring `Enabled`).
- **HighlightPainter** (Task 5): `internal static class HighlightPainter` in `src/Darkraise.Win32UI/Controls/HighlightPainter.cs` with `internal static void Paint(IDrawingContext ctx, string text, IReadOnlyList<MatchSpan> spans, Rectangle area, Color textColor, Color matchColor, float fontSize)`; `Highlight.Ranges` (`IReadOnlyList<MatchSpan>?`).
- **RangeSlider** (Task 6): `public enum RangeSliderSize { Sm, Md, Lg }`; `public sealed class RangeSlider : Control` with `double Low, High, Min, Max, Step, MinGap`, `Orientation Orientation`, `RangeSliderSize Size`, `bool ShowTicks`, `bool ShowValueTooltip`, `string ValueFormat`, events `Action? ValueChanged`, `DragCompleted`, `DragCancelled`; private painting helpers `PaintRail`, `PaintDisc`, `PaintBubble` with the exact signatures in Task 6 (Task 13 moves them). `BindingExtensions.Bind<TSource>(this RangeSlider, TSource, Expression<Func<TSource,double>> low, Expression<Func<TSource,double>> high)`.
- **Control/Button hooks** (Task 7): `protected virtual void OnEnabledChanged()` on `Control`, called at the end of the `Enabled` setter on every change; `internal bool HoldsPressed` on `Button`, painting the pressed fill while true.
- **CommandPaletteSession** (Task 8), files under `src/Darkraise.Win32UI/Controls/`:
  - `public sealed record CommandPaletteItem(string Label)` with init properties `Detail`, `Icon`, `Shortcut`, `Group`, `Invoke`, `Tag`.
  - `public interface ICommandPaletteSource { string? Prefix { get; } string Title { get; } string Placeholder { get; } Task<IReadOnlyList<CommandPaletteItem>> GetItemsAsync(CancellationToken cancellationToken = default); }`
  - `internal sealed record CommandPaletteRow(CommandPaletteItem Item, IReadOnlyList<MatchSpan> Spans, string? GroupHeader);`
  - `internal sealed class CommandPaletteSession(IReadOnlyList<ICommandPaletteSource> sources, int maxResults, Action<Action> postToUi)` with `string Query`, `ICommandPaletteSource? ActiveSource`, `IReadOnlyList<CommandPaletteRow> Rows`, `string Status`, `event Action? Changed`, `void SetQuery(string text)`, `void Cancel()`.
- **Breadcrumb** (Task 9): `public sealed record BreadcrumbItem(string Label, IconKind? Icon = null, object? Tag = null);`, `public enum BreadcrumbSize { Sm, Md }`, `public sealed class Breadcrumb : Control` with `IReadOnlyList<BreadcrumbItem> Items`, `BreadcrumbSize Size`, `event Action<BreadcrumbItem>? ItemClicked`; `internal static string TruncateMiddle(string text, float maxWidth, Func<string, float> measure)`.
- **FilterChipGroup** (Task 10): `public sealed class FilterChipGroup : Panel` with `bool SingleSelection`, `IReadOnlyList<FilterChip> Chips`, `FilterChip? SelectedChip`, `void AddChip(FilterChip chip)`, `void RemoveChip(FilterChip chip, Action? removed = null)`, `event Action? SelectionChanged`.
- **SplitButton** (Task 11): `public enum SplitButtonVariant { Primary, Secondary }`; `public sealed class SplitButton : ContainerControl` with `string Text`, `IconKind? Icon`, `SplitButtonVariant Variant`, `ButtonSize Size`, `bool IsBusy`, `ICommand? Command`, `string ChevronTooltip`, `DropdownMenu Menu`, `event Action? Click` (the action segment's click, raised through the inherited `Control.Click`).
- **SliderPainter** (Task 12): `internal static class SliderPainter` with `FillRail`, `PaintDisc`, `PaintBubble`, signatures in Task 12.
- **BreadcrumbCollapse** (Task 13): `internal static class BreadcrumbCollapse { internal static IReadOnlyList<int> Collapse(IReadOnlyList<float> chipWidths, float separatorWidth, float ellipsisWidth, float available); }`.
- **CommandPalette** (Task 14): `public sealed class CommandPalette` with `IList<ICommandPaletteSource> Sources`, `int MaxResults` (200), `bool IsOpen`, `void Open(Window owner, string? query = null)` (the window must have no `Layout`), `void Close()`, `event Action<CommandPaletteItem>? ItemInvoked`, `event Action? Closed`.
- **KbdCapPainter** (Task 21): `internal static class KbdCapPainter` with `FontSize`, `Padding`, `Measure`, `PaintText`, `PaintHairline`, `PaintCap`, signatures in Task 21.
- **HotkeyRecorder** (Task 22): `public enum HotkeyInputMode { Default, ChordRequired, Sequence }` (file `HotkeyInputMode.cs`); `internal enum HotkeyRecordResult { None, Preview, Committed, Rejected, Cancelled }`; `internal sealed class HotkeyRecorder` with members in Task 22.
- **Yielding control** (Task 23): `internal virtual bool YieldsPreviewChords => false;` and `internal virtual void OnYieldInterrupted() { }` on `Control`; `InputRouter.HandleKeyDown` delivers every key straight to a focused control whose `YieldsPreviewChords` is true.
- **Window yield** (Task 24): `internal bool FocusedControlYieldsKeys`, `internal bool OfferKeyDownToPreview(int vk)`, `internal void DeliverYieldedSystemKey(int vk)`, `internal void OnDeactivatedForInput()` on `Window`.
- **HotkeyInput** (Task 25): `public enum HotkeyInputSize { Md, Lg }`; `public sealed class HotkeyInput : Control` with `KeySequence? Value`, `HotkeyInputMode Mode`, `HotkeyInputSize Size`, `string Placeholder`, `Func<KeySequence, string?>? ConflictCheck`, `TimeSpan SecondStrokeTimeout`, `bool IsRecording`, `string? ConflictOwner`, `string? ConflictMessage`, `string? RejectionMessage` (the ChordRequired refusal, for a hosting Field), `void StartRecording()`, `void CancelRecording()`, `event Action? ValueChanged`.
- **Demo page labels** used by `tools/capture.sh`: `EmptyState`, `FilterChip`, `SplitButton`, `RangeSlider`, `Breadcrumb`, `CommandPalette`, `HotkeyInput`.

## Assumptions (evidence)

- `View` is a plain `public static class` at `src/Darkraise.Win32UI/Builder/View.cs:10` (read 2026-10-17).
- `Control` overrides used here exist: `OnMouseDown/Up/Move(MouseButton, int, int)`, `OnKeyDown(int) → bool`, `OnKeyUp(int)`, `OnChar(char)`, `OnGotFocus`, `OnLostFocus`, `OnMouseCaptureLost`, `OnDisabled`, `WantsTabKey`, `WantsShiftTabKey`, `ActivatesOnEnter`, `ActivatesOnSpace`, `ComputeBoxStyle`, `OnPaintContent(IDrawingContext, Rectangle)`, `OnPaintForeground`, `MeasureOverride(Size)`, `ArrangeOverride(Rectangle)` (`Controls/Control.cs:812-1608`, read 2026-10-17). `Control.Enabled` dims a node at paint time (`Graphics/VisualTreeRenderer.cs:96`) but the router checks only the target's own `Enabled` (`Core/InputRouter.cs:297`), so a container must disable its children itself — the reason for Task 7's hook.
- `Popover` exposes `Target`, `AttachTriggerEvents`, `Placement`, `AnchorRect`, `IsOpen`, `Opened`, `Closed`, and the test seam `HwndFreeOpenForTest` (`Controls/Popover.cs:107-272, 646, 934`); `DropdownMenu()` has a parameterless constructor (`Controls/DropdownMenu.cs:22`) and `ItemsForTest` (`:19`).
- `new Tooltip { Target = control, Text = "…" }` attaches a tooltip (`Controls/ThemeSwitcher.cs:55`).
- `TextBox` offers `KeyInterceptor` for Up/Down/PageUp/PageDown/Left/Right/Backspace/Delete/F3 (`Controls/TextBox.cs:42-69`), `TextChanged` (`Action<string>`, `:558`), `Submitted` (`:561`), `Placeholder` (`:446`), and the seams `SimulateTypedTextForTest`, `RaiseSubmittedForTest` (`:404, :569`). unverified — Task 14 verifies that `SimulateTypedTextForTest` raises `TextChanged`, and falls back to setting `Text` if it does not.
- `InputRouter(Window)`, `SetFocus(Control?, bool focusVisible = false)`, `FocusedControl`, `PushFocusScope(Control, Control?)`, `PopFocusScope(Control)`, `HandleKeyDown(int)` (`Core/InputRouter.cs:53, 59, 445, 639, 685, 897`); `Window.SetInputRouterForTest` (`Controls/Window.cs:2226`); `Window.InputRouter` (`:942`).
- `Window`'s `WM_KEYDOWN` preview block, `WM_SYSKEYDOWN`, `WM_SYSKEYUP`, `WM_KEYUP` branches are at `Controls/Window.cs:1380-1477`; `WM_ACTIVATE` at `:1298`.
- `KeyChord(int KeyCode, bool Ctrl, bool Shift, bool Alt)` with `Format()` (`Controls/KeyChord.cs`); `KeySequence(KeyChord First, KeyChord? Second)` with a one-chord constructor and `Format()` joining with `", "` (`Controls/CodeEditorKeymap.cs:6-16`).
- `InputState.KeyDownOverrideForTest` (`Core/InputState.cs:22`) feeds `InputState.IsKeyDown`.
- `VirtualKeys` constants: `Back, Tab, Return, Alt, Escape, Space, Prior, Next, End, Home, Left, Up, Right, Down, Delete, Apps, F10, AltDown` (`Core/VirtualKeys.cs:11-42`).
- `IconPainter.Stroke(ctx, kind, x, y, size, color, strokeWidth, rotationDeg)` (`Controls/IconPainter.cs:44`); the icon kinds used here exist (`Controls/IconKind.cs`, checked 2026-10-17).
- `RecordingDrawingContext` records `Rects` (`Op`, `X`, `Y`, `W`, `H`, `Color`, …) with op names equal to the method names, e.g. `"FillRoundedRect"`, and `Texts` (`Text`, `FontFamily`, `FontSize`, `FontStyle`, `Color`, …) (`tests/Darkraise.Win32UI.Tests/RecordingDrawingContext.cs:12-121, 270`).
- `ComponentDemos.Page(title, description, params Control[])` and `Section(heading, code, params Control[])` (`samples/Darkraise.Win32UIDemo/ComponentDemos.cs:67, 143`); each `*Demos.Entries()` yields `new Entry(name, IconKind, () => Page(...))`.
- FilterChip shows a count in Filter and Choice modes; the spec's mode table lists the count only under Filter, but `selection.md`'s anatomy offers the trailing count segment generally and the modder's single-select type chips carry counts. Removable and Dropdown keep their trailing slot for the × and the chevron.
- FilterChip's removal fades over 150 ms without the 0.9 scale: `Control` has no render-scale transform to drive. Task 16 records this departure in `selection.md`.
- EmptyState fades in once, on its first arrange in a live window; it has no hook to detect a later hide and show. Task 15 states this in `feedback.md`.
- `FilterChipGroup.Chips` is read-only, with `AddChip`/`RemoveChip` doing the mutation: a mutable `IList<FilterChip>` would have to mirror the panel's children through a custom list, which nothing needs. This refines the spec's `IList<FilterChip> Chips` signature.
- plan-lint warns that the Execution line is subagent while only 2 of 27 tasks are heavy; this repository's standing rule executes plans subagent-driven (CLAUDE.md, "Plans are executed subagent-driven"), which outranks the majority rule.
- The `codex` executor is not usable on this machine (`codex-gate usable=false reason=plugin-not-enabled`, 2026-10-17), so no task carries an Executor line.
- The spec chose parallel execution; the plan runs sequentially because the tool scripts' cleanup is not scoped to a worktree (`tools/lib.sh:18-28`, read 2026-10-18; plan review round 1). Scoping `kill_spawned_since` to the worktree path and skipping the build-server shutdown would make waves possible again; that is a tools change outside this spec.
- The router calls `target.OnMouseUp(...)` and then `armed.OnClick()` for a click (`Core/InputRouter.cs:372-375`), which Task 4's remove-glyph handling relies on.
- `Popover.Opened` and `Closed` fire under `HwndFreeOpenForTest` (`Controls/Popover.cs:646-651`, and `LogicalClose` fires `Closed`, `:827-880`), which Task 11's latch test relies on.
- A `Window` that was never shown has no `FrameScheduler` (`Controls/Window.cs:682`), so every animation in these tests settles synchronously.
- `Window.MainWindow` is set by the first window constructed (`MainWindow ??= this`); the demo pages reach their window through it, as `ImageEditorDemos.cs:372` does.
- A window with no `Layout` gives every child its full client area (`Window.FillChildren`, `Controls/Window.cs:878-906`); the command palette overlay relies on it, and its `Open` documents that precondition.
- Demo pages that need a state a static capture cannot reach implement `ICaptureStates` (`samples/Darkraise.Win32UIDemo/ICaptureStates.cs`), and `tools/capture.sh --state <name>` captures it; this replaces driving the app by hand.
- Factories are one-line `View` methods returning the control, as `View.Kbd`, `View.Toggle` and `View.DropdownMenu` are (`Builder/View.cs:207, 330, 451`); no `*Builder` class is added. Object initializers already cover every property, and a builder per control would double the public surface. The spec's revision 3 records this in section 3.
- `DropdownMenu` has no public way to highlight its first row when opened from the keyboard (only `MenuPopup.HighlightFirstEnabled`, internal to menus); SplitButton opens its menu with no row highlighted and the menu's own Down key reaches the first row. Task 17 records this departure from spec section 4 in `actions.md`.
- `register set <file> <id> <state> [--assigned <path>] [--acceptance <text>] [--note <text>]` is the syntax this plan used to mark the rows planned (2026-10-18), and Task 27 uses it to close them.
- Review round 1 scored executability 13, coherence 13, coverage 13, assumptions 12, borderline with no Critical finding; every Important finding was fixed in the plan, so no second round ran. Deferred from that review: the spec's RangeSlider "ease then drag" test with a frame scheduler, SplitButton's "Esc returns focus to the chevron" test, and EmptyState's "stack is centred" test, which need a shown window or a frame scheduler; Slider's step-dot painting stays in `Slider` and is not moved into `SliderPainter`.

## Task index

1. Make View a partial class
2. FuzzyMatcher in core
3. EmptyState control
4. FilterChip control
5. Highlight multi-span painting
6. RangeSlider control
7. Enabled-change hook and Button pressed latch
8. Command palette session
9. Breadcrumb control
10. FilterChipGroup
11. SplitButton control
12. Shared slider painter
13. Breadcrumb collapse helper
14. Command palette overlay and controller
15. EmptyState factory, demo and design doc
16. FilterChip factory, demo and design doc
17. SplitButton factory, demo and design doc
18. RangeSlider factory, demo and design doc
19. Breadcrumb factory, demo and design doc
20. CommandPalette factory, demo and design doc
21. Kbd cap painter
22. Hotkey recorder
23. Router delivers keys to a yielding control
24. Window key paths yield to a recording control
25. HotkeyInput control
26. HotkeyInput factory, demo and design doc
27. Catalog, design index and registers

---

### Task 1: Make View a partial class

**Files:**
- Modify: `src/Darkraise.Win32UI/Builder/View.cs:10`

**Interfaces:**
- Consumes: none
- Produces: View partial (Contracts)

**Items:** 1, 2, 3, 4, 5, 6, 7

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 0 - spec 0 - coupling 2 - risk 0 = 2

- [ ] **Step 1: Change the declaration**

In `src/Darkraise.Win32UI/Builder/View.cs`, replace line 10:

```csharp
public static class View
```

with:

```csharp
public static partial class View
```

Change nothing else in the file.

- [ ] **Step 2: Build**

Run: `tools/build.sh src/Darkraise.Win32UI/Darkraise.Win32UI.csproj`
Expected: build succeeds with no errors and no warnings.

- [ ] **Step 3: Commit**

```bash
git add src/Darkraise.Win32UI/Builder/View.cs
git commit -m "refactor(builder): make View a partial class"
```

---

### Task 2: FuzzyMatcher in core

**Files:**
- Create: `src/Darkraise/Text/Matching/FuzzyMatcher.cs`
- Test: `tests/Darkraise.Tests/Text/FuzzyMatcherTests.cs`

**Interfaces:**
- Consumes: none
- Produces: FuzzyMatcher (Contracts)

**Items:** 3

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 0 = 3

- [ ] **Step 1: Write the failing tests**

Create `tests/Darkraise.Tests/Text/FuzzyMatcherTests.cs`:

```csharp
namespace Darkraise.Tests.Text;

using Darkraise.Text.Matching;

public class FuzzyMatcherTests
{
    [Fact]
    public void EmptyQueryMatchesWithZeroScoreAndNoSpans()
    {
        var match = FuzzyMatcher.Match("", "Save");

        Assert.NotNull(match);
        Assert.Equal(0, match.Score);
        Assert.Empty(match.Spans);
    }

    [Fact]
    public void UnmatchedCharacterReturnsNull()
    {
        Assert.Null(FuzzyMatcher.Match("xyz", "Save"));
        Assert.Null(FuzzyMatcher.Match("saves", "Save"));
    }

    [Fact]
    public void ExactBeatsPrefixBeatsBoundaryBeatsMidWord()
    {
        int exact = FuzzyMatcher.Match("save", "Save")!.Score;
        int prefix = FuzzyMatcher.Match("save", "Save As")!.Score;
        int boundary = FuzzyMatcher.Match("save", "Quick Save")!.Score;
        int midWord = FuzzyMatcher.Match("save", "Unsaved")!.Score;

        Assert.True(exact > prefix, $"{exact} > {prefix}");
        Assert.True(prefix > boundary, $"{prefix} > {boundary}");
        Assert.True(boundary > midWord, $"{boundary} > {midWord}");
    }

    [Fact]
    public void CamelCaseHumpsAreBoundaries()
    {
        var match = FuzzyMatcher.Match("gtd", "goToDefinition");

        Assert.NotNull(match);
        Assert.Equal([new MatchSpan(0, 1), new MatchSpan(2, 1), new MatchSpan(4, 1)], match.Spans);
    }

    [Fact]
    public void BestAlignmentBeatsTheGreedyOne()
    {
        var match = FuzzyMatcher.Match("ab", "axxxxxxxxx ab");

        Assert.NotNull(match);
        Assert.Equal([new MatchSpan(11, 2)], match.Spans);
    }

    [Fact]
    public void ConsecutiveCharactersMergeIntoOneSpan()
    {
        var match = FuzzyMatcher.Match("save", "Quick Save");

        Assert.NotNull(match);
        Assert.Equal([new MatchSpan(6, 4)], match.Spans);
    }

    [Fact]
    public void MatchingIgnoresCase()
    {
        Assert.NotNull(FuzzyMatcher.Match("SAVE", "save"));
    }

    [Fact]
    public void SameInputsGiveTheSameResult()
    {
        var first = FuzzyMatcher.Match("ofl", "Open folder listing")!;
        var second = FuzzyMatcher.Match("ofl", "Open folder listing")!;

        Assert.Equal(first.Score, second.Score);
        Assert.Equal(first.Spans, second.Spans);
    }

    [Fact]
    public void NullArgumentsThrow()
    {
        Assert.Throws<ArgumentNullException>(() => FuzzyMatcher.Match(null!, "a"));
        Assert.Throws<ArgumentNullException>(() => FuzzyMatcher.Match("a", null!));
    }
}
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `tools/test.sh --project core FuzzyMatcherTests --exclude-trait Category=Corpus --timeout 600`
Expected: the build fails with "The type or namespace name 'Matching' does not exist".

- [ ] **Step 3: Write the implementation**

Create `src/Darkraise/Text/Matching/FuzzyMatcher.cs`:

```csharp
namespace Darkraise.Text.Matching;

/// <summary>A run of matched characters in a candidate string.</summary>
public readonly record struct MatchSpan(int Start, int Length);

/// <summary>A successful fuzzy match. Higher scores rank first; spans are merged and ordered.</summary>
public sealed record FuzzyMatch(int Score, IReadOnlyList<MatchSpan> Spans);

/// <summary>
/// Case-insensitive subsequence matching for command and file pickers. Every query character must
/// appear in order in the candidate; the score prefers exact matches, then prefixes, then matches that
/// start words, then consecutive runs, and penalises gaps and a late first match. The alignment with
/// the highest score wins, not the first greedy one.
/// </summary>
public static class FuzzyMatcher
{
    private const int CharScore = 16;
    private const int StartBonus = 30;
    private const int BoundaryBonus = 24;
    private const int ConsecutiveBonus = 20;
    private const int MaxLeadingPenalty = 10;
    private const int PrefixBonus = 500;
    private const int ExactBonus = 1000;
    private const int Unreachable = int.MinValue / 4;
    private const string Separators = " -_:/.";

    /// <summary>Matches <paramref name="query"/> against <paramref name="candidate"/>, or returns null.</summary>
    public static FuzzyMatch? Match(string query, string candidate)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(candidate);

        int m = query.Length;
        int n = candidate.Length;
        if (m == 0)
            return new FuzzyMatch(0, []);
        if (m > n)
            return null;

        var score = new int[m * n];
        var from = new int[m * n];
        for (int i = 0; i < m; i++)
        {
            char q = char.ToLowerInvariant(query[i]);
            int runBest = Unreachable;
            int runArg = -1;
            for (int j = 0; j < n; j++)
            {
                int cell = i * n + j;
                score[cell] = Unreachable;
                from[cell] = -1;

                if (i > 0 && j >= 2)
                {
                    int k = j - 2;
                    int previous = score[(i - 1) * n + k];
                    if (previous > Unreachable && previous + k > runBest)
                    {
                        runBest = previous + k;
                        runArg = k;
                    }
                }

                if (char.ToLowerInvariant(candidate[j]) != q)
                    continue;

                int own = CharScore + (j == 0 ? StartBonus : IsBoundary(candidate, j) ? BoundaryBonus : 0);
                if (i == 0)
                {
                    score[cell] = own - Math.Min(j, MaxLeadingPenalty);
                    continue;
                }

                int best = Unreachable;
                int arg = -1;
                int diagonal = j >= 1 ? score[(i - 1) * n + j - 1] : Unreachable;
                if (diagonal > Unreachable)
                {
                    best = diagonal + ConsecutiveBonus;
                    arg = j - 1;
                }
                if (runArg >= 0)
                {
                    int gapped = runBest - j + 1;
                    if (gapped > best)
                    {
                        best = gapped;
                        arg = runArg;
                    }
                }
                if (arg < 0)
                    continue;
                score[cell] = best + own;
                from[cell] = arg;
            }
        }

        int end = -1;
        int top = Unreachable;
        for (int j = 0; j < n; j++)
        {
            int s = score[(m - 1) * n + j];
            if (s > top)
            {
                top = s;
                end = j;
            }
        }
        if (end < 0)
            return null;

        var positions = new int[m];
        int position = end;
        for (int i = m - 1; i >= 0; i--)
        {
            positions[i] = position;
            position = from[i * n + position];
        }

        var spans = new List<MatchSpan>();
        int start = positions[0];
        int length = 1;
        for (int i = 1; i < m; i++)
        {
            if (positions[i] == positions[i - 1] + 1)
            {
                length++;
                continue;
            }
            spans.Add(new MatchSpan(start, length));
            start = positions[i];
            length = 1;
        }
        spans.Add(new MatchSpan(start, length));

        bool prefix = candidate.StartsWith(query, StringComparison.OrdinalIgnoreCase);
        int total = top + (prefix ? PrefixBonus : 0) + (prefix && n == m ? ExactBonus : 0);
        return new FuzzyMatch(total, spans);
    }

    private static bool IsBoundary(string text, int index)
    {
        char previous = text[index - 1];
        char current = text[index];
        return Separators.Contains(previous)
            || (char.IsLower(previous) && char.IsUpper(current))
            || (!char.IsLetterOrDigit(previous) && char.IsLetterOrDigit(current));
    }
}
```

- [ ] **Step 4: Run the tests to verify they pass**

Run: `tools/test.sh --project core FuzzyMatcherTests --exclude-trait Category=Corpus --timeout 600`
Expected: 9 passed, 0 failed.

- [ ] **Step 5: Check warnings and format**

Run: `csharpier format src/Darkraise/Text/Matching/FuzzyMatcher.cs tests/Darkraise.Tests/Text/FuzzyMatcherTests.cs && tools/warnings.sh core src/Darkraise/Text/Matching`
Expected: csharpier reports the files; warnings.sh prints no warning.

- [ ] **Step 6: Commit**

```bash
git add src/Darkraise/Text/Matching/FuzzyMatcher.cs tests/Darkraise.Tests/Text/FuzzyMatcherTests.cs
git commit -m "feat(text): add FuzzyMatcher for command pickers"
```

---

### Task 3: EmptyState control

**Files:**
- Create: `src/Darkraise.Win32UI/Controls/EmptyState.cs`
- Test: `tests/Darkraise.Win32UI.Tests/EmptyStateTests.cs`

**Interfaces:**
- Consumes: none
- Produces: EmptyState (Contracts)

**Items:** 4

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 1 - coupling 0 - risk 0 = 2

- [ ] **Step 1: Write the failing tests**

Create `tests/Darkraise.Win32UI.Tests/EmptyStateTests.cs`:

```csharp
namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class EmptyStateTests
{
    public EmptyStateTests() => ThemeManager.Initialize();

    [Fact]
    public void OptionalPartsAreHiddenUntilSet()
    {
        var empty = new EmptyState { Text = "No files yet" };

        Assert.False(empty.IconForTest.Visible);
        Assert.False(empty.HintForTest.Visible);
        Assert.False(empty.ActionForTest.Visible);
        Assert.Equal("No files yet", empty.TextForTest.Text);
    }

    [Fact]
    public void FunctionalIconIsSmallAndMuted()
    {
        var empty = new EmptyState { Icon = IconKind.Inbox };

        Assert.True(empty.IconForTest.Visible);
        Assert.Equal(IconKind.Inbox, empty.IconForTest.Kind);
        Assert.Equal(20f, empty.IconForTest.IconSize);
        Assert.Equal(ThemeColor.Muted, empty.IconForTest.Color);
    }

    [Fact]
    public void IllustrativeIconIsLargeAndSubtle()
    {
        var empty = new EmptyState { Icon = IconKind.Inbox, Kind = EmptyStateKind.Illustrative };

        Assert.Equal(48f, empty.IconForTest.IconSize);
        Assert.Equal(ThemeColor.Subtle, empty.IconForTest.Color);
    }

    [Fact]
    public void TextAndHintUseTheirColoursAndCapWidth()
    {
        var empty = new EmptyState { Text = "No matches", Hint = "Try a shorter search" };

        Assert.Equal(ThemeColor.Muted, empty.TextForTest.TextColor);
        Assert.Equal(EmptyState.MaxContentWidth, empty.TextForTest.MaxWidth);
        Assert.True(empty.HintForTest.Visible);
        Assert.Equal(ThemeColor.Subtle, empty.HintForTest.TextColor);
        Assert.Equal(FontSize.Small, empty.HintForTest.FontSizeKind);
        Assert.Equal(EmptyState.MaxContentWidth, empty.HintForTest.MaxWidth);
    }

    [Fact]
    public void ActionTextShowsASecondaryButtonThatRaisesAction()
    {
        int raised = 0;
        var empty = new EmptyState { ActionText = "Add file" };
        empty.Action += () => raised++;

        Assert.True(empty.ActionForTest.Visible);
        Assert.Equal(ButtonVariant.Secondary, empty.ActionForTest.Variant);
        Assert.Equal("Add file", empty.ActionForTest.Text);
        empty.ActionForTest.PerformClick();
        Assert.Equal(1, raised);
    }

    [Fact]
    public void ClearingActionTextHidesTheButton()
    {
        var empty = new EmptyState { ActionText = "Add file" };

        empty.ActionText = null;

        Assert.False(empty.ActionForTest.Visible);
    }

    [Fact]
    public void OnlyTheActionTakesInput()
    {
        var empty = new EmptyState();

        Assert.False(empty.IconForTest.IsHitTestVisible);
        Assert.False(empty.TextForTest.IsHitTestVisible);
        Assert.False(empty.HintForTest.IsHitTestVisible);
        Assert.True(empty.ActionForTest.IsHitTestVisible);
    }

    [Fact]
    public void WithoutAWindowArrangeShowsAtOnce()
    {
        var empty = new EmptyState { Text = "x" };

        empty.ArrangeOverride(new Layout.Rectangle(0, 0, 400, 300));

        Assert.Equal(1f, empty.Opacity);
        Assert.False(empty.IsAnimatingForTest);
    }

    [Fact]
    public void FadeRunsFromZeroToOne()
    {
        var empty = new EmptyState { Text = "x" };

        empty.StartEnterForTest();
        Assert.Equal(0f, empty.Opacity);
        empty.TickForTest(90f);
        Assert.InRange(empty.Opacity, 0.01f, 0.99f);
        empty.TickForTest(200f);
        Assert.Equal(1f, empty.Opacity);
        Assert.False(empty.IsAnimatingForTest);
    }
}
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `tools/test.sh --project win32ui EmptyStateTests --timeout 600`
Expected: build fails with "The type or namespace name 'EmptyState' could not be found".

- [ ] **Step 3: Write the implementation**

Create `src/Darkraise.Win32UI/Controls/EmptyState.cs`:

```csharp
namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>Icon size and colour of an <see cref="EmptyState"/>.</summary>
public enum EmptyStateKind
{
    /// <summary>A 20px outline icon in ForegroundMuted, for panes and lists.</summary>
    Functional,

    /// <summary>A 48px icon in ForegroundSubtle, for whole-page empty states.</summary>
    Illustrative,
}

/// <summary>
/// The invitation shown when a list, grid or pane has nothing to show: an icon, one line of what
/// belongs here, an optional hint, and the action that puts it there, centred and at most 360px wide.
/// It fades in over 180ms the first time it is arranged in a live window.
/// </summary>
public sealed class EmptyState : Panel, IFrameTickable
{
    internal const int MaxContentWidth = 360;
    private const float FunctionalIconSize = 20f;
    private const float IllustrativeIconSize = 48f;

    private readonly Icon _icon = new() { IsHitTestVisible = false, Visible = false };
    private readonly Label _text = new()
    {
        IsHitTestVisible = false,
        TextColor = ThemeColor.Muted,
        Wrap = true,
        HAlign = 1,
        MaxWidth = MaxContentWidth,
    };
    private readonly Label _hint = new()
    {
        IsHitTestVisible = false,
        TextColor = ThemeColor.Subtle,
        FontSizeKind = FontSize.Small,
        Wrap = true,
        HAlign = 1,
        MaxWidth = MaxContentWidth,
        Visible = false,
    };
    private readonly Button _action = new() { Variant = ButtonVariant.Secondary, Visible = false };
    private EmptyStateKind _kind;
    private bool _entered;
    private bool _animating;
    private float _elapsedMs;

    public EmptyState()
    {
        Layout = new StackLayout(Orientation.Vertical, Tokens.SpacingSm)
        {
            Align = StackAlign.Center,
            Justify = StackJustify.Center,
        };
        _action.Margin = new Margin(0, Tokens.SpacingMd - Tokens.SpacingSm, 0, 0);
        _action.Click += () => Action?.Invoke();
        Add(_icon);
        Add(_text);
        Add(_hint);
        Add(_action);
        ApplyKind();
    }

    /// <summary>Raised when the action button is clicked.</summary>
    public event Action? Action;

    /// <summary>The icon above the line; null shows none.</summary>
    public IconKind? Icon
    {
        get => _icon.Visible ? _icon.Kind : null;
        set
        {
            if (value is { } kind)
                _icon.Kind = kind;
            _icon.Visible = value is not null;
        }
    }

    /// <summary>One line of what belongs here.</summary>
    public string Text
    {
        get => _text.Text;
        set => _text.Text = value ?? "";
    }

    /// <summary>An optional second, quieter line.</summary>
    public string? Hint
    {
        get => _hint.Visible ? _hint.Text : null;
        set
        {
            _hint.Text = value ?? "";
            _hint.Visible = !string.IsNullOrEmpty(value);
        }
    }

    /// <summary>The action button's label; the button shows only when this is set.</summary>
    public string? ActionText
    {
        get => _action.Visible ? _action.Text : null;
        set
        {
            _action.Text = value ?? "";
            _action.Visible = !string.IsNullOrEmpty(value);
        }
    }

    /// <summary>Functional (20px muted icon) or Illustrative (48px subtle icon).</summary>
    public EmptyStateKind Kind
    {
        get => _kind;
        set
        {
            if (_kind == value)
                return;
            _kind = value;
            ApplyKind();
        }
    }

    internal Icon IconForTest => _icon;
    internal Label TextForTest => _text;
    internal Label HintForTest => _hint;
    internal Button ActionForTest => _action;
    internal bool IsAnimatingForTest => _animating;

    internal void StartEnterForTest()
    {
        Opacity = 0f;
        _elapsedMs = 0f;
        _animating = true;
    }

    internal void TickForTest(float deltaMs) => Tick(deltaMs);

    public override void ArrangeOverride(Rectangle bounds)
    {
        base.ArrangeOverride(bounds);
        if (_entered)
            return;
        _entered = true;
        var scheduler = OwnerWindow?.FrameScheduler;
        if (scheduler is null || ThemeTokens.MotionOpenMs <= 0f)
        {
            Opacity = 1f;
            return;
        }
        StartEnterForTest();
        TickScheduler = scheduler;
        scheduler.RegisterContinuous(this);
    }

    void IFrameTickable.OnFrameTick(float deltaMs) => Tick(deltaMs);

    private void Tick(float deltaMs)
    {
        if (!_animating)
            return;
        _elapsedMs += deltaMs;
        float duration = ThemeTokens.MotionOpenMs;
        float raw = duration <= 0f ? 1f : MathF.Min(1f, _elapsedMs / duration);
        Opacity = Easing.Entrance(raw);
        if (raw < 1f)
            return;
        Opacity = 1f;
        _animating = false;
        TickScheduler?.UnregisterContinuous(this);
        TickScheduler = null;
    }

    private void ApplyKind()
    {
        bool illustrative = _kind == EmptyStateKind.Illustrative;
        _icon.IconSize = illustrative ? IllustrativeIconSize : FunctionalIconSize;
        _icon.Color = illustrative ? ThemeColor.Subtle : ThemeColor.Muted;
    }
}
```

`Tokens` is the protected static theme accessor on `Control`. If `Label.MaxWidth`, `Label.HAlign` or `Icon.IconSize` have different names than used here, read `Controls/Label.cs` and `Controls/Icon.cs` and use theirs; do not change those files.

- [ ] **Step 4: Run the tests to verify they pass**

Run: `tools/test.sh --project win32ui EmptyStateTests --timeout 600`
Expected: 9 passed, 0 failed.

- [ ] **Step 5: Check warnings and format**

Run: `csharpier format src/Darkraise.Win32UI/Controls/EmptyState.cs tests/Darkraise.Win32UI.Tests/EmptyStateTests.cs && tools/warnings.sh win32ui src/Darkraise.Win32UI/Controls/EmptyState.cs`
Expected: no warning printed.

- [ ] **Step 6: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/EmptyState.cs tests/Darkraise.Win32UI.Tests/EmptyStateTests.cs
git commit -m "feat(controls): add EmptyState"
```

---

### Task 4: FilterChip control

**Files:**
- Create: `src/Darkraise.Win32UI/Controls/FilterChip.cs`
- Test: `tests/Darkraise.Win32UI.Tests/FilterChipTests.cs`

**Interfaces:**
- Consumes: none
- Produces: FilterChip (Contracts)

**Items:** 7

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 2 - coupling 0 - risk 0 = 3

Read first: `docs/win32ui/design/selection.md` lines 539-641 (the FilterChip spec), `src/Darkraise.Win32UI/Controls/TagChip.cs:60-220` (the motion pattern this chip copies) and `:278-350` (box style and glyph painting), and `src/Darkraise.Win32UI/Controls/Button.cs:284-318` (focus ring in `ComputeBoxStyle`).

- [ ] **Step 1: Write the failing tests**

Create `tests/Darkraise.Win32UI.Tests/FilterChipTests.cs`:

```csharp
namespace Darkraise.Win32UI.Tests;

using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class FilterChipTests
{
    public FilterChipTests() => ThemeManager.Initialize();

    private static RecordingDrawingContext Paint(FilterChip chip)
    {
        var size = chip.Measure(new Layout.Size(400, 100));
        chip.ArrangeOverride(new Layout.Rectangle(0, 0, size.Width, size.Height));
        var ctx = new RecordingDrawingContext();
        chip.PaintContentForTest(ctx);
        return ctx;
    }

    [Fact]
    public void RestIsTransparentWithABorder()
    {
        var chip = new FilterChip { Text = "Images" };

        Assert.Equal(Graphics.Color.Transparent, chip.CurrentBoxStyle.Background);
        Assert.Equal(ThemeManager.Current.Border, chip.CurrentBoxStyle.BorderColor);
    }

    [Fact]
    public void SelectedPaintsTheSelectionFillAndAPrimaryBorder()
    {
        var chip = new FilterChip { Text = "Images", IsSelected = true };

        Assert.Equal(ThemeManager.Current.Primary.Base, chip.CurrentBoxStyle.BorderColor);
        var ctx = Paint(chip);
        Assert.Contains(ctx.Rects, r => r.Op == "FillRoundedRect" && r.Color == ThemeManager.Current.SelectionFill);
    }

    [Fact]
    public void HoveredSelectedKeepsTheSelectionAlphaOverTheHoverStep()
    {
        var chip = new FilterChip { Text = "Images", IsSelected = true };
        chip.IsHovered = true;
        chip.OnMouseEnter();

        Assert.Equal(ThemeManager.Current.HoverStepFor(chip.HostSurface), chip.CurrentBoxStyle.Background);
        var ctx = Paint(chip);
        var selection = ctx.Rects.Single(r => r.Op == "FillRoundedRect" && r.Color == ThemeManager.Current.SelectionFill);
        Assert.Equal(36, selection.Color.A);
    }

    [Fact]
    public void FilterClickTogglesAndRaisesEvents()
    {
        int selected = 0;
        int clicked = 0;
        var chip = new FilterChip { Text = "Images" };
        chip.SelectedChanged += () => selected++;
        chip.Click += () => clicked++;

        chip.ActivateForTest();
        Assert.True(chip.IsSelected);
        chip.ActivateForTest();
        Assert.False(chip.IsSelected);
        Assert.Equal(2, selected);
        Assert.Equal(2, clicked);
    }

    [Fact]
    public void ChoiceClickSelectsButNeverDeselects()
    {
        var chip = new FilterChip { Text = "All", Mode = FilterChipMode.Choice };

        chip.ActivateForTest();
        chip.ActivateForTest();

        Assert.True(chip.IsSelected);
    }

    [Fact]
    public void AssistNeverStaysSelected()
    {
        int clicked = 0;
        var chip = new FilterChip { Text = "Add filter", Mode = FilterChipMode.Assist };
        chip.Click += () => clicked++;

        chip.ActivateForTest();
        chip.IsSelected = true;

        Assert.False(chip.IsSelected);
        Assert.Equal(1, clicked);
    }

    [Fact]
    public void RemoveGlyphClickRaisesRemoveWithoutToggling()
    {
        int removed = 0;
        var chip = new FilterChip { Text = "Owner: Alice", Mode = FilterChipMode.Removable };
        chip.RemoveRequested += () => removed++;
        Paint(chip);
        var glyph = chip.RemoveGlyphRectForTest;
        int x = (int)(glyph.X + glyph.Width / 2);
        int y = (int)(glyph.Y + glyph.Height / 2);

        chip.OnMouseDown(MouseButton.Left, x, y);
        chip.OnMouseUp(MouseButton.Left, x, y);
        chip.OnClick();

        Assert.Equal(1, removed);
        Assert.False(chip.IsSelected);
    }

    [Theory]
    [InlineData(VirtualKeys.Delete)]
    [InlineData(VirtualKeys.Back)]
    public void DeleteAndBackspaceRemoveARemovableChip(int key)
    {
        int removed = 0;
        var chip = new FilterChip { Text = "Owner: Alice", Mode = FilterChipMode.Removable };
        chip.RemoveRequested += () => removed++;

        Assert.True(chip.OnKeyDown(key));
        Assert.Equal(1, removed);
    }

    [Theory]
    [InlineData(VirtualKeys.Return)]
    [InlineData(VirtualKeys.AltDown)]
    public void DropdownKeysOpenTheMenu(int key)
    {
        var menu = new DropdownMenu { HwndFreeOpenForTest = true };
        var chip = new FilterChip { Text = "Owner", Mode = FilterChipMode.Dropdown, Menu = menu };

        chip.OnKeyDown(key);

        Assert.True(menu.IsOpen);
        Assert.Same(chip, menu.Target);
    }

    [Fact]
    public void DropdownWithoutAMenuRaisesClick()
    {
        int clicked = 0;
        var chip = new FilterChip { Text = "Owner", Mode = FilterChipMode.Dropdown };
        chip.Click += () => clicked++;

        chip.ActivateForTest();

        Assert.Equal(1, clicked);
    }

    [Fact]
    public void DropdownWithAMenuOpensItWithoutRaisingClick()
    {
        int clicked = 0;
        var menu = new DropdownMenu { HwndFreeOpenForTest = true };
        var chip = new FilterChip { Text = "Owner", Mode = FilterChipMode.Dropdown, Menu = menu };
        chip.Click += () => clicked++;

        chip.ActivateForTest();

        Assert.True(menu.IsOpen);
        Assert.Equal(0, clicked);
    }

    [Fact]
    public void CheckWidthIsReservedAtRest()
    {
        var chip = new FilterChip { Text = "Images" };
        int rest = chip.Measure(new Layout.Size(400, 100)).Width;

        chip.IsSelected = true;

        Assert.Equal(rest, chip.Measure(new Layout.Size(400, 100)).Width);
    }

    [Fact]
    public void SelectedFilterChipPaintsACheck()
    {
        var chip = new FilterChip { Text = "Images", IsSelected = true };

        Paint(chip);

        Assert.True(chip.PaintedCheckForTest);
    }

    [Fact]
    public void DenseIsShorterAndNarrower()
    {
        var regular = new FilterChip { Text = "Images" }.Measure(new Layout.Size(400, 100));
        var dense = new FilterChip { Text = "Images", Dense = true }.Measure(new Layout.Size(400, 100));

        Assert.Equal(ThemeManager.Current.Cell, regular.Height);
        Assert.Equal(ThemeManager.Current.CellSm, dense.Height);
        Assert.True(dense.Width < regular.Width);
    }

    [Fact]
    public void CountWidensTheChip()
    {
        int without = new FilterChip { Text = "Images" }.Measure(new Layout.Size(400, 100)).Width;
        int with = new FilterChip { Text = "Images", Count = 12 }.Measure(new Layout.Size(400, 100)).Width;

        Assert.True(with > without);
    }

    [Fact]
    public void DisabledIgnoresActivation()
    {
        var chip = new FilterChip { Text = "Images", Enabled = false };

        chip.ActivateForTest();

        Assert.False(chip.IsSelected);
    }
}
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `tools/test.sh --project win32ui FilterChipTests --timeout 600`
Expected: build fails with "The type or namespace name 'FilterChip' could not be found".

- [ ] **Step 3: Write the implementation**

Create `src/Darkraise.Win32UI/Controls/FilterChip.cs` with this public surface and these members, then fill the bodies as described:

```csharp
namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>How a <see cref="FilterChip"/> responds to a click.</summary>
public enum FilterChipMode { Filter, Removable, Assist, Choice, Dropdown }

/// <summary>
/// A standalone pill that toggles, removes or opens a filter facet in a filter bar. Selection uses the
/// 14% selection fill, a Primary border and a leading check, so it is never shown by colour alone.
/// </summary>
public sealed class FilterChip : Control, IFrameTickable
{
    private const float GlyphSize = 16f;

    public FilterChip()
    {
        Focusable = true;
        UsesBoxModel = true;
    }

    public string Text { get; set; }              // RequestHostLayout(); Invalidate();
    public IconKind? Icon { get; set; }           // RequestHostLayout(); Invalidate();
    public FilterChipMode Mode { get; set; }      // clears IsSelected when Assist or Dropdown; RequestHostLayout(); InvalidateBoxStyle(animate: false);
    public bool IsSelected { get; set; }          // see below
    public int? Count { get; set; }               // RequestHostLayout(); Invalidate();
    public bool IsBusy { get; set; }              // starts/stops the spinner rotation; Invalidate();
    public bool Dense { get; set; }               // RequestHostLayout(); Invalidate();
    public DropdownMenu? Menu { get; set; }       // see below
    public event Action? SelectedChanged;
    public event Action? RemoveRequested;

    protected override bool ActivatesOnEnter => true;
    protected override bool ActivatesOnSpace => true;

    internal Rectangle RemoveGlyphRectForTest { get; private set; }
    internal bool PaintedCheckForTest { get; private set; }
    internal void ActivateForTest() => Activate();
    internal void PaintContentForTest(IDrawingContext ctx) => OnPaintContent(ctx, new Rectangle(0, 0, Width, Height));
    internal void BeginEnter();                   // 90ms fade-in (MotionMicroMs), TagChip.BeginEnter pattern
    internal void BeginExit(Action onSettled);    // 150ms fade-out (MotionStateMs), TagChip.BeginExit pattern; onSettled at the end
}
```

Behaviour to implement:

1. **`IsSelected` setter:** when `Mode` is `Assist` or `Dropdown`, ignore `true` (keep false). Otherwise, on change set the field, `InvalidateBoxStyle(animate: false)`, `Invalidate()`, start the 150 ms check crossfade (field `_checkProgress` animated 0→1 or 1→0 with `ThemeTokens.MotionStateMs`, snapping when no scheduler), and raise `SelectedChanged`.
2. **`Menu` setter:** store it; when non-null set `Target = this`, `AttachTriggerEvents = false`, `Placement = PopoverPlacement.BottomStart`.
3. **`Activate()`** (private): return when `!Enabled`. Then by mode: `Filter`, `Removable` → `IsSelected = !IsSelected`, then raise `Click`; `Choice` → `IsSelected = true`, then raise `Click`; `Assist` → raise `Click`; `Dropdown` → when `Menu` is non-null set `Menu.IsOpen = true` and raise nothing, otherwise raise `Click`. Raise `Click` by calling `base.OnClick()`.
4. **`OnClick` override:** the router calls `OnMouseUp` and then `OnClick` for one click. When `_pressOnRemove` is set, clear it and return without activating (the glyph's mouse-up already raised `RemoveRequested`); otherwise call `Activate()`, so the mouse click and the Space/Enter activation both route through it.
5. **`OnKeyDown(int keyCode)`:** `Delete` or `Back` on a `Removable` chip → raise `RemoveRequested`, return true. `VirtualKeys.AltDown` on a `Dropdown` chip → `Activate()`, return true. Otherwise `return base.OnKeyDown(keyCode)` (which handles Space and Enter through `ActivatesOnSpace`/`ActivatesOnEnter`). If the test `DropdownKeysOpenTheMenu(Return)` fails because the base does not activate on Enter for this test path, handle `VirtualKeys.Return` explicitly the same way as AltDown.
6. **Mouse:** `OnMouseDown(Left, x, y)` sets `_pressOnRemove = Mode == Removable && RemoveGlyphRect.Contains(x, y)` (every press overwrites it); `OnMouseUp(Left, x, y)` on a press that began on the glyph and ends on it raises `RemoveRequested`, leaving `_pressOnRemove` set for `OnClick` to clear. Call the base implementations too. Track `_removeHovered` in `OnMouseMove` to paint the glyph's `Surface3` circular hover fill.
7. **Geometry** (one method `Geometry()` used by measure, paint and hit-testing):
   - height = `Dense ? Tokens.CellSm : Tokens.Cell`; horizontal padding `Tokens.SpacingSm`; gap between slots `Tokens.SpacingXs`.
   - leading slot (16px + gap) exists when not `Dense` and either `Icon` is set or `Mode` is `Filter`, `Removable` or `Choice` (reserved for the check even when unselected);
   - label width = `ThemeRenderer.MeasureText(Text, Tokens.FontSizeMd).Width`;
   - trailing: `Removable` → 16px × glyph (+ gap); `Dropdown` → 16px chevron (+ gap); `Filter` or `Choice` with `Count` → gap + count text width (`ThemeRenderer.MeasureText(Count.Value.ToString(CultureInfo.CurrentCulture), Tokens.FontSizeMd)`; paint the count with the same culture).
   - `MeasureOverride` returns the summed width (rounded up) and the height, honouring `HasExplicitWidth`/`HasExplicitHeight`.
8. **`ComputeBoxStyle`:** `Background` = `Tokens.PressStepFor(HostSurface)` when pressed, `Tokens.HoverStepFor(HostSurface)` when hovered, otherwise `Color.Transparent`; `BorderColor` = `Tokens.BorderSubtle` when `!Enabled`, `Tokens.Primary.Base` when selected, `Tokens.BorderHover` when hovered, otherwise `Tokens.Border`; `BorderWidth = 1f`; `Radius = new CornerRadius(ThemeTokens.RadiusPill)`; focus ring exactly as `Button.ComputeBoxStyle` sets it.
9. **`OnPaintContent`:** when selected, first `ctx.FillRoundedRect(1, 1, Width - 2, Height - 2, (Height - 2) / 2f, Tokens.SelectionFill)` (inside the 1px border, over the hover step). Leading slot: when `IsBusy` stroke `IconKind.LoaderCircle` rotated by `_spinDegrees`; else when selected in Filter/Removable/Choice stroke `IconKind.Check` in `Tokens.Foreground` with alpha `_checkProgress` (set `PaintedCheckForTest = true`); else when `Icon` is set stroke it in `Tokens.ForegroundMuted`. Label: `ThemeRenderer.DrawText(ctx, Text, Tokens.Foreground, …, Tokens.FontSizeMd, hAlign: 0, vAlign: 1)`. Trailing: count text in `Tokens.ForegroundMuted`; × glyph (`IconKind.X`, `Tokens.ForegroundMuted`, with a `Tokens.Surface3` circle under it when `_removeHovered`), storing its rect in `RemoveGlyphRect` (and `RemoveGlyphRectForTest`); chevron (`IconKind.ChevronDown`, `Tokens.ForegroundMuted`). Use `IconPainter.Stroke` for every glyph. Disabled dimming is applied by the renderer; do not dim again.
10. **Ticking:** one `IFrameTickable.OnFrameTick` drives the check crossfade, the enter/exit fades and, while `IsBusy`, `_spinDegrees += deltaMs * 0.36f` (one turn per second). Unregister when nothing is animating and the chip is not busy.

- [ ] **Step 4: Run the tests to verify they pass**

Run: `tools/test.sh --project win32ui FilterChipTests --timeout 600`
Expected: 18 passed, 0 failed.

- [ ] **Step 5: Check warnings and format**

Run: `csharpier format src/Darkraise.Win32UI/Controls/FilterChip.cs tests/Darkraise.Win32UI.Tests/FilterChipTests.cs && tools/warnings.sh win32ui src/Darkraise.Win32UI/Controls/FilterChip.cs`
Expected: no warning printed.

- [ ] **Step 6: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/FilterChip.cs tests/Darkraise.Win32UI.Tests/FilterChipTests.cs
git commit -m "feat(controls): add FilterChip"
```

---
### Task 5: Highlight multi-span painting

**Files:**
- Create: `src/Darkraise.Win32UI/Controls/HighlightPainter.cs`
- Modify: `src/Darkraise.Win32UI/Controls/Highlight.cs:13-110`
- Test: `tests/Darkraise.Win32UI.Tests/HighlightRangesTests.cs`

**Interfaces:**
- Consumes: FuzzyMatcher (`MatchSpan`)
- Produces: HighlightPainter (Contracts)

**Items:** 3

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 1 = 3

- [ ] **Step 1: Write the failing tests**

Create `tests/Darkraise.Win32UI.Tests/HighlightRangesTests.cs`:

```csharp
namespace Darkraise.Win32UI.Tests;

using System.Linq;
using Darkraise.Text.Matching;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class HighlightRangesTests
{
    public HighlightRangesTests() => ThemeManager.Initialize();

    private static RecordingDrawingContext Paint(Highlight highlight)
    {
        var ctx = new RecordingDrawingContext();
        highlight.OnPaintContent(ctx, new Rectangle(0, 0, 400, 24));
        return ctx;
    }

    [Fact]
    public void EachRangeGetsItsOwnPillAndAccentRun()
    {
        var highlight = new Highlight
        {
            Text = "goToDefinition",
            Ranges = [new MatchSpan(0, 1), new MatchSpan(2, 1), new MatchSpan(4, 1)],
        };

        var ctx = Paint(highlight);

        Assert.Equal(["g", "o", "T", "o", "D", "efinition"], ctx.Texts.Select(t => t.Text));
        var accent = ThemeManager.Current.Primary.Base;
        Assert.Equal(["g", "T", "D"], ctx.Texts.Where(t => t.Color == accent).Select(t => t.Text));
        Assert.Equal(3, ctx.Rects.Count(r => r.Op == "FillRoundedRect" && r.Color == ThemeManager.Current.HighlightFill));
    }

    [Fact]
    public void RangesOverrideQuery()
    {
        var highlight = new Highlight { Text = "Save As", Query = "As", Ranges = [new MatchSpan(0, 1)] };

        var ctx = Paint(highlight);

        Assert.Equal(["S", "ave As"], ctx.Texts.Select(t => t.Text));
    }

    [Fact]
    public void OutOfRangeSpansAreClamped()
    {
        var highlight = new Highlight { Text = "abc", Ranges = [new MatchSpan(1, 10)] };

        var ctx = Paint(highlight);

        Assert.Equal(["a", "bc"], ctx.Texts.Select(t => t.Text));
    }

    [Fact]
    public void QueryPathIsUnchanged()
    {
        var highlight = new Highlight { Text = "Quick Save", Query = "save" };

        var ctx = Paint(highlight);

        Assert.Equal(["Quick ", "Save"], ctx.Texts.Select(t => t.Text));
    }
}
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `tools/test.sh --project win32ui HighlightRangesTests --timeout 600`
Expected: build fails with "'Highlight' does not contain a definition for 'Ranges'".

- [ ] **Step 3: Write the implementation**

Create `src/Darkraise.Win32UI/Controls/HighlightPainter.cs`:

```csharp
namespace Darkraise.Win32UI.Controls;

using Darkraise.Text.Matching;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Paints text with matched runs set apart by an accent colour on a HighlightFill pill. Each run is
/// drawn once, left to right, and measured with the drawing context that draws it: drawing the full
/// text and overlaying the match instead misaligns the two (an isolated substring measurement never
/// matches its advance inside the full-string layout), so the offset glyphs ghost and read as a
/// different font.
/// </summary>
internal static class HighlightPainter
{
    internal static void Paint(
        IDrawingContext ctx,
        string text,
        IReadOnlyList<MatchSpan> spans,
        Rectangle area,
        Color textColor,
        Color matchColor,
        float fontSize
    )
    {
        if (string.IsNullOrEmpty(text))
            return;

        float x = area.X;
        int cursor = 0;
        foreach (var span in spans)
        {
            int start = Math.Clamp(span.Start, cursor, text.Length);
            int stop = Math.Clamp(span.Start + span.Length, start, text.Length);
            if (start > cursor)
            {
                var plain = text[cursor..start];
                DrawRun(ctx, plain, textColor, x, area, fontSize);
                x += ThemeRenderer.MeasureText(ctx, plain, fontSize).Width;
            }
            if (stop > start)
            {
                var match = text[start..stop];
                var (matchW, matchH) = ThemeRenderer.MeasureText(ctx, match, fontSize);
                float midY = area.Y + (area.Height - matchH) / 2f;
                var tokens = ThemeManager.Current;
                ctx.FillRoundedRect(x - 2, midY, matchW + 4, matchH, tokens.RadiusSm, tokens.HighlightFill);
                DrawRun(ctx, match, matchColor, x, area, fontSize);
                x += matchW;
            }
            cursor = stop;
        }
        if (cursor < text.Length)
            DrawRun(ctx, text[cursor..], textColor, x, area, fontSize);
    }

    private static void DrawRun(IDrawingContext ctx, string run, Color color, float x, Rectangle area, float fontSize)
    {
        float w = area.X + area.Width - x;
        if (w <= 0)
            return;
        ctx.DrawText(
            run,
            ThemeManager.Current.FontFamily,
            fontSize,
            fontStyle: 0,
            color,
            x,
            area.Y,
            w,
            area.Height,
            hAlign: 0,
            vAlign: 1
        );
    }
}
```

In `src/Darkraise.Win32UI/Controls/Highlight.cs`:

1. Add `using Darkraise.Text.Matching;`.
2. Add below the `Query` property:

```csharp
    private IReadOnlyList<MatchSpan>? _ranges;

    /// <summary>
    /// Explicit matched runs, for fuzzy matches that are not one contiguous substring. When set it
    /// overrides <see cref="Query"/>.
    /// </summary>
    public IReadOnlyList<MatchSpan>? Ranges
    {
        get => _ranges;
        set
        {
            _ranges = value;
            Invalidate();
        }
    }
```

3. Replace the whole body of `OnPaintContent` and delete the private `DrawRun` method (its comment now lives on `HighlightPainter`):

```csharp
    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        if (string.IsNullOrEmpty(Text))
            return;

        IReadOnlyList<MatchSpan> spans = Ranges ?? QuerySpans();
        HighlightPainter.Paint(ctx, Text, spans, contentArea, Tokens.Foreground, Tokens.Primary.Base, Tokens.FontSizeMd);
    }

    private IReadOnlyList<MatchSpan> QuerySpans()
    {
        int idx = string.IsNullOrEmpty(Query) ? -1 : Text.IndexOf(Query, System.StringComparison.OrdinalIgnoreCase);
        return idx < 0 ? [] : [new MatchSpan(idx, Query.Length)];
    }
```

The old `DrawRun` used `Tokens.FontFamily`; `ThemeManager.Current.FontFamily` is the same instance (`Tokens` returns `ThemeManager.Current`).

- [ ] **Step 4: Run the new and the existing Highlight tests**

Run: `tools/test.sh --project win32ui HighlightRangesTests --timeout 600`, then `tools/test.sh --project win32ui HighlightTests --no-build --timeout 600`
Expected: 4 passed; every existing `HighlightTests` test passes unchanged.

- [ ] **Step 5: Check warnings and format**

Run: `csharpier format src/Darkraise.Win32UI/Controls/HighlightPainter.cs src/Darkraise.Win32UI/Controls/Highlight.cs tests/Darkraise.Win32UI.Tests/HighlightRangesTests.cs && tools/warnings.sh win32ui src/Darkraise.Win32UI/Controls/Highlight`
Expected: no warning printed.

- [ ] **Step 6: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/HighlightPainter.cs src/Darkraise.Win32UI/Controls/Highlight.cs tests/Darkraise.Win32UI.Tests/HighlightRangesTests.cs
git commit -m "feat(controls): highlight several match ranges"
```

---

### Task 6: RangeSlider control

**Files:**
- Create: `src/Darkraise.Win32UI/Controls/RangeSlider.cs`
- Modify: `src/Darkraise.Win32UI/Binding/BindingExtensions.cs` (one overload after `Bind(this Slider …)`, near line 97)
- Test: `tests/Darkraise.Win32UI.Tests/RangeSliderTests.cs`

**Interfaces:**
- Consumes: none
- Produces: RangeSlider, including its three private painting helpers (Contracts)

**Items:** 5

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 2 - coupling 0 - risk 0 = 3

Read first: `docs/win32ui/design/range-pickers.md` lines 112-205 (the RangeSlider spec) and `src/Darkraise.Win32UI/Controls/Slider.cs` lines 20-40 (constants), 215-300 (focus ring, thumb centre, tooltip constants), 486-560 (bubble and horizontal track), 686-705 (circle thumb), 763-800 (pointer capture) and 997-1060 (step dots). RangeSlider copies these behaviours; it does not edit `Slider.cs`.

- [ ] **Step 1: Write the failing tests**

Create `tests/Darkraise.Win32UI.Tests/RangeSliderTests.cs`:

```csharp
namespace Darkraise.Win32UI.Tests;

using System.ComponentModel;
using System.Runtime.CompilerServices;
using Darkraise.Win32UI.Binding;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class RangeSliderTests
{
    public RangeSliderTests() => ThemeManager.Initialize();

    private static RangeSlider Arranged(double low = 20, double high = 80, double minGap = 0)
    {
        var slider = new RangeSlider { Min = 0, Max = 100, Step = 1, Low = low, High = high, MinGap = minGap };
        slider.ArrangeOverride(new Rectangle(0, 0, 216, 32));
        return slider;
    }

    [Fact]
    public void DefaultsSpanTheWholeRange()
    {
        var slider = new RangeSlider();

        Assert.Equal(0, slider.Low);
        Assert.Equal(100, slider.High);
    }

    [Fact]
    public void SettingLowAboveHighClampsLowAndNeverPushesHigh()
    {
        var slider = Arranged(minGap: 10);

        slider.Low = 95;

        Assert.Equal(70, slider.Low);
        Assert.Equal(80, slider.High);
    }

    [Fact]
    public void SettingHighBelowLowClampsHigh()
    {
        var slider = Arranged();

        slider.High = 5;

        Assert.Equal(20, slider.High);
        Assert.Equal(20, slider.Low);
    }

    [Fact]
    public void ValuesSnapToStep()
    {
        var slider = new RangeSlider { Min = 0, Max = 100, Step = 5 };

        slider.Low = 12;

        Assert.Equal(10, slider.Low);
    }

    [Fact]
    public void ValueChangedFiresOnlyOnChange()
    {
        int changed = 0;
        var slider = Arranged();
        slider.ValueChanged += () => changed++;

        slider.Low = 30;
        slider.Low = 30;

        Assert.Equal(1, changed);
    }

    [Fact]
    public void PressNearTheHighThumbDragsTheHighThumb()
    {
        var slider = Arranged();
        int x = (int)slider.ThumbPositionForTest(high: true);

        slider.OnMouseDown(MouseButton.Left, x + 2, 16);
        slider.OnMouseMove(slider.PositionForValueForTest(90), 16);
        slider.OnMouseUp(MouseButton.Left, slider.PositionForValueForTest(90), 16);

        Assert.Equal(20, slider.Low);
        Assert.Equal(90, slider.High);
    }

    [Fact]
    public void TrackPressWithoutAWindowMovesTheNearerThumbAtOnce()
    {
        var slider = Arranged();

        slider.OnMouseDown(MouseButton.Left, slider.PositionForValueForTest(30), 16);

        Assert.Equal(30, slider.Low);
        Assert.Equal(80, slider.High);
    }

    [Fact]
    public void CoincidentThumbsPickByThePressSide()
    {
        var slider = Arranged(low: 50, high: 50);

        slider.OnMouseDown(MouseButton.Left, slider.PositionForValueForTest(60), 16);
        slider.OnMouseUp(MouseButton.Left, slider.PositionForValueForTest(60), 16);
        Assert.Equal(60, slider.High);
        Assert.Equal(50, slider.Low);

        slider.OnMouseDown(MouseButton.Left, slider.PositionForValueForTest(40), 16);
        slider.OnMouseUp(MouseButton.Left, slider.PositionForValueForTest(40), 16);
        Assert.Equal(40, slider.Low);
    }

    [Fact]
    public void DraggedThumbStopsAtItsNeighbourPlusMinGap()
    {
        var slider = Arranged(minGap: 10);
        int x = (int)slider.ThumbPositionForTest(high: false);

        slider.OnMouseDown(MouseButton.Left, x, 16);
        slider.OnMouseMove(slider.PositionForValueForTest(99), 16);

        Assert.Equal(70, slider.Low);
        Assert.Equal(80, slider.High);
    }

    [Fact]
    public void EscapeRestoresOnlyTheDraggedThumb()
    {
        int cancelled = 0;
        var slider = Arranged();
        slider.DragCancelled += () => cancelled++;
        int x = (int)slider.ThumbPositionForTest(high: false);

        slider.OnMouseDown(MouseButton.Left, x, 16);
        slider.OnMouseMove(slider.PositionForValueForTest(50), 16);
        Assert.True(slider.OnKeyDown(VirtualKeys.Escape));

        Assert.Equal(20, slider.Low);
        Assert.Equal(80, slider.High);
        Assert.Equal(1, cancelled);
    }

    [Fact]
    public void ArrowsMoveTheFocusedThumbByOneStep()
    {
        var slider = Arranged();

        slider.OnKeyDown(VirtualKeys.Right);
        slider.OnKeyDown(VirtualKeys.Up);
        slider.OnKeyDown(VirtualKeys.Left);

        Assert.Equal(21, slider.Low);
    }

    [Fact]
    public void PageKeysMoveTenSteps()
    {
        var slider = Arranged();

        slider.OnKeyDown(VirtualKeys.Prior);

        Assert.Equal(30, slider.Low);
    }

    [Fact]
    public void HomeAndEndStopAtEachThumbsOwnLimits()
    {
        var slider = Arranged(minGap: 5);

        slider.OnKeyDown(VirtualKeys.End);
        Assert.Equal(75, slider.Low);
        slider.OnKeyDown(VirtualKeys.Home);
        Assert.Equal(0, slider.Low);

        slider.OnKeyDown(VirtualKeys.Tab);
        slider.OnKeyDown(VirtualKeys.Home);
        Assert.Equal(5, slider.High);
        slider.OnKeyDown(VirtualKeys.End);
        Assert.Equal(100, slider.High);
    }

    [Fact]
    public void TabMovesFromTheLowThumbToTheHighThumbOnly()
    {
        var slider = Arranged();

        Assert.True(slider.WantsTabKey);
        Assert.False(slider.WantsShiftTabKey);
        slider.OnKeyDown(VirtualKeys.Tab);
        Assert.False(slider.WantsTabKey);
        Assert.True(slider.WantsShiftTabKey);
    }

    [Fact]
    public void TooltipsMergeWhenTheThumbsAreClose()
    {
        var near = Arranged(low: 48, high: 52);
        near.ShowValueTooltip = true;
        var far = Arranged(low: 10, high: 90);
        far.ShowValueTooltip = true;

        Assert.True(near.TooltipsMergedForTest);
        Assert.False(far.TooltipsMergedForTest);
    }

    [Fact]
    public void MergedTextJoinsTheEndsWithAnEnDash()
    {
        var slider = Arranged(low: 48, high: 52);

        Assert.Equal("48 – 52", slider.MergedTooltipTextForTest);
    }

    [Fact]
    public void VerticalPutsLowAtTheBottom()
    {
        var slider = new RangeSlider { Orientation = Orientation.Vertical, Low = 0, High = 100 };
        slider.ArrangeOverride(new Rectangle(0, 0, 32, 216));

        Assert.True(slider.ThumbPositionForTest(high: false) > slider.ThumbPositionForTest(high: true));
    }

    [Fact]
    public void DisabledIgnoresInput()
    {
        var slider = Arranged();
        slider.Enabled = false;

        slider.OnMouseDown(MouseButton.Left, slider.PositionForValueForTest(30), 16);
        slider.OnKeyDown(VirtualKeys.Right);

        Assert.Equal(20, slider.Low);
    }

    [Fact]
    public void BindKeepsBothEndsInSync()
    {
        var model = new RangeModel { Low = 10, High = 60 };
        var slider = new RangeSlider().Bind(model, m => m.Low, m => m.High);

        Assert.Equal(10, slider.Low);
        Assert.Equal(60, slider.High);
        slider.High = 70;
        Assert.Equal(70, model.High);
        model.Low = 15;
        Assert.Equal(15, slider.Low);
    }

    private sealed class RangeModel : INotifyPropertyChanged
    {
        private double _low;
        private double _high;

        public event PropertyChangedEventHandler? PropertyChanged;

        public double Low
        {
            get => _low;
            set => Set(ref _low, value);
        }

        public double High
        {
            get => _high;
            set => Set(ref _high, value);
        }

        private void Set(ref double field, double value, [CallerMemberName] string? name = null)
        {
            if (field == value)
                return;
            field = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }
    }
}
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `tools/test.sh --project win32ui RangeSliderTests --timeout 600`
Expected: build fails with "The type or namespace name 'RangeSlider' could not be found".

- [ ] **Step 3: Write the value model and input**

Create `src/Darkraise.Win32UI/Controls/RangeSlider.cs`. The value rules and input handling are complete below; geometry and painting are Step 4.

```csharp
namespace Darkraise.Win32UI.Controls;

using System.Globalization;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>Row height, thumb and rail size of a <see cref="RangeSlider"/>.</summary>
public enum RangeSliderSize { Sm, Md, Lg }

/// <summary>
/// A two-thumb slider selecting a low–high band on one track. A press grabs the nearer thumb; the
/// thumbs may meet but never cross; each thumb is its own tab stop.
/// </summary>
public sealed class RangeSlider : Control, IFrameTickable
{
    private enum Thumb { None, Low, High }

    private const int MinLength = 140;
    private const int MinLengthVertical = 96;

    private double _low;
    private double _high = 100;
    private double _min;
    private double _max = 100;
    private double _step = 1;
    private double _minGap;
    private Orientation _orientation = Orientation.Horizontal;
    private RangeSliderSize _size = RangeSliderSize.Md;
    private bool _showTicks;
    private bool _showValueTooltip;
    private string _valueFormat = "0";

    private Thumb _focus = Thumb.Low;
    private Thumb _active = Thumb.None;
    private Thumb _hover = Thumb.None;
    private double _preDrag;
    private Thumb _easeThumb = Thumb.None;
    private double _easeFrom;
    private double _easeTo;
    private float _easeMs;
    private float _mergeT;
    private bool _mergeTarget;

    public RangeSlider() => Focusable = true;

    /// <summary>Raised when <see cref="Low"/> or <see cref="High"/> changes.</summary>
    public event Action? ValueChanged;

    public event Action? DragCompleted;

    public event Action? DragCancelled;

    public double Low
    {
        get => _low;
        set => SetEnd(Thumb.Low, value);
    }

    public double High
    {
        get => _high;
        set => SetEnd(Thumb.High, value);
    }

    public double Min
    {
        get => _min;
        set
        {
            _min = value;
            Normalize();
        }
    }

    public double Max
    {
        get => _max;
        set
        {
            _max = value;
            Normalize();
        }
    }

    public double Step
    {
        get => _step;
        set
        {
            _step = Math.Max(0, value);
            Normalize();
        }
    }

    /// <summary>The least distance kept between the two ends; 0 lets the thumbs touch.</summary>
    public double MinGap
    {
        get => _minGap;
        set
        {
            _minGap = Math.Max(0, value);
            Normalize();
        }
    }

    public Orientation Orientation
    {
        get => _orientation;
        set
        {
            _orientation = value;
            RequestHostLayout();
            Invalidate();
        }
    }

    public RangeSliderSize Size
    {
        get => _size;
        set
        {
            _size = value;
            RequestHostLayout();
            Invalidate();
        }
    }

    public bool ShowTicks
    {
        get => _showTicks;
        set
        {
            _showTicks = value;
            Invalidate();
        }
    }

    public bool ShowValueTooltip
    {
        get => _showValueTooltip;
        set
        {
            _showValueTooltip = value;
            RequestHostLayout();
            Invalidate();
        }
    }

    /// <summary>The numeric format of the tooltips, as for <see cref="double.ToString(string)"/>.</summary>
    public string ValueFormat
    {
        get => _valueFormat;
        set
        {
            _valueFormat = value ?? "0";
            Invalidate();
        }
    }

    protected internal override bool WantsTabKey => _focus == Thumb.Low;

    protected internal override bool WantsShiftTabKey => _focus == Thumb.High;

    private double KeyStep => _step > 0 ? _step : (_max - _min) / 100;

    private double Snap(double value)
    {
        if (_step > 0)
            value = _min + Math.Round((value - _min) / _step) * _step;
        return Math.Clamp(value, _min, Math.Max(_min, _max));
    }

    private void SetEnd(Thumb thumb, double value)
    {
        double next =
            thumb == Thumb.Low
                ? Math.Clamp(Snap(value), _min, Math.Max(_min, _high - _minGap))
                : Math.Clamp(Snap(value), Math.Min(_max, _low + _minGap), _max);
        if (thumb == Thumb.Low)
        {
            if (_low == next)
                return;
            _low = next;
        }
        else
        {
            if (_high == next)
                return;
            _high = next;
        }
        Invalidate();
        ValueChanged?.Invoke();
    }

    private double GetEnd(Thumb thumb) => thumb == Thumb.Low ? _low : _high;

    private void Normalize()
    {
        double low = Math.Clamp(Snap(_low), _min, _max);
        double high = Math.Clamp(Snap(_high), _min, _max);
        if (high - low < _minGap)
        {
            high = Math.Min(_max, low + _minGap);
            low = Math.Max(_min, high - _minGap);
        }
        bool changed = low != _low || high != _high;
        _low = low;
        _high = high;
        Invalidate();
        if (changed)
            ValueChanged?.Invoke();
    }

    protected internal override void OnGotFocus()
    {
        _focus = InputState.IsKeyDown(0x10) ? Thumb.High : Thumb.Low;
        Invalidate();
        base.OnGotFocus();
    }

    protected internal override bool OnKeyDown(int keyCode)
    {
        if (!Enabled)
            return false;
        if (keyCode == VirtualKeys.Escape && _active != Thumb.None)
        {
            CancelDrag();
            return true;
        }

        bool shift = InputState.IsKeyDown(0x10);
        double value = GetEnd(_focus);
        double other = GetEnd(_focus == Thumb.Low ? Thumb.High : Thumb.Low);
        switch (keyCode)
        {
            case VirtualKeys.Tab:
                _focus = _focus == Thumb.Low ? Thumb.High : Thumb.Low;
                Invalidate();
                return true;
            case VirtualKeys.Left:
            case VirtualKeys.Down:
                SetEnd(_focus, value - KeyStep * (shift ? 10 : 1));
                return true;
            case VirtualKeys.Right:
            case VirtualKeys.Up:
                SetEnd(_focus, value + KeyStep * (shift ? 10 : 1));
                return true;
            case VirtualKeys.Prior:
                SetEnd(_focus, value + KeyStep * 10);
                return true;
            case VirtualKeys.Next:
                SetEnd(_focus, value - KeyStep * 10);
                return true;
            case VirtualKeys.Home:
                SetEnd(_focus, _focus == Thumb.Low ? _min : other + _minGap);
                return true;
            case VirtualKeys.End:
                SetEnd(_focus, _focus == Thumb.Low ? other - _minGap : _max);
                return true;
        }
        return base.OnKeyDown(keyCode);
    }

    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        base.OnMouseDown(button, x, y);
        if (button != MouseButton.Left || !Enabled)
            return;
        float p = AxisPosition(x, y);
        float lowPos = PositionOf(_low);
        float highPos = PositionOf(_high);
        Thumb grabbed;
        if (Math.Abs(lowPos - highPos) < 0.5f)
            grabbed = ValueAt(p) > _low ? Thumb.High : Thumb.Low;
        else
            grabbed = Math.Abs(p - lowPos) <= Math.Abs(p - highPos) ? Thumb.Low : Thumb.High;

        _active = grabbed;
        _focus = grabbed;
        _preDrag = GetEnd(grabbed);
        (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.Capture(this);

        bool onThumb = Math.Abs(p - PositionOf(GetEnd(grabbed))) <= ThumbDiameter / 2f;
        var scheduler = OwnerWindow?.FrameScheduler;
        if (!onThumb && scheduler is not null && ThemeTokens.MotionStateMs > 0f)
        {
            _easeThumb = grabbed;
            _easeFrom = GetEnd(grabbed);
            _easeTo = ValueAt(p);
            _easeMs = 0f;
            TickScheduler = scheduler;
            scheduler.RegisterContinuous(this);
        }
        else
        {
            SetEnd(grabbed, ValueAt(p));
        }
        Invalidate();
    }

    protected internal override void OnMouseMove(int x, int y)
    {
        base.OnMouseMove(x, y);
        float p = AxisPosition(x, y);
        if (_active != Thumb.None)
        {
            _easeThumb = Thumb.None;
            SetEnd(_active, ValueAt(p));
            return;
        }
        var hover = Math.Abs(p - PositionOf(_low)) <= Math.Abs(p - PositionOf(_high)) ? Thumb.Low : Thumb.High;
        if (hover != _hover)
        {
            _hover = hover;
            Invalidate();
        }
    }

    protected internal override void OnMouseUp(MouseButton button, int x, int y)
    {
        base.OnMouseUp(button, x, y);
        if (_active == Thumb.None)
            return;
        if (_easeThumb != Thumb.None)
            SetEnd(_easeThumb, _easeTo);
        _easeThumb = Thumb.None;
        _active = Thumb.None;
        (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.ReleaseCapture();
        Invalidate();
        DragCompleted?.Invoke();
    }

    protected internal override void OnMouseCaptureLost()
    {
        base.OnMouseCaptureLost();
        if (_active != Thumb.None)
            CancelDrag();
    }

    protected internal override void OnMouseLeave()
    {
        base.OnMouseLeave();
        _hover = Thumb.None;
        Invalidate();
    }

    protected override void OnDisabled()
    {
        if (_active != Thumb.None)
            CancelDrag();
    }

    private void CancelDrag()
    {
        var thumb = _active;
        _easeThumb = Thumb.None;
        _active = Thumb.None;
        SetEnd(thumb, _preDrag);
        (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.ReleaseCapture();
        Invalidate();
        DragCancelled?.Invoke();
    }

    void IFrameTickable.OnFrameTick(float deltaMs)
    {
        bool busy = false;
        if (_easeThumb != Thumb.None)
        {
            _easeMs += deltaMs;
            float duration = ThemeTokens.MotionStateMs;
            float t = duration <= 0f ? 1f : MathF.Min(1f, _easeMs / duration);
            SetEnd(_easeThumb, _easeFrom + (_easeTo - _easeFrom) * Easing.Entrance(t));
            if (t >= 1f)
                _easeThumb = Thumb.None;
            else
                busy = true;
        }
        float target = _mergeTarget ? 1f : 0f;
        if (_mergeT != target)
        {
            float step = ThemeTokens.MotionMicroMs <= 0f ? 1f : deltaMs / ThemeTokens.MotionMicroMs;
            _mergeT = _mergeT < target ? MathF.Min(target, _mergeT + step) : MathF.Max(target, _mergeT - step);
            busy |= _mergeT != target;
            Invalidate();
        }
        if (!busy)
        {
            TickScheduler?.UnregisterContinuous(this);
            TickScheduler = null;
        }
    }

    internal float ThumbPositionForTest(bool high) => PositionOf(high ? _high : _low);

    internal int PositionForValueForTest(double value) => (int)MathF.Round(PositionOf(value));

    internal bool TooltipsMergedForTest => TooltipsOverlap();

    internal string MergedTooltipTextForTest => MergedText();
}
```

The `(OwnerWindow ?? FindOwnerWindow())?.InputRouter?.Capture(this)` and `ReleaseCapture()` calls are the ones `Slider` makes at `Slider.cs:770` and `:795`.

- [ ] **Step 4: Write geometry, measuring and painting**

Add to the class. Geometry reads `Width`/`Height`, so tests that only call `ArrangeOverride` see the same positions paint uses.

```csharp
    private int ThumbDiameter => _size == RangeSliderSize.Sm ? 12 : 16;

    private int RailThickness => _size == RangeSliderSize.Sm ? 3 : 4;

    private int RowHeight =>
        _size switch
        {
            RangeSliderSize.Sm => Tokens.CellSm,
            RangeSliderSize.Lg => Tokens.CellLg,
            _ => Tokens.Cell,
        };

    private float TooltipBubbleHeight => Tokens.FontSizeSm + 2 * Tokens.SpacingXs;

    private float TooltipReserve => _showValueTooltip ? TooltipBubbleHeight + Tokens.SpacingXs : 0f;

    private float Inset => ThumbDiameter / 2f;

    private float TrackLength => Math.Max(0f, (_orientation == Orientation.Vertical ? Height : Width) - 2 * Inset);

    private float CrossCentre =>
        _orientation == Orientation.Vertical ? RowHeight / 2f : TooltipReserve + RowHeight / 2f;

    private float Fraction(double value) => _max > _min ? (float)((value - _min) / (_max - _min)) : 0f;

    private float PositionOf(double value) =>
        _orientation == Orientation.Vertical
            ? Inset + TrackLength * (1f - Fraction(value))
            : Inset + TrackLength * Fraction(value);

    private float AxisPosition(int x, int y) => _orientation == Orientation.Vertical ? y : x;

    private double ValueAt(float position)
    {
        float t = TrackLength <= 0f ? 0f : Math.Clamp((position - Inset) / TrackLength, 0f, 1f);
        if (_orientation == Orientation.Vertical)
            t = 1f - t;
        return Snap(_min + t * (_max - _min));
    }

    private string Format(double value) => value.ToString(_valueFormat, CultureInfo.CurrentCulture);

    private string MergedText() => $"{Format(_low)} – {Format(_high)}";

    private float BubbleWidth(string text) =>
        ThemeRenderer.MeasureText(text, Tokens.FontSizeSm).Width + 2 * Tokens.SpacingSm;

    private bool TooltipsOverlap()
    {
        float lowPos = PositionOf(_low);
        float highPos = PositionOf(_high);
        if (_orientation == Orientation.Vertical)
            return Math.Abs(lowPos - highPos) < TooltipBubbleHeight + Tokens.SpacingXs;
        float halfLow = BubbleWidth(Format(_low)) / 2f;
        float halfHigh = BubbleWidth(Format(_high)) / 2f;
        return highPos - halfHigh - (lowPos + halfLow) < Tokens.SpacingXs;
    }

    public override Size MeasureOverride(Size available)
    {
        if (_orientation == Orientation.Vertical)
        {
            int side = _showValueTooltip ? (int)MathF.Ceiling(BubbleWidth(MergedText()) + Tokens.SpacingXs) : 0;
            return new Size(
                HasExplicitWidth ? AuthoredWidth : RowHeight + side,
                HasExplicitHeight ? AuthoredHeight : MinLengthVertical
            );
        }
        return new Size(
            HasExplicitWidth ? AuthoredWidth : MinLength,
            HasExplicitHeight ? AuthoredHeight : RowHeight + (int)MathF.Ceiling(TooltipReserve)
        );
    }
```

Painting helpers — exactly these three private static signatures, which Task 12 moves into `SliderPainter` unchanged:

```csharp
    private static void PaintRail(IDrawingContext ctx, float x, float y, float w, float h, Color color) =>
        ctx.FillRoundedRect(x, y, w, h, Math.Min(w, h) / 2f, color);

    private static void PaintDisc(IDrawingContext ctx, float cx, float cy, float diameter, float stroke, Color fill, Color border)
    {
        float x = cx - diameter / 2f;
        float y = cy - diameter / 2f;
        ctx.FillEllipse(x, y, diameter, diameter, border);
        ctx.FillEllipse(x + stroke, y + stroke, diameter - 2 * stroke, diameter - 2 * stroke, fill);
    }

    private static void PaintBubble(
        IDrawingContext ctx,
        string text,
        float anchorX,
        float anchorY,
        bool vertical,
        float thumbRadius,
        Color textColor,
        float alpha
    )
    {
        var tokens = ThemeManager.Current;
        float fontSize = tokens.FontSizeSm;
        float bubbleW = ThemeRenderer.MeasureText(ctx, text, fontSize).Width + 2 * tokens.SpacingSm;
        float bubbleH = fontSize + 2 * tokens.SpacingXs;
        float gap = tokens.SpacingXs;
        float bx = vertical ? anchorX + thumbRadius + gap : anchorX - bubbleW / 2f;
        float by = vertical ? anchorY - bubbleH / 2f : anchorY - thumbRadius - gap - bubbleH;
        var fill = alpha >= 1f ? tokens.SurfaceOverlay : tokens.SurfaceOverlay.WithAlpha((byte)(255 * alpha));
        var ink = alpha >= 1f ? textColor : textColor.WithAlpha((byte)(255 * alpha));
        ctx.FillRoundedRect(bx, by, bubbleW, bubbleH, tokens.RadiusSm, fill);
        ThemeRenderer.DrawText(ctx, text, ink, bx, by, bubbleW, bubbleH, fontSize, hAlign: 1, vAlign: 1);
    }
```

`OnPaintContent(ctx, contentArea)` draws in this order (control-local coordinates, as `Slider` uses them):

1. **Rail:** `PaintRail` over the whole track (from `Inset` for `TrackLength` along the axis, `RailThickness` across, centred on `CrossCentre`, the cross coordinate pixel-snapped with `MathF.Round` as `Slider.PaintTrackAndThumbHorizontal` does), in `Tokens.HoverStepFor(HostSurface)` (Slider's `TrackColor`).
2. **Ticks** when `ShowTicks`, `Step > 0` and at most 60 steps: a dot of diameter `RailThickness` at each step position, coloured as `Slider.PaintStepDotsHorizontal` colours its dots.
3. **Band:** `ctx.FillRectangle` between the two thumb centres along the axis, `RailThickness` across, in `Tokens.Primary.Base` (square ends; the thumbs cover them).
4. **Thumbs:** `PaintDisc(ctx, cx, cy, ThumbDiameter, 1f, fill, Tokens.Border)` for low, then high, where `fill` is `Tokens.Primary.Pressed` for `_active`, `Tokens.Primary.Hover` for `_hover`, otherwise `Tokens.Primary.Base`. Paint the focus ring around `_focus` only, when `IsFocusVisible`, the way `Slider` paints its thumb focus ring.
5. **Tooltips** when `ShowValueTooltip`: both bubbles show while `_active != None`; only `_focus`'s bubble shows while `IsFocusVisible` and not dragging. When both show, set `_mergeTarget = TooltipsOverlap()`; when `_mergeT` differs from it, register for ticks if a scheduler exists (`OwnerWindow?.FrameScheduler`), else snap `_mergeT` to the target. Paint the separate bubbles with alpha `1 - _mergeT` and the merged bubble (`MergedText()`, anchored at the band midpoint) with alpha `_mergeT`, all through `PaintBubble` with `Tokens.Foreground` and `ThumbDiameter / 2f`.

- [ ] **Step 5: Add the binding overload**

In `src/Darkraise.Win32UI/Binding/BindingExtensions.cs`, after `Bind(this Slider …)`, add:

```csharp
    /// <summary>
    /// Bind a RangeSlider's two ends to two double properties (two-way).
    /// </summary>
    public static RangeSlider Bind<TSource>(
        this RangeSlider slider,
        TSource source,
        Expression<Func<TSource, double>> lowProperty,
        Expression<Func<TSource, double>> highProperty
    )
        where TSource : INotifyPropertyChanged
    {
        var low = new Binding<TSource, double>(source, lowProperty, value => slider.Low = value, null, BindingMode.TwoWay);
        var high = new Binding<TSource, double>(source, highProperty, value => slider.High = value, null, BindingMode.TwoWay);
        slider.ValueChanged += () =>
        {
            low.UpdateSource(slider.Low);
            high.UpdateSource(slider.High);
        };
        TrackBinding(slider, low);
        TrackBinding(slider, high);
        return slider;
    }
```

If `BindKeepsBothEndsInSync` fails at its first assertion, the binding does not push the source's initial value; read how `Bind(this Slider …)` (lines 84-97) gets it and do the same. Binding `High` first would avoid the low end being clamped by the default high when the model's low exceeds 100; the test's values stay within range, so order the two bindings low then high as written.

- [ ] **Step 6: Run the tests to verify they pass**

Run: `tools/test.sh --project win32ui RangeSliderTests --timeout 600`
Expected: 19 passed, 0 failed.

- [ ] **Step 7: Check warnings and format**

Run: `csharpier format src/Darkraise.Win32UI/Controls/RangeSlider.cs src/Darkraise.Win32UI/Binding/BindingExtensions.cs tests/Darkraise.Win32UI.Tests/RangeSliderTests.cs && tools/warnings.sh win32ui src/Darkraise.Win32UI/Controls/RangeSlider.cs src/Darkraise.Win32UI/Binding/BindingExtensions.cs`
Expected: no warning printed.

- [ ] **Step 8: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/RangeSlider.cs src/Darkraise.Win32UI/Binding/BindingExtensions.cs tests/Darkraise.Win32UI.Tests/RangeSliderTests.cs
git commit -m "feat(controls): add RangeSlider"
```

---

### Task 7: Enabled-change hook and Button pressed latch

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/Control.cs:402-431` (the `Enabled` setter and `OnDisabled`)
- Modify: `src/Darkraise.Win32UI/Controls/Button.cs:262-500` (one property near `GroupPosition`; `GetColors`)
- Test: `tests/Darkraise.Win32UI.Tests/EnabledChangedHookTests.cs`

**Interfaces:**
- Consumes: none
- Produces: Control/Button hooks (Contracts)

**Items:** 1

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 1 = 4

- [ ] **Step 1: Write the failing tests**

Create `tests/Darkraise.Win32UI.Tests/EnabledChangedHookTests.cs`:

```csharp
namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class EnabledChangedHookTests
{
    public EnabledChangedHookTests() => ThemeManager.Initialize();

    private sealed class Probe : Control
    {
        public int Calls;

        protected override void OnEnabledChanged() => Calls++;
    }

    [Fact]
    public void HookRunsOnEveryChangeOnly()
    {
        var probe = new Probe();

        probe.Enabled = false;
        probe.Enabled = false;
        probe.Enabled = true;

        Assert.Equal(2, probe.Calls);
    }

    [Theory]
    [InlineData(ButtonVariant.Primary)]
    [InlineData(ButtonVariant.Secondary)]
    public void HoldsPressedPaintsThePressedFill(ButtonVariant variant)
    {
        var pressed = new Button { Text = "Save", Variant = variant };
        pressed.IsPressed = true;
        pressed.OnMouseDown(MouseButton.Left, 0, 0);
        var latched = new Button { Text = "Save", Variant = variant, HoldsPressed = true };

        Assert.Equal(pressed.CurrentBoxStyle.Background, latched.CurrentBoxStyle.Background);
    }

    [Fact]
    public void ReleasingTheLatchRestoresRest()
    {
        var rest = new Button { Text = "Save", Variant = ButtonVariant.Primary };
        var button = new Button { Text = "Save", Variant = ButtonVariant.Primary, HoldsPressed = true };

        button.HoldsPressed = false;

        Assert.Equal(rest.CurrentBoxStyle.Background, button.CurrentBoxStyle.Background);
    }
}
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `tools/test.sh --project win32ui EnabledChangedHookTests --timeout 600`
Expected: build fails with "'EnabledChangedHookTests.Probe.OnEnabledChanged()': no suitable method found to override".

- [ ] **Step 3: Add the hook to Control**

In `src/Darkraise.Win32UI/Controls/Control.cs`, in the `Enabled` setter, after

```csharp
            if (!value)
                OnDisabled();
```

add

```csharp
            OnEnabledChanged();
```

and after the `OnDisabled` declaration add

```csharp
    /// <summary>
    /// Called after every change of <see cref="Enabled"/>, both ways. The input router checks only the
    /// target's own <see cref="Enabled"/>, so a composite control mirrors the change onto the children
    /// that take input here.
    /// </summary>
    protected virtual void OnEnabledChanged() { }
```

- [ ] **Step 4: Add the latch to Button**

In `src/Darkraise.Win32UI/Controls/Button.cs`, add next to the `GroupPosition` property:

```csharp
    private bool _holdsPressed;

    /// <summary>
    /// Paints the pressed fill without a pointer press, for a trigger whose menu is open: a split
    /// button's chevron holds its pressed fill while the menu shows.
    /// </summary>
    internal bool HoldsPressed
    {
        get => _holdsPressed;
        set
        {
            if (_holdsPressed == value)
                return;
            _holdsPressed = value;
            InvalidateBoxStyle(animate: false);
            Invalidate();
        }
    }

    private bool PaintsPressed => IsPressed || _holdsPressed;
```

Then, inside `GetColors()` only, replace every read of `IsPressed` with `PaintsPressed`. Leave every other use of `IsPressed` in the file as it is.

- [ ] **Step 5: Run the new and the existing Button tests**

Run: `tools/test.sh --project win32ui EnabledChangedHookTests --timeout 600`, then `tools/test.sh --project win32ui ButtonTests --no-build --timeout 600`, then `tools/test.sh --project win32ui ButtonGroupFusedSegmentTests --no-build --timeout 600`
Expected: 4 passed; the existing Button and ButtonGroup tests all pass.

- [ ] **Step 6: Check warnings and format**

Run: `csharpier format src/Darkraise.Win32UI/Controls/Control.cs src/Darkraise.Win32UI/Controls/Button.cs tests/Darkraise.Win32UI.Tests/EnabledChangedHookTests.cs && tools/warnings.sh win32ui src/Darkraise.Win32UI/Controls/Control.cs src/Darkraise.Win32UI/Controls/Button.cs`
Expected: no warning printed.

- [ ] **Step 7: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/Control.cs src/Darkraise.Win32UI/Controls/Button.cs tests/Darkraise.Win32UI.Tests/EnabledChangedHookTests.cs
git commit -m "feat(controls): add enabled hook and pressed latch"
```

---

### Task 8: Command palette session

**Files:**
- Create: `src/Darkraise.Win32UI/Controls/CommandPaletteItem.cs` (the record and the interface)
- Create: `src/Darkraise.Win32UI/Controls/CommandPaletteSession.cs`
- Test: `tests/Darkraise.Win32UI.Tests/CommandPaletteSessionTests.cs`

**Interfaces:**
- Consumes: FuzzyMatcher
- Produces: CommandPaletteSession (Contracts)

**Items:** 3

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 1 - coupling 1 - risk 1 = 4

- [ ] **Step 1: Write the failing tests**

Create `tests/Darkraise.Win32UI.Tests/CommandPaletteSessionTests.cs`:

```csharp
namespace Darkraise.Win32UI.Tests;

using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Darkraise.Win32UI.Controls;

public class CommandPaletteSessionTests
{
    private sealed class FakeSource(string? prefix, string title) : ICommandPaletteSource
    {
        public string? Prefix { get; } = prefix;
        public string Title { get; } = title;
        public string Placeholder => $"Search {Title}";
        public int Calls;
        public CancellationToken LastToken;
        public TaskCompletionSource<IReadOnlyList<CommandPaletteItem>> Pending = new();

        public Task<IReadOnlyList<CommandPaletteItem>> GetItemsAsync(CancellationToken cancellationToken = default)
        {
            Calls++;
            LastToken = cancellationToken;
            Pending = new TaskCompletionSource<IReadOnlyList<CommandPaletteItem>>();
            return Pending.Task;
        }

        public void Complete(params CommandPaletteItem[] items) => Pending.SetResult(items);
    }

    private static CommandPaletteItem Item(string label, string? group = null) => new(label) { Group = group };

    private static CommandPaletteSession Session(int max, params ICommandPaletteSource[] sources) =>
        new(sources, max, action => action());

    [Fact]
    public void DefaultSourceAppliesWithoutAPrefix()
    {
        var files = new FakeSource(null, "Files");
        var commands = new FakeSource(">", "Commands");
        var session = Session(200, files, commands);

        session.SetQuery("rep");

        Assert.Same(files, session.ActiveSource);
        Assert.Equal("Loading…", session.Status);
    }

    [Fact]
    public void PrefixSelectsItsSourceAndIsStripped()
    {
        var files = new FakeSource(null, "Files");
        var commands = new FakeSource(">", "Commands");
        var session = Session(200, files, commands);

        session.SetQuery(">sav");
        commands.Complete(Item("Save"), Item("Close"));

        Assert.Same(commands, session.ActiveSource);
        Assert.Equal(["Save"], session.Rows.Select(r => r.Item.Label));
    }

    [Fact]
    public void ItemsLoadOncePerSession()
    {
        var files = new FakeSource(null, "Files");
        var session = Session(200, files);

        session.SetQuery("a");
        files.Complete(Item("alpha"));
        session.SetQuery("al");

        Assert.Equal(1, files.Calls);
        Assert.Equal(["alpha"], session.Rows.Select(r => r.Item.Label));
    }

    [Fact]
    public void SwitchingSourceCancelsThePendingLoadAndDropsItsResult()
    {
        var files = new FakeSource(null, "Files");
        var commands = new FakeSource(">", "Commands");
        var session = Session(200, files, commands);

        session.SetQuery("x");
        var filesToken = files.LastToken;
        var stale = files.Pending;
        session.SetQuery(">x");
        stale.SetResult([Item("x-file")]);

        Assert.True(filesToken.IsCancellationRequested);
        Assert.Same(commands, session.ActiveSource);
        Assert.Equal("Loading…", session.Status);
        Assert.Empty(session.Rows);
    }

    [Fact]
    public void AFailingSourceShowsItsMessage()
    {
        var files = new FakeSource(null, "Files");
        var session = Session(200, files);

        session.SetQuery("x");
        files.Pending.SetException(new InvalidOperationException("Index unavailable"));

        Assert.Equal("Index unavailable", session.Status);
        Assert.Empty(session.Rows);
    }

    [Fact]
    public void WithAQueryGroupsOrderByTheirBestScore()
    {
        var files = new FakeSource(null, "Files");
        var session = Session(200, files);

        session.SetQuery("s");
        files.Complete(Item("Save", "File"), Item("Open settings", "Preferences"), Item("Settings", "Preferences"));

        Assert.Equal(["Save", "Settings", "Open settings"], session.Rows.Select(r => r.Item.Label));
        Assert.Equal(["File", "Preferences", null], session.Rows.Select(r => r.GroupHeader));
    }

    [Fact]
    public void WithoutAQuerySourceOrderAndFirstSeenGroupsAreKept()
    {
        var files = new FakeSource(null, "Files");
        var session = Session(200, files);

        session.SetQuery("");
        files.Complete(Item("A", "g2"), Item("B", "g1"), Item("C", "g2"));

        Assert.Equal(["A", "C", "B"], session.Rows.Select(r => r.Item.Label));
        Assert.Equal(["g2", null, "g1"], session.Rows.Select(r => r.GroupHeader));
    }

    [Fact]
    public void ASingleGroupShowsNoHeader()
    {
        var files = new FakeSource(null, "Files");
        var session = Session(200, files);

        session.SetQuery("");
        files.Complete(Item("A"), Item("B"));

        Assert.All(session.Rows, row => Assert.Null(row.GroupHeader));
    }

    [Fact]
    public void RowsCarryTheMatchSpans()
    {
        var files = new FakeSource(null, "Files");
        var session = Session(200, files);

        session.SetQuery("qs");
        files.Complete(Item("Quick Save"));

        Assert.Equal(2, session.Rows.Single().Spans.Count);
    }

    [Fact]
    public void CappedResultsReportShownOfTotal()
    {
        var files = new FakeSource(null, "Files");
        var session = Session(3, files);

        session.SetQuery("");
        files.Complete(Item("a"), Item("b"), Item("c"), Item("d"), Item("e"));

        Assert.Equal(3, session.Rows.Count);
        Assert.Equal("3 of 5", session.Status);
    }

    [Fact]
    public void NoMatchesReportsSo()
    {
        var files = new FakeSource(null, "Files");
        var session = Session(200, files);

        session.SetQuery("zzz");
        files.Complete(Item("Save"));

        Assert.Empty(session.Rows);
        Assert.Equal("No matching results", session.Status);
    }

    [Fact]
    public void CancelCancelsThePendingLoad()
    {
        var files = new FakeSource(null, "Files");
        var session = Session(200, files);

        session.SetQuery("x");
        session.Cancel();

        Assert.True(files.LastToken.IsCancellationRequested);
    }

    [Fact]
    public void ChangedFiresWhenRowsChange()
    {
        int changed = 0;
        var files = new FakeSource(null, "Files");
        var session = Session(200, files);
        session.Changed += () => changed++;

        session.SetQuery("");
        files.Complete(Item("a"));

        Assert.True(changed >= 2);
    }
}
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `tools/test.sh --project win32ui CommandPaletteSessionTests --timeout 600`
Expected: build fails with "The type or namespace name 'ICommandPaletteSource' could not be found".

- [ ] **Step 3: Write the data types**

Create `src/Darkraise.Win32UI/Controls/CommandPaletteItem.cs`:

```csharp
namespace Darkraise.Win32UI.Controls;

/// <summary>One row a <see cref="ICommandPaletteSource"/> offers to the command palette.</summary>
public sealed record CommandPaletteItem(string Label)
{
    /// <summary>A muted second text after the label, such as a folder path.</summary>
    public string? Detail { get; init; }

    public IconKind? Icon { get; init; }

    /// <summary>The shortcut text shown right-aligned, such as "Ctrl+S".</summary>
    public string? Shortcut { get; init; }

    /// <summary>The section heading this row sits under.</summary>
    public string? Group { get; init; }

    /// <summary>Runs when the row is chosen.</summary>
    public Action? Invoke { get; init; }

    public object? Tag { get; init; }
}

/// <summary>
/// A list of items the command palette can search. The source with a null <see cref="Prefix"/> is the
/// default; typing another source's prefix switches to it.
/// </summary>
public interface ICommandPaletteSource
{
    /// <summary>The leading text that selects this source, such as "&gt;"; null for the default source.</summary>
    string? Prefix { get; }

    string Title { get; }

    /// <summary>The search field's placeholder while this source is active.</summary>
    string Placeholder { get; }

    /// <summary>Loads the items once per opening of the palette.</summary>
    Task<IReadOnlyList<CommandPaletteItem>> GetItemsAsync(CancellationToken cancellationToken = default);
}
```

- [ ] **Step 4: Write the session**

Create `src/Darkraise.Win32UI/Controls/CommandPaletteSession.cs`:

```csharp
namespace Darkraise.Win32UI.Controls;

using Darkraise.Text.Matching;

internal sealed record CommandPaletteRow(CommandPaletteItem Item, IReadOnlyList<MatchSpan> Spans, string? GroupHeader);

/// <summary>
/// The palette's state for one opening: which source the query selects, that source's items (loaded
/// once), and the ranked rows. Load completions are marshalled through <c>postToUi</c>; a completion
/// whose generation is no longer current is dropped.
/// </summary>
internal sealed class CommandPaletteSession(
    IReadOnlyList<ICommandPaletteSource> sources,
    int maxResults,
    Action<Action> postToUi
)
{
    private readonly Dictionary<ICommandPaletteSource, IReadOnlyList<CommandPaletteItem>> _items = [];
    private readonly Dictionary<ICommandPaletteSource, string> _errors = [];
    private CancellationTokenSource? _pending;
    private ICommandPaletteSource? _loading;
    private int _generation;

    internal string Query { get; private set; } = "";
    internal ICommandPaletteSource? ActiveSource { get; private set; }
    internal IReadOnlyList<CommandPaletteRow> Rows { get; private set; } = [];
    internal string Status { get; private set; } = "";
    internal event Action? Changed;

    internal void SetQuery(string text)
    {
        Query = text ?? "";
        var source = Resolve(Query, out _);
        if (!ReferenceEquals(source, ActiveSource))
        {
            ActiveSource = source;
            if (_loading is not null && !ReferenceEquals(_loading, source))
                Cancel();
        }
        if (source is not null && !_items.ContainsKey(source) && !_errors.ContainsKey(source) && _loading is null)
            Load(source);
        Rebuild();
    }

    internal void Cancel()
    {
        _generation++;
        _pending?.Cancel();
        _pending?.Dispose();
        _pending = null;
        _loading = null;
    }

    private ICommandPaletteSource? Resolve(string text, out string stripped)
    {
        ICommandPaletteSource? best = null;
        foreach (var source in sources)
        {
            if (
                source.Prefix is { Length: > 0 } prefix
                && text.StartsWith(prefix, StringComparison.Ordinal)
                && (best?.Prefix is null || prefix.Length > best.Prefix.Length)
            )
                best = source;
        }
        if (best is not null)
        {
            stripped = text[best.Prefix!.Length..].Trim();
            return best;
        }
        stripped = text.Trim();
        return sources.FirstOrDefault(source => source.Prefix is null);
    }

    private void Load(ICommandPaletteSource source)
    {
        int generation = ++_generation;
        _pending = new CancellationTokenSource();
        _loading = source;
        Task<IReadOnlyList<CommandPaletteItem>> task;
        try
        {
            task = source.GetItemsAsync(_pending.Token);
        }
        catch (Exception ex)
        {
            Finish(source, generation, null, ex);
            return;
        }
        task.ContinueWith(
            completed =>
                postToUi(() =>
                    Finish(
                        source,
                        generation,
                        completed.Status == TaskStatus.RanToCompletion ? completed.Result : null,
                        completed.Exception?.InnerException
                    )
                ),
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default
        );
    }

    private void Finish(ICommandPaletteSource source, int generation, IReadOnlyList<CommandPaletteItem>? items, Exception? error)
    {
        if (generation != _generation)
            return;
        _pending?.Dispose();
        _pending = null;
        _loading = null;
        if (items is not null)
            _items[source] = items;
        else
            _errors[source] = error?.Message ?? "";
        Rebuild();
    }

    private void Rebuild()
    {
        var source = ActiveSource;
        Resolve(Query, out string query);
        if (source is null)
        {
            Publish([], "");
            return;
        }
        if (_errors.TryGetValue(source, out var error))
        {
            Publish([], error);
            return;
        }
        if (!_items.TryGetValue(source, out var items))
        {
            Publish([], "Loading…");
            return;
        }

        var ranked = new List<(CommandPaletteItem Item, int Index, FuzzyMatch Match)>();
        for (int i = 0; i < items.Count; i++)
        {
            if (FuzzyMatcher.Match(query, items[i].Label) is { } match)
                ranked.Add((items[i], i, match));
        }

        var groups = ranked
            .GroupBy(entry => entry.Item.Group ?? source.Title)
            .Select(group =>
                (
                    Name: group.Key,
                    First: group.Min(entry => entry.Index),
                    Best: group.Max(entry => entry.Match.Score),
                    Rows: query.Length == 0
                        ? group.OrderBy(entry => entry.Index).ToList()
                        : group.OrderByDescending(entry => entry.Match.Score).ThenBy(entry => entry.Index).ToList()
                )
            );
        var ordered =
            query.Length == 0
                ? groups.OrderBy(group => group.First).ToList()
                : groups.OrderByDescending(group => group.Best).ThenBy(group => group.First).ToList();
        bool headers = ordered.Count > 1;

        var rows = new List<CommandPaletteRow>();
        int total = ranked.Count;
        foreach (var group in ordered)
        {
            for (int i = 0; i < group.Rows.Count && rows.Count < maxResults; i++)
            {
                var entry = group.Rows[i];
                rows.Add(new CommandPaletteRow(entry.Item, entry.Match.Spans, headers && i == 0 ? group.Name : null));
            }
        }

        string status =
            total == 0 ? "No matching results"
            : total > rows.Count ? $"{rows.Count} of {total}"
            : "";
        Publish(rows, status);
    }

    private void Publish(IReadOnlyList<CommandPaletteRow> rows, string status)
    {
        Rows = rows;
        Status = status;
        Changed?.Invoke();
    }
}
```

In `SwitchingSourceCancelsThePendingLoadAndDropsItsResult`, switching to the commands source calls `Cancel()`, which bumps the generation and cancels the files token; the commands source then starts loading, so the status is "Loading…", and the stale files completion is dropped because its generation is old.

- [ ] **Step 5: Run the tests to verify they pass**

Run: `tools/test.sh --project win32ui CommandPaletteSessionTests --timeout 600`
Expected: 13 passed, 0 failed.

- [ ] **Step 6: Check warnings and format**

Run: `csharpier format src/Darkraise.Win32UI/Controls/CommandPaletteItem.cs src/Darkraise.Win32UI/Controls/CommandPaletteSession.cs tests/Darkraise.Win32UI.Tests/CommandPaletteSessionTests.cs && tools/warnings.sh win32ui src/Darkraise.Win32UI/Controls/CommandPalette`
Expected: no warning printed. A warning on the `ContinueWith` call is fixed at that call (it already passes an explicit scheduler); never suppress it.

- [ ] **Step 7: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/CommandPaletteItem.cs src/Darkraise.Win32UI/Controls/CommandPaletteSession.cs tests/Darkraise.Win32UI.Tests/CommandPaletteSessionTests.cs
git commit -m "feat(controls): add command palette session"
```

---

### Task 9: Breadcrumb control

**Files:**
- Create: `src/Darkraise.Win32UI/Controls/Breadcrumb.cs`
- Test: `tests/Darkraise.Win32UI.Tests/BreadcrumbTests.cs`

**Interfaces:**
- Consumes: none (it calls the existing public `FileBrowserLogic.CollapseBreadcrumb`; Task 13 moves that algorithm)
- Produces: Breadcrumb (Contracts)

**Items:** 2

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 2 - coupling 0 - risk 0 = 3

Read first: `docs/win32ui/design/modals.md` lines 490-500 and 556-570 (the file-dialog bar this public control generalises), `src/Darkraise.Win32UI/Dialogs/FileBrowserLogic.cs:231-293` (`CollapseBreadcrumb`) and `src/Darkraise.Win32UI/Dialogs/BreadcrumbBar.cs` (geometry and painting precedent; do not edit it).

- [ ] **Step 1: Write the failing tests**

Create `tests/Darkraise.Win32UI.Tests/BreadcrumbTests.cs`:

```csharp
namespace Darkraise.Win32UI.Tests;

using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class BreadcrumbTests
{
    public BreadcrumbTests() => ThemeManager.Initialize();

    private static Breadcrumb Trail(int count)
    {
        var items = Enumerable.Range(0, count).Select(i => new BreadcrumbItem($"Level {i}", Tag: i)).ToList();
        return new Breadcrumb { Items = items };
    }

    [Fact]
    public void WideEnoughShowsEveryItem()
    {
        var crumb = Trail(5);

        var slots = crumb.SlotsForTest(4000);

        Assert.Equal([0, 1, 2, 3, 4], slots.Select(s => s.ItemIndex));
    }

    [Fact]
    public void NarrowKeepsTheRootTheEllipsisAndTheCurrentItem()
    {
        var crumb = Trail(5);

        var slots = crumb.SlotsForTest(1);

        Assert.Equal([0, -1, 4], slots.Select(s => s.ItemIndex));
    }

    [Fact]
    public void OverflowMenuListsExactlyTheHiddenItemsInOrder()
    {
        var crumb = Trail(5);
        crumb.ArrangeOverride(new Layout.Rectangle(0, 0, 1, 32));
        int ellipsis = crumb.SlotsForTest(1).ToList().FindIndex(s => s.ItemIndex == -1);

        crumb.ActivateSlotForTest(ellipsis);

        var menu = crumb.OverflowMenuForTest!;
        Assert.True(menu.IsOpen);
        Assert.Equal(["Level 1", "Level 2", "Level 3"], menu.ItemsForTest.Select(i => i.Text));
    }

    [Fact]
    public void ClickingASegmentRaisesItsItem()
    {
        BreadcrumbItem? clicked = null;
        var crumb = Trail(3);
        crumb.ItemClicked += item => clicked = item;
        crumb.ArrangeOverride(new Layout.Rectangle(0, 0, 4000, 32));

        crumb.ActivateSlotForTest(1);

        Assert.Equal(1, clicked?.Tag);
    }

    [Fact]
    public void TheCurrentItemRaisesNothing()
    {
        int clicked = 0;
        var crumb = Trail(3);
        crumb.ItemClicked += _ => clicked++;
        crumb.ArrangeOverride(new Layout.Rectangle(0, 0, 4000, 32));

        crumb.ActivateSlotForTest(2);

        Assert.Equal(0, clicked);
    }

    [Fact]
    public void LongLabelsAreMiddleTruncated()
    {
        var crumb = new Breadcrumb { Items = [new BreadcrumbItem(new string('W', 80)), new BreadcrumbItem("End")] };

        var label = crumb.SlotsForTest(4000)[0].Display;

        Assert.Contains("…", label);
        Assert.True(Graphics.ThemeRenderer.MeasureText(label, ThemeManager.Current.FontSizeMd).Width <= Breadcrumb.MaxLabelWidth);
    }

    [Fact]
    public void TruncateMiddleKeepsBothEnds()
    {
        string result = Breadcrumb.TruncateMiddle("abcdefghij", 55, s => s.Length * 10);

        Assert.Equal("ab…ij", result);
    }

    [Fact]
    public void ArrowsMoveFocusBetweenClickableSegments()
    {
        var crumb = Trail(4);
        crumb.ArrangeOverride(new Layout.Rectangle(0, 0, 4000, 32));
        crumb.OnGotFocus();

        Assert.Equal(2, crumb.FocusedSlotForTest);
        crumb.OnKeyDown(VirtualKeys.Left);
        Assert.Equal(1, crumb.FocusedSlotForTest);
        crumb.OnKeyDown(VirtualKeys.Home);
        Assert.Equal(0, crumb.FocusedSlotForTest);
        crumb.OnKeyDown(VirtualKeys.End);
        Assert.Equal(2, crumb.FocusedSlotForTest);
        crumb.OnKeyDown(VirtualKeys.Right);
        Assert.Equal(2, crumb.FocusedSlotForTest);
    }

    [Fact]
    public void EnterActivatesTheFocusedSegment()
    {
        BreadcrumbItem? clicked = null;
        var crumb = Trail(3);
        crumb.ItemClicked += item => clicked = item;
        crumb.ArrangeOverride(new Layout.Rectangle(0, 0, 4000, 32));
        crumb.OnGotFocus();

        crumb.OnKeyDown(VirtualKeys.Return);

        Assert.Equal(1, clicked?.Tag);
    }

    [Fact]
    public void EmptyItemsMeasureToNothing()
    {
        var crumb = new Breadcrumb();

        Assert.Equal(0, crumb.Measure(new Layout.Size(400, 100)).Width);
    }

    [Fact]
    public void SmallIsShorterThanMedium()
    {
        var medium = Trail(2).Measure(new Layout.Size(4000, 100));
        var small = new Breadcrumb { Items = Trail(2).Items, Size = BreadcrumbSize.Sm }.Measure(new Layout.Size(4000, 100));

        Assert.Equal(ThemeManager.Current.Cell, medium.Height);
        Assert.Equal(ThemeManager.Current.CellSm, small.Height);
    }
}
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `tools/test.sh --project win32ui BreadcrumbTests --timeout 600`
Expected: build fails with "The type or namespace name 'Breadcrumb' could not be found".

- [ ] **Step 3: Write the model and input**

Create `src/Darkraise.Win32UI/Controls/Breadcrumb.cs`:

```csharp
namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Dialogs;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>One level of a <see cref="Breadcrumb"/> trail.</summary>
public sealed record BreadcrumbItem(string Label, IconKind? Icon = null, object? Tag = null);

/// <summary>Text and row size of a <see cref="Breadcrumb"/>.</summary>
public enum BreadcrumbSize { Sm, Md }

/// <summary>
/// A trail of clickable ancestors joined by chevrons; the last item is the current page. When the trail
/// does not fit, the middle collapses into a "…" chip that lists the hidden items in a menu.
/// </summary>
public sealed class Breadcrumb : Control
{
    internal const int MaxLabelWidth = 160;
    private const string Ellipsis = "…";

    internal readonly record struct Slot(int ItemIndex, float X, float Width, string Display);

    private IReadOnlyList<BreadcrumbItem> _items = [];
    private BreadcrumbSize _size = BreadcrumbSize.Md;
    private int _focusSlot = -1;
    private int _hoverSlot = -1;
    private DropdownMenu? _overflowMenu;

    public Breadcrumb() => Focusable = true;

    /// <summary>Raised when a clickable item is chosen, from the bar or from the overflow menu.</summary>
    public event Action<BreadcrumbItem>? ItemClicked;

    public IReadOnlyList<BreadcrumbItem> Items
    {
        get => _items;
        set
        {
            _items = value ?? [];
            _focusSlot = -1;
            _hoverSlot = -1;
            RequestHostLayout();
            Invalidate();
        }
    }

    public BreadcrumbSize Size
    {
        get => _size;
        set
        {
            _size = value;
            RequestHostLayout();
            Invalidate();
        }
    }

    private float FontSize => _size == BreadcrumbSize.Sm ? Tokens.FontSizeSm : Tokens.FontSizeMd;

    private float GlyphSize => _size == BreadcrumbSize.Sm ? 14f : 16f;

    private int RowHeight => _size == BreadcrumbSize.Sm ? Tokens.CellSm : Tokens.Cell;

    private float PadX => Tokens.SpacingXs;

    private float SeparatorWidth => GlyphSize + 2 * Tokens.SpacingXs;

    private float EllipsisWidth => MeasureText(Ellipsis) + 2 * PadX;

    private float MeasureText(string text) => ThemeRenderer.MeasureText(text, FontSize).Width;

    internal static string TruncateMiddle(string text, float maxWidth, Func<string, float> measure)
    {
        if (measure(text) <= maxWidth)
            return text;
        int lo = 0;
        int hi = text.Length - 1;
        string best = Ellipsis;
        while (lo <= hi)
        {
            int keep = (lo + hi) / 2;
            int head = (keep + 1) / 2;
            int tail = keep / 2;
            string candidate = text[..head] + Ellipsis + text[(text.Length - tail)..];
            if (measure(candidate) <= maxWidth)
            {
                best = candidate;
                lo = keep + 1;
            }
            else
            {
                hi = keep - 1;
            }
        }
        return best;
    }

    private string Display(int index) => TruncateMiddle(_items[index].Label, MaxLabelWidth, MeasureText);

    private float NaturalWidth(int index) =>
        2 * PadX + (_items[index].Icon is null ? 0f : GlyphSize + Tokens.SpacingXs) + MeasureText(Display(index));

    private IReadOnlyList<Slot> ComputeSlots(float available)
    {
        if (_items.Count == 0)
            return [];
        var widths = new float[_items.Count];
        for (int i = 0; i < widths.Length; i++)
            widths[i] = NaturalWidth(i);
        var indices = FileBrowserLogic.CollapseBreadcrumb(widths, SeparatorWidth, EllipsisWidth, available);
        var slots = new List<Slot>(indices.Count);
        float x = 0f;
        foreach (int index in indices)
        {
            if (slots.Count > 0)
                x += SeparatorWidth;
            float w = index < 0 ? EllipsisWidth : widths[index];
            slots.Add(new Slot(index, x, w, index < 0 ? Ellipsis : Display(index)));
            x += w;
        }
        return slots;
    }

    private bool IsClickable(Slot slot) => slot.ItemIndex < 0 || slot.ItemIndex < _items.Count - 1;

    private IReadOnlyList<Slot> CurrentSlots() => ComputeSlots(Width);

    public override Size MeasureOverride(Size available)
    {
        if (_items.Count == 0)
            return new Size(HasExplicitWidth ? AuthoredWidth : 0, HasExplicitHeight ? AuthoredHeight : RowHeight);
        float natural = (_items.Count - 1) * SeparatorWidth;
        for (int i = 0; i < _items.Count; i++)
            natural += NaturalWidth(i);
        return new Size(
            HasExplicitWidth ? AuthoredWidth : (int)MathF.Ceiling(natural),
            HasExplicitHeight ? AuthoredHeight : RowHeight
        );
    }

    private void Activate(int slotIndex)
    {
        var slots = CurrentSlots();
        if (!Enabled || slotIndex < 0 || slotIndex >= slots.Count || !IsClickable(slots[slotIndex]))
            return;
        var slot = slots[slotIndex];
        if (slot.ItemIndex >= 0)
        {
            ItemClicked?.Invoke(_items[slot.ItemIndex]);
            return;
        }

        var shown = slots.Where(s => s.ItemIndex >= 0).Select(s => s.ItemIndex).ToHashSet();
        var menu = new DropdownMenu
        {
            Target = this,
            AttachTriggerEvents = false,
            Placement = PopoverPlacement.BottomStart,
            AnchorRect = new Rectangle((int)slot.X, 0, (int)MathF.Ceiling(slot.Width), Height),
            HwndFreeOpenForTest = HwndFreeMenusForTest,
        };
        for (int i = 0; i < _items.Count; i++)
        {
            if (shown.Contains(i))
                continue;
            var item = _items[i];
            menu.AddItem(item.Label, item.Icon, () => ItemClicked?.Invoke(item));
        }
        _overflowMenu = menu;
        menu.IsOpen = true;
    }

    private int[] ClickableSlots()
    {
        var slots = CurrentSlots();
        return Enumerable.Range(0, slots.Count).Where(i => IsClickable(slots[i])).ToArray();
    }

    protected internal override void OnGotFocus()
    {
        var clickable = ClickableSlots();
        _focusSlot = clickable.Length == 0 ? -1 : clickable[^1];
        Invalidate();
        base.OnGotFocus();
    }

    protected internal override bool OnKeyDown(int keyCode)
    {
        var clickable = ClickableSlots();
        if (clickable.Length == 0)
            return base.OnKeyDown(keyCode);
        int at = Math.Max(0, Array.IndexOf(clickable, _focusSlot));
        switch (keyCode)
        {
            case VirtualKeys.Left:
                _focusSlot = clickable[Math.Max(0, at - 1)];
                Invalidate();
                return true;
            case VirtualKeys.Right:
                _focusSlot = clickable[Math.Min(clickable.Length - 1, at + 1)];
                Invalidate();
                return true;
            case VirtualKeys.Home:
                _focusSlot = clickable[0];
                Invalidate();
                return true;
            case VirtualKeys.End:
                _focusSlot = clickable[^1];
                Invalidate();
                return true;
            case VirtualKeys.Return:
            case VirtualKeys.Space:
                Activate(_focusSlot);
                return true;
        }
        return base.OnKeyDown(keyCode);
    }

    protected internal override void OnMouseMove(int x, int y)
    {
        base.OnMouseMove(x, y);
        int hover = SlotAt(x);
        if (hover == _hoverSlot)
            return;
        _hoverSlot = hover;
        Invalidate();
    }

    protected internal override void OnMouseLeave()
    {
        base.OnMouseLeave();
        _hoverSlot = -1;
        Invalidate();
    }

    protected internal override void OnMouseUp(MouseButton button, int x, int y)
    {
        base.OnMouseUp(button, x, y);
        if (button == MouseButton.Left)
            Activate(SlotAt(x));
    }

    private int SlotAt(int x)
    {
        var slots = CurrentSlots();
        for (int i = 0; i < slots.Count; i++)
        {
            if (x >= slots[i].X && x < slots[i].X + slots[i].Width)
                return i;
        }
        return -1;
    }

    /// <summary>Test switch: this breadcrumb's overflow menus open without a popup window.</summary>
    internal bool HwndFreeMenusForTest { get; set; }

    internal IReadOnlyList<Slot> SlotsForTest(int width) => ComputeSlots(width);

    internal void ActivateSlotForTest(int slotIndex)
    {
        HwndFreeMenusForTest = true;
        Activate(slotIndex);
    }

    internal int FocusedSlotForTest => _focusSlot;

    internal DropdownMenu? OverflowMenuForTest => _overflowMenu;
}
```

`HwndFreeMenusForTest` is per instance, like `Popover.HwndFreeOpenForTest`, so a test never leaves process-wide state behind. Check `DropdownMenu.AddItem`'s parameter list in `Controls/DropdownMenu.cs` and adapt the one call if it differs. Ensure `System.Linq` is available (implicit usings normally include it).

- [ ] **Step 4: Write the painting**

Add `OnPaintContent(ctx, contentArea)`:

1. Lay the slots from `ComputeSlots(contentArea.Width)`, offset by `contentArea.X`, vertically centred in `contentArea`.
2. Before every slot but the first, stroke `IconKind.ChevronRight` at `GlyphSize` in `Tokens.ForegroundSubtle` with `IconPainter.Stroke`, centred in the separator width.
3. A clickable slot that is `_hoverSlot`: `ctx.FillRoundedRect` over it in `Tokens.HoverStepFor(HostSurface)`, radius `Tokens.RadiusSm`.
4. The `_focusSlot` slot while `IsFocusVisible`: `ctx.DrawRoundedRect` over it in `Tokens.BorderFocus`, 1px, radius `Tokens.RadiusSm`.
5. The item's icon, when set, at `PadX`, size `GlyphSize`, coloured like its text.
6. The text through `ThemeRenderer.DrawText(ctx, slot.Display, color, …, FontSize, hAlign: 0, vAlign: 1)`: the last item in `Tokens.Foreground` at the Emphasis weight (draw it the way `Label` draws `FontSize.Emphasis`); others in `Tokens.ForegroundMuted`, or `Tokens.Foreground` while hovered.

- [ ] **Step 5: Run the tests to verify they pass**

Run: `tools/test.sh --project win32ui BreadcrumbTests --timeout 600`
Expected: 11 passed, 0 failed.

- [ ] **Step 6: Check warnings and format**

Run: `csharpier format src/Darkraise.Win32UI/Controls/Breadcrumb.cs tests/Darkraise.Win32UI.Tests/BreadcrumbTests.cs && tools/warnings.sh win32ui src/Darkraise.Win32UI/Controls/Breadcrumb.cs`
Expected: no warning printed.

- [ ] **Step 7: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/Breadcrumb.cs tests/Darkraise.Win32UI.Tests/BreadcrumbTests.cs
git commit -m "feat(controls): add Breadcrumb"
```

---

### Task 10: FilterChipGroup

**Files:**
- Create: `src/Darkraise.Win32UI/Controls/FilterChipGroup.cs`
- Test: `tests/Darkraise.Win32UI.Tests/FilterChipGroupTests.cs`

**Interfaces:**
- Consumes: FilterChip
- Produces: FilterChipGroup (Contracts)

**Items:** 7

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 1 - coupling 1 - risk 0 = 3

- [ ] **Step 1: Write the failing tests**

Create `tests/Darkraise.Win32UI.Tests/FilterChipGroupTests.cs`:

```csharp
namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class FilterChipGroupTests
{
    public FilterChipGroupTests() => ThemeManager.Initialize();

    private static (FilterChipGroup Group, FilterChip A, FilterChip B, FilterChip C) Choice()
    {
        var group = new FilterChipGroup { SingleSelection = true };
        var a = new FilterChip { Text = "All", Mode = FilterChipMode.Choice, IsSelected = true };
        var b = new FilterChip { Text = "Images", Mode = FilterChipMode.Choice };
        var c = new FilterChip { Text = "Audio", Mode = FilterChipMode.Choice };
        group.AddChip(a);
        group.AddChip(b);
        group.AddChip(c);
        return (group, a, b, c);
    }

    private static InputRouter Host(Control control)
    {
        var window = new Window();
        window.Add(control);
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        return router;
    }

    [Fact]
    public void SingleSelectionKeepsExactlyOneSelected()
    {
        int changed = 0;
        var (group, a, b, _) = Choice();
        group.SelectionChanged += () => changed++;

        b.ActivateForTest();

        Assert.False(a.IsSelected);
        Assert.True(b.IsSelected);
        Assert.Same(b, group.SelectedChip);
        Assert.Equal(1, changed);
    }

    [Fact]
    public void OnlyTheSelectedChipIsATabStop()
    {
        var (_, a, b, c) = Choice();

        Assert.True(a.Focusable);
        Assert.False(b.Focusable);
        Assert.False(c.Focusable);
    }

    [Fact]
    public void ArrowsMoveSelectionAndFocusTogether()
    {
        var (group, a, b, _) = Choice();
        var router = Host(group);
        router.SetFocus(a);

        Assert.True(group.OnKeyDown(VirtualKeys.Right));

        Assert.True(b.IsSelected);
        Assert.Same(b, router.FocusedControl);
        Assert.True(b.Focusable);
        Assert.False(a.Focusable);
    }

    [Fact]
    public void MultiSelectionAllowsSeveral()
    {
        var group = new FilterChipGroup();
        var a = new FilterChip { Text = "Mine" };
        var b = new FilterChip { Text = "Starred" };
        group.AddChip(a);
        group.AddChip(b);

        a.ActivateForTest();
        b.ActivateForTest();

        Assert.True(a.IsSelected);
        Assert.True(b.IsSelected);
        Assert.True(a.Focusable);
        Assert.True(b.Focusable);
    }

    [Fact]
    public void RemoveChipWithoutAWindowRemovesAtOnce()
    {
        bool removed = false;
        var group = new FilterChipGroup();
        var a = new FilterChip { Text = "Owner: Alice", Mode = FilterChipMode.Removable };
        group.AddChip(a);

        group.RemoveChip(a, () => removed = true);

        Assert.True(removed);
        Assert.Empty(group.Chips);
    }

    [Fact]
    public void RemovingTheFocusedChipFocusesItsNeighbour()
    {
        var group = new FilterChipGroup();
        var a = new FilterChip { Text = "A", Mode = FilterChipMode.Removable };
        var b = new FilterChip { Text = "B", Mode = FilterChipMode.Removable };
        group.AddChip(a);
        group.AddChip(b);
        var router = Host(group);
        router.SetFocus(b);

        group.RemoveChip(b);

        Assert.Same(a, router.FocusedControl);
    }
}
```

`RemoveChip` runs without a frame scheduler in these tests (a `Window` that was never shown has none), so `FilterChip.BeginExit` settles synchronously and the removal is immediate.

- [ ] **Step 2: Run the tests to verify they fail**

Run: `tools/test.sh --project win32ui FilterChipGroupTests --timeout 600`
Expected: build fails with "The type or namespace name 'FilterChipGroup' could not be found".

- [ ] **Step 3: Write the implementation**

Create `src/Darkraise.Win32UI/Controls/FilterChipGroup.cs`:

```csharp
namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;

/// <summary>
/// A wrapping bar of <see cref="FilterChip"/>s. With <see cref="SingleSelection"/> it behaves like a
/// radio group: exactly one chip is selected, the bar is one tab stop, and the arrow keys move
/// selection and focus together.
/// </summary>
public sealed class FilterChipGroup : Panel
{
    private readonly List<FilterChip> _chips = [];
    private bool _singleSelection;
    private bool _syncing;

    public FilterChipGroup() => Layout = new FlowLayout(Tokens.SpacingSm, Tokens.SpacingSm);

    /// <summary>Raised when the selection changes through a chip.</summary>
    public event Action? SelectionChanged;

    public bool SingleSelection
    {
        get => _singleSelection;
        set
        {
            _singleSelection = value;
            UpdateTabStops();
        }
    }

    public IReadOnlyList<FilterChip> Chips => _chips;

    public FilterChip? SelectedChip => _chips.FirstOrDefault(chip => chip.IsSelected);

    public void AddChip(FilterChip chip)
    {
        ArgumentNullException.ThrowIfNull(chip);
        _chips.Add(chip);
        Add(chip);
        chip.SelectedChanged += () => OnChipSelectedChanged(chip);
        chip.BeginEnter();
        UpdateTabStops();
    }

    /// <summary>Fades the chip out, removes it, and moves focus to a neighbour if it had focus.</summary>
    public void RemoveChip(FilterChip chip, Action? removed = null)
    {
        ArgumentNullException.ThrowIfNull(chip);
        int index = _chips.IndexOf(chip);
        if (index < 0)
            return;
        var router = (OwnerWindow ?? FindOwnerWindow())?.InputRouter;
        bool hadFocus = router is not null && ReferenceEquals(router.FocusedControl, chip);
        chip.BeginExit(() =>
        {
            _chips.Remove(chip);
            Remove(chip);
            UpdateTabStops();
            if (hadFocus && _chips.Count > 0)
                router!.SetFocus(_chips[Math.Min(index, _chips.Count - 1)], focusVisible: true);
            removed?.Invoke();
        });
    }

    private void OnChipSelectedChanged(FilterChip chip)
    {
        if (_syncing)
            return;
        if (!_singleSelection)
        {
            SelectionChanged?.Invoke();
            return;
        }
        if (!chip.IsSelected)
            return;
        _syncing = true;
        foreach (var other in _chips)
        {
            if (!ReferenceEquals(other, chip))
                other.IsSelected = false;
        }
        _syncing = false;
        UpdateTabStops();
        SelectionChanged?.Invoke();
    }

    private void UpdateTabStops()
    {
        if (!_singleSelection)
        {
            foreach (var chip in _chips)
                chip.Focusable = true;
            return;
        }
        var stop = SelectedChip ?? _chips.FirstOrDefault(chip => chip.Enabled);
        foreach (var chip in _chips)
            chip.Focusable = ReferenceEquals(chip, stop);
    }

    protected internal override bool OnKeyDown(int keyCode)
    {
        if (keyCode is not (VirtualKeys.Left or VirtualKeys.Right))
            return base.OnKeyDown(keyCode);
        var router = (OwnerWindow ?? FindOwnerWindow())?.InputRouter;
        int current = _chips.FindIndex(chip => ReferenceEquals(chip, router?.FocusedControl));
        if (current < 0)
            return base.OnKeyDown(keyCode);
        int step = keyCode == VirtualKeys.Left ? -1 : 1;
        int next = current + step;
        while (next >= 0 && next < _chips.Count && !_chips[next].Enabled)
            next += step;
        if (next < 0 || next >= _chips.Count)
            return true;
        var target = _chips[next];
        if (_singleSelection)
            target.IsSelected = true;
        router!.SetFocus(target, focusVisible: true);
        return true;
    }
}
```

The arrow keys reach the group because `FilterChip.OnKeyDown` returns `base.OnKeyDown` for them, which bubbles to the parent. Selecting the target first makes it the tab stop (through `OnChipSelectedChanged` → `UpdateTabStops`) before it is focused.

- [ ] **Step 4: Run the tests to verify they pass**

Run: `tools/test.sh --project win32ui FilterChipGroupTests --timeout 600`
Expected: 6 passed, 0 failed.

- [ ] **Step 5: Check warnings and format**

Run: `csharpier format src/Darkraise.Win32UI/Controls/FilterChipGroup.cs tests/Darkraise.Win32UI.Tests/FilterChipGroupTests.cs && tools/warnings.sh win32ui src/Darkraise.Win32UI/Controls/FilterChipGroup.cs`
Expected: no warning printed.

- [ ] **Step 6: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/FilterChipGroup.cs tests/Darkraise.Win32UI.Tests/FilterChipGroupTests.cs
git commit -m "feat(controls): add FilterChipGroup"
```

---

### Task 11: SplitButton control

**Files:**
- Create: `src/Darkraise.Win32UI/Controls/SplitButton.cs`
- Test: `tests/Darkraise.Win32UI.Tests/SplitButtonTests.cs`

**Interfaces:**
- Consumes: Control/Button hooks (`OnEnabledChanged`, `Button.HoldsPressed`)
- Produces: SplitButton (Contracts)

**Items:** 1

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 1 - coupling 1 - risk 0 = 3

Read first: the SplitButton section of the deleted spec, `git show ef14ffef^:docs/win32ui/design/actions.md` (search for "## SplitButton"), and `src/Darkraise.Win32UI/Controls/ButtonGroup.cs` (fusing, seams, arrow-key movement, which this control reuses by hosting a `ButtonGroup`).

- [ ] **Step 1: Write the failing tests**

Create `tests/Darkraise.Win32UI.Tests/SplitButtonTests.cs`:

```csharp
namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class SplitButtonTests
{
    public SplitButtonTests() => ThemeManager.Initialize();

    private static SplitButton Make()
    {
        var split = new SplitButton { Text = "Save" };
        split.Menu.HwndFreeOpenForTest = true;
        split.Menu.AddItem("Save as…", null, () => { });
        return split;
    }

    [Fact]
    public void TheActionRaisesClickWithoutOpeningTheMenu()
    {
        int clicked = 0;
        var split = Make();
        split.Click += () => clicked++;

        split.ActionForTest.PerformClick();

        Assert.Equal(1, clicked);
        Assert.False(split.Menu.IsOpen);
    }

    [Fact]
    public void TheChevronOpensTheMenuAnchoredToTheWholeControl()
    {
        var split = Make();

        split.ChevronForTest.PerformClick();

        Assert.True(split.Menu.IsOpen);
        Assert.Same(split, split.Menu.Target);
        Assert.Equal(PopoverPlacement.BottomEnd, split.Menu.Placement);
        Assert.False(split.Menu.AttachTriggerEvents);
    }

    [Fact]
    public void TheChevronHoldsItsPressedFillWhileTheMenuIsOpen()
    {
        var split = Make();

        split.ChevronForTest.PerformClick();
        Assert.True(split.ChevronForTest.HoldsPressed);

        split.Menu.IsOpen = false;
        Assert.False(split.ChevronForTest.HoldsPressed);
    }

    [Theory]
    [InlineData(VirtualKeys.Down)]
    [InlineData(VirtualKeys.AltDown)]
    [InlineData(VirtualKeys.Return)]
    [InlineData(VirtualKeys.Space)]
    public void ChevronKeysOpenTheMenu(int key)
    {
        var split = Make();

        Assert.True(split.ChevronForTest.OnKeyDown(key));

        Assert.True(split.Menu.IsOpen);
    }

    [Fact]
    public void BusyAffectsOnlyTheAction()
    {
        var split = Make();

        split.IsBusy = true;

        Assert.True(split.ActionForTest.IsBusy);
        Assert.False(split.ChevronForTest.IsBusy);
    }

    [Fact]
    public void DisablingDisablesBothSegmentsAndBack()
    {
        var split = Make();

        split.Enabled = false;
        Assert.False(split.ActionForTest.Enabled);
        Assert.False(split.ChevronForTest.Enabled);

        split.Enabled = true;
        Assert.True(split.ActionForTest.Enabled);
        Assert.True(split.ChevronForTest.Enabled);
    }

    [Fact]
    public void DisabledDoesNotOpenTheMenu()
    {
        var split = Make();
        split.Enabled = false;

        split.OpenMenu(keyboard: false);

        Assert.False(split.Menu.IsOpen);
    }

    [Theory]
    [InlineData(SplitButtonVariant.Primary, ButtonVariant.Primary)]
    [InlineData(SplitButtonVariant.Secondary, ButtonVariant.Secondary)]
    public void TheVariantAppliesToBothSegments(SplitButtonVariant variant, ButtonVariant expected)
    {
        var split = new SplitButton { Variant = variant };

        Assert.Equal(expected, split.ActionForTest.Variant);
        Assert.Equal(expected, split.ChevronForTest.Variant);
    }

    [Fact]
    public void TheChevronIsSquareAtEverySize()
    {
        var split = new SplitButton { Size = ButtonSize.Lg };

        Assert.Equal(ThemeManager.Current.CellLg, split.ChevronForTest.Width);
        split.Size = ButtonSize.Sm;
        Assert.Equal(ThemeManager.Current.CellSm, split.ChevronForTest.Width);
    }

    [Fact]
    public void BothSegmentsAreTabStops()
    {
        var split = Make();

        Assert.True(split.ActionForTest.Focusable);
        Assert.True(split.ChevronForTest.Focusable);
    }

    [Fact]
    public void TheChevronTooltipIsSettable()
    {
        var split = new SplitButton { ChevronTooltip = "More save options" };

        Assert.Equal("More save options", split.ChevronTooltip);
    }
}
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `tools/test.sh --project win32ui SplitButtonTests --timeout 600`
Expected: build fails with "The type or namespace name 'SplitButton' could not be found".

- [ ] **Step 3: Write the implementation**

Create `src/Darkraise.Win32UI/Controls/SplitButton.cs` (add the `ICommand` using that `Button.cs` uses for `Button.Command`):

```csharp
namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;

/// <summary>The two visual weights of a <see cref="SplitButton"/>.</summary>
public enum SplitButtonVariant { Primary, Secondary }

/// <summary>
/// A default action fused with a chevron that opens a menu of related alternatives (Save / Save As…).
/// The action segment acts on click and never opens the menu; the menu opens below the whole control,
/// aligned to its right edge.
/// </summary>
public sealed class SplitButton : ContainerControl
{
    private readonly ButtonGroup _group = new();
    private readonly Button _action = new();
    private readonly ChevronSegment _chevron;
    private readonly Tooltip _chevronTooltip;
    private SplitButtonVariant _variant = SplitButtonVariant.Primary;
    private bool _openedFromKeyboard;

    public SplitButton()
    {
        _chevron = new ChevronSegment(this) { Icon = IconKind.ChevronDown };
        _group.Add(_action);
        _group.Add(_chevron);
        Add(_group);

        Menu = new DropdownMenu
        {
            Target = this,
            AttachTriggerEvents = false,
            Placement = PopoverPlacement.BottomEnd,
        };
        Menu.Opened += () => _chevron.HoldsPressed = true;
        Menu.Closed += OnMenuClosed;

        _action.Click += () => base.OnClick();
        _chevron.Click += () => OpenMenu(keyboard: false);
        _chevronTooltip = new Tooltip { Target = _chevron, Text = "More options" };
        ApplyVariant();
        ApplySize();
    }

    /// <summary>The default action's label.</summary>
    public string Text
    {
        get => _action.Text;
        set => _action.Text = value;
    }

    public IconKind? Icon
    {
        get => _action.Icon;
        set => _action.Icon = value;
    }

    public SplitButtonVariant Variant
    {
        get => _variant;
        set
        {
            _variant = value;
            ApplyVariant();
        }
    }

    public ButtonSize Size
    {
        get => _action.Size;
        set
        {
            _action.Size = value;
            ApplySize();
        }
    }

    /// <summary>Swaps the action segment to its spinner; the chevron stays live.</summary>
    public bool IsBusy
    {
        get => _action.IsBusy;
        set => _action.IsBusy = value;
    }

    public ICommand? Command
    {
        get => _action.Command;
        set => _action.Command = value;
    }

    /// <summary>The chevron's tooltip, naming what it reveals.</summary>
    public string ChevronTooltip
    {
        get => _chevronTooltip.Text;
        set => _chevronTooltip.Text = value;
    }

    /// <summary>The alternatives; add rows with its AddItem and AddSeparator.</summary>
    public DropdownMenu Menu { get; }

    internal Button ActionForTest => _action;

    internal Button ChevronForTest => _chevron;

    internal void OpenMenu(bool keyboard)
    {
        if (!Enabled || Menu.IsOpen)
            return;
        _openedFromKeyboard = keyboard;
        Menu.IsOpen = true;
    }

    private void OnMenuClosed()
    {
        _chevron.HoldsPressed = false;
        if (_openedFromKeyboard)
            (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.SetFocus(_chevron, focusVisible: true);
        _openedFromKeyboard = false;
    }

    protected override void OnEnabledChanged()
    {
        _action.Enabled = Enabled;
        _chevron.Enabled = Enabled;
        if (!Enabled && Menu.IsOpen)
            Menu.IsOpen = false;
    }

    public override Size MeasureOverride(Size available)
    {
        var size = _group.Measure(available);
        return new Size(
            HasExplicitWidth ? AuthoredWidth : size.Width,
            HasExplicitHeight ? AuthoredHeight : size.Height
        );
    }

    public override void PerformLayout()
    {
        if (Width <= 0 || Height <= 0)
            return;
        _group.ArrangeOverride(new Rectangle(0, 0, Width, Height));
    }

    private void ApplyVariant()
    {
        var variant = _variant == SplitButtonVariant.Primary ? ButtonVariant.Primary : ButtonVariant.Secondary;
        _action.Variant = variant;
        _chevron.Variant = variant;
    }

    private void ApplySize()
    {
        _chevron.Size = _action.Size;
        _chevron.Width = _action.Size switch
        {
            ButtonSize.Sm => Tokens.CellSm,
            ButtonSize.Lg => Tokens.CellLg,
            _ => Tokens.Cell,
        };
        RequestHostLayout();
    }

    private sealed class ChevronSegment(SplitButton owner) : Button
    {
        protected internal override bool OnKeyDown(int keyCode)
        {
            if (keyCode is VirtualKeys.Down or VirtualKeys.AltDown or VirtualKeys.Return or VirtualKeys.Space)
            {
                owner.OpenMenu(keyboard: true);
                return true;
            }
            return base.OnKeyDown(keyCode);
        }
    }
}
```

Notes for the implementer:

- `base.OnClick()` raises the inherited `Control.Click`; the test subscribes to `split.Click`. If `Control.OnClick` does not raise `Click`, raise it the way `Button.OnClick` does.
- If `PerformLayout` is not virtual on `ContainerControl`, override the method `ButtonGroup` overrides for the same purpose (it is `public override void PerformLayout()` there).
- The chevron's square width comes from setting `Width`, which `ButtonGroup.PerformLayout` honours through `HasExplicitWidth`.

- [ ] **Step 4: Run the tests to verify they pass**

Run: `tools/test.sh --project win32ui SplitButtonTests --timeout 600`
Expected: 15 passed, 0 failed.

- [ ] **Step 5: Check warnings and format**

Run: `csharpier format src/Darkraise.Win32UI/Controls/SplitButton.cs tests/Darkraise.Win32UI.Tests/SplitButtonTests.cs && tools/warnings.sh win32ui src/Darkraise.Win32UI/Controls/SplitButton.cs`
Expected: no warning printed.

- [ ] **Step 6: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/SplitButton.cs tests/Darkraise.Win32UI.Tests/SplitButtonTests.cs
git commit -m "feat(controls): add SplitButton"
```

---

### Task 12: Shared slider painter

**Files:**
- Create: `src/Darkraise.Win32UI/Controls/SliderPainter.cs`
- Modify: `src/Darkraise.Win32UI/Controls/Slider.cs:486-705` (`PaintValueBubble`, the rail fills in the two track painters, the circle case of `PaintThumb`)
- Modify: `src/Darkraise.Win32UI/Controls/RangeSlider.cs` (delete its three private helpers, call the painter)

**Interfaces:**
- Consumes: RangeSlider's private helpers `PaintRail`, `PaintDisc`, `PaintBubble` (Contracts)
- Produces: SliderPainter (Contracts)

**Items:** 5

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 1 = 3

This is a behaviour-preserving move: the existing Slider and RangeSlider tests are the check, so there is no new test file.

- [ ] **Step 1: Run the tests before the move**

Run: `tools/test.sh --project win32ui Slider --timeout 600`
Expected: every test whose name contains "Slider" passes (the Slider suites and `RangeSliderTests`). Note the count.

- [ ] **Step 2: Create the painter**

Create `src/Darkraise.Win32UI/Controls/SliderPainter.cs`:

```csharp
namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

/// <summary>The rail, disc thumb and value bubble shared by <see cref="Slider"/> and <see cref="RangeSlider"/>.</summary>
internal static class SliderPainter
{
    internal static void FillRail(IDrawingContext ctx, float x, float y, float w, float h, Color color) =>
        ctx.FillRoundedRect(x, y, w, h, Math.Min(w, h) / 2f, color);

    internal static void PaintDisc(IDrawingContext ctx, float cx, float cy, float diameter, float stroke, Color fill, Color border)
    {
        float x = cx - diameter / 2f;
        float y = cy - diameter / 2f;
        ctx.FillEllipse(x, y, diameter, diameter, border);
        ctx.FillEllipse(x + stroke, y + stroke, diameter - 2 * stroke, diameter - 2 * stroke, fill);
    }

    internal static void PaintBubble(
        IDrawingContext ctx,
        string text,
        float anchorX,
        float anchorY,
        bool vertical,
        float thumbRadius,
        Color textColor,
        float alpha
    )
    {
        var tokens = ThemeManager.Current;
        float fontSize = tokens.FontSizeSm;
        float bubbleW = ThemeRenderer.MeasureText(ctx, text, fontSize).Width + 2 * tokens.SpacingSm;
        float bubbleH = fontSize + 2 * tokens.SpacingXs;
        float gap = tokens.SpacingXs;
        float bx = vertical ? anchorX + thumbRadius + gap : anchorX - bubbleW / 2f;
        float by = vertical ? anchorY - bubbleH / 2f : anchorY - thumbRadius - gap - bubbleH;
        var fill = alpha >= 1f ? tokens.SurfaceOverlay : tokens.SurfaceOverlay.WithAlpha((byte)(255 * alpha));
        var ink = alpha >= 1f ? textColor : textColor.WithAlpha((byte)(255 * alpha));
        ctx.FillRoundedRect(bx, by, bubbleW, bubbleH, tokens.RadiusSm, fill);
        ThemeRenderer.DrawText(ctx, text, ink, bx, by, bubbleW, bubbleH, fontSize, hAlign: 1, vAlign: 1);
    }
}
```

- [ ] **Step 3: Make RangeSlider use it**

In `src/Darkraise.Win32UI/Controls/RangeSlider.cs`, delete the private static `PaintRail`, `PaintDisc` and `PaintBubble` methods and rename their call sites: `PaintRail(` → `SliderPainter.FillRail(`, `PaintDisc(` → `SliderPainter.PaintDisc(`, `PaintBubble(` → `SliderPainter.PaintBubble(`. The signatures are identical, so the arguments do not change.

- [ ] **Step 4: Make Slider use it**

In `src/Darkraise.Win32UI/Controls/Slider.cs`:

1. Replace the body of `PaintValueBubble(IDrawingContext ctx, float thumbCx, float thumbCy)` with:

```csharp
        SliderPainter.PaintBubble(
            ctx,
            FormatValue(),
            thumbCx,
            thumbCy,
            Orientation == Orientation.Vertical,
            ThumbRadius,
            Tokens.Foreground,
            1f
        );
```

   The painter computes the same bubble: `TooltipBubbleHeight` is `FontSizeSm + 2 * SpacingXs` and `TooltipGap` is `SpacingXs` (`Slider.cs:277-280`).

2. In the `SliderThumbShape.Circle` case of `PaintThumb(IDrawingContext ctx, float cx, float cy, Color fill, Color border)`, replace the two `ctx.FillEllipse` calls (and the `x`/`y` locals they use) with `SliderPainter.PaintDisc(ctx, cx, cy, ThumbDiameter, ThumbStroke, fill, border);`. Leave the other shapes as they are.

3. In `PaintTrackAndThumbHorizontal` and `PaintTrackAndThumbVertical`, replace the plain rail fill (`ctx.FillRoundedRect(trackLeft, trackY, trackWidth, TrackHeight, trackRadius, TrackColor)` and its vertical counterpart) with `SliderPainter.FillRail(...)` with the same position, size and colour. Leave the gradient branch and the accent fill as they are.

- [ ] **Step 5: Run the same tests after the move**

Run: `tools/test.sh --project win32ui Slider --timeout 600`
Expected: the same count as Step 1, all passing. A failure means a call no longer draws exactly what it drew; fix the call, not the test.

- [ ] **Step 6: Check warnings and format**

Run: `csharpier format src/Darkraise.Win32UI/Controls/SliderPainter.cs src/Darkraise.Win32UI/Controls/Slider.cs src/Darkraise.Win32UI/Controls/RangeSlider.cs && tools/warnings.sh win32ui src/Darkraise.Win32UI/Controls/SliderPainter.cs src/Darkraise.Win32UI/Controls/Slider.cs src/Darkraise.Win32UI/Controls/RangeSlider.cs`
Expected: no warning printed.

- [ ] **Step 7: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/SliderPainter.cs src/Darkraise.Win32UI/Controls/Slider.cs src/Darkraise.Win32UI/Controls/RangeSlider.cs
git commit -m "refactor(controls): share slider painting"
```

---

### Task 13: Breadcrumb collapse helper

**Files:**
- Create: `src/Darkraise.Win32UI/Controls/BreadcrumbCollapse.cs`
- Modify: `src/Darkraise.Win32UI/Dialogs/FileBrowserLogic.cs:231-293`
- Modify: `src/Darkraise.Win32UI/Controls/Breadcrumb.cs` (the one `CollapseBreadcrumb` call)

**Interfaces:**
- Consumes: Breadcrumb
- Produces: BreadcrumbCollapse (Contracts)

**Items:** 2

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 0 = 2

A behaviour-preserving move; the existing tests are the check.

- [ ] **Step 1: Run the tests before the move**

Run: `tools/test.sh --project win32ui Breadcrumb --timeout 600` then `tools/test.sh --project win32ui FileBrowserLogicTests --no-build --timeout 600`
Expected: all pass (`BreadcrumbTests`, `BreadcrumbBarTests`, `FileBrowserLogicTests`).

- [ ] **Step 2: Move the algorithm**

Create `src/Darkraise.Win32UI/Controls/BreadcrumbCollapse.cs`:

```csharp
namespace Darkraise.Win32UI.Controls;

internal static class BreadcrumbCollapse
{
    /// <summary>
    /// Decide which breadcrumb segments stay visible when the full set is wider than
    /// <paramref name="available"/>. Returns ordered items: a segment index (&gt;= 0) to show, or
    /// -1 for a collapsed-middle "…" chip. The first (root) and last segment are always kept; middle
    /// segments are added back from the end inward until the chips + separators (+ one ellipsis when
    /// any are dropped) fit. With two or fewer segments returns every index unchanged. When not even
    /// "root › … › last" fits, returns [first, -1, last] — root, ellipsis, and the current-folder
    /// chip (the latter hard-clipped to the bar width by the renderer; no trailing ellipsis).
    /// </summary>
    internal static IReadOnlyList<int> Collapse(
        IReadOnlyList<float> chipWidths,
        float separatorWidth,
        float ellipsisWidth,
        float available
    )
    {
        int n = chipWidths.Count;
        if (n <= 2)
        {
            var all = new List<int>(n);
            for (int i = 0; i < n; i++)
                all.Add(i);
            return all;
        }

        int first = 0;
        int last = n - 1;

        float full = (n - 1) * separatorWidth;
        for (int i = 0; i < n; i++)
            full += chipWidths[i];
        if (full <= available)
        {
            var all = new List<int>(n);
            for (int i = 0; i < n; i++)
                all.Add(i);
            return all;
        }

        // Collapsed layout: "root › … › [middle tail…] › last". Minimal is just root + … + last.
        float minimal = chipWidths[first] + separatorWidth + ellipsisWidth + separatorWidth + chipWidths[last];
        if (minimal > available)
            return new List<int> { first, -1, last }; // keep the current folder (hard-clipped), don't drop it

        var tail = new List<int> { last };
        float used = minimal;
        for (int i = last - 1; i > first; i--)
        {
            float add = separatorWidth + chipWidths[i];
            if (used + add <= available)
            {
                tail.Insert(0, i);
                used += add;
            }
            else
            {
                break; // keep the tail contiguous nearest the current folder
            }
        }

        var result = new List<int> { first, -1 };
        result.AddRange(tail);
        return result;
    }
}
```

This is `FileBrowserLogic.CollapseBreadcrumb`'s body and doc comment as of 2026-10-17 (`FileBrowserLogic.cs:231-293`); if the file differs from it, move the file's version instead. Then replace that method's body in `FileBrowserLogic.cs` with a forwarder, keeping it public and keeping a one-line summary:

```csharp
    /// <summary>Decide which breadcrumb segments stay visible; see <see cref="Controls.BreadcrumbCollapse"/>.</summary>
    public static IReadOnlyList<int> CollapseBreadcrumb(
        IReadOnlyList<float> chipWidths,
        float separatorWidth,
        float ellipsisWidth,
        float available
    ) => Controls.BreadcrumbCollapse.Collapse(chipWidths, separatorWidth, ellipsisWidth, available);
```

- [ ] **Step 3: Point Breadcrumb at the helper**

In `src/Darkraise.Win32UI/Controls/Breadcrumb.cs`, replace `FileBrowserLogic.CollapseBreadcrumb(` with `BreadcrumbCollapse.Collapse(` and remove `using Darkraise.Win32UI.Dialogs;` if nothing else uses it.

- [ ] **Step 4: Run the same tests after the move**

Run: `tools/test.sh --project win32ui Breadcrumb --timeout 600` then `tools/test.sh --project win32ui FileBrowserLogicTests --no-build --timeout 600`
Expected: the same tests, all passing.

- [ ] **Step 5: Check warnings and format**

Run: `csharpier format src/Darkraise.Win32UI/Controls/BreadcrumbCollapse.cs src/Darkraise.Win32UI/Dialogs/FileBrowserLogic.cs src/Darkraise.Win32UI/Controls/Breadcrumb.cs && tools/warnings.sh win32ui src/Darkraise.Win32UI/Controls/BreadcrumbCollapse.cs src/Darkraise.Win32UI/Dialogs/FileBrowserLogic.cs src/Darkraise.Win32UI/Controls/Breadcrumb.cs`
Expected: no warning printed.

- [ ] **Step 6: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/BreadcrumbCollapse.cs src/Darkraise.Win32UI/Dialogs/FileBrowserLogic.cs src/Darkraise.Win32UI/Controls/Breadcrumb.cs
git commit -m "refactor(controls): share the breadcrumb collapse"
```

---

### Task 14: Command palette overlay and controller

**Files:**
- Create: `src/Darkraise.Win32UI/Controls/CommandPalette.cs`
- Create: `src/Darkraise.Win32UI/Controls/CommandPaletteOverlay.cs` (the overlay and its internal row list)
- Test: `tests/Darkraise.Win32UI.Tests/CommandPaletteTests.cs`

**Interfaces:**
- Consumes: CommandPaletteSession, HighlightPainter
- Produces: CommandPalette (Contracts)

**Items:** 3

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 1 - coupling 1 - risk 1 = 4

Read first: `src/Darkraise.Win32UI/Controls/ModalDialog.cs:300-360` (how a topmost overlay attaches, traps focus and restores it), `:660-720` (backdrop and card painting) and `:800-840` (child layout inside the card); `src/Darkraise.Win32UI/Controls/MenuItemsView.cs` (row highlight and shortcut column painting).

- [ ] **Step 1: Write the failing tests**

Create `tests/Darkraise.Win32UI.Tests/CommandPaletteTests.cs`:

```csharp
namespace Darkraise.Win32UI.Tests;

using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class CommandPaletteTests
{
    public CommandPaletteTests() => ThemeManager.Initialize();

    private sealed class StaticSource(params CommandPaletteItem[] items) : ICommandPaletteSource
    {
        public int Calls;
        public string? Prefix => null;
        public string Title => "Commands";
        public string Placeholder => "Type a command";

        public Task<IReadOnlyList<CommandPaletteItem>> GetItemsAsync(CancellationToken cancellationToken = default)
        {
            Calls++;
            return Task.FromResult<IReadOnlyList<CommandPaletteItem>>(items);
        }
    }

    private sealed record Host(CommandPalette Palette, Window Window, InputRouter Router, StaticSource Source)
    {
        public CommandPaletteOverlay Overlay => Palette.OverlayForTest!;
    }

    private static Host Open(params CommandPaletteItem[] items)
    {
        var window = new Window();
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        var source = new StaticSource(items);
        var palette = new CommandPalette { PostToUi = action => action() };
        palette.Sources.Add(source);
        palette.Open(window);
        palette.OverlayForTest!.ArrangeOverride(new Rectangle(0, 0, 1000, 700));
        return new Host(palette, window, router, source);
    }

    private static CommandPaletteItem[] Items(params string[] labels) =>
        labels.Select(label => new CommandPaletteItem(label)).ToArray();

    private static void Type(CommandPaletteOverlay overlay, string text)
    {
        overlay.Search.SimulateTypedTextForTest(text);
    }

    [Fact]
    public void OpenAddsTheOverlayAndFocusesTheSearch()
    {
        var host = Open(Items("Save", "Close"));

        Assert.True(host.Palette.IsOpen);
        Assert.Contains(host.Overlay, host.Window.Children);
        Assert.Same(host.Overlay.Search, host.Router.FocusedControl);
        Assert.True(host.Overlay.IsTopmostOverlay);
    }

    [Fact]
    public void ThePlaceholderFollowsTheActiveSource()
    {
        var host = Open(Items("Save"));

        Assert.Equal("Type a command", host.Overlay.Search.Placeholder);
    }

    [Fact]
    public void TypingFiltersTheRows()
    {
        var host = Open(Items("Save", "Close"));

        Type(host.Overlay, "sav");

        Assert.Equal(["Save"], host.Overlay.List.RowsForTest.Select(r => r.Item.Label));
    }

    [Fact]
    public void NoMatchesShowsTheStatus()
    {
        var host = Open(Items("Save"));

        Type(host.Overlay, "zzz");

        Assert.Equal("No matching results", host.Overlay.List.StatusForTest);
    }

    [Fact]
    public void DownAndUpWrap()
    {
        var host = Open(Items("A", "B"));
        var intercept = host.Overlay.Search.KeyInterceptor!;

        Assert.Equal(0, host.Overlay.List.HighlightedIndexForTest);
        Assert.True(intercept(VirtualKeys.Down));
        Assert.Equal(1, host.Overlay.List.HighlightedIndexForTest);
        intercept(VirtualKeys.Down);
        Assert.Equal(0, host.Overlay.List.HighlightedIndexForTest);
        intercept(VirtualKeys.Up);
        Assert.Equal(1, host.Overlay.List.HighlightedIndexForTest);
    }

    [Fact]
    public void PageDownMovesByAVisiblePage()
    {
        var host = Open(Items(Enumerable.Range(0, 40).Select(i => $"Item {i:00}").ToArray()));
        int page = host.Overlay.List.VisibleRowCountForTest;

        host.Overlay.Search.KeyInterceptor!(VirtualKeys.Next);

        Assert.True(page > 1);
        Assert.Equal(page, host.Overlay.List.HighlightedIndexForTest);
    }

    [Fact]
    public void EnterInvokesClosesAndRaisesItemInvoked()
    {
        int invoked = 0;
        int closed = 0;
        CommandPaletteItem? raised = null;
        var save = new CommandPaletteItem("Save") { Invoke = () => invoked++ };
        var host = Open(save);
        host.Palette.ItemInvoked += item => raised = item;
        host.Palette.Closed += () => closed++;

        host.Overlay.Search.RaiseSubmittedForTest();

        Assert.Equal(1, invoked);
        Assert.Same(save, raised);
        Assert.False(host.Palette.IsOpen);
        Assert.Equal(1, closed);
    }

    [Fact]
    public void EscapeClosesAndReturnsFocus()
    {
        var window = new Window();
        var before = new Button { Text = "Before" };
        window.Add(before);
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        router.SetFocus(before);
        var palette = new CommandPalette { PostToUi = action => action() };
        palette.Sources.Add(new StaticSource(Items("Save")));
        palette.Open(window);
        var overlay = palette.OverlayForTest!;

        Assert.True(overlay.OnKeyDown(VirtualKeys.Escape));

        Assert.False(palette.IsOpen);
        Assert.DoesNotContain(overlay, window.Children);
        Assert.Same(before, router.FocusedControl);
    }

    [Fact]
    public void ReopeningLoadsAgainAndStartsEmpty()
    {
        var host = Open(Items("Save", "Close"));
        Type(host.Overlay, "sav");
        host.Palette.Close();

        host.Palette.Open(host.Window);

        Assert.Equal(2, host.Source.Calls);
        Assert.Equal(2, host.Palette.OverlayForTest!.List.RowsForTest.Count);
    }

    [Fact]
    public void OpeningWithAQueryPrefillsTheSearch()
    {
        var host = Open(Items("Save", "Close"));
        host.Palette.Close();

        host.Palette.Open(host.Window, "clo");

        Assert.Equal("clo", host.Palette.OverlayForTest!.Search.Text);
        Assert.Equal(["Close"], host.Palette.OverlayForTest.List.RowsForTest.Select(r => r.Item.Label));
    }
}
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `tools/test.sh --project win32ui CommandPaletteTests --timeout 600`
Expected: build fails with "The type or namespace name 'CommandPalette' could not be found".

- [ ] **Step 3: Write the controller**

Create `src/Darkraise.Win32UI/Controls/CommandPalette.cs`:

```csharp
namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;

/// <summary>
/// A Ctrl+K style overlay that fuzzy-filters items from one or more sources into a grouped,
/// keyboard-driven list. An app holds one, adds its sources, and opens it from its own shortcut.
/// </summary>
public sealed class CommandPalette
{
    private readonly List<ICommandPaletteSource> _sources = [];
    private CommandPaletteOverlay? _overlay;
    private CommandPaletteSession? _session;
    private InputRouter? _router;

    public IList<ICommandPaletteSource> Sources => _sources;

    /// <summary>The most rows shown; the status line reports how many matched in all.</summary>
    public int MaxResults { get; set; } = 200;

    public bool IsOpen => _overlay is not null;

    /// <summary>Raised after a row is chosen and its <see cref="CommandPaletteItem.Invoke"/> has run.</summary>
    public event Action<CommandPaletteItem>? ItemInvoked;

    public event Action? Closed;

    internal Action<Action> PostToUi { get; set; } = MessageLoop.BeginInvoke;

    internal CommandPaletteOverlay? OverlayForTest => _overlay;

    /// <summary>
    /// Shows the palette over <paramref name="owner"/>, optionally with the search field pre-filled
    /// (pass "&gt;" to open straight into a prefixed source). The window must have no
    /// <see cref="ContainerControl.Layout"/> assigned, so it gives the overlay its whole client area.
    /// </summary>
    public void Open(Window owner, string? query = null)
    {
        ArgumentNullException.ThrowIfNull(owner);
        if (_overlay is not null)
            return;
        _session = new CommandPaletteSession([.. _sources], MaxResults, PostToUi);
        _overlay = new CommandPaletteOverlay(_session, Choose, Close);
        owner.Add(_overlay);
        _overlay.ArrangeOverride(new Rectangle(0, 0, owner.Width, owner.Height));
        _router = owner.InputRouter;
        _router?.PushFocusScope(_overlay, _overlay.Search);
        _session.SetQuery(query ?? "");
        if (!string.IsNullOrEmpty(query))
            _overlay.Search.Text = query;
    }

    public void Close()
    {
        if (_overlay is not { } overlay)
            return;
        _overlay = null;
        _session?.Cancel();
        _session = null;
        _router?.PopFocusScope(overlay);
        _router = null;
        (overlay.Parent as ContainerControl)?.Remove(overlay);
        Closed?.Invoke();
    }

    private void Choose(CommandPaletteItem item)
    {
        Close();
        item.Invoke?.Invoke();
        ItemInvoked?.Invoke(item);
    }
}
```

The `ArrangeOverride` in `Open` gives the overlay its first full-window bounds; on later layouts and resizes a window with no `Layout` refills every child to its client area (`Window.FillChildren`, `Window.cs:878-906`), so the overlay keeps them with no code of its own. Setting `Search.Text` raises `TextChanged`, which sets the session's query again; that second call is harmless.

- [ ] **Step 4: Write the overlay and its list**

Create `src/Darkraise.Win32UI/Controls/CommandPaletteOverlay.cs`:

```csharp
namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>The full-window layer the palette shows: a scrim, and a card holding the search field and rows.</summary>
internal sealed class CommandPaletteOverlay : ContainerControl
{
    internal const int CardWidth = 640;
    internal const int MaxCardHeight = 420;

    private readonly CommandPaletteSession _session;
    private readonly Action<CommandPaletteItem> _choose;
    private readonly Action _close;

    internal CommandPaletteOverlay(CommandPaletteSession session, Action<CommandPaletteItem> choose, Action close)
    {
        _session = session;
        _choose = choose;
        _close = close;
        Search = new TextBox();
        Search.TextChanged += text => _session.SetQuery(text);
        Search.Submitted += ChooseHighlighted;
        Search.KeyInterceptor = Intercept;
        List = new CommandPaletteList(row => _choose(row.Item));
        Add(Search);
        Add(List);
        _session.Changed += OnSessionChanged;
    }

    internal TextBox Search { get; }

    internal CommandPaletteList List { get; }

    internal override bool IsTopmostOverlay => true;

    private int SearchBand => Tokens.Cell + 2 * Tokens.SpacingSm;

    private bool Intercept(int vk) =>
        vk switch
        {
            VirtualKeys.Up => List.Move(-1),
            VirtualKeys.Down => List.Move(1),
            VirtualKeys.Prior => List.Page(-1),
            VirtualKeys.Next => List.Page(1),
            _ => false,
        };

    private void ChooseHighlighted()
    {
        if (List.HighlightedRow is { } row)
            _choose(row.Item);
    }

    private void OnSessionChanged()
    {
        Search.Placeholder = _session.ActiveSource?.Placeholder ?? "";
        List.SetRows(_session.Rows, _session.Status);
        PerformLayout();
        Invalidate();
    }

    protected internal override bool OnKeyDown(int keyCode)
    {
        if (keyCode == VirtualKeys.Escape)
        {
            _close();
            return true;
        }
        return base.OnKeyDown(keyCode);
    }

    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        base.OnMouseDown(button, x, y);
        var card = CardRect();
        if (x < card.X || x >= card.X + card.Width || y < card.Y || y >= card.Y + card.Height)
            _close();
    }

    internal Rectangle CardRect()
    {
        int width = Math.Min(CardWidth, Math.Max(0, Width - 2 * Tokens.SpacingLg));
        int listHeight = Math.Min(List.DesiredHeight, MaxCardHeight - SearchBand);
        return new Rectangle((Width - width) / 2, (int)(Height * 0.2f), width, SearchBand + listHeight);
    }

    public override void PerformLayout()
    {
        if (Width <= 0 || Height <= 0)
            return;
        var card = CardRect();
        int pad = Tokens.SpacingSm;
        Search.ArrangeOverride(new Rectangle(card.X + pad, card.Y + pad, card.Width - 2 * pad, Tokens.Cell));
        int top = card.Y + SearchBand;
        List.ArrangeOverride(new Rectangle(card.X, top, card.Width, card.Y + card.Height - top));
    }

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        ctx.FillRoundedRectBackdropBlur(0, 0, Width, Height, CornerRadius.Zero, 8f, ThemeTokens.ScrimModalBackdrop);
        var card = CardRect();
        ctx.FillRoundedRectWithBorder(card.X, card.Y, card.Width, card.Height, Tokens.RadiusLg, Tokens.SurfaceRaised, Tokens.Border, 1f);
        ctx.DrawLine(card.X, card.Y + SearchBand, card.X + card.Width, card.Y + SearchBand, Tokens.BorderSubtle, 1f);
    }
}

/// <summary>The palette's rows: group headers, highlight, match spans, detail and shortcut text.</summary>
internal sealed class CommandPaletteList : Control
{
    private readonly Action<CommandPaletteRow> _choose;
    private IReadOnlyList<CommandPaletteRow> _rows = [];
    private string _status = "";
    private int _highlight = -1;
    private int _scrollY;

    internal CommandPaletteList(Action<CommandPaletteRow> choose) => _choose = choose;

    internal CommandPaletteRow? HighlightedRow => _highlight >= 0 && _highlight < _rows.Count ? _rows[_highlight] : null;

    private int RowHeight => Tokens.Cell;

    private int HeaderHeight => Tokens.CellSm;

    private int StatusHeight => _status.Length > 0 ? Tokens.CellSm : 0;

    private int HeightOf(int index) => RowHeight + (_rows[index].GroupHeader is null ? 0 : HeaderHeight);

    private int TopOf(int index)
    {
        int y = StatusHeight;
        for (int i = 0; i < index; i++)
            y += HeightOf(i);
        return y;
    }

    internal int DesiredHeight => TopOf(_rows.Count) + Tokens.SpacingXs;

    internal int VisibleRowCount => Math.Max(1, (Height - StatusHeight) / RowHeight);

    internal void SetRows(IReadOnlyList<CommandPaletteRow> rows, string status)
    {
        _rows = rows;
        _status = status;
        _highlight = rows.Count > 0 ? 0 : -1;
        _scrollY = 0;
        Invalidate();
    }

    internal bool Move(int delta)
    {
        if (_rows.Count == 0)
            return true;
        _highlight = ((_highlight + delta) % _rows.Count + _rows.Count) % _rows.Count;
        EnsureVisible();
        Invalidate();
        return true;
    }

    internal bool Page(int direction)
    {
        if (_rows.Count == 0)
            return true;
        _highlight = Math.Clamp(_highlight + direction * VisibleRowCount, 0, _rows.Count - 1);
        EnsureVisible();
        Invalidate();
        return true;
    }

    private void EnsureVisible()
    {
        int top = TopOf(_highlight);
        int bottom = top + HeightOf(_highlight);
        if (top - StatusHeight < _scrollY)
            _scrollY = Math.Max(0, top - StatusHeight);
        else if (bottom > _scrollY + Height)
            _scrollY = bottom - Height;
    }

    private int RowAt(int y)
    {
        int at = y + _scrollY;
        for (int i = 0; i < _rows.Count; i++)
        {
            int top = TopOf(i) + (_rows[i].GroupHeader is null ? 0 : HeaderHeight);
            if (at >= top && at < top + RowHeight)
                return i;
        }
        return -1;
    }

    protected internal override void OnMouseMove(int x, int y)
    {
        base.OnMouseMove(x, y);
        int row = RowAt(y);
        if (row >= 0 && row != _highlight)
        {
            _highlight = row;
            Invalidate();
        }
    }

    protected internal override void OnMouseUp(MouseButton button, int x, int y)
    {
        base.OnMouseUp(button, x, y);
        int row = RowAt(y);
        if (button == MouseButton.Left && row >= 0)
            _choose(_rows[row]);
    }

    protected internal override bool OnMouseWheel(in MouseWheelInput e)
    {
        int max = Math.Max(0, DesiredHeight - Height);
        _scrollY = Math.Clamp(_scrollY - Math.Sign(e.Delta) * RowHeight, 0, max);
        Invalidate();
        return true;
    }

    internal IReadOnlyList<CommandPaletteRow> RowsForTest => _rows;

    internal string StatusForTest => _status;

    internal int HighlightedIndexForTest => _highlight;

    internal int VisibleRowCountForTest => VisibleRowCount;
}
```

`MouseWheelInput`'s delta member may have another name; read `Control.OnMouseWheel`'s callers and use it.

Then add `CommandPaletteList.OnPaintContent(ctx, contentArea)`, clipping to the list's own bounds the way `MenuItemsView` clips its rows:

1. Status line, when set: Caption size, `Tokens.ForegroundMuted`, at `Tokens.SpacingMd` from the left, in the first `StatusHeight` pixels.
2. For each row, from `TopOf(i) - _scrollY`: its group header first when set (Caption, `Tokens.ForegroundSubtle`, `HeaderHeight` tall); then, for the highlighted row, a `Tokens.Surface3` rounded pill inset by `Tokens.SpacingXs` with radius `Tokens.RadiusSm` (the `DropdownMenu` row recipe); the 16px icon at `Tokens.SpacingMd` in `Tokens.ForegroundMuted`; the label through `HighlightPainter.Paint(ctx, row.Item.Label, row.Spans, labelArea, Tokens.Foreground, Tokens.Primary.Base, Tokens.FontSizeMd)`; the detail after the label in `Tokens.ForegroundMuted` at `Tokens.FontSizeSm`; the shortcut right-aligned at `Tokens.SpacingMd` from the right in `Tokens.ForegroundMuted` at `Tokens.FontSizeSm`.

- [ ] **Step 5: Run the tests to verify they pass**

Run: `tools/test.sh --project win32ui CommandPaletteTests --timeout 600`
Expected: 10 passed, 0 failed. If `TypingFiltersTheRows` fails because `SimulateTypedTextForTest` does not raise `TextChanged`, change the test helper `Type` to set `overlay.Search.Text = text` and confirm that raises it; keep whichever drives the real event.

- [ ] **Step 6: Run the session tests too**

Run: `tools/test.sh --project win32ui CommandPalette --no-build --timeout 600`
Expected: `CommandPaletteTests` and `CommandPaletteSessionTests` all pass.

- [ ] **Step 7: Check warnings and format**

Run: `csharpier format src/Darkraise.Win32UI/Controls/CommandPalette.cs src/Darkraise.Win32UI/Controls/CommandPaletteOverlay.cs tests/Darkraise.Win32UI.Tests/CommandPaletteTests.cs && tools/warnings.sh win32ui src/Darkraise.Win32UI/Controls/CommandPalette`
Expected: no warning printed.

- [ ] **Step 8: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/CommandPalette.cs src/Darkraise.Win32UI/Controls/CommandPaletteOverlay.cs tests/Darkraise.Win32UI.Tests/CommandPaletteTests.cs
git commit -m "feat(controls): add CommandPalette"
```

---

### Task 15: EmptyState factory, demo and design doc

**Files:**
- Create: `src/Darkraise.Win32UI/Builder/View.EmptyState.cs`
- Modify: `samples/Darkraise.Win32UIDemo/Demos/FeedbackDemos.cs` (one `Entry` in `Entries()`, one `BuildEmptyState()` method)
- Modify: `docs/win32ui/design/feedback.md` (append the EmptyState section)

**Interfaces:**
- Consumes: View partial, EmptyState
- Produces: the `EmptyState` demo page

**Items:** 4

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 1 - coupling 1 - risk 0 = 3

Use the `/demo-entry` skill's conventions for the page. Every section goes through `ComponentDemos.Section(heading, code, …)` so it has the code popover.

- [ ] **Step 1: Add the factory**

Create `src/Darkraise.Win32UI/Builder/View.EmptyState.cs`. Qualify the type, as `View.Kbd` does, because the method shares its name:

```csharp
namespace Darkraise.Win32UI.Builder;

using Darkraise.Win32UI.Controls;

public static partial class View
{
    /// <summary>Creates an empty state: an icon, one line of what belongs here, and an optional action.</summary>
    public static Controls.EmptyState EmptyState(string text, IconKind? icon = null, string? actionText = null) =>
        new()
        {
            Text = text,
            Icon = icon,
            ActionText = actionText,
        };
}
```

- [ ] **Step 2: Add the demo page**

In `samples/Darkraise.Win32UIDemo/Demos/FeedbackDemos.cs`, add to `Entries()`:

```csharp
        yield return new Entry(
            "EmptyState",
            IconKind.Inbox,
            () =>
                Page(
                    "EmptyState",
                    "The invitation shown when a list, grid or pane is empty: one line of what belongs here and the action that puts it there.",
                    BuildEmptyState()
                )
        );
```

and add the builder, matching the file's existing usings and its `StackPanel` alias (add `using LPC = Darkraise.Win32UI.Controls.LayoutPrimitives;` if the file lacks it):

```csharp
    private static Control BuildEmptyState()
    {
        static Control Pane(EmptyState empty)
        {
            empty.Width = 420;
            empty.Height = 220;
            var card = new Card();
            card.Add(empty);
            return card;
        }

        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };
        stack.Add(
            Section(
                "Functional, in a pane",
                """
                new EmptyState { Icon = IconKind.Inbox, Text = "No files in this folder", ActionText = "Add file" }
                """,
                Pane(new EmptyState { Icon = IconKind.Inbox, Text = "No files in this folder", ActionText = "Add file" })
            )
        );
        stack.Add(
            Section(
                "No matches, with a hint",
                """
                new EmptyState
                {
                    Icon = IconKind.Search,
                    Text = "No matching files",
                    Hint = "Try a shorter search or clear the filters",
                    ActionText = "Clear filters",
                }
                """,
                Pane(
                    new EmptyState
                    {
                        Icon = IconKind.Search,
                        Text = "No matching files",
                        Hint = "Try a shorter search or clear the filters",
                        ActionText = "Clear filters",
                    }
                )
            )
        );
        stack.Add(
            Section(
                "Illustrative, for a whole page",
                """
                new EmptyState
                {
                    Kind = EmptyStateKind.Illustrative,
                    Icon = IconKind.FolderOpen,
                    Text = "Open a folder to start",
                    ActionText = "Open folder",
                }
                """,
                Pane(
                    new EmptyState
                    {
                        Kind = EmptyStateKind.Illustrative,
                        Icon = IconKind.FolderOpen,
                        Text = "Open a folder to start",
                        ActionText = "Open folder",
                    }
                )
            )
        );
        stack.Add(
            Section(
                "Text only",
                """
                new EmptyState { Text = "Nothing scheduled" }
                """,
                Pane(new EmptyState { Text = "Nothing scheduled" })
            )
        );
        return stack;
    }
```

`Card` is a `Panel` (it has `HeaderContent` but no `Content` property), so the pane is added as a child.

- [ ] **Step 3: Write the design-doc section**

Append to `docs/win32ui/design/feedback.md`:

```markdown
## EmptyState

_Status: shipped (`EmptyState`, `View.EmptyState`)._

### Purpose & when to use

The invitation shown when a list, grid, tree or pane has no items, or a search has no matches: one line of what
belongs here, and the action that puts it there. Use it inside the surface that is empty, never as a dialog. Don't use
it for an error (that is `Alert`) or for loading (that is `Skeleton`; a skeleton degrades to the empty state after about
10s, status.md).

### Anatomy

- A centred vertical stack at `SpacingSm`, at most 360px wide, centred in the space its parent gives it.
- **Icon** (optional) — Functional: a 20px outline icon in `ForegroundMuted`. Illustrative: 48px in `ForegroundSubtle`,
  never `Primary`.
- **Line** — Body, `ForegroundMuted`, wrapping, centred.
- **Hint** (optional) — Small 12, `ForegroundSubtle`.
- **Action** (optional) — a Secondary `Button`, `SpacingMd` below the text.

### Variants & sizes

- **Functional** (default) — panes, lists, grids, search results.
- **Illustrative** — a whole page or a large first-run surface.
- One size; the stack fills its host and centres.

### States

Static. The action button runs the Button state matrix. The icon and the text are not hit-test visible.

### Motion

Fades in over 180ms (the fade half of Pop) the first time it is arranged in a live window. It does not re-fade when
hidden and shown again. Reduced motion: instant.

### Content & copy

One line of what belongs here, at most 60 characters, no period: "No files in this folder", not "There are no files.".
The action restates the verb: "Add file". Show separate copy for an unfiltered empty view and a filtered one ("No
matching files" with a "Clear filters" action). Don't stack two messages.

### Keyboard & accessibility

Only the action takes focus. The line is read as the surface's content.

### Do / Don't

- **Do** name what belongs here. **Don't** apologise or explain the system.
- **Do** offer the action that fills the surface. **Don't** offer an action that does something else.
- **Do** use the Illustrative kind only for whole pages.

### D2D notes

Composed of `Icon`, two `Label`s and a `Button` in a vertical `StackLayout`; the fade drives `Control.Opacity`.
```

- [ ] **Step 4: Build, capture and look**

Run: `tools/app.sh demo stop`, then `tools/build.sh samples/Darkraise.Win32UIDemo/Darkraise.Win32UIDemo.csproj`, then `tools/capture.sh --mode dark,light "EmptyState"`.
Expected: the build succeeds and the capture prints two PNG paths. Open both: four framed panes, each centred, icons sized 20/48 as described, text muted, hint subtle, buttons Secondary, nothing clipped, in both themes. Fix and re-capture anything that differs.

- [ ] **Step 5: Format and commit**

```bash
csharpier format src/Darkraise.Win32UI/Builder/View.EmptyState.cs samples/Darkraise.Win32UIDemo/Demos/FeedbackDemos.cs
git add src/Darkraise.Win32UI/Builder/View.EmptyState.cs samples/Darkraise.Win32UIDemo/Demos/FeedbackDemos.cs docs/win32ui/design/feedback.md
git commit -m "docs(design): add EmptyState demo and section"
```

---

### Task 16: FilterChip factory, demo and design doc

**Files:**
- Create: `src/Darkraise.Win32UI/Builder/View.FilterChip.cs`
- Modify: `samples/Darkraise.Win32UIDemo/Demos/SelectionDemos.cs` (one `Entry`, one `BuildFilterChip()` method)
- Modify: `docs/win32ui/design/selection.md:539-641` (the FilterChip section)

**Interfaces:**
- Consumes: View partial, FilterChip, FilterChipGroup
- Produces: the `FilterChip` demo page

**Items:** 7

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 1 - coupling 1 - risk 0 = 3

- [ ] **Step 1: Add the factories**

Create `src/Darkraise.Win32UI/Builder/View.FilterChip.cs`:

```csharp
namespace Darkraise.Win32UI.Builder;

using Darkraise.Win32UI.Controls;

public static partial class View
{
    /// <summary>Creates a filter chip in the given mode.</summary>
    public static Controls.FilterChip FilterChip(string text, FilterChipMode mode = FilterChipMode.Filter, bool selected = false) =>
        new()
        {
            Text = text,
            Mode = mode,
            IsSelected = selected,
        };

    /// <summary>Creates a wrapping bar of filter chips; single selection makes it a radio group.</summary>
    public static Controls.FilterChipGroup FilterChipGroup(bool singleSelection, params Controls.FilterChip[] chips)
    {
        var group = new Controls.FilterChipGroup { SingleSelection = singleSelection };
        foreach (var chip in chips)
            group.AddChip(chip);
        return group;
    }
}
```

- [ ] **Step 2: Add the demo page**

In `samples/Darkraise.Win32UIDemo/Demos/SelectionDemos.cs`, add to `Entries()`:

```csharp
        yield return new Entry(
            "FilterChip",
            IconKind.Funnel,
            () =>
                Page(
                    "FilterChip",
                    "Standalone pills that toggle, remove or open filter facets in a filter bar.",
                    BuildFilterChip()
                )
        );
```

and the builder:

```csharp
    private static Control BuildFilterChip()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };

        stack.Add(
            Section(
                "Filter (toggle, several at once)",
                """
                View.FilterChipGroup(false,
                    new FilterChip { Text = "Images", Count = 12 },
                    new FilterChip { Text = "Audio", Count = 3 },
                    new FilterChip { Text = "Video", IsSelected = true })
                """,
                View.FilterChipGroup(
                    false,
                    new FilterChip { Text = "Images", Count = 12 },
                    new FilterChip { Text = "Audio", Count = 3 },
                    new FilterChip { Text = "Video", IsSelected = true }
                )
            )
        );

        stack.Add(
            Section(
                "Choice (one selected, arrows move)",
                """
                View.FilterChipGroup(true,
                    new FilterChip { Text = "All", Mode = FilterChipMode.Choice, IsSelected = true, Count = 15 },
                    new FilterChip { Text = "Images", Mode = FilterChipMode.Choice, Count = 12 },
                    new FilterChip { Text = "Audio", Mode = FilterChipMode.Choice, Count = 3 })
                """,
                View.FilterChipGroup(
                    true,
                    new FilterChip { Text = "All", Mode = FilterChipMode.Choice, IsSelected = true, Count = 15 },
                    new FilterChip { Text = "Images", Mode = FilterChipMode.Choice, Count = 12 },
                    new FilterChip { Text = "Audio", Mode = FilterChipMode.Choice, Count = 3 }
                )
            )
        );

        var active = new FilterChipGroup();
        foreach (var label in new[] { "Owner: Alice", "Type: PNG", "Size: Large" })
        {
            var chip = new FilterChip { Text = label, Mode = FilterChipMode.Removable };
            chip.RemoveRequested += () => active.RemoveChip(chip);
            active.AddChip(chip);
        }
        stack.Add(
            Section(
                "Removable (active filters)",
                """
                var chip = new FilterChip { Text = "Owner: Alice", Mode = FilterChipMode.Removable };
                chip.RemoveRequested += () => group.RemoveChip(chip);
                group.AddChip(chip);
                """,
                active
            )
        );

        var owner = new FilterChip { Text = "Owner: Alice", Mode = FilterChipMode.Dropdown, Menu = new DropdownMenu() };
        owner.Menu!.AddItem("Alice", null, () => owner.Text = "Owner: Alice");
        owner.Menu.AddItem("Bob", null, () => owner.Text = "Owner: Bob");
        stack.Add(
            Section(
                "Assist and dropdown",
                """
                new FilterChip { Text = "Add filter", Mode = FilterChipMode.Assist, Icon = IconKind.Funnel }
                new FilterChip { Text = "Owner: Alice", Mode = FilterChipMode.Dropdown, Menu = menu }
                """,
                WrapRow(new FilterChip { Text = "Add filter", Mode = FilterChipMode.Assist, Icon = IconKind.Funnel }, owner)
            )
        );

        stack.Add(
            Section(
                "States",
                """
                new FilterChip { Text = "Disabled", Enabled = false }
                new FilterChip { Text = "Disabled, selected", IsSelected = true, Enabled = false }
                new FilterChip { Text = "Loading", IsBusy = true }
                """,
                WrapRow(
                    new FilterChip { Text = "Disabled", Enabled = false },
                    new FilterChip { Text = "Disabled, selected", IsSelected = true, Enabled = false },
                    new FilterChip { Text = "Loading", IsBusy = true }
                )
            )
        );

        stack.Add(
            Section(
                "Dense (toolbar rows)",
                """
                new FilterChip { Text = "Mine", Dense = true, IsSelected = true }
                """,
                WrapRow(
                    new FilterChip { Text = "Mine", Dense = true, IsSelected = true },
                    new FilterChip { Text = "Starred", Dense = true },
                    new FilterChip { Text = "Shared", Dense = true }
                )
            )
        );
        return stack;
    }
```

Adapt the `DropdownMenu.AddItem` call to its real parameters if they differ, and match the file's usings (`Darkraise.Win32UI.Builder` for `View`).

- [ ] **Step 3: Update the design-doc section**

In `docs/win32ui/design/selection.md`'s FilterChip section:

1. Replace the status line `_Status: proposed — spec-complete, not yet implemented. …_` with `_Status: shipped (`FilterChip`, `FilterChipGroup`)._`.
2. In Anatomy, replace "the radius is clamped to height/2 (a pill silhouette, not a `Radius*` step)" with "`RadiusPill`, a pill silhouette".
3. In the Selected row of States, replace "a 16px leading check may fade in (150ms) to double-encode beyond color" with "a 16px leading check fades in (150ms) in Filter, Removable and Choice modes, so selection is never colour alone".
4. In Motion, replace the Remove bullet with: "Remove: the chip fades out over 150ms, then the bar re-flows instantly (no scale: the framework has no render-scale transform)."
5. In Anatomy's trailing slot, add after the count segment: "(the count shows in Filter and Choice modes)".
6. Add under Variants & sizes: "`FilterChipGroup` hosts the chips in a wrapping bar; with `SingleSelection` it is the Choice group — one tab stop, arrows move selection and focus together."

- [ ] **Step 4: Build, capture and look**

Run: `tools/app.sh demo stop`, `tools/build.sh samples/Darkraise.Win32UIDemo/Darkraise.Win32UIDemo.csproj`, `tools/capture.sh --mode dark,light "FilterChip"`.
Expected: two PNGs. Open both: pills at 32px (24px dense), selected chips with the 14% fill, Primary border and a check, counts muted, the × and chevron glyphs visible, disabled chips dimmed, nothing clipped, in both themes.

- [ ] **Step 5: Format and commit**

```bash
csharpier format src/Darkraise.Win32UI/Builder/View.FilterChip.cs samples/Darkraise.Win32UIDemo/Demos/SelectionDemos.cs
git add src/Darkraise.Win32UI/Builder/View.FilterChip.cs samples/Darkraise.Win32UIDemo/Demos/SelectionDemos.cs docs/win32ui/design/selection.md
git commit -m "docs(design): add FilterChip demo and section"
```

---

### Task 17: SplitButton factory, demo and design doc

**Files:**
- Create: `src/Darkraise.Win32UI/Builder/View.SplitButton.cs`
- Modify: `samples/Darkraise.Win32UIDemo/Demos/ButtonsDemos.cs` (one `Entry`, one `BuildSplitButton()` method)
- Modify: `docs/win32ui/design/actions.md` (restore the SplitButton section; repoint the two "compose a `Button` with a `DropdownMenu`" passages near lines 107-111 and 133)

**Interfaces:**
- Consumes: View partial, SplitButton
- Produces: the `SplitButton` demo page

**Items:** 1

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 1 - coupling 1 - risk 0 = 3

- [ ] **Step 1: Add the factory**

Create `src/Darkraise.Win32UI/Builder/View.SplitButton.cs`:

```csharp
namespace Darkraise.Win32UI.Builder;

using Darkraise.Win32UI.Controls;

public static partial class View
{
    /// <summary>Creates a split button: a default action fused with a menu of alternatives.</summary>
    public static Controls.SplitButton SplitButton(string text, SplitButtonVariant variant = SplitButtonVariant.Primary) =>
        new() { Text = text, Variant = variant };
}
```

- [ ] **Step 2: Add the demo page**

In `samples/Darkraise.Win32UIDemo/Demos/ButtonsDemos.cs`, add to `Entries()`:

```csharp
        yield return new Entry(
            "SplitButton",
            IconKind.ChevronDown,
            () =>
                Page(
                    "SplitButton",
                    "A default action fused with a chevron that opens its alternatives.",
                    BuildSplitButton()
                )
        );
```

and the builder:

```csharp
    private static Control BuildSplitButton()
    {
        static SplitButton Save(SplitButtonVariant variant = SplitButtonVariant.Primary, ButtonSize size = ButtonSize.Md)
        {
            var split = new SplitButton { Text = "Save", Variant = variant, Size = size, ChevronTooltip = "More save options" };
            split.Menu.AddItem("Save as…", null, () => { });
            split.Menu.AddItem("Save all", null, () => { });
            return split;
        }

        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };
        stack.Add(
            Section(
                "Primary and Secondary",
                """
                var split = new SplitButton { Text = "Save", ChevronTooltip = "More save options" };
                split.Menu.AddItem("Save as…", null, SaveAs);
                split.Menu.AddItem("Save all", null, SaveAll);
                """,
                Row(Save(), Save(SplitButtonVariant.Secondary))
            )
        );
        stack.Add(
            Section(
                "Sizes",
                """
                new SplitButton { Text = "Save", Size = ButtonSize.Sm }
                """,
                Row(Save(size: ButtonSize.Sm), Save(), Save(size: ButtonSize.Lg))
            )
        );

        var run = new SplitButton { Text = "Run", Icon = IconKind.Play, ChevronTooltip = "More run options" };
        run.Menu.AddItem("Run without debugging", null, () => { });
        run.Menu.AddItem("Profile", null, () => { });
        stack.Add(
            Section(
                "With an icon",
                """
                new SplitButton { Text = "Run", Icon = IconKind.Play }
                """,
                Row(run)
            )
        );

        var busy = Save();
        busy.IsBusy = true;
        var disabled = Save();
        disabled.Enabled = false;
        stack.Add(
            Section(
                "Busy and disabled",
                """
                split.IsBusy = true;   // the chevron stays live
                split.Enabled = false; // both segments
                """,
                Row(busy, disabled)
            )
        );
        return stack;
    }
```

- [ ] **Step 3: Restore and update the design-doc section**

1. Extract the old section: `git show ef14ffef^:docs/win32ui/design/actions.md > "$TMPDIR/actions-old.md"` (any scratch path), and copy everything from its `## SplitButton` heading up to, not including, the next `## ` heading (`## Toggle`).
2. Paste it into `docs/win32ui/design/actions.md` at the same position: directly before the current `## Toggle` heading.
3. Add the status line under the heading: `_Status: shipped (`SplitButton`, `View.SplitButton`)._`.
4. Find the passages that say to "compose a `Button` with a `DropdownMenu`" (around lines 107-111 and 133 before the paste) and change them to point to SplitButton, for example "use `SplitButton` (a default action fused with a `DropdownMenu`)".
5. In the restored Keyboard & accessibility paragraph, replace "opens the menu with its first row highlighted" with "opens the menu; Down then highlights its first row (DropdownMenu has no keyboard-open highlight)".

- [ ] **Step 4: Build, capture and look**

Run: `tools/app.sh demo stop`, `tools/build.sh samples/Darkraise.Win32UIDemo/Darkraise.Win32UIDemo.csproj`, `tools/capture.sh --mode dark,light "SplitButton"`.
Expected: two PNGs. Open both: each split button reads as one silhouette with a 1px seam (on-colour on Primary, `Border` on Secondary), the chevron square at each size, the busy action showing its spinner, the disabled one dimmed, in both themes.

- [ ] **Step 5: Format and commit**

```bash
csharpier format src/Darkraise.Win32UI/Builder/View.SplitButton.cs samples/Darkraise.Win32UIDemo/Demos/ButtonsDemos.cs
git add src/Darkraise.Win32UI/Builder/View.SplitButton.cs samples/Darkraise.Win32UIDemo/Demos/ButtonsDemos.cs docs/win32ui/design/actions.md
git commit -m "docs(design): add SplitButton demo and section"
```

---

### Task 18: RangeSlider factory, demo and design doc

**Files:**
- Create: `src/Darkraise.Win32UI/Builder/View.RangeSlider.cs`
- Modify: `samples/Darkraise.Win32UIDemo/Demos/RangeDemos.cs` (one `Entry`, one `BuildRangeSlider()` method)
- Modify: `docs/win32ui/design/range-pickers.md:112-205` (the RangeSlider section)

**Interfaces:**
- Consumes: View partial, RangeSlider
- Produces: the `RangeSlider` demo page

**Items:** 5

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 1 - coupling 1 - risk 0 = 3

- [ ] **Step 1: Add the factory**

Create `src/Darkraise.Win32UI/Builder/View.RangeSlider.cs`:

```csharp
namespace Darkraise.Win32UI.Builder;

using Darkraise.Win32UI.Controls;

public static partial class View
{
    /// <summary>Creates a two-thumb range slider over [min, max] with the band set to [low, high].</summary>
    public static Controls.RangeSlider RangeSlider(double min, double max, double low, double high, double step = 1) =>
        new()
        {
            Min = min,
            Max = max,
            Step = step,
            Low = low,
            High = high,
        };
}
```

- [ ] **Step 2: Add the demo page**

In `samples/Darkraise.Win32UIDemo/Demos/RangeDemos.cs`, add to `Entries()` after the Slider entry:

```csharp
        yield return new Entry(
            "RangeSlider",
            IconKind.SlidersHorizontal,
            () => Page("RangeSlider", "Two thumbs selecting a low–high band on one track.", BuildRangeSlider())
        );
```

and the builder:

```csharp
    private static Control BuildRangeSlider()
    {
        static Control WithReadout(RangeSlider slider, string unit)
        {
            var readout = new Label { TextColor = ThemeColor.Muted };
            void Update() => readout.Text = $"{unit}{slider.Low:0} – {unit}{slider.High:0}";
            slider.ValueChanged += Update;
            Update();
            var row = new LPC.StackPanel { Gap = LPC.StackGap.Sm };
            row.Add(slider);
            row.Add(readout);
            return row;
        }

        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };
        stack.Add(
            Section(
                "Default, with a readout",
                """
                new RangeSlider { Min = 0, Max = 200, Low = 40, High = 120, Width = 320 }
                """,
                WithReadout(new RangeSlider { Min = 0, Max = 200, Low = 40, High = 120, Width = 320 }, "$")
            )
        );
        stack.Add(
            Section(
                "Value tooltips (they merge when the thumbs meet)",
                """
                new RangeSlider { Low = 45, High = 55, ShowValueTooltip = true, Width = 320 }
                """,
                new RangeSlider { Low = 45, High = 55, ShowValueTooltip = true, Width = 320 }
            )
        );
        stack.Add(
            Section(
                "Stepped, with ticks",
                """
                new RangeSlider { Step = 10, Low = 20, High = 70, ShowTicks = true, Size = RangeSliderSize.Lg, Width = 320 }
                """,
                new RangeSlider { Step = 10, Low = 20, High = 70, ShowTicks = true, Size = RangeSliderSize.Lg, Width = 320 }
            )
        );
        stack.Add(
            Section(
                "Minimum gap",
                """
                new RangeSlider { Low = 30, High = 50, MinGap = 20, Width = 320 }
                """,
                new RangeSlider { Low = 30, High = 50, MinGap = 20, Width = 320 }
            )
        );
        stack.Add(
            Section(
                "Small, vertical and disabled",
                """
                new RangeSlider { Size = RangeSliderSize.Sm, Width = 200 }
                new RangeSlider { Orientation = Orientation.Vertical, Height = 160 }
                new RangeSlider { Enabled = false, Width = 200 }
                """,
                Row(
                    new RangeSlider { Size = RangeSliderSize.Sm, Low = 25, High = 75, Width = 200 },
                    new RangeSlider { Orientation = Orientation.Vertical, Low = 20, High = 60, Height = 160 },
                    new RangeSlider { Enabled = false, Low = 25, High = 75, Width = 200 }
                )
            )
        );
        return stack;
    }
```

- [ ] **Step 3: Update the design-doc section**

In `docs/win32ui/design/range-pickers.md`'s RangeSlider section:

1. Replace `_Status: proposed — spec-complete, not yet implemented. Shares the Slider track/thumb machinery._` with `_Status: shipped (`RangeSlider`, `View.RangeSlider`). Shares the Slider rail, thumb and bubble painting (`SliderPainter`)._`.
2. In Anatomy's Hit box bullet, replace "instead pointer-down grabs the **nearer** thumb and begins its drag" with "instead pointer-down grabs the **nearer** thumb, which eases to the press point over 150ms and then follows the drag".
3. In States, replace the Invalid row's recipe with "Not shipped — a paired field owns validation."
4. In Motion, replace "Programmatic changes tween the moved end(s) over 150ms; reduced motion applies them instantly (the tooltip still shows)." with "Programmatic changes apply at once."
5. In D2D notes, replace "The merged tooltip is a single overlay window repositioned to the band midpoint; dismiss it on capture loss, not just mouse-up." with "The merged tooltip is painted inside the control at the band midpoint, like Slider's value bubble; it hides on capture loss, not just mouse-up."

- [ ] **Step 4: Build, capture and look**

Run: `tools/app.sh demo stop`, `tools/build.sh samples/Darkraise.Win32UIDemo/Darkraise.Win32UIDemo.csproj`, `tools/capture.sh --mode dark,light "RangeSlider"`.
Expected: two PNGs. Open both: the band drawn only between the thumbs, both thumbs with a visible stroke, the readout "$40 – $120", tick dots on the stepped slider, the vertical slider with low at the bottom, the disabled one dimmed, in both themes. Tooltips show only while dragging or focused, so the capture does not show them.

- [ ] **Step 5: Format and commit**

```bash
csharpier format src/Darkraise.Win32UI/Builder/View.RangeSlider.cs samples/Darkraise.Win32UIDemo/Demos/RangeDemos.cs
git add src/Darkraise.Win32UI/Builder/View.RangeSlider.cs samples/Darkraise.Win32UIDemo/Demos/RangeDemos.cs docs/win32ui/design/range-pickers.md
git commit -m "docs(design): add RangeSlider demo and section"
```

---

### Task 19: Breadcrumb factory, demo and design doc

**Files:**
- Create: `src/Darkraise.Win32UI/Builder/View.Breadcrumb.cs`
- Modify: `samples/Darkraise.Win32UIDemo/Demos/NavigationDemos.cs` (one `Entry`, one `BuildBreadcrumb()` method)
- Modify: `docs/win32ui/design/navigation.md` (append the Breadcrumb section)

**Interfaces:**
- Consumes: View partial, Breadcrumb
- Produces: the `Breadcrumb` demo page

**Items:** 2

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 1 - coupling 1 - risk 0 = 3

- [ ] **Step 1: Add the factory**

Create `src/Darkraise.Win32UI/Builder/View.Breadcrumb.cs`:

```csharp
namespace Darkraise.Win32UI.Builder;

using Darkraise.Win32UI.Controls;

public static partial class View
{
    /// <summary>Creates a breadcrumb trail from labels; the last label is the current page.</summary>
    public static Controls.Breadcrumb Breadcrumb(params string[] labels) =>
        new() { Items = [.. labels.Select(label => new BreadcrumbItem(label))] };
}
```

- [ ] **Step 2: Add the demo page**

In `samples/Darkraise.Win32UIDemo/Demos/NavigationDemos.cs`, add to `Entries()`:

```csharp
        yield return new Entry(
            "Breadcrumb",
            IconKind.ChevronRight,
            () =>
                Page(
                    "Breadcrumb",
                    "A trail of clickable ancestors; the middle collapses into a menu when space runs out.",
                    BuildBreadcrumb()
                )
        );
```

and the builder:

```csharp
    private static Control BuildBreadcrumb()
    {
        var clicked = new Label { Text = "Click a segment", TextColor = ThemeColor.Muted };
        var trail = new Breadcrumb
        {
            Items =
            [
                new BreadcrumbItem("Home", IconKind.House),
                new BreadcrumbItem("Projects"),
                new BreadcrumbItem("Darkraise"),
                new BreadcrumbItem("Controls"),
            ],
        };
        trail.ItemClicked += item => clicked.Text = $"Clicked: {item.Label}";
        var basic = new LPC.StackPanel { Gap = LPC.StackGap.Sm };
        basic.Add(trail);
        basic.Add(clicked);

        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };
        stack.Add(
            Section(
                "Trail with a root icon",
                """
                var trail = new Breadcrumb { Items = [new("Home", IconKind.House), new("Projects"), new("Darkraise"), new("Controls")] };
                trail.ItemClicked += item => Navigate(item);
                """,
                basic
            )
        );
        stack.Add(
            Section(
                "Collapsed into a menu when narrow",
                """
                new Breadcrumb { Items = eightLevels, Width = 280 }
                """,
                new Breadcrumb
                {
                    Width = 280,
                    Items = [.. Enumerable.Range(1, 8).Select(i => new BreadcrumbItem($"Level {i}"))],
                }
            )
        );
        stack.Add(
            Section(
                "Long labels are middle-truncated",
                """
                new Breadcrumb { Items = [new("Reports"), new("Quarterly revenue summary for the northern region"), new("Q3")] }
                """,
                new Breadcrumb
                {
                    Items =
                    [
                        new BreadcrumbItem("Reports"),
                        new BreadcrumbItem("Quarterly revenue summary for the northern region"),
                        new BreadcrumbItem("Q3"),
                    ],
                }
            )
        );
        stack.Add(
            Section(
                "Small",
                """
                new Breadcrumb { Size = BreadcrumbSize.Sm, Items = … }
                """,
                new Breadcrumb
                {
                    Size = BreadcrumbSize.Sm,
                    Items = [new BreadcrumbItem("Jobs"), new BreadcrumbItem("Overview")],
                }
            )
        );
        return stack;
    }
```

- [ ] **Step 3: Write the design-doc section**

Append to `docs/win32ui/design/navigation.md`:

```markdown
## Breadcrumb

_Status: shipped (`Breadcrumb`, `View.Breadcrumb`). The file dialog's internal `BreadcrumbBar` (modals.md) shares its
collapse algorithm but keeps its own anatomy._

### Purpose & when to use

Shows where the current page sits in a hierarchy and lets the user jump to any ancestor: drill-down admin screens, file
and folder paths, document outlines, an app bar's "Jobs › Overview". Don't use it for a flat set of peers (that is
`TabControl` or `SegmentedControl`) or for step progress (that is `Steps`).

### Anatomy

- **Segments** — text buttons, Body (Md) or Small (Sm), with an optional 16px leading icon. Ancestors in
  `ForegroundMuted`; the last item is the current page, `Foreground` at Emphasis weight, and not clickable.
- **Separators** — a 16px (14px at Sm) chevron-right glyph in `ForegroundSubtle` between segments.
- **Truncation** — a label shows in full up to 160px, then truncates in the middle ("Quarterly…region").
- **Overflow** — when the trail does not fit, the root and the current item stay and the middle collapses into one "…"
  chip that opens a `DropdownMenu` listing the hidden items in trail order.

### Variants & sizes

- **Md** (default) — `Cell` row, Body text, 16px glyphs.
- **Sm** — `CellSm` row, Small text, 14px glyphs; for app bars and dense headers.

### States

| State | Recipe |
|---|---|
| Rest | Ancestors `ForegroundMuted`, current item `Foreground` Emphasis. |
| Hover | The hovered ancestor or "…" chip gets the host's hover step as a `RadiusSm` pill and its text goes `Foreground`. |
| Pressed | Activation happens on release. |
| Focus-visible | A 1px `BorderFocus` rounded rect around the focused segment; mouse focus shows nothing. |
| Disabled | 45% opacity; no hover, no activation. |

### Motion

None of its own; the overflow menu uses the standard menu Pop.

### Content & copy

Each label is the destination's own title, in its own case. Don't add a trailing separator after the current item.

### Keyboard & accessibility

One tab stop. On focus the nearest ancestor is focused; Left and Right move between clickable segments (the "…" chip
included), Home and End go to the first and last; Enter or Space activates. The current item is announced but not
actionable.

### Do / Don't

- **Do** keep the root and the current item visible. **Don't** drop the current item to make room.
- **Do** make every ancestor clickable. **Don't** make the current item a link to itself.

### D2D notes

One control paints every segment; the collapse algorithm (`BreadcrumbCollapse`) is shared with the file dialog. Hit
testing, painting and keyboard focus all read the same slot geometry.
```

- [ ] **Step 4: Build, capture and look**

Run: `tools/app.sh demo stop`, `tools/build.sh samples/Darkraise.Win32UIDemo/Darkraise.Win32UIDemo.csproj`, `tools/capture.sh --mode dark,light "Breadcrumb"`.
Expected: two PNGs. Open both: chevrons subtle, ancestors muted, the current item in Emphasis, the 280px trail collapsed to "Level 1 › … › Level 8" (with as many tail levels as fit), the long label middle-truncated, the Sm row shorter, in both themes.

- [ ] **Step 5: Format and commit**

```bash
csharpier format src/Darkraise.Win32UI/Builder/View.Breadcrumb.cs samples/Darkraise.Win32UIDemo/Demos/NavigationDemos.cs
git add src/Darkraise.Win32UI/Builder/View.Breadcrumb.cs samples/Darkraise.Win32UIDemo/Demos/NavigationDemos.cs docs/win32ui/design/navigation.md
git commit -m "docs(design): add Breadcrumb demo and section"
```

---

### Task 20: CommandPalette factory, demo and design doc

**Files:**
- Create: `src/Darkraise.Win32UI/Builder/View.CommandPalette.cs`
- Modify: `samples/Darkraise.Win32UIDemo/Demos/OverlayDemos.cs` (one `Entry`, one `BuildCommandPalette()` method, one private demo source class)
- Modify: `docs/win32ui/design/overlays.md` (append the CommandPalette section)
- Modify: `docs/win32ui/design/layout.md` (the Label match-highlight passage near lines 483-487 only)

**Interfaces:**
- Consumes: View partial, CommandPalette
- Produces: the `CommandPalette` demo page

**Items:** 3

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 1 - coupling 1 - risk 0 = 3

- [ ] **Step 1: Add the factory**

Create `src/Darkraise.Win32UI/Builder/View.CommandPalette.cs`:

```csharp
namespace Darkraise.Win32UI.Builder;

using Darkraise.Win32UI.Controls;

public static partial class View
{
    /// <summary>Creates a command palette over the given sources; open it with <see cref="Controls.CommandPalette.Open"/>.</summary>
    public static Controls.CommandPalette CommandPalette(params ICommandPaletteSource[] sources)
    {
        var palette = new Controls.CommandPalette();
        foreach (var source in sources)
            palette.Sources.Add(source);
        return palette;
    }
}
```

- [ ] **Step 2: Add the demo page**

In `samples/Darkraise.Win32UIDemo/Demos/OverlayDemos.cs`, add to `Entries()`:

```csharp
        yield return new Entry(
            "CommandPalette",
            IconKind.Command,
            () =>
                Page(
                    "CommandPalette",
                    "A Ctrl+K overlay that fuzzy-filters commands and files into a grouped, keyboard-driven list.",
                    BuildCommandPalette()
                )
        );
```

and, in the same class:

```csharp
    private sealed class DemoSource(string? prefix, string title, string placeholder, int delayMs, CommandPaletteItem[] items)
        : ICommandPaletteSource
    {
        public string? Prefix => prefix;
        public string Title => title;
        public string Placeholder => placeholder;

        public async Task<IReadOnlyList<CommandPaletteItem>> GetItemsAsync(CancellationToken cancellationToken = default)
        {
            if (delayMs > 0)
                await Task.Delay(delayMs, cancellationToken);
            return items;
        }
    }

    private static Control BuildCommandPalette()
    {
        var last = new Label { Text = "Nothing chosen yet", TextColor = ThemeColor.Muted };
        CommandPaletteItem Command(string label, string group, string? shortcut = null) =>
            new(label) { Group = group, Shortcut = shortcut, Invoke = () => last.Text = $"Ran: {label}" };
        CommandPaletteItem File(string name, string folder) =>
            new(name) { Detail = folder, Icon = IconKind.FileText, Invoke = () => last.Text = $"Opened: {name}" };

        var commands = new DemoSource(
            ">",
            "Commands",
            "Type a command",
            0,
            [
                Command("Save", "File", "Ctrl+S"),
                Command("Save all", "File", "Ctrl+K S"),
                Command("Close editor", "File", "Ctrl+W"),
                Command("Toggle theme", "View"),
                Command("Go to definition", "Go", "F12"),
                Command("Open settings", "Preferences", "Ctrl+,"),
            ]
        );
        var files = new DemoSource(
            null,
            "Files",
            "Search files by name (type > for commands)",
            300,
            [
                File("Breadcrumb.cs", "src/Darkraise.Win32UI/Controls"),
                File("CommandPalette.cs", "src/Darkraise.Win32UI/Controls"),
                File("FuzzyMatcher.cs", "src/Darkraise/Text/Matching"),
                File("README.md", "docs/win32ui/design"),
            ]
        );
        var palette = new CommandPalette();
        palette.Sources.Add(files);
        palette.Sources.Add(commands);

        var open = new Button { Text = "Open command palette", Icon = IconKind.Command };
        open.Click += () => palette.Open(Window.MainWindow ?? throw new InvalidOperationException("The demo has no main window."));
        var openCommands = new Button { Text = "Open in command mode", Variant = ButtonVariant.Secondary };
        openCommands.Click += () => palette.Open(Window.MainWindow!, ">");

        var page = new PalettePage(palette) { Gap = LPC.StackGap.Lg };
        page.Add(
            Section(
                "Files by default, commands after >",
                """
                var palette = new CommandPalette();
                palette.Sources.Add(filesSource);     // Prefix null: the default
                palette.Sources.Add(commandsSource);  // Prefix ">"
                palette.Open(window);                 // from the app's own Ctrl+K
                palette.Open(window, ">");            // from its Ctrl+Shift+P
                """,
                Row(open, openCommands, last)
            )
        );
        return page;
    }

    /// <summary>Lets <c>tools/capture.sh --state files,commands</c> capture the open palette.</summary>
    private sealed class PalettePage(CommandPalette palette) : LPC.StackPanel, ICaptureStates
    {
        public IReadOnlyList<string> States { get; } = ["files", "commands"];

        public async Task EnterAsync(string state)
        {
            palette.Close();
            palette.Open(Window.MainWindow!, state == "commands" ? ">sa" : null);
            await Task.Delay(400);
        }
    }
```

- [ ] **Step 3: Write the design-doc sections**

Append to `docs/win32ui/design/overlays.md`:

```markdown
## CommandPalette

_Status: shipped (`CommandPalette`, `ICommandPaletteSource`, `CommandPaletteItem`, `View.CommandPalette`; matching by
`Darkraise.Text.Matching.FuzzyMatcher`)._

### Purpose & when to use

The go-anywhere overlay: one field that fuzzy-filters commands, files, pages or records from several sources into a
ranked, grouped list. Open it from the app's own shortcut (Ctrl+K, or Ctrl+Shift+P for commands); the framework binds
none. Don't use it for a short fixed list (that is `DropdownMenu`) or as a search results page.

### Anatomy

- A topmost overlay with the modal scrim and backdrop blur.
- **Card** — 640 wide (narrower windows keep a `SpacingLg` gutter), its top edge at 20% of the window height, at most
  420 tall, painted like a `ModalDialog` card.
- **Search field** — a `Cell` `TextBox` at the top; its placeholder is the active source's.
- **Status line** — Caption `ForegroundMuted`: "Loading…", "No matching results", or "200 of 1,340".
- **Rows** — `Cell` tall: a 16px icon, the label with every matched run in `Primary` on a `HighlightFill` pill (layout.md,
  Label match highlight), a muted detail, and the shortcut right-aligned in `ForegroundMuted` text (not `Kbd` caps).
- **Group headers** — Caption `ForegroundSubtle`, shown only when the results span more than one group.

### Variants & sizes

One size. Sources choose the content: the source with no prefix is the default; typing another source's prefix (such
as ">") switches to it, and the prefix is not matched.

### States

| State | Recipe |
|---|---|
| Loading | The status line reads "Loading…" until the source's items arrive (once per opening). |
| Results | The first row is highlighted after every query change; the highlighted row has the `Surface3` menu pill. |
| Empty | "No matching results". |
| Error | The source's error message in the status line, no rows. |

### Motion

Opens and closes with the overlay fade; rows do not animate.

### Content & copy

Labels are commands in verb form ("Save all") or the item's own name. Details are context, not repetition.

### Keyboard & accessibility

Focus goes to the search field and is trapped in the overlay. Up and Down move the highlight and wrap; Page Up and Page
Down move by the visible page; Enter runs the highlighted row and closes; Esc closes. Closing returns focus to where it
was before opening. A click outside the card closes it.

### Do / Don't

- **Do** give every command its shortcut text. **Don't** render shortcuts as `Kbd` caps in the rows.
- **Do** load a large source once per opening. **Don't** reload on every keystroke.

### D2D notes

Matching is `FuzzyMatcher` (case-insensitive subsequence, best alignment, word-boundary and camelCase bonuses); rows
draw their spans with the same painter as `Highlight.Ranges`.
```

In `docs/win32ui/design/layout.md`, in the Label match-highlight passage (around lines 483-487), add one sentence: "`Highlight.Ranges` draws several runs for a fuzzy match; the command palette's rows use the same painter."

- [ ] **Step 4: Build, capture, open the palette and look**

Run: `tools/app.sh demo stop`, `tools/build.sh samples/Darkraise.Win32UIDemo/Darkraise.Win32UIDemo.csproj`, `tools/capture.sh --mode dark,light "CommandPalette"`.
Expected: two PNGs of the page with its buttons. Then run `tools/capture.sh --mode dark,light --state files,commands "CommandPalette"` and open the four PNGs it prints: "files" shows the open card at 20% height over the scrim with the four files, their muted folder details and file icons (the 300 ms load has finished within the state's 400 ms); "commands" shows the search field reading ">sa", the rows "Save" and "Save all" under a "File" header only if more than one group matched, every matched run on a highlight pill, and the shortcuts right-aligned in muted text. Check both themes.

- [ ] **Step 5: Format and commit**

```bash
csharpier format src/Darkraise.Win32UI/Builder/View.CommandPalette.cs samples/Darkraise.Win32UIDemo/Demos/OverlayDemos.cs
git add src/Darkraise.Win32UI/Builder/View.CommandPalette.cs samples/Darkraise.Win32UIDemo/Demos/OverlayDemos.cs docs/win32ui/design/overlays.md docs/win32ui/design/layout.md
git commit -m "docs(design): add CommandPalette demo and section"
```

---

### Task 21: Kbd cap painter

**Files:**
- Create: `src/Darkraise.Win32UI/Controls/KbdCapPainter.cs`
- Modify: `src/Darkraise.Win32UI/Controls/Kbd.cs:66-152`
- Test: `tests/Darkraise.Win32UI.Tests/KbdCapPainterTests.cs`

**Interfaces:**
- Consumes: none
- Produces: KbdCapPainter (Contracts)

**Items:** 6

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 1 = 4

- [ ] **Step 1: Write the failing tests**

Create `tests/Darkraise.Win32UI.Tests/KbdCapPainterTests.cs`:

```csharp
namespace Darkraise.Win32UI.Tests;

using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class KbdCapPainterTests
{
    public KbdCapPainterTests() => ThemeManager.Initialize();

    [Theory]
    [InlineData(Kbd.KbdSize.Sm)]
    [InlineData(Kbd.KbdSize.Md)]
    [InlineData(Kbd.KbdSize.Lg)]
    public void MeasureMatchesTheKbdControl(Kbd.KbdSize size)
    {
        var kbd = new Kbd { Text = "Ctrl", Size = size };

        Assert.Equal(kbd.Measure(new Layout.Size(400, 100)), KbdCapPainter.Measure("Ctrl", size));
    }

    [Fact]
    public void PaintCapDrawsTheKeycapRecipe()
    {
        var tokens = ThemeManager.Current;
        var ctx = new RecordingDrawingContext();

        KbdCapPainter.PaintCap(ctx, "S", Kbd.KbdSize.Md, 10, 4, 20, 20);

        Assert.Contains(ctx.Rects, r => r.Op == "FillRoundedRect" && r.Color == tokens.Surface3);
        Assert.Contains(ctx.Rects, r => r.Op == "DrawRoundedRect" && r.Color == tokens.BorderHover);
        Assert.Contains(ctx.Rects, r => r.Op == "DrawLine" && r.Color == tokens.BorderSubtle);
        var text = Assert.Single(ctx.Texts);
        Assert.Equal("S", text.Text);
        Assert.Equal(ThemeTokens.FontFamilyMono, text.FontFamily);
        Assert.Equal(tokens.Foreground, text.Color);
    }

    [Fact]
    public void PaintCapUsesAGivenTextColour()
    {
        var ctx = new RecordingDrawingContext();

        KbdCapPainter.PaintCap(ctx, "S", Kbd.KbdSize.Md, 0, 0, 20, 20, ThemeManager.Current.Destructive.Base);

        Assert.Equal(ThemeManager.Current.Destructive.Base, ctx.Texts.Single().Color);
    }
}
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `tools/test.sh --project win32ui KbdCapPainterTests --timeout 600`
Expected: build fails with "The name 'KbdCapPainter' does not exist in the current context".

- [ ] **Step 3: Create the painter**

Create `src/Darkraise.Win32UI/Controls/KbdCapPainter.cs`:

```csharp
namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// The keycap recipe (status.md, Kbd anatomy) for controls that draw caps themselves: a Surface3 cap
/// with a BorderHover outline, a BorderSubtle hairline along the inside bottom edge as its depth cue
/// (never a shadow), and monospace text.
/// </summary>
internal static class KbdCapPainter
{
    internal static float FontSize(Kbd.KbdSize size) =>
        size switch
        {
            Kbd.KbdSize.Sm => ThemeManager.Current.FontSizeCaption,
            Kbd.KbdSize.Md => ThemeManager.Current.FontSizeSmall,
            Kbd.KbdSize.Lg => ThemeManager.Current.FontSizeBody,
            _ => ThemeManager.Current.FontSizeSmall,
        };

    internal static (int X, int Y) Padding(Kbd.KbdSize size) =>
        size switch
        {
            Kbd.KbdSize.Sm => (4, 1),
            Kbd.KbdSize.Md => (6, 2),
            Kbd.KbdSize.Lg => (8, 3),
            _ => (6, 2),
        };

    /// <summary>
    /// The cap's natural size. Measured with the monospace family and bold weight the cap paints with;
    /// the proportional UI font would under-measure the wider monospace glyphs and clip the text.
    /// </summary>
    internal static Size Measure(string text, Kbd.KbdSize size)
    {
        var fontSize = FontSize(size);
        var (padX, padY) = Padding(size);
        if (string.IsNullOrEmpty(text))
            return new Size(padX * 2, (int)fontSize + padY * 2);
        var (tw, th) = ThemeRenderer.MeasureText(
            text,
            ThemeTokens.FontFamilyMono,
            fontSize,
            fontWeight: ThemeManager.Current.FontWeightBold
        );
        return new Size((int)Math.Ceiling(tw) + padX * 2, (int)Math.Ceiling(th) + padY * 2);
    }

    internal static void PaintText(IDrawingContext ctx, string text, Kbd.KbdSize size, Color color, float x, float y, float w, float h) =>
        ctx.DrawText(text, ThemeTokens.FontFamilyMono, FontSize(size), fontStyle: 1, color, x, y, w, h, hAlign: 1, vAlign: 1);

    /// <summary>The 1px hairline just inside the bottom border, inset by RadiusSm to clear the corner arcs.</summary>
    internal static void PaintHairline(IDrawingContext ctx, float x, float y, float w, float h)
    {
        var tokens = ThemeManager.Current;
        float line = y + h - 1.5f;
        ctx.DrawLine(x + tokens.RadiusSm, line, x + w - tokens.RadiusSm, line, tokens.BorderSubtle, 1f);
    }

    internal static void PaintCap(
        IDrawingContext ctx,
        string text,
        Kbd.KbdSize size,
        float x,
        float y,
        float w,
        float h,
        Color? textColor = null
    )
    {
        var tokens = ThemeManager.Current;
        ctx.FillRoundedRect(x, y, w, h, tokens.RadiusSm, tokens.Surface3);
        ctx.DrawRoundedRect(x + 0.5f, y + 0.5f, w - 1f, h - 1f, tokens.RadiusSm, tokens.BorderHover, 1f);
        PaintHairline(ctx, x, y, w, h);
        PaintText(ctx, text, size, textColor ?? tokens.Foreground, x, y, w, h);
    }
}
```

- [ ] **Step 4: Make Kbd use it**

In `src/Darkraise.Win32UI/Controls/Kbd.cs`:

1. In `OnPaintForeground`, replace the two lines `float y = Height - 1.5f;` and `ctx.DrawLine(Tokens.RadiusSm, y, Width - Tokens.RadiusSm, y, Tokens.BorderSubtle, 1f);` with `KbdCapPainter.PaintHairline(ctx, 0, 0, Width, Height);`, keeping the comment above them.
2. In `OnPaintContent`, after the empty-text return, replace the `ctx.DrawText(...)` call and the `fontSize` local with `KbdCapPainter.PaintText(ctx, Text, Size, Tokens.Foreground, contentArea.X, contentArea.Y, contentArea.Width, contentArea.Height);` (keep the comment about the monospace family).
3. Replace the body of `MeasureOverride` with:

```csharp
        if (HasExplicitWidth && HasExplicitHeight)
            return new Layout.Size(AuthoredWidth, AuthoredHeight);
        var natural = KbdCapPainter.Measure(Text, Size);
        return new Layout.Size(
            HasExplicitWidth ? AuthoredWidth : natural.Width,
            HasExplicitHeight ? AuthoredHeight : natural.Height
        );
```

4. Delete `FontSizeFor` and `PaddingFor`.

- [ ] **Step 5: Run the new and the existing Kbd tests**

Run: `tools/test.sh --project win32ui KbdCapPainterTests --timeout 600`, then `tools/test.sh --project win32ui KbdTests --no-build --timeout 600`
Expected: 5 passed; every existing `KbdTests` test passes unchanged.

- [ ] **Step 6: Check warnings and format**

Run: `csharpier format src/Darkraise.Win32UI/Controls/KbdCapPainter.cs src/Darkraise.Win32UI/Controls/Kbd.cs tests/Darkraise.Win32UI.Tests/KbdCapPainterTests.cs && tools/warnings.sh win32ui src/Darkraise.Win32UI/Controls/Kbd`
Expected: no warning printed.

- [ ] **Step 7: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/KbdCapPainter.cs src/Darkraise.Win32UI/Controls/Kbd.cs tests/Darkraise.Win32UI.Tests/KbdCapPainterTests.cs
git commit -m "refactor(controls): share the Kbd cap painting"
```

---

### Task 22: Hotkey recorder

**Files:**
- Create: `src/Darkraise.Win32UI/Controls/HotkeyInputMode.cs`
- Create: `src/Darkraise.Win32UI/Controls/HotkeyRecorder.cs`
- Test: `tests/Darkraise.Win32UI.Tests/HotkeyRecorderTests.cs`

**Interfaces:**
- Consumes: none
- Produces: HotkeyRecorder, HotkeyInputMode (Contracts)

**Items:** 6

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 0 = 3

- [ ] **Step 1: Write the failing tests**

Create `tests/Darkraise.Win32UI.Tests/HotkeyRecorderTests.cs`:

```csharp
namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;

public class HotkeyRecorderTests
{
    private const int Ctrl = 0x11;
    private const int Alt = 0x12;
    private const int KeyA = 0x41;
    private const int KeyK = 0x4B;
    private const int KeyS = 0x53;
    private const int F4 = 0x73;
    private static readonly TimeSpan T0 = TimeSpan.Zero;

    private static HotkeyRecorder Recording(HotkeyInputMode mode = HotkeyInputMode.Default)
    {
        var recorder = new HotkeyRecorder(mode, TimeSpan.FromSeconds(1.5));
        recorder.Start();
        return recorder;
    }

    [Fact]
    public void TheFirstNonModifierKeyCommitsTheChord()
    {
        var recorder = Recording();

        Assert.Equal(HotkeyRecordResult.Preview, recorder.KeyDown(Ctrl, true, false, false, T0));
        Assert.Equal((true, false, false), recorder.HeldModifiers);
        Assert.Equal(HotkeyRecordResult.Committed, recorder.KeyDown(KeyS, true, false, false, T0));

        Assert.Equal(new KeySequence(new KeyChord(KeyS, true, false, false)), recorder.Result);
        Assert.False(recorder.IsRecording);
    }

    [Fact]
    public void ModifiersPressedAndReleasedAloneCancel()
    {
        var recorder = Recording();

        recorder.KeyDown(Ctrl, true, false, false, T0);

        Assert.Equal(HotkeyRecordResult.Cancelled, recorder.KeyUp(Ctrl, false, false, false));
        Assert.Null(recorder.Result);
        Assert.False(recorder.IsRecording);
    }

    [Fact]
    public void BareEscapeCancels()
    {
        var recorder = Recording();

        Assert.Equal(HotkeyRecordResult.Cancelled, recorder.KeyDown(VirtualKeys.Escape, false, false, false, T0));
        Assert.False(recorder.IsRecording);
    }

    [Fact]
    public void ChordRequiredRejectsABareKeyAndKeepsRecording()
    {
        var recorder = Recording(HotkeyInputMode.ChordRequired);

        Assert.Equal(HotkeyRecordResult.Rejected, recorder.KeyDown(KeyA, false, false, false, T0));
        Assert.NotNull(recorder.Error);
        Assert.True(recorder.IsRecording);
        recorder.KeyUp(KeyA, false, false, false);

        recorder.KeyDown(Ctrl, true, false, false, T0);
        Assert.Equal(HotkeyRecordResult.Committed, recorder.KeyDown(KeyA, true, false, false, T0));
        Assert.Null(recorder.Error);
    }

    [Fact]
    public void SequenceTakesTwoChords()
    {
        var recorder = Recording(HotkeyInputMode.Sequence);

        recorder.KeyDown(Ctrl, true, false, false, T0);
        Assert.Equal(HotkeyRecordResult.Preview, recorder.KeyDown(KeyK, true, false, false, T0));
        recorder.KeyUp(KeyK, true, false, false);
        Assert.Equal(HotkeyRecordResult.Committed, recorder.KeyDown(KeyS, true, false, false, T0));

        Assert.Equal(
            new KeySequence(new KeyChord(KeyK, true, false, false), new KeyChord(KeyS, true, false, false)),
            recorder.Result
        );
    }

    [Fact]
    public void SequenceTimeoutCommitsTheFirstChordAlone()
    {
        var recorder = Recording(HotkeyInputMode.Sequence);

        recorder.KeyDown(Ctrl, true, false, false, T0);
        recorder.KeyDown(KeyK, true, false, false, T0);

        Assert.Equal(HotkeyRecordResult.None, recorder.Tick(TimeSpan.FromSeconds(1)));
        Assert.Equal(HotkeyRecordResult.Committed, recorder.Tick(TimeSpan.FromSeconds(1.5)));
        Assert.Equal(new KeySequence(new KeyChord(KeyK, true, false, false)), recorder.Result);
    }

    [Fact]
    public void ReleasingModifiersAfterTheFirstChordOfASequenceDoesNotCancel()
    {
        var recorder = Recording(HotkeyInputMode.Sequence);

        recorder.KeyDown(Ctrl, true, false, false, T0);
        recorder.KeyDown(KeyK, true, false, false, T0);
        recorder.KeyUp(KeyK, true, false, false);

        Assert.NotEqual(HotkeyRecordResult.Cancelled, recorder.KeyUp(Ctrl, false, false, false));
        Assert.True(recorder.IsRecording);
    }

    [Fact]
    public void RepeatedKeyDownsAreIgnored()
    {
        var recorder = Recording();

        recorder.KeyDown(Ctrl, true, false, false, T0);

        Assert.Equal(HotkeyRecordResult.None, recorder.KeyDown(Ctrl, true, false, false, T0));
    }

    [Fact]
    public void TheStartingKeysRepeatAndReleaseAreIgnored()
    {
        var recorder = new HotkeyRecorder(HotkeyInputMode.Default, TimeSpan.FromSeconds(1.5));
        recorder.Start(VirtualKeys.Return);

        Assert.Equal(HotkeyRecordResult.None, recorder.KeyDown(VirtualKeys.Return, false, false, false, T0));
        Assert.Equal(HotkeyRecordResult.None, recorder.KeyUp(VirtualKeys.Return, false, false, false));
        Assert.True(recorder.IsRecording);
    }

    [Theory]
    [InlineData(0x5B)]
    [InlineData(0x5C)]
    [InlineData(0xE5)]
    public void WinKeysAndTheImeProcessKeyAreIgnored(int vk)
    {
        var recorder = Recording();

        Assert.Equal(HotkeyRecordResult.None, recorder.KeyDown(vk, false, false, false, T0));
        Assert.True(recorder.IsRecording);
    }

    [Fact]
    public void AltChordsAreRecorded()
    {
        var recorder = Recording();

        recorder.KeyDown(Alt, false, false, true, T0);
        recorder.KeyDown(F4, false, false, true, T0);

        Assert.Equal(new KeySequence(new KeyChord(F4, false, false, true)), recorder.Result);
    }

    [Fact]
    public void KeysAreIgnoredWhileNotRecording()
    {
        var recorder = new HotkeyRecorder(HotkeyInputMode.Default, TimeSpan.FromSeconds(1.5));

        Assert.Equal(HotkeyRecordResult.None, recorder.KeyDown(KeyS, true, false, false, T0));
        Assert.Null(recorder.Result);
    }
}
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `tools/test.sh --project win32ui HotkeyRecorderTests --timeout 600`
Expected: build fails with "The type or namespace name 'HotkeyRecorder' could not be found".

- [ ] **Step 3: Write the implementation**

Create `src/Darkraise.Win32UI/Controls/HotkeyInputMode.cs`:

```csharp
namespace Darkraise.Win32UI.Controls;

/// <summary>What a <see cref="HotkeyInput"/> accepts.</summary>
public enum HotkeyInputMode
{
    /// <summary>Any single chord, bare keys included.</summary>
    Default,

    /// <summary>A single chord that holds Ctrl or Alt, for global shortcuts that must not collide with typing.</summary>
    ChordRequired,

    /// <summary>One chord, or two chords pressed in turn (Ctrl+K Ctrl+S).</summary>
    Sequence,
}
```

Create `src/Darkraise.Win32UI/Controls/HotkeyRecorder.cs`:

```csharp
namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;

internal enum HotkeyRecordResult { None, Preview, Committed, Rejected, Cancelled }

/// <summary>
/// The recording state machine behind <see cref="HotkeyInput"/>, fed raw key-downs and key-ups with the
/// held modifiers. Modifier keys alone only preview; the first other key forms the chord. Auto-repeats,
/// the Win keys and the IME's VK_PROCESSKEY are ignored.
/// </summary>
internal sealed class HotkeyRecorder(HotkeyInputMode mode, TimeSpan secondStrokeTimeout)
{
    private const int ProcessKey = 0xE5;
    private readonly HashSet<int> _down = [];
    private KeyChord? _pendingFirst;
    private TimeSpan _firstAt;
    private bool _sawKey;
    private bool _sawModifier;
    private int _ignoreKeyUp;

    internal HotkeyInputMode Mode { get; set; } = mode;

    internal TimeSpan SecondStrokeTimeout { get; set; } = secondStrokeTimeout;

    internal bool IsRecording { get; private set; }

    internal KeyChord? PendingFirst => _pendingFirst;

    internal (bool Ctrl, bool Shift, bool Alt) HeldModifiers { get; private set; }

    internal KeySequence? Result { get; private set; }

    internal string? Error { get; private set; }

    /// <summary>Starts listening; <paramref name="startingKey"/> is the Enter or Space that began it, whose repeat and release are ignored.</summary>
    internal void Start(int startingKey = 0)
    {
        IsRecording = true;
        Result = null;
        Error = null;
        _pendingFirst = null;
        _sawKey = false;
        _sawModifier = false;
        HeldModifiers = default;
        _down.Clear();
        _ignoreKeyUp = startingKey;
        if (startingKey != 0)
            _down.Add(startingKey);
    }

    internal void Cancel() => Stop();

    internal static bool IsModifier(int vk) => vk is 0x10 or 0x11 or 0x12 or >= 0xA0 and <= 0xA5;

    private static bool IsIgnored(int vk) => vk is 0x5B or 0x5C or ProcessKey;

    internal HotkeyRecordResult KeyDown(int vk, bool ctrl, bool shift, bool alt, TimeSpan now)
    {
        if (!IsRecording || IsIgnored(vk) || !_down.Add(vk))
            return HotkeyRecordResult.None;
        if (IsModifier(vk))
        {
            _sawModifier = true;
            HeldModifiers = (ctrl, shift, alt);
            return HotkeyRecordResult.Preview;
        }

        _sawKey = true;
        if (vk == VirtualKeys.Escape && !ctrl && !shift && !alt)
        {
            Stop();
            return HotkeyRecordResult.Cancelled;
        }

        var chord = new KeyChord(vk, ctrl, shift, alt);
        if (Mode == HotkeyInputMode.ChordRequired && !ctrl && !alt)
        {
            Error = "Add Ctrl or Alt to this shortcut.";
            return HotkeyRecordResult.Rejected;
        }
        Error = null;

        if (Mode == HotkeyInputMode.Sequence && _pendingFirst is null)
        {
            _pendingFirst = chord;
            _firstAt = now;
            return HotkeyRecordResult.Preview;
        }

        Result = _pendingFirst is { } first ? new KeySequence(first, chord) : new KeySequence(chord);
        Stop();
        return HotkeyRecordResult.Committed;
    }

    internal HotkeyRecordResult KeyUp(int vk, bool ctrl, bool shift, bool alt)
    {
        if (!IsRecording)
            return HotkeyRecordResult.None;
        _down.Remove(vk);
        if (vk == _ignoreKeyUp)
        {
            _ignoreKeyUp = 0;
            return HotkeyRecordResult.None;
        }
        if (!IsModifier(vk))
            return HotkeyRecordResult.None;
        HeldModifiers = (ctrl, shift, alt);
        if (!ctrl && !shift && !alt && _sawModifier && !_sawKey && _pendingFirst is null)
        {
            Stop();
            return HotkeyRecordResult.Cancelled;
        }
        return HotkeyRecordResult.Preview;
    }

    internal HotkeyRecordResult Tick(TimeSpan now)
    {
        if (!IsRecording || Mode != HotkeyInputMode.Sequence || _pendingFirst is not { } first)
            return HotkeyRecordResult.None;
        if (now - _firstAt < SecondStrokeTimeout)
            return HotkeyRecordResult.None;
        Result = new KeySequence(first);
        Stop();
        return HotkeyRecordResult.Committed;
    }

    private void Stop()
    {
        IsRecording = false;
        _pendingFirst = null;
        _down.Clear();
        HeldModifiers = default;
        _ignoreKeyUp = 0;
    }
}
```

`KeyChord` and `KeySequence` are in `Darkraise.Win32UI.Controls` (`KeyChord.cs`, `CodeEditorKeymap.cs`).

- [ ] **Step 4: Run the tests to verify they pass**

Run: `tools/test.sh --project win32ui HotkeyRecorderTests --timeout 600`
Expected: 14 passed, 0 failed.

- [ ] **Step 5: Check warnings and format**

Run: `csharpier format src/Darkraise.Win32UI/Controls/HotkeyInputMode.cs src/Darkraise.Win32UI/Controls/HotkeyRecorder.cs tests/Darkraise.Win32UI.Tests/HotkeyRecorderTests.cs && tools/warnings.sh win32ui src/Darkraise.Win32UI/Controls/Hotkey`
Expected: no warning printed.

- [ ] **Step 6: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/HotkeyInputMode.cs src/Darkraise.Win32UI/Controls/HotkeyRecorder.cs tests/Darkraise.Win32UI.Tests/HotkeyRecorderTests.cs
git commit -m "feat(controls): add the hotkey recorder"
```

---

### Task 23: Router delivers keys to a yielding control

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/Control.cs` (two internal virtuals, next to `WantsTabKey` near line 1490)
- Modify: `src/Darkraise.Win32UI/Core/InputRouter.cs:445-447` (the start of `HandleKeyDown`)
- Test: `tests/Darkraise.Win32UI.Tests/RouterYieldTests.cs`

**Interfaces:**
- Consumes: none
- Produces: Yielding control (Contracts)

**Items:** 6

**Implementer:** dr-superpowers:impl-sonnet-high
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 2 = 5

- [ ] **Step 1: Write the failing tests**

Create `tests/Darkraise.Win32UI.Tests/RouterYieldTests.cs`:

```csharp
namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class RouterYieldTests
{
    public RouterYieldTests() => ThemeManager.Initialize();

    private sealed class Recorder : Control
    {
        public bool Listening = true;
        public readonly List<int> Keys = [];

        public Recorder() => Focusable = true;

        internal override bool YieldsPreviewChords => Listening;

        protected internal override bool OnKeyDown(int keyCode)
        {
            Keys.Add(keyCode);
            return true;
        }
    }

    private static (InputRouter Router, Recorder Recorder, Button Other) Host()
    {
        var window = new Window();
        var recorder = new Recorder();
        var other = new Button { Text = "Other" };
        window.Add(recorder);
        window.Add(other);
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        router.SetFocus(recorder);
        return (router, recorder, other);
    }

    [Theory]
    [InlineData(VirtualKeys.Tab)]
    [InlineData(VirtualKeys.Escape)]
    [InlineData(VirtualKeys.Return)]
    [InlineData(VirtualKeys.Apps)]
    [InlineData(0x53)]
    public void AYieldingControlReceivesEveryKeyFirst(int key)
    {
        var (router, recorder, _) = Host();

        Assert.True(router.HandleKeyDown(key));

        Assert.Equal([key], recorder.Keys);
        Assert.Same(recorder, router.FocusedControl);
    }

    [Fact]
    public void TabMovesFocusAgainOnceTheControlStopsYielding()
    {
        var (router, recorder, other) = Host();
        recorder.Listening = false;

        router.HandleKeyDown(VirtualKeys.Tab);

        Assert.Same(other, router.FocusedControl);
        Assert.Empty(recorder.Keys);
    }

    [Fact]
    public void TheDefaultsDoNotYield()
    {
        var button = new Button();

        Assert.False(button.YieldsPreviewChords);
    }
}
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `tools/test.sh --project win32ui RouterYieldTests --timeout 600`
Expected: build fails with "'RouterYieldTests.Recorder.YieldsPreviewChords': no suitable method found to override".

- [ ] **Step 3: Add the two virtuals to Control**

In `src/Darkraise.Win32UI/Controls/Control.cs`, after `WantsShiftTabKey`, add:

```csharp
    /// <summary>
    /// True while this control records raw keys (a listening HotkeyInput). The input router then hands it
    /// every key before its own Escape, Tab, Apps-key and menu handling, and the window skips its
    /// shortcut hooks and Alt menu handling, so a shortcut can be recorded instead of run.
    /// </summary>
    internal virtual bool YieldsPreviewChords => false;

    /// <summary>Called on the focused yielding control when its window loses activation, which ends recording.</summary>
    internal virtual void OnYieldInterrupted() { }
```

- [ ] **Step 4: Deliver keys first in the router**

In `src/Darkraise.Win32UI/Core/InputRouter.cs`, in `HandleKeyDown`, directly after `_lastInputWasKeyboard = true;`, add:

```csharp
        // A recording control (a listening HotkeyInput) records Escape, Tab, Enter and the Apps key
        // instead of letting them dismiss overlays, move focus or open a context menu.
        if (FocusedControl is { YieldsPreviewChords: true } recorder)
            return recorder.OnKeyDown(keyCode);
```

- [ ] **Step 5: Run the new tests and the router's existing tests**

Run: `tools/test.sh --project win32ui RouterYieldTests --timeout 600`, then `tools/test.sh --project win32ui InputRouter --no-build --timeout 600`
Expected: 7 passed; every existing test whose name contains "InputRouter" passes.

- [ ] **Step 6: Check warnings and format**

Run: `csharpier format src/Darkraise.Win32UI/Controls/Control.cs src/Darkraise.Win32UI/Core/InputRouter.cs tests/Darkraise.Win32UI.Tests/RouterYieldTests.cs && tools/warnings.sh win32ui src/Darkraise.Win32UI/Controls/Control.cs src/Darkraise.Win32UI/Core/InputRouter.cs`
Expected: no warning printed.

- [ ] **Step 7: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/Control.cs src/Darkraise.Win32UI/Core/InputRouter.cs tests/Darkraise.Win32UI.Tests/RouterYieldTests.cs
git commit -m "feat(input): deliver keys first to a recording control"
```

---

### Task 24: Window key paths yield to a recording control

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/Window.cs` (the `WM_KEYDOWN` preview block near lines 1385-1408, the `WM_SYSKEYDOWN`, `WM_SYSKEYUP` and `WM_KEYUP` cases near lines 1432-1477, the `WM_ACTIVATE` handling near line 1298, and three new internal members next to `DispatchPreviewChord` near line 394)
- Test: `tests/Darkraise.Win32UI.Tests/WindowYieldTests.cs`

**Interfaces:**
- Consumes: Yielding control
- Produces: Window yield (Contracts)

**Items:** 6

**Implementer:** dr-superpowers:impl-sonnet-high
**Evaluation:** files 1 - spec 1 - coupling 1 - risk 2 = 5

- [ ] **Step 1: Write the failing tests**

Create `tests/Darkraise.Win32UI.Tests/WindowYieldTests.cs`:

```csharp
namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;

[Collection("UiZoom")]
public class WindowYieldTests : IDisposable
{
    public WindowYieldTests() => ThemeManager.Initialize();

    public void Dispose()
    {
        Window.AppPreviewKeyDown = null;
        InputState.KeyDownOverrideForTest = null;
        GC.SuppressFinalize(this);
    }

    private sealed class Recorder : Control
    {
        public bool Listening = true;
        public int Interrupted;
        public readonly List<int> Keys = [];

        public Recorder() => Focusable = true;

        internal override bool YieldsPreviewChords => Listening;

        internal override void OnYieldInterrupted() => Interrupted++;

        protected internal override bool OnKeyDown(int keyCode)
        {
            Keys.Add(keyCode);
            return true;
        }
    }

    private static (Window Window, Recorder Recorder) Host()
    {
        var window = new Window();
        var recorder = new Recorder();
        window.Add(recorder);
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        router.SetFocus(recorder);
        return (window, recorder);
    }

    [Fact]
    public void ARecordingControlKeepsTheAppHookFromClaimingTheKey()
    {
        bool called = false;
        var (window, _) = Host();
        Window.AppPreviewKeyDown = _ =>
        {
            called = true;
            return true;
        };
        InputState.KeyDownOverrideForTest = vk => vk == 0x11;

        Assert.True(window.FocusedControlYieldsKeys);
        Assert.False(window.OfferKeyDownToPreview(0x53));
        Assert.False(called);
    }

    [Fact]
    public void AnIdleControlLetsTheAppHookClaimTheKey()
    {
        bool called = false;
        var (window, recorder) = Host();
        recorder.Listening = false;
        Window.AppPreviewKeyDown = _ =>
        {
            called = true;
            return true;
        };
        InputState.KeyDownOverrideForTest = vk => vk == 0x11;

        Assert.False(window.FocusedControlYieldsKeys);
        Assert.True(window.OfferKeyDownToPreview(0x53));
        Assert.True(called);
    }

    [Fact]
    public void AltKeysGoToTheRecordingControl()
    {
        var (window, recorder) = Host();

        window.DeliverYieldedSystemKey(0x73);

        Assert.Equal([0x73], recorder.Keys);
    }

    [Fact]
    public void LosingActivationInterruptsARecordingControl()
    {
        var (window, recorder) = Host();

        window.OnDeactivatedForInput();

        Assert.Equal(1, recorder.Interrupted);
    }

    [Fact]
    public void LosingActivationLeavesAnIdleControlAlone()
    {
        var (window, recorder) = Host();
        recorder.Listening = false;

        window.OnDeactivatedForInput();

        Assert.Equal(0, recorder.Interrupted);
    }
}
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `tools/test.sh --project win32ui WindowYieldTests --timeout 600`
Expected: build fails with "'Window' does not contain a definition for 'FocusedControlYieldsKeys'".

- [ ] **Step 3: Add the members**

In `src/Darkraise.Win32UI/Controls/Window.cs`, after `DispatchPreviewChord`, add:

```csharp
    /// <summary>True while the focused control records keys (a listening HotkeyInput).</summary>
    internal bool FocusedControlYieldsKeys => _inputRouter?.FocusedControl?.YieldsPreviewChords == true;

    /// <summary>
    /// The WM_KEYDOWN preview step: app zoom and the preview hooks, skipped while the focused control
    /// yields. True means the key was claimed and must be swallowed.
    /// </summary>
    internal bool OfferKeyDownToPreview(int vk)
    {
        if (FocusedControlYieldsKeys)
            return false;
        // The guard lets a window with no zoom and neither hook skip the three InputState reads on
        // every keystroke.
        if (!AppZoom.Enabled && AppPreviewKeyDown is null && PreviewKeyDown is null)
            return false;
        var chord = new KeyChord(vk, InputState.IsKeyDown(0x11), InputState.IsKeyDown(0x10), InputState.IsKeyDown(0x12));
        return DispatchPreviewChord(chord);
    }

    /// <summary>
    /// Hands an Alt-held key (WM_SYSKEYDOWN) to the yielding focused control, and arms the WM_SYSCHAR
    /// swallow so DefWindowProc neither beeps nor opens the system menu.
    /// </summary>
    internal void DeliverYieldedSystemKey(int vk)
    {
        _sysCharSwallow.OnKeyDown();
        _sysCharSwallow.OnKeyDownSwallowed();
        _inputRouter?.DisarmAlt();
        _inputRouter?.HandleKeyDown(vk);
    }

    /// <summary>Ends a recording when the window loses activation; Alt+Tab moves no focus inside the window.</summary>
    internal void OnDeactivatedForInput()
    {
        if (_inputRouter?.FocusedControl is { YieldsPreviewChords: true } recorder)
            recorder.OnYieldInterrupted();
    }
```

- [ ] **Step 4: Route the message handlers through them**

1. **`WM_KEYDOWN`:** replace the block

```csharp
                    if (AppZoom.Enabled || AppPreviewKeyDown is not null || PreviewKeyDown is not null)
                    {
                        var chord = new KeyChord(...);
                        if (DispatchPreviewChord(chord))
                        {
                            // TranslateMessage already queued …
                            _charSwallow.OnKeyDownSwallowed();
                            return IntPtr.Zero;
                        }
                    }
```

   with

```csharp
                    if (OfferKeyDownToPreview((int)wParam))
                    {
                        // (keep the existing comment about TranslateMessage having queued the WM_CHAR)
                        _charSwallow.OnKeyDownSwallowed();
                        return IntPtr.Zero;
                    }
```

   Move the existing comment about the app-level shortcut preview to stay above the new `if`.

2. **`WM_SYSKEYDOWN`:** as the first statements of the case (before the Shift+F10 check), add:

```csharp
                    if (FocusedControlYieldsKeys)
                    {
                        DeliverYieldedSystemKey((int)wParam);
                        return IntPtr.Zero;
                    }
```

3. **`WM_SYSKEYUP`** and **`WM_KEYUP`:** as the first statements of each case, add:

```csharp
                    if (FocusedControlYieldsKeys)
                    {
                        _inputRouter.DisarmAlt();
                        _inputRouter.HandleKeyUp((int)wParam);
                        return IntPtr.Zero;
                    }
```

   (`WM_SYSKEYUP` is a bare `case` without braces today; add braces around its body.)

4. **`WM_ACTIVATE`:** where the handler near line 1298 records that the window became inactive, call `OnDeactivatedForInput();`.

- [ ] **Step 5: Run the new tests and the existing preview-key tests**

Run: `tools/test.sh --project win32ui WindowYieldTests --timeout 600`, then `tools/test.sh --project win32ui PreviewKey --no-build --timeout 600`
Expected: 5 passed; every existing test whose name contains "PreviewKey" (`AppPreviewKeyDownTests`, `WindowDialogPreviewKeyTests`) passes.

- [ ] **Step 6: Run the whole Win32UI suite**

Run: `tools/test.sh --project win32ui --timeout 1200`
Expected: 0 failed. This change sits on every window's key path.

- [ ] **Step 7: Check warnings and format**

Run: `csharpier format src/Darkraise.Win32UI/Controls/Window.cs tests/Darkraise.Win32UI.Tests/WindowYieldTests.cs && tools/warnings.sh win32ui src/Darkraise.Win32UI/Controls/Window.cs`
Expected: no warning printed.

- [ ] **Step 8: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/Window.cs tests/Darkraise.Win32UI.Tests/WindowYieldTests.cs
git commit -m "feat(input): yield window shortcuts while recording"
```

---

### Task 25: HotkeyInput control

**Files:**
- Create: `src/Darkraise.Win32UI/Controls/HotkeyInput.cs`
- Test: `tests/Darkraise.Win32UI.Tests/HotkeyInputTests.cs`
- Test: `tests/Darkraise.Win32UI.Tests/HotkeyInputPaintTests.cs`

**Interfaces:**
- Consumes: KbdCapPainter, HotkeyRecorder, Yielding control
- Produces: HotkeyInput (Contracts)

**Items:** 6

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 1 - coupling 1 - risk 1 = 4

Read first: `docs/win32ui/design/text-input.md` lines 573-664 (the HotkeyInput spec).

- [ ] **Step 1: Write the failing behaviour tests**

Create `tests/Darkraise.Win32UI.Tests/HotkeyInputTests.cs` (the `UiZoom` collection, because it drives `InputState.KeyDownOverrideForTest`):

```csharp
namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;

[Collection("UiZoom")]
public class HotkeyInputTests : IDisposable
{
    private const int Ctrl = 0x11;
    private const int KeyK = 0x4B;
    private const int KeyS = 0x53;
    private readonly HashSet<int> _held = [];
    private TimeSpan _now = TimeSpan.Zero;

    public HotkeyInputTests()
    {
        ThemeManager.Initialize();
        InputState.KeyDownOverrideForTest = vk => _held.Contains(vk);
    }

    public void Dispose()
    {
        InputState.KeyDownOverrideForTest = null;
        GC.SuppressFinalize(this);
    }

    private HotkeyInput Make(HotkeyInputMode mode = HotkeyInputMode.Default)
    {
        var input = new HotkeyInput { Mode = mode };
        input.Clock = () => _now;
        return input;
    }

    private void Press(HotkeyInput input, params int[] keys)
    {
        foreach (int key in keys)
        {
            _held.Add(key);
            input.OnKeyDown(key);
        }
        for (int i = keys.Length - 1; i >= 0; i--)
        {
            _held.Remove(keys[i]);
            input.OnKeyUp(keys[i]);
        }
    }

    private static KeySequence CtrlS => new(new KeyChord(KeyS, true, false, false));

    [Fact]
    public void EnterStartsRecordingAndTabPassesWhileIdle()
    {
        var input = Make();

        Assert.False(input.WantsTabKey);
        input.OnKeyDown(VirtualKeys.Return);

        Assert.True(input.IsRecording);
        Assert.True(input.WantsTabKey);
        Assert.True(input.YieldsPreviewChords);
    }

    [Fact]
    public void TheStartingEnterIsNotRecorded()
    {
        var input = Make();

        input.OnKeyDown(VirtualKeys.Return);
        input.OnKeyUp(VirtualKeys.Return);

        Assert.True(input.IsRecording);
        Assert.Null(input.Value);
    }

    [Fact]
    public void AChordCommitsAndRaisesValueChanged()
    {
        int changed = 0;
        var input = Make();
        input.ValueChanged += () => changed++;

        input.StartRecording();
        Press(input, Ctrl, KeyS);

        Assert.Equal(CtrlS, input.Value);
        Assert.False(input.IsRecording);
        Assert.Equal(1, changed);
    }

    [Fact]
    public void ModifiersAloneCancelAndKeepTheOldValue()
    {
        var input = Make();
        input.Value = CtrlS;

        input.StartRecording();
        Press(input, Ctrl);

        Assert.False(input.IsRecording);
        Assert.Equal(CtrlS, input.Value);
    }

    [Fact]
    public void EscapeCancelsAndKeepsTheOldValue()
    {
        var input = Make();
        input.Value = CtrlS;

        input.StartRecording();
        Press(input, VirtualKeys.Escape);

        Assert.False(input.IsRecording);
        Assert.Equal(CtrlS, input.Value);
    }

    [Fact]
    public void ChordRequiredRejectsABareKeyAndKeepsListening()
    {
        var input = Make(HotkeyInputMode.ChordRequired);

        input.StartRecording();
        Press(input, KeyS);

        Assert.True(input.IsRecording);
        Assert.NotNull(input.ErrorForTest);
        Assert.Null(input.Value);
    }

    [Fact]
    public void SequenceTakesASecondChord()
    {
        var input = Make(HotkeyInputMode.Sequence);

        input.StartRecording();
        Press(input, Ctrl, KeyK);
        Assert.True(input.IsRecording);
        Press(input, Ctrl, KeyS);

        Assert.Equal(new KeySequence(new KeyChord(KeyK, true, false, false), new KeyChord(KeyS, true, false, false)), input.Value);
    }

    [Fact]
    public void SequenceTimeoutCommitsTheFirstChord()
    {
        var input = Make(HotkeyInputMode.Sequence);

        input.StartRecording();
        Press(input, Ctrl, KeyK);
        _now = TimeSpan.FromSeconds(2);
        input.TickForTest();

        Assert.Equal(new KeySequence(new KeyChord(KeyK, true, false, false)), input.Value);
        Assert.False(input.IsRecording);
    }

    [Fact]
    public void DeleteClearsAnIdleValue()
    {
        int changed = 0;
        var input = Make();
        input.Value = CtrlS;
        input.ValueChanged += () => changed++;

        input.OnKeyDown(VirtualKeys.Delete);

        Assert.Null(input.Value);
        Assert.Equal(1, changed);
    }

    [Fact]
    public void AConflictSetsTheOwnerAndTheMessage()
    {
        var input = Make();
        input.ConflictCheck = sequence => sequence.First.KeyCode == KeyS ? "Save" : null;

        input.StartRecording();
        Press(input, Ctrl, KeyS);

        Assert.Equal("Save", input.ConflictOwner);
        Assert.Equal("Ctrl+S is already used by Save.", input.ConflictMessage);
    }

    [Fact]
    public void LosingFocusCancels()
    {
        var input = Make();

        input.StartRecording();
        input.OnLostFocus();

        Assert.False(input.IsRecording);
    }

    [Fact]
    public void AnInterruptionCancels()
    {
        var input = Make();

        input.StartRecording();
        input.OnYieldInterrupted();

        Assert.False(input.IsRecording);
    }

    [Fact]
    public void DisabledDoesNotStart()
    {
        var input = Make();
        input.Enabled = false;

        input.StartRecording();

        Assert.False(input.IsRecording);
    }
}
```

- [ ] **Step 2: Write the failing paint tests**

Create `tests/Darkraise.Win32UI.Tests/HotkeyInputPaintTests.cs`:

```csharp
namespace Darkraise.Win32UI.Tests;

using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class HotkeyInputPaintTests
{
    public HotkeyInputPaintTests() => ThemeManager.Initialize();

    private static readonly KeySequence CtrlS = new(new KeyChord(0x53, true, false, false));

    [Fact]
    public void RestIsTheSunkenWell()
    {
        var input = new HotkeyInput();

        Assert.Equal(ThemeManager.Current.SurfaceSunken, input.CurrentBoxStyle.Background);
        Assert.Equal(ThemeManager.Current.Border, input.CurrentBoxStyle.BorderColor);
    }

    [Fact]
    public void AConflictTurnsTheBorderDestructive()
    {
        var input = new HotkeyInput { ConflictCheck = _ => "Save" };

        input.Value = CtrlS;

        Assert.Equal(ThemeManager.Current.Destructive.Base, input.CurrentBoxStyle.BorderColor);
    }

    [Fact]
    public void ItIsAtLeast160WideAndCellTall()
    {
        var size = new HotkeyInput().Measure(new Layout.Size(1000, 100));

        Assert.True(size.Width >= 160);
        Assert.Equal(ThemeManager.Current.Cell, size.Height);
    }

    [Fact]
    public void LargeIsCellLgTall()
    {
        var size = new HotkeyInput { Size = HotkeyInputSize.Lg }.Measure(new Layout.Size(1000, 100));

        Assert.Equal(ThemeManager.Current.CellLg, size.Height);
    }

    [Fact]
    public void AnEmptyInputPaintsThePlaceholder()
    {
        var input = new HotkeyInput();
        input.ArrangeOverride(new Layout.Rectangle(0, 0, 200, 32));
        var ctx = new RecordingDrawingContext();

        input.PaintForTest(ctx);

        Assert.Contains(ctx.Texts, t => t.Text == "Press a shortcut" && t.Color == ThemeManager.Current.ForegroundSubtle);
    }

    [Fact]
    public void AValuePaintsOneCapPerKey()
    {
        var input = new HotkeyInput { Value = CtrlS };
        input.ArrangeOverride(new Layout.Rectangle(0, 0, 200, 32));
        var ctx = new RecordingDrawingContext();

        input.PaintForTest(ctx);

        Assert.Equal(["Ctrl", "S"], ctx.Texts.Where(t => t.FontFamily == ThemeTokens.FontFamilyMono).Select(t => t.Text));
    }
}
```

- [ ] **Step 3: Run the tests to verify they fail**

Run: `tools/test.sh --project win32ui HotkeyInput --timeout 600`
Expected: build fails with "The type or namespace name 'HotkeyInput' could not be found".

- [ ] **Step 4: Write the control**

Create `src/Darkraise.Win32UI/Controls/HotkeyInput.cs`:

```csharp
namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>Row height of a <see cref="HotkeyInput"/>.</summary>
public enum HotkeyInputSize { Md, Lg }

/// <summary>
/// A field that records the next key chord and shows it as keycaps. While it listens it receives every
/// key first, the window's own shortcuts included, so a shortcut is recorded instead of run.
/// </summary>
public sealed class HotkeyInput : Control, IFrameTickable
{
    private const int MinWidth = 160;
    private const float SlotSize = 16f;
    private const float PulseMs = 1200f;

    private readonly HotkeyRecorder _recorder = new(HotkeyInputMode.Default, TimeSpan.FromSeconds(1.5));
    private KeySequence? _value;
    private HotkeyInputSize _size = HotkeyInputSize.Md;
    private string _placeholder = "Press a shortcut";
    private int _startingKey;
    private float _pulseMs;
    private bool _clearHovered;
    private (float X, float Y, float W, float H) _clearRect;

    public HotkeyInput()
    {
        Focusable = true;
        UsesBoxModel = true;
    }

    public event Action? ValueChanged;

    public KeySequence? Value
    {
        get => _value;
        set => SetValue(value);
    }

    public HotkeyInputMode Mode
    {
        get => _recorder.Mode;
        set
        {
            _recorder.Mode = value;
            Invalidate();
        }
    }

    public HotkeyInputSize Size
    {
        get => _size;
        set
        {
            _size = value;
            RequestHostLayout();
            Invalidate();
        }
    }

    public string Placeholder
    {
        get => _placeholder;
        set
        {
            _placeholder = value ?? "";
            Invalidate();
        }
    }

    /// <summary>Returns the name of the command that already owns a sequence, or null when it is free.</summary>
    public Func<KeySequence, string?>? ConflictCheck { get; set; }

    /// <summary>How long a Sequence input waits for the second chord before committing the first alone.</summary>
    public TimeSpan SecondStrokeTimeout
    {
        get => _recorder.SecondStrokeTimeout;
        set => _recorder.SecondStrokeTimeout = value;
    }

    public bool IsRecording => _recorder.IsRecording;

    public string? ConflictOwner { get; private set; }

    /// <summary>"Ctrl+S is already used by Save." for a hosting Field to show; null without a conflict.</summary>
    public string? ConflictMessage { get; private set; }

    internal Func<TimeSpan> Clock { get; set; } = () => TimeSpan.FromMilliseconds(Environment.TickCount64);

    /// <summary>Why the last key was refused while recording ("Add Ctrl or Alt to this shortcut."), for a hosting Field to show; null otherwise.</summary>
    public string? RejectionMessage => _recorder.Error;

    internal string? ErrorForTest => _recorder.Error;

    internal override bool YieldsPreviewChords => IsRecording;

    protected internal override bool WantsTabKey => IsRecording;

    public void StartRecording()
    {
        if (!Enabled || IsRecording)
            return;
        _recorder.Start(_startingKey);
        _startingKey = 0;
        _pulseMs = 0f;
        if (OwnerWindow?.FrameScheduler is { } scheduler)
        {
            TickScheduler = scheduler;
            scheduler.RegisterContinuous(this);
        }
        Refresh();
    }

    public void CancelRecording()
    {
        if (!IsRecording)
            return;
        _recorder.Cancel();
        StopTicking();
    }

    private void StopTicking()
    {
        TickScheduler?.UnregisterContinuous(this);
        TickScheduler = null;
        Refresh();
    }

    private void Refresh()
    {
        InvalidateBoxStyle(animate: false);
        RequestHostLayout();
        Invalidate();
    }

    private void SetValue(KeySequence? value)
    {
        if (Nullable.Equals(_value, value))
            return;
        _value = value;
        ConflictOwner = value is { } sequence ? ConflictCheck?.Invoke(sequence) : null;
        ConflictMessage = ConflictOwner is null ? null : $"{Describe(value!.Value)} is already used by {ConflictOwner}.";
        Refresh();
        ValueChanged?.Invoke();
    }

    private static string Describe(KeySequence sequence) =>
        sequence.Second is { } second ? $"{sequence.First.Format()} {second.Format()}" : sequence.First.Format();

    protected internal override bool OnKeyDown(int keyCode)
    {
        if (!Enabled)
            return false;
        if (!IsRecording)
        {
            if (keyCode is VirtualKeys.Return or VirtualKeys.Space)
            {
                _startingKey = keyCode;
                StartRecording();
                return true;
            }
            if (keyCode is VirtualKeys.Delete or VirtualKeys.Back && _value is not null)
            {
                SetValue(null);
                return true;
            }
            return base.OnKeyDown(keyCode);
        }
        Apply(_recorder.KeyDown(keyCode, InputState.IsKeyDown(0x11), InputState.IsKeyDown(0x10), InputState.IsKeyDown(0x12), Clock()));
        return true;
    }

    protected internal override void OnKeyUp(int keyCode)
    {
        if (IsRecording)
            Apply(_recorder.KeyUp(keyCode, InputState.IsKeyDown(0x11), InputState.IsKeyDown(0x10), InputState.IsKeyDown(0x12)));
        else
            base.OnKeyUp(keyCode);
    }

    protected internal override void OnChar(char c)
    {
        if (!IsRecording)
            base.OnChar(c);
    }

    private void Apply(HotkeyRecordResult result)
    {
        switch (result)
        {
            case HotkeyRecordResult.Committed:
                SetValue(_recorder.Result);
                StopTicking();
                break;
            case HotkeyRecordResult.Cancelled:
                StopTicking();
                break;
            case HotkeyRecordResult.Preview:
            case HotkeyRecordResult.Rejected:
                Refresh();
                break;
        }
    }

    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        base.OnMouseDown(button, x, y);
        if (button != MouseButton.Left || !Enabled)
            return;
        if (!IsRecording && _value is not null && InClear(x, y))
        {
            SetValue(null);
            return;
        }
        StartRecording();
    }

    protected internal override void OnMouseMove(int x, int y)
    {
        base.OnMouseMove(x, y);
        bool over = InClear(x, y);
        if (over == _clearHovered)
            return;
        _clearHovered = over;
        Invalidate();
    }

    private bool InClear(int x, int y) =>
        x >= _clearRect.X && x < _clearRect.X + _clearRect.W && y >= _clearRect.Y && y < _clearRect.Y + _clearRect.H;

    protected internal override void OnLostFocus()
    {
        CancelRecording();
        base.OnLostFocus();
    }

    internal override void OnYieldInterrupted() => CancelRecording();

    protected override void OnDisabled() => CancelRecording();

    void IFrameTickable.OnFrameTick(float deltaMs)
    {
        _pulseMs = (_pulseMs + deltaMs) % PulseMs;
        TickForTest();
        Invalidate();
    }

    internal void TickForTest() => Apply(_recorder.Tick(Clock()));

    internal void PaintForTest(IDrawingContext ctx) => OnPaintContent(ctx, new Rectangle(0, 0, Width, Height));
}
```

- [ ] **Step 5: Write measuring, box style and painting**

Add to the class:

1. **Cap parts.** A private `IReadOnlyList<IReadOnlyList<string>> Chords()` returning, for each chord to show, its cap texts: the modifiers in the order `KeyChord.Format` writes them (read `KeyChord.Format`), then the key name `new KeyChord(chord.KeyCode, false, false, false).Format()`. While recording it shows `_recorder.PendingFirst` (when set) and then the held modifiers (`_recorder.HeldModifiers`) as a partial chord; while idle it shows `_value`'s one or two chords.
2. **`MeasureOverride`:** height `Size == Lg ? Tokens.CellLg : Tokens.Cell`; width `Math.Max(MinWidth, padding + caps width + SlotSize + gap)`, where padding is `Tokens.SpacingSm` on each side, each cap's width is `KbdCapPainter.Measure(part, Kbd.KbdSize.Md).Width`, a "+" (Small, `ForegroundSubtle`) with `Tokens.SpacingXs` either side sits between caps of one chord, and `Tokens.SpacingSm` separates two chords. Honour `HasExplicitWidth`/`HasExplicitHeight`.
3. **`ComputeBoxStyle`:** `Background = Tokens.SurfaceSunken`; `BorderColor` = `Tokens.Destructive.Base` when `ConflictOwner` or `_recorder.Error` is set, else `Tokens.BorderFocus` while recording, else `Tokens.BorderHover` while hovered, else `Tokens.Border`; `BorderWidth = 1f`; `Radius = new CornerRadius(Tokens.RadiusMd)`; the focus ring as `Button.ComputeBoxStyle` sets it.
4. **`OnPaintContent`:** from `Tokens.SpacingSm`, vertically centred:
   - no chords and not recording → the placeholder in `Tokens.ForegroundSubtle` (`ThemeRenderer.DrawText`);
   - each cap through `KbdCapPainter.PaintCap(ctx, part, Kbd.KbdSize.Md, x, y, w, h, invalid ? Tokens.Destructive.Base : null)`, with the "+" between caps of a chord and the gap between chords;
   - while recording with a partial chord or a pending first chord, a trailing "…" in `Tokens.ForegroundSubtle`;
   - the 16px trailing slot at `Width - Tokens.SpacingSm - SlotSize`: while recording, the record dot — an 8px circle in `Tokens.Destructive.Base` with alpha `1 - 0.6 * (0.5 - 0.5 * cos(2π · _pulseMs / PulseMs))`; else, when a value is set and the control is hovered or focus-visible, the clear glyph (`IconKind.X`, `Tokens.ForegroundMuted`, over a `Tokens.Surface3` circle while `_clearHovered`), storing its rectangle in `_clearRect`; else the keyboard glyph (`IconKind.Keyboard`, `Tokens.ForegroundSubtle`), with `_clearRect` cleared.
   - Draw glyphs with `IconPainter.Stroke`.

- [ ] **Step 6: Run the tests to verify they pass**

Run: `tools/test.sh --project win32ui HotkeyInput --timeout 600`
Expected: `HotkeyInputTests` 13 passed and `HotkeyInputPaintTests` 6 passed, 0 failed.

- [ ] **Step 7: Check warnings and format**

Run: `csharpier format src/Darkraise.Win32UI/Controls/HotkeyInput.cs tests/Darkraise.Win32UI.Tests/HotkeyInputTests.cs tests/Darkraise.Win32UI.Tests/HotkeyInputPaintTests.cs && tools/warnings.sh win32ui src/Darkraise.Win32UI/Controls/HotkeyInput.cs`
Expected: no warning printed.

- [ ] **Step 8: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/HotkeyInput.cs tests/Darkraise.Win32UI.Tests/HotkeyInputTests.cs tests/Darkraise.Win32UI.Tests/HotkeyInputPaintTests.cs
git commit -m "feat(controls): add HotkeyInput"
```

---

### Task 26: HotkeyInput factory, demo and design doc

**Files:**
- Create: `src/Darkraise.Win32UI/Builder/View.HotkeyInput.cs`
- Modify: `samples/Darkraise.Win32UIDemo/Demos/TextInputDemos.cs` (one `Entry`, one `BuildHotkeyInput()` method)
- Modify: `docs/win32ui/design/text-input.md:573-664` (the HotkeyInput section)
- Modify: `docs/win32ui/known-limitations.md` (one IME entry)

**Interfaces:**
- Consumes: View partial, HotkeyInput
- Produces: the `HotkeyInput` demo page

**Items:** 6

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 1 - coupling 1 - risk 0 = 3

- [ ] **Step 1: Add the factory**

Create `src/Darkraise.Win32UI/Builder/View.HotkeyInput.cs`:

```csharp
namespace Darkraise.Win32UI.Builder;

using Darkraise.Win32UI.Controls;

public static partial class View
{
    /// <summary>Creates a field that records a key chord.</summary>
    public static Controls.HotkeyInput HotkeyInput(HotkeyInputMode mode = HotkeyInputMode.Default, KeySequence? value = null) =>
        new() { Mode = mode, Value = value };
}
```

- [ ] **Step 2: Add the demo page**

In `samples/Darkraise.Win32UIDemo/Demos/TextInputDemos.cs`, add to `Entries()`:

```csharp
        yield return new Entry(
            "HotkeyInput",
            IconKind.Keyboard,
            () =>
                Page(
                    "HotkeyInput",
                    "Records the next key chord as keycaps; while it listens, the app's own shortcuts are recorded instead of run.",
                    BuildHotkeyInput()
                )
        );
```

and the builder:

```csharp
    private static Control BuildHotkeyInput()
    {
        var ctrlS = new KeySequence(new KeyChord(0x53, true, false, false));
        var conflict = new Label { TextColor = ThemeColor.Destructive };
        var checkedInput = new HotkeyInput
        {
            ConflictCheck = sequence => sequence == ctrlS ? "Save" : null,
            Width = 240,
        };
        checkedInput.ValueChanged += () => conflict.Text = checkedInput.ConflictMessage ?? "";
        var withConflict = new LPC.StackPanel { Gap = LPC.StackGap.Sm };
        withConflict.Add(checkedInput);
        withConflict.Add(conflict);

        var stack = new HotkeyPage(checkedInput, ctrlS) { Gap = LPC.StackGap.Lg };
        stack.Add(
            Section(
                "Default",
                """
                new HotkeyInput { Value = new KeySequence(new KeyChord(0x53, Ctrl: true, Shift: false, Alt: false)) }
                """,
                Row(new HotkeyInput { Width = 240 }, new HotkeyInput { Value = ctrlS, Width = 240 })
            )
        );
        stack.Add(
            Section(
                "Chord required (Ctrl or Alt)",
                """
                new HotkeyInput { Mode = HotkeyInputMode.ChordRequired }
                """,
                new HotkeyInput { Mode = HotkeyInputMode.ChordRequired, Width = 240 }
            )
        );
        stack.Add(
            Section(
                "Two-chord sequence",
                """
                new HotkeyInput { Mode = HotkeyInputMode.Sequence }
                """,
                new HotkeyInput
                {
                    Mode = HotkeyInputMode.Sequence,
                    Value = new KeySequence(new KeyChord(0x4B, true, false, false), new KeyChord(0x53, true, false, false)),
                    Width = 240,
                }
            )
        );
        stack.Add(
            Section(
                "Conflict check (try Ctrl+S)",
                """
                new HotkeyInput { ConflictCheck = sequence => sequence == ctrlS ? "Save" : null }
                """,
                withConflict
            )
        );
        stack.Add(
            Section(
                "Large and disabled",
                """
                new HotkeyInput { Size = HotkeyInputSize.Lg }
                new HotkeyInput { Enabled = false }
                """,
                Row(
                    new HotkeyInput { Size = HotkeyInputSize.Lg, Value = ctrlS, Width = 240 },
                    new HotkeyInput { Enabled = false, Value = ctrlS, Width = 240 }
                )
            )
        );
        return stack;
    }

    /// <summary>Lets <c>tools/capture.sh --state recording,conflict</c> capture states a static capture cannot reach.</summary>
    private sealed class HotkeyPage(HotkeyInput input, KeySequence conflicting) : LPC.StackPanel, ICaptureStates
    {
        public IReadOnlyList<string> States { get; } = ["recording", "conflict"];

        public Task EnterAsync(string state)
        {
            input.CancelRecording();
            input.Value = null;
            if (state == "recording")
                input.StartRecording();
            else
                input.Value = conflicting;
            return Task.CompletedTask;
        }
    }
```

- [ ] **Step 3: Update the design docs**

In `docs/win32ui/design/text-input.md`'s HotkeyInput section:

1. Replace its status line with `_Status: shipped (`HotkeyInput`, `View.HotkeyInput`)._`.
2. Add after the status line: "While it listens, the window hands it every key before its own shortcuts and Alt menu handling, so an app shortcut such as Ctrl+Shift+P is recorded instead of run (`Control.YieldsPreviewChords`)."
3. In Content & copy, replace the `Win` entry of the key-name list with a sentence: "The Win key is not recorded: the Windows shell intercepts most Win chords before an app sees them."
4. Where the spec places the conflict message in a `Field` message, add: "The control exposes the text as `ConflictMessage` and paints the Invalid border and tinted caps; the hosting `Field` shows the message."
5. Where sequences are described, state that two chords are drawn as caps separated by a space.

In `docs/win32ui/known-limitations.md`, add an entry in the file's format: "**HotkeyInput and IMEs.** While an IME is converting input, Windows delivers keys as VK_PROCESSKEY, which HotkeyInput ignores, so a chord typed in conversion mode is not recorded. Most IMEs pass Ctrl and Alt chords through; switch the IME to direct input to record a bare key."

- [ ] **Step 4: Build, capture, record and look**

Run: `tools/app.sh demo stop`, `tools/build.sh samples/Darkraise.Win32UIDemo/Darkraise.Win32UIDemo.csproj`, `tools/capture.sh --mode dark,light "HotkeyInput"`.
Expected: two PNGs. Open both: sunken wells at least 160 wide, "Press a shortcut" in subtle text, Ctrl+S as two keycaps with a "+" between, the sequence as two chords separated by a space, the keyboard glyph in the trailing slot, the disabled field dimmed, in both themes.

Then run `tools/capture.sh --mode dark,light --state recording,conflict "HotkeyInput"` and open the four PNGs: "recording" shows the conflict-check field with a BorderFocus border and the record dot in its trailing slot; "conflict" shows Ctrl+S in that field with a Destructive border, tinted caps, and the label "Ctrl+S is already used by Save." beneath. Check both themes. That a real Ctrl+S press is recorded instead of run is covered by `WindowYieldTests` and `HotkeyInputTests`; report that a live key press was not driven.

- [ ] **Step 5: Format and commit**

```bash
csharpier format src/Darkraise.Win32UI/Builder/View.HotkeyInput.cs samples/Darkraise.Win32UIDemo/Demos/TextInputDemos.cs
git add src/Darkraise.Win32UI/Builder/View.HotkeyInput.cs samples/Darkraise.Win32UIDemo/Demos/TextInputDemos.cs docs/win32ui/design/text-input.md docs/win32ui/known-limitations.md
git commit -m "docs(design): add HotkeyInput demo and section"
```

---

### Task 27: Catalog, design index and registers

**Files:**
- Modify: `docs/win32ui/design/controls-catalog.md` (line 8 totals; the seven category tables; the Proposed table near lines 217-230; the Guidance paragraph near line 234)
- Modify: `docs/win32ui/design/README.md` (the Controls column)
- Modify: `docs/superpowers/registers/2026-10-17-proposed-controls.md` (rows 1-8)
- Modify: `docs/superpowers/registers/2026-10-09-cross-platform.md` (row 154)

**Interfaces:**
- Consumes: every earlier task
- Produces: none

**Items:** 8

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 1 - coupling 1 - risk 0 = 3

- [ ] **Step 1: Add the seven catalog rows**

In `docs/win32ui/design/controls-catalog.md`, add one row to each category table, in the table's column format `| **Control** | Purpose | Functionality & abilities | Variants & sizes |`:

- **Actions:** `| **SplitButton** | A default action fused with a chevron that opens a DropdownMenu of related alternatives (Save / Save As…). | Hosts a two-segment ButtonGroup (one 1px seam: on-colour at 25% on Primary, Border on Secondary; outer corners only); the action segment acts on click and never opens the menu; the square chevron opens the menu BottomEnd of the whole control and holds its pressed fill while open; busy swaps only the action to its spinner; two tab stops, Down/Alt+Down/Enter/Space on the chevron open the menu, Esc returns focus to the chevron. | primary (default), secondary; sm/md/lg |`
- **Navigation:** `| **Breadcrumb** | A trail of clickable ancestors joined by chevrons; the last item is the current page. | Ancestors ForegroundMuted, current item Foreground Emphasis and not clickable; 16px ForegroundSubtle chevrons; labels middle-truncate past 160px; when the trail does not fit the root and the current item stay and the middle collapses into a "…" chip that lists the hidden items in a DropdownMenu; one tab stop with Left/Right/Home/End and Enter/Space. | Md (Cell), Sm (CellSm) |`
- **Overlays:** `| **CommandPalette** | A Ctrl+K overlay that fuzzy-filters commands, files and records from several sources into a grouped, keyboard-driven list. | Topmost overlay with the modal scrim, 640-wide card at 20% height, search field, status line ("Loading…", "No matching results", "200 of 1,340"); sources by prefix (">" for commands), loaded once per opening; FuzzyMatcher ranking with every matched run highlighted; group headers only across groups; shortcut text right-aligned (not Kbd caps); Up/Down wrap, PageUp/PageDown, Enter runs and closes, Esc restores focus. | one size |`
- **Feedback:** `| **EmptyState** | The invitation shown when a list, grid or pane is empty: one line of what belongs here and the action that puts it there. | Centred stack at most 360px wide: icon, line in ForegroundMuted, optional Small ForegroundSubtle hint, optional Secondary action; only the action takes input; fades in over 180ms on first show. | Functional (20px muted icon), Illustrative (48px subtle icon) |`
- **Range & pickers:** `| **RangeSlider** | Two thumbs selecting a low–high band on one track. | A press grabs the nearer thumb, which eases to the press point and follows the drag; thumbs meet but never cross (MinGap); band only between the thumb centres; two tab stops, each thumb's Home/End limited by the other, Esc restores the dragged thumb; value tooltips merge into one "low – high" pill when they would overlap; shares Slider's rail, thumb and bubble painting. | horizontal, vertical, ticks; Sm (CellSm), Md (Cell), Lg (CellLg) |`
- **Text input:** `| **HotkeyInput** | A field that records the next key chord and shows it as keycaps. | SurfaceSunken well at least 160 wide; Kbd caps with "+" between keys and a space between chords; while listening it receives every key first (the window's shortcuts and Alt menu yield), modifiers alone preview, Esc cancels, Delete clears; conflict check names the owner and turns the border Destructive; record dot pulses while listening. | Default, ChordRequired, Sequence; Md (Cell), Lg (CellLg) |`
- **Selection:** `| **FilterChip** | A standalone pill that toggles, removes or opens a filter facet in a filter bar. | Cell-height pill (RadiusPill); selected = Primary 14% fill + Primary border + a reserved-width check; modes Filter (toggle), Removable (× and Delete/Backspace), Assist (one-shot), Choice (single select through FilterChipGroup: one tab stop, arrows move selection and focus), Dropdown (chevron opens a menu); optional count; busy spinner; remove fades over 150ms. | filter, removable, assist, choice, dropdown; Cell, dense CellSm |`

- [ ] **Step 2: Update the totals, the Proposed table and the Guidance**

1. Line 8: change "**109 controls** across **16 categories**" to "**116 controls** across **16 categories**".
2. In the "Proposed / not yet built" table, delete the rows for SplitButton, Breadcrumb, CommandPalette, SettingRow, EmptyState, RangeSlider, HotkeyInput and FilterChip. If the table is then empty, replace it with the sentence "None at present."
3. In the Guidance paragraph, change the passage that calls breadcrumb trails, the Ctrl+K palette and the empty state the set's shortfall so it says they now ship as Breadcrumb, CommandPalette and EmptyState; change "the default-action-plus-menu belongs in its own **SplitButton** rather than a ButtonGroup variant (proposed, not yet built — see above)" to "the default-action-plus-menu is its own **SplitButton** rather than a ButtonGroup variant".
4. Find the ButtonGroup row's "(A default action fused with a menu chevron would be a distinct control — see the proposed SplitButton.)" and change it to "(A default action fused with a menu chevron is SplitButton.)".

- [ ] **Step 3: Update the design index**

In `docs/win32ui/design/README.md`, add Breadcrumb to the navigation row, CommandPalette to the overlays row, EmptyState to the feedback row, RangeSlider to the range-pickers row, HotkeyInput to the text-input row and FilterChip to the selection row of the Controls column (SplitButton is already listed in the actions row; keep it).

- [ ] **Step 4: Check the docs**

Run: `rg -n "proposed|not yet built" docs/win32ui/design/controls-catalog.md docs/win32ui/design/selection.md docs/win32ui/design/range-pickers.md docs/win32ui/design/text-input.md docs/win32ui/design/actions.md`
Expected: no line still calls any of the seven controls, or SettingRow, proposed or not yet built. Fix any that remain.

- [ ] **Step 5: Run all three suites**

Run: `tools/test.sh --project all --timeout 1800` (add `--exclude-trait Category=Corpus` only where the LFS corpus is not checked out)
Expected: 0 failed in core, win32ui and editor.

- [ ] **Step 6: Close the register rows**

Run, from the repository root, with `S=C:/Users/Darkraise/.claude-alt2/plugins/cache/darkraise/dr-superpowers/1.34.1/scripts`:

```bash
R=docs/superpowers/registers/2026-10-17-proposed-controls.md
for id in 1 2 3 4 5 6 7 8; do bash $S/register set $R $id done --note "shipped by docs/superpowers/plans/2026-10-17-win32ui-proposed-controls.md"; done
bash $S/register set docs/superpowers/registers/2026-10-09-cross-platform.md 154 done --note "specced and shipped: docs/superpowers/specs/2026-10-17-win32ui-proposed-controls-design.md"
bash $S/register check $R
```

Expected: `register: 0 errors`.

- [ ] **Step 7: Commit**

```bash
git add docs/win32ui/design/controls-catalog.md docs/win32ui/design/README.md
git add -f docs/superpowers/registers/2026-10-17-proposed-controls.md docs/superpowers/registers/2026-10-09-cross-platform.md
git commit -m "docs(design): list the seven new controls"
```
