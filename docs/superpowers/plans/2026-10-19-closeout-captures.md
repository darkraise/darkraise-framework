# Closeout plan 3: deterministic captures, canvas pixels in captures and palette restore Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: the skill the **Execution:** line names — dr-superpowers:subagent-driven-development for `subagent`, dr-superpowers:executing-plans for `inline`. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Resolve Part E of the framework closeout (spec section 9): two consecutive captures of the same page are byte-identical (ERR-56), the image editor's canvas shows its picture in an offscreen capture (ECO-8, with its duplicates ER-P-T70-b, ER-D-T70 and ER-D-T91-c), a capture run killed at its timeout no longer changes the demo's saved theme (ER-FR-02), and write the outcomes into the registers.

**Architecture:** A new public `AnimationClock` in Win32UI pins the frame clock process-wide: once pinned, `FrameScheduler.Tick` (the frame timer) advances nothing, and time moves only through `AnimationClock.Advance(window, duration)`, which steps the window's scheduler synchronously in whole 8 ms frames. Both capture harnesses pin the clock at start, park the real cursor outside the window and put it back at the end, and advance one second after each navigation, after each capture state is entered and again before every capture, so finite animations (layout-changing ones included) have finished before the page settles, and endless ones stand at a phase fixed by the walk. `CanvasControl` keeps a CPU copy of each shown frame while `ImageEditorWorkspace.KeepPresentedFrameCopy` is on and draws it through `IDrawingContext.DrawImageData` in a context that cannot draw its retained bitmap; the demo turns it on under its harness and waits for `HasPresentedFrameCopy`. `DarkraiseApplication.SuspendThemePersistence()` returns a scope during which theme changes are not saved, and the demo harness holds it for its whole run.

**Tech Stack:** .NET 10, C# latest, Win32UI (Direct2D), the embeddable image editor (`Darkraise.Imaging.Editor`), xUnit v3 on Microsoft Testing Platform, `tools/build.sh`, `tools/test.sh`, `tools/capture.sh`, `tools/warnings.sh`, `csharpier`, Python 3 (a PNG diff helper in Task 8).

**Spec:** docs/superpowers/specs/2026-10-18-framework-closeout-design.md

**Execution:** subagent — `claude --model sonnet --effort high` — the repo's standing rule (`CLAUDE.md`, "Plans are executed subagent-driven") and spec section 13 execute every closeout plan subagent-driven; two tasks of nine are heavy (Task 1, the clock seam, and Task 5, the canvas copy).
**Plan review:** 2026-10-19 — dr-superpowers:judge-opus — executability 15 / coherence 17 / coverage 17 / assumptions 13 (round 1)

**Parallelism:** sequential — the spec's execution strategy is sequential: `tools/test.sh` and `tools/capture.sh` kill every darkraise process started since their run began (`tools/lib.sh`), and Tasks 3, 4 and 6 edit `samples/Darkraise.Win32UIDemo/CaptureHarness.cs` in turn.

## Global Constraints

- Win32UI targets `net10.0-windows`; `Darkraise` (core) is not touched by this plan. `TreatWarningsAsErrors` with `AnalysisLevel=latest-recommended` is on in `Darkraise.Win32UI` and `Darkraise.Imaging.Editor`: a task adds no warning and suppresses none (`tools/warnings.sh win32ui`; the editor's own build fails on a new warning).
- No test creates a real window or popup HWND: tests drive `FrameScheduler`, `CanvasControl` and `DarkraiseApplication` directly through `*ForTest` seams (`CLAUDE.md`, Testing and Build Gotchas). Theme tests carry `[Collection("ThemeManager")]`. A test that pins `AnimationClock` (process-wide) runs in the non-parallel collection `"AnimationClock"` and unpins in a `finally`.
- The public surface this plan adds is exactly: `AnimationClock.Pin()`, `AnimationClock.Advance(Window, TimeSpan)`, `DarkraiseApplication.SuspendThemePersistence()`, `ImageEditorWorkspace.KeepPresentedFrameCopy` and `ImageEditorWorkspace.HasPresentedFrameCopy`. Every other new member is `internal` or `private`, and each public one carries an XML summary.
- Live painting does not change while `KeepPresentedFrameCopy` is false, and a normal (non-capture) run never pins the clock.
- Files this plan may touch: `src/Darkraise.Win32UI/Graphics/FrameScheduler.cs`, `src/Darkraise.Win32UI/Graphics/AnimationClock.cs` (new), `src/Darkraise.Win32UI/Application/DarkraiseApplication.cs`, `src/Darkraise.Imaging.Editor/Canvas/CanvasControl.cs`, `src/Darkraise.Imaging.Editor/ImageEditorWorkspace.cs`, `src/Darkraise.Imaging.Editor/README.md`, `samples/Darkraise.Win32UIDemo/CaptureHarness.cs`, `samples/Darkraise.Win32UIDemo/ICaptureReady.cs` (new), `samples/Darkraise.Win32UIDemo/Demos/ImageEditorDemos.cs`, `samples/Darkraise.Win32UIDemo/Demos/ImageEditorSurfacesDemo.cs`, `samples/Darkraise.Win32UIShowcase/ShowcaseCaptureHarness.cs`, `tools/capture.sh`, `tools/lib.sh`, `CHANGELOG.md`, the new tests `tests/Darkraise.Win32UI.Tests/AnimationClockTests.cs`, `tests/Darkraise.Win32UI.Tests/ThemePersistenceSuspensionTests.cs` and `tests/Darkraise.Imaging.Editor.Tests/Canvas/PresentedFrameCopyTests.cs`, the existing `tests/Darkraise.Imaging.Editor.Tests/ImageEditorWorkspaceTests.cs`, the registers and the editor-redesign followups note (Task 9 only), and git-ignored scratch files under `.superpowers/tmp/`.
- No file in `../darkfoto` or `../darkraise-modder` is edited. `CLAUDE.md` is not edited.
- A visual change is looked at: the capture tasks open every PNG they name with the Read tool before the task is done. The owner's demo settings file (`samples/Darkraise.Win32UIDemo/bin/Debug/net10.0-windows/settings.json`) is backed up before any direct demo run and put back after it.
- Build and test only through `tools/build.sh`, `tools/test.sh` and `tools/capture.sh` (they shut the build servers down and kill leftover processes); any raw `dotnet` command is followed by `dotnet build-server shutdown`. A demo or showcase process a task starts outside those scripts is killed by PID (`pwsh -NoProfile -Command "Stop-Process -Id <pid> -Force"`) before the task ends; `pwsh -NoProfile -File tools/orphans.ps1` lists none at the end of each capture task.
- Format every changed `.cs` file with `csharpier format <files>` (the standalone CLI, not `dotnet csharpier`) before committing.
- Execution runs on the branch `closeout-captures`, cut from `master` before Task 1 (closeout plans 1 and 2 are merged: `master` contains `42b5bae7 docs(plans): complete closeout-win32ui`). Before Task 1 the controller runs `git switch -c closeout-captures master` in this checkout (an in-place branch, not a worktree: the modder builds against this checkout, `CLAUDE.md`) and confirms `git rev-parse --abbrev-ref HEAD` prints `closeout-captures`. Task 9 reads `git log master..HEAD`, so no task commits on `master`.
- Commits are local, conventional (`<type>(<scope>): <subject>`, subject at most 50 characters, imperative, no period), one per task (Task 8 commits nothing), no push. Each task's commit step has exactly one `git commit -m "<subject>"` line, which Task 9 looks up by subject. Files under `docs/superpowers/` are git-ignored: add them with `git add -f`.
- Every task's `**Triage:**` line lists the triage IDs it discharges one by one; Task 9 maps each ID to the commits of the tasks naming it.
- Comments explain why, never what; existing comments stay unless the code they describe changes.

## Contracts

- **C1 `AnimationClock`** (Task 1; called by Tasks 2 and 3) — `src/Darkraise.Win32UI/Graphics/AnimationClock.cs`, namespace `Darkraise.Win32UI.Graphics`:

  ```csharp
  public static class AnimationClock
  {
      internal static bool IsPinned { get; }                        // read by FrameScheduler.Tick
      public static void Pin();                                     // one-way, process-wide
      public static void Advance(Window window, TimeSpan duration); // ceil(duration / 8 ms) synchronous frames
      internal static void UnpinForTest();
  }
  ```

  `FrameScheduler` gains `internal const int FrameIntervalMs = 8` (was private) and `internal void Step(float deltaMs)`, which holds the old body of `Tick` after the delta computation. `Tick` returns at once while `AnimationClock.IsPinned`, before it reads `Environment.TickCount64`.
- **C2 the capture advance** (Tasks 2 and 3) — each harness has `private static readonly TimeSpan CaptureAdvance = TimeSpan.FromSeconds(1);` and calls `AnimationClock.Advance(window, CaptureAdvance)` immediately before the repaint that precedes every capture. The demo harness also advances straight after each navigation in `RunCell` and straight after each state's entry in `RunState`, before the settle or ready wait, so an animation that changes layout (a `DockPane` slide, a `Collapsible` group) has finished and the canvas has re-specced during the settle, not inside the capture call. Each harness pins the clock in `TryStart`, saves the cursor there, parks it outside the window it is about to capture (`ParkPointer`), and puts the saved cursor back in `Finish`.
- **C3 `tools/capture.sh --showcase`** (Task 2; run by Task 8) — builds and runs `samples/Darkraise.Win32UIShowcase` with `DRUI_CAPTURE_DIR`, takes no page names and no `--all`, honours `--out DIR` and `--no-build`, and writes `<target>_<mode>.png` for the targets `launcher`, `settings`, `dashboard`, `code-editor`, `datamanager` and the modes `dark`, `light`. `tools/lib.sh` defines `SHOWCASE_PROJ`.
- **C4 `DarkraiseApplication.SuspendThemePersistence()`** (Task 4; called by the demo harness in Task 4) — `public IDisposable SuspendThemePersistence()`; while any returned scope is undisposed, `OnThemeChanged` returns at once (no `CaptureInto`, no save request). Scopes nest; a second `Dispose` of one scope is a no-op. Test seams: `internal void UseThemeSectionForTest(IApplicationSettings<ThemeState> section)` and `internal void ThemeChangedForTest()`.
- **C5 the frame copy** (Task 5; read by Task 6) — on `CanvasControl`: `internal bool KeepPresentedFrameCopy { get; set; }` (turning it on asks the active document's frames for a full frame; turning it off drops the copy) and `internal bool HasPresentedFrameCopy { get; }`. On `ImageEditorWorkspace`: `public bool KeepPresentedFrameCopy { get; set; }` and `public bool HasPresentedFrameCopy { get; }`, both forwarding to `Canvas`.
- **C6 `ICaptureReady`** (Task 6) — `samples/Darkraise.Win32UIDemo/ICaptureReady.cs`: `internal interface ICaptureReady { Task WhenReadyAsync(); }`. `CaptureHarness.IsActive` (`internal static bool`, set in `TryStart`) and `ImageEditorDemos.EditorRun.WhenShownAsync()` (`public Task`) are Task 6's too.
- **Task 9's inputs:** the plan's first line starts `# Closeout plan 3`; every `**Triage:**` line and every `git commit -m` subject as written in this plan.

## Assumptions (evidence)

- Owner rulings 2026-10-19, recorded here because they override the spec where they conflict: (1) "Resolve all items you can resolve": every item of Part E ends fixed with a test or a recorded check, or closed with a written reason; (2) a check a headless capture cannot reach is done by driving the running demo; no check in this plan needs that, because each one is a capture, a test or a direct run of the demo executable; (3) the plan runs on its own in-place branch `closeout-captures` and the controller fast-forwards master after the final review; (4) XP-9, XP-10 and XP-11 are not in this plan.
- The items: ERR-56 (editor-redesign register row 56), ECO-8 (editor-consumer-options register row 8) and ER-FR-02 (the followups note line `- capture palette not restored when capture.sh kills a run`). Triage records ER-P-T70-b, ER-D-T70 and ER-D-T91-c as duplicates of ECO-8 (`docs/superpowers/notes/2026-10-18-framework-closeout-triage.md`, Triage C header, and rows ER-P-T70-b, ER-D-T70, ER-D-T91-c); no other triage item duplicates ERR-56 or ER-FR-02 (searched for capture, hover, spinner, palette and determinism, 2026-10-19). ERR-55 (the rail-flyout capture state) is in spec 6.3's live-check pass, so closeout plan 4 owns it; ER-D-T91-a and ER-D-T91-b on the same followups line as ER-D-T91-c are closeout plan 4's too.
- `FrameScheduler.Tick` (`src/Darkraise.Win32UI/Graphics/FrameScheduler.cs:55-95`) reads `Environment.TickCount64` and feeds both finite transitions (`BoxTransition`) and every `IFrameTickable`, finite (CheckBox, Chart entrance, Transition, ModalDialog) and endless (BusySpinner, Spinner, MultiSelect's busy chevron, the canvas's marching ants) alike. Pinning the time to a fixed value would stall finite animations mid-flight, so the seam is a pin under which timer ticks advance nothing plus `Advance` in fixed synchronous frames. `Tick` returns before it reads the time, so the cold-start rule (`_lastTickMs == 0 ? FrameIntervalMs`, line 58) can never inject a wall-clock-dependent frame while pinned. The spec's wording ("the scheduler reads time through an internal clock the capture harness can pin") is met by a pin flag rather than a substitutable time value: under a pinned clock no wall time is read at all.
- `MotionSettings.AnimationsEnabled = false` (reduced motion) was rejected as the freeze: it changes what is drawn (`ThemeTokens.MotionMicroMs` and the other tokens become 0, `ThemeTokens.cs:189-204`), so the capture would no longer show the normal look.
- One second covers every finite animation: the longest motion token is `MotionLargeMs` 320 ms (`ThemeTokens.cs:201`), `Transition` defaults to `MotionOpenMs` 180 ms (`Transition.cs:41-45`), the chart entrance is `MotionExpressiveMs` 240 ms (`Chart.cs:362`). An advance is 125 synchronous `Step` calls.
- Other readers of wall time in `src/Darkraise.Win32UI` (`rg -n "TickCount64|Stopwatch" src/Darkraise.Win32UI`, 2026-10-19) and why none changes the acceptance pages (the demo's MultiSelect page, the showcase's code-editor and datamanager windows): `ScrollbarPainter` (hover fade) and `SmoothScroller` (wheel ease) move only after hover or a wheel, which parking and the absence of wheel input rule out; `TabControl`'s content cross-fade (`Stopwatch`, paint-driven, `TabControl.cs:1505-1520`) is finite and ends seconds before the code editor's capture at 4.8 s; `Popover`, `MenuPopup` and `NotificationBanner` animate their own popup HWNDs, which `Window.CaptureClient` never renders; `TextBox`, `ListBox`, `DataGrid.Editing`, `TreeView`, `TabControl` (double-click), `ResizableHandle`, `CodeDisplay.Input`, `CodeDisplay.Keymap`, `HotkeyInput`, `MenuTypeAhead` and `Tooltip` (warm chain) time input, not paint; `UiThreadWatchdog`, `OffscreenRenderer` and `MessageLoop` (drain budget) are diagnostics or scheduling. `CodeDisplay`'s caret blink is a `System.Threading.Timer` (`CodeDisplay.Input.cs:611-638`), but the caret is drawn only while focused (`CodeDisplay.Rendering.cs:141`) and nothing focuses an editor in the showcase capture (`CodeEditorWindow.cs` calls `GoToLine`, which moves the caret without focus, `CodeDisplay.EditCommands.cs:279-297`). `Window`'s shared caret-blink timer (`Window.cs:258-318`, a `SetTimer` at `GetCaretBlinkTime`) drives every focused `TextBox`, whose caret is drawn only while its edit has focus (`TextBox.cs:1122`); the MultiSelect page has no `TextBox`, and the data manager's search box is focused only by Ctrl+K (`DataManagerView.cs:68`), which no capture sends.
- Unverified — Task 8 verifies it: two wall-clock effects remain on the acceptance pages and are believed to render identically either way. The code editor's analysis cell is removed by a 600 ms `System.Threading.Timer` after its fade (`CodeEditorWindow.cs:714-748`); it is the last child of the status bar's left-aligned leading zone, so whether it was removed or only faded out by the advance, nothing visible moves. The demo's status bar shows the window position from `Window.Moved` (`ShellViewModel.cs:48-53`); the hidden capture window never moves after it is created. If Task 8 finds a difference, its diff helper names the region and the task stops rather than loosening the check.
- The demo's capture window is hidden (`App.cs:38-39`), so the real cursor cannot hover it through mouse messages, but `InputRouter.RefreshHoverAtCursor` maps the live cursor into the window after a scroll or zoom (`InputRouter.cs:253-285`, `ScrollViewer.cs:276`, `Window.cs:224`); the showcase's windows are visible. Both harnesses therefore park the cursor. A page with capture states (Image Editor: Surfaces) places the cursor itself during a state and puts it back (`ImageEditorSurfacesDemo.cs`, `PlaceCursor`/`RestoreCursor`), so the demo harness parks once per page, before the page arrives, not before each state. The park point is the primary screen's last pixel, or its first pixel when the target window covers that corner. A run killed by `capture.sh`'s timeout does not put the owner's cursor back; a cursor position is not saved state, so that is accepted.
- Samples cannot see Win32UI internals: `InternalsVisibleTo` names only `Darkraise.Win32UI.Tests` (`src/Darkraise.Win32UI/Darkraise.Win32UI.csproj:30`), and the editor grants internals only to `Darkraise.Imaging.Editor.Testing` and its tests (`src/Darkraise.Imaging.Editor/Darkraise.Imaging.Editor.csproj:17-18`). Hence C1's two public members and C5's public workspace pair; the canvas members stay internal. Parking the pointer stays in each harness (four small `user32` imports each, as the harnesses already duplicate their PNG encoder) rather than becoming more public Win32UI surface.
- `tools/capture.sh` runs only the demo today (`tools/capture.sh:38-50`), but spec 9's acceptance names the showcase's code-editor and data-manager pages, which only `ShowcaseCaptureHarness` captures; Task 2 adds `--showcase` (C3).
- ECO-8: `Window.CaptureClient` builds its context with `renderTargetManager: null` (`Window.cs:2423-2426`), so `CanDrawRetainedBitmap` is false and `CreateRetainedBitmap` throws `NotSupportedException` (`IDrawingContext.cs:286-295`, `Direct2DDrawingContext.cs:1794-1798`); `CanvasControl.PaintViewportContent` then returns without drawing (`CanvasControl.cs:1659-1660`, `:1666-1696`). `IFramePayload.PixelsBgra` is a `ReadOnlySpan<byte>` over a pooled engine buffer that the pump disposes after `ApplyFrame` (`Ports/IFramePayload.cs:12`), so the spec's "can be the retained payload's PixelsBgra" is not possible: the canvas copies the frame. Every pooled buffer holds the whole current frame when it is emitted (`src/Darkraise/Imaging/Viewports/FramePool.cs:52-87`) at a stride of `_framePx.Width * 4` (`FramePool.Resize`), so one copy of `stride * _framePx.Height` bytes is the shown picture. A fresh array per shown frame keeps `DrawImageData`'s cache-by-reference contract (`IDrawingContext.cs:230-238`) in any context; the cost is paid only while the flag is on.
- Unverified — Task 6 Step 4 verifies it: the demo's capture window is hidden, so no live paint allocates the canvas bitmap; frames still arrive, because a fresh frame source renders a full frame (`EditorDocument.EnsureFrames`, `Canvas/EditorDocument.cs:199-215`), and `ApplyFrame`'s no-bitmap branch accepts them (`CanvasControl.cs:2152-2162`). Task 5 copies there as well as after an upload. On open, a frame of the first spec can land just before the fitted one (`CanvasControl.UploadRegion` remarks); the copy keeps only a frame whose stride and length match the current `_framePx`, `PaintPresentedCopy` draws a copy only while its size still equals `_framePx` (otherwise it asks for a full frame), and the demo harness gives a ready page its settle time again before capturing, so the fitted frame lands first.
- The demo's settings file shows the capture walk already persists more than the palette: `samples/Darkraise.Win32UIDemo/bin/Debug/net10.0-windows/settings.json` reads `"mode": "Light"` (read 2026-10-19), the last mode of an earlier `--mode dark,light` run. `SuspendThemePersistence` covers every axis, and the exit save writes the cached theme section, which a suspended change never updates (`DarkraiseApplication.cs:234-240`, `:255-265`). The harness's own `_surfaceAtStart` restore becomes redundant and is removed. The showcase sets `PersistTheme = false` (`samples/Darkraise.Win32UIShowcase/App.cs:25`) and needs no scope.
- Capture states that await something only an animation produces would stall under a pinned clock. None was found: the Surfaces states wait for `ModalDialog.IsOpen`, a `Visible` flag, a command or an operation fraction (`ImageEditorSurfacesDemo.cs`, `WaitForDialogAsync`, `WaitUntilAsync`), the overlay demo waits on `Task.Delay` (`OverlayDemos.cs:1643-1648`). Unverified — Task 6 verifies it by capturing the Surfaces states it names and Task 8 by the manifests carrying no `ERROR:` line. A related case: an animation that changes layout, such as the `DockPane.IsOpen` slide (`DockPane.cs:244-298`) that `ShowOnly` and `RestorePanels` set (`ImageEditorSurfacesDemo.cs:279-303`) or a `Collapsible` group (`Collapsible.cs:292-308`), would otherwise finish only inside the pre-capture advance, and the canvas would re-spec after the PNG is written while `PaintPresentedCopy` stretched the old copy. The demo harness therefore also advances straight after navigation and after each state's entry (C2), and `PaintPresentedCopy` refuses a copy of another size.
- Found while drafting, outside Part E's items and to be filed as closeout register rows rather than built here: in a capture, the Develop clipping overlay and map (`CanvasControl.EnsureClippingBitmap`) and the compare before-picture (`PaintBefore`, `_beforeBitmap`) still need a retained bitmap, so the `clipping-overlay`, `clipping-map`, `compare-split` and `compare-side-by-side` Surfaces states capture the after picture without them.
- Other closeout plans that touch this plan's files: closeout plan 4 (Part B) edits `CanvasControl.cs`, `ImageEditorWorkspace.cs`, `ImageEditorSurfacesDemo.cs` (ER-FR-05) and `CHANGELOG.md`, and closeout plan 5 (Part C) may edit `tools/lib.sh`; both run after this plan in spec order, but if either has landed on master first, re-read the file before editing it: every line number here is at master `1f2cacb0`.
- The closeout register's `check` fails today with one error, the Covers-cell limitation recorded as its row 21; the editor-redesign and consumer-options registers check clean (`register check`, 2026-10-19). Task 9 expects exactly that.
- Every red step's expected failure was reasoned from the source at master `1f2cacb0` (2026-10-19), not run: no task was built during planning. A task whose Step 2 does not fail as stated stops and reports, rather than adjusting the test to fail. The capture comparisons a task runs before its change (Tasks 2 and 3) are evidence, not gates: a pair that happens to match on the old code is recorded and the task continues.
- Plan review round 1 scored assumptions 13 (borderline); the findings were fixed without a further round because none was Critical.
- The Execution line names `subagent` although only two tasks are heavy, which `plan-lint` may dispute: `CLAUDE.md` ("Plans are executed subagent-driven") and spec section 13 require it.

## Task index

1. A pinnable animation clock in Win32UI
2. Showcase captures: pinned clock, parked pointer, capture.sh --showcase
3. Demo captures: pinned clock and parked pointer
4. A capture run never reaches the demo's saved theme
5. The canvas keeps a copy of its shown frame for offscreen captures
6. The demo turns the frame copy on and waits for the picture
7. Changelog and editor README
8. Acceptance: identical captures and the picture in editor captures
9. Close the Part E register rows

---

### Task 1: A pinnable animation clock in Win32UI

**Files:**
- Create: `src/Darkraise.Win32UI/Graphics/AnimationClock.cs`
- Modify: `src/Darkraise.Win32UI/Graphics/FrameScheduler.cs:15` (the interval constant), `:54-95` (`Tick`)
- Test: `tests/Darkraise.Win32UI.Tests/AnimationClockTests.cs` (create)

**Interfaces:**
- Consumes: nothing
- Produces: Contract C1

**Triage:** `ERR-56`

**Implementer:** dr-superpowers:impl-sonnet-high
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 2 = 5

Under a pinned clock the frame timer still fires, but its tick returns before it reads the time, so no animation moves until a harness calls `Advance`. The body of `Tick` after the delta computation moves unchanged into `Step(float)`, which `Advance` calls once per 8 ms frame.

- [ ] **Step 1: Write the failing tests**

Create `tests/Darkraise.Win32UI.Tests/AnimationClockTests.cs`:

```csharp
namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class AnimationClockCollection
{
    public const string Name = "AnimationClock";
}

/// <summary>
/// ERR-56: a capture harness pins the frame clock so two captures of one state are identical. While pinned, a
/// frame-timer tick moves no animation, and time moves only through <see cref="AnimationClock.Advance"/>, in whole
/// frames. The clock is process-wide, so these tests run alone and unpin in a finally: a pinned clock under the
/// parallel suites would freeze every other test's scheduler.
/// </summary>
[Collection(AnimationClockCollection.Name)]
public sealed class AnimationClockTests
{
    public AnimationClockTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private sealed class DeltaProbe : Control, IFrameTickable
    {
        public int Ticks;
        public float Elapsed;

        void IFrameTickable.OnFrameTick(float deltaMs)
        {
            Ticks++;
            Elapsed += deltaMs;
        }
    }

    private static (Window Window, FrameScheduler Scheduler, DeltaProbe Probe) Wire()
    {
        var window = new Window { Width = 100, Height = 100 };
        var scheduler = new FrameScheduler(window);
        window.SetFrameSchedulerForTest(scheduler);
        var probe = new DeltaProbe { OwnerWindow = window };
        scheduler.RegisterContinuous(probe);
        return (window, scheduler, probe);
    }

    [Fact]
    public void APinnedClock_TimerTicksMoveNothing_NotEvenTheColdStartFrame()
    {
        var (_, scheduler, probe) = Wire();
        AnimationClock.Pin();
        try
        {
            // The first tick after a cold start would pass one whole 8 ms frame on an unpinned clock.
            scheduler.Tick();
            scheduler.Tick();
            scheduler.Tick();

            Assert.Equal(0, probe.Ticks);
            Assert.Equal(0f, probe.Elapsed);
        }
        finally
        {
            AnimationClock.UnpinForTest();
        }
    }

    [Fact]
    public void Advance_StepsEveryAnimationInWholeEightMillisecondFrames()
    {
        var (window, _, probe) = Wire();
        AnimationClock.Pin();
        try
        {
            AnimationClock.Advance(window, TimeSpan.FromMilliseconds(100));

            // 100 / 8 is 12.5: a partial frame counts as a whole one.
            Assert.Equal(13, probe.Ticks);
            Assert.Equal(104f, probe.Elapsed);
        }
        finally
        {
            AnimationClock.UnpinForTest();
        }
    }

    [Fact]
    public void AnUnpinnedClock_StillMovesOnATimerTick()
    {
        var (_, scheduler, probe) = Wire();

        scheduler.Tick();

        Assert.Equal(1, probe.Ticks);
        Assert.Equal(8f, probe.Elapsed); // the cold-start frame
    }

    [Fact]
    public void Advance_RefusesANegativeDuration()
    {
        var (window, _, _) = Wire();

        Assert.Throws<ArgumentOutOfRangeException>(() => AnimationClock.Advance(window, TimeSpan.FromMilliseconds(-1)));
    }
}
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `tools/test.sh --project win32ui AnimationClockTests`

Expected: the test project fails to build with CS0103 (`The name 'AnimationClock' does not exist in the current context`); no test runs.

- [ ] **Step 3: Write the implementation**

Record the warning baseline first:

```bash
mkdir -p .superpowers/tmp
tools/warnings.sh win32ui Graphics/ > .superpowers/tmp/plan3-t1-warn-before.txt; echo "exit $?"
```

Create `src/Darkraise.Win32UI/Graphics/AnimationClock.cs`:

```csharp
namespace Darkraise.Win32UI.Graphics;

using Darkraise.Win32UI.Controls;

/// <summary>
/// The clock behind every window's frame animations, for a capture harness that needs two captures of the same
/// state to be identical. Live, the frame timer advances each animation by the wall time between its ticks, so a
/// spinner's phase and a transition's progress at the moment of a capture depend on how the timers fell. After
/// <see cref="Pin"/>, a frame-timer tick advances nothing, and time moves only through <see cref="Advance"/>, in
/// whole frames: a finite animation advanced far enough has finished, and an endless one stands at a phase that
/// depends only on how far it was advanced.
/// </summary>
/// <remarks>
/// Process-wide and one-way: there is no unpin, because a pinned clock is meant for a process that exists to
/// capture. Animations that keep their own timers or read wall time themselves (the scrollbar hover fade, smooth
/// wheel scrolling, the tab content cross-fade, a focused code editor's caret blink, popup fades) are not
/// affected.
/// </remarks>
public static class AnimationClock
{
    private static int _pinned;

    internal static bool IsPinned => Volatile.Read(ref _pinned) != 0;

    /// <summary>From now on a frame-timer tick advances no animation in any window of this process.</summary>
    public static void Pin() => Volatile.Write(ref _pinned, 1);

    /// <summary>
    /// Advances every animation registered with <paramref name="window"/>'s frame scheduler by
    /// <paramref name="duration"/>, synchronously, in frames of the scheduler's 8 ms interval; a partial frame counts
    /// as a whole one. Works whether or not the clock is pinned. Call it on the UI thread.
    /// </summary>
    public static void Advance(Window window, TimeSpan duration)
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentOutOfRangeException.ThrowIfLessThan(duration, TimeSpan.Zero);
        if (window.FrameScheduler is not { } scheduler)
            return;
        long frames = (long)Math.Ceiling(duration.TotalMilliseconds / FrameScheduler.FrameIntervalMs);
        for (long i = 0; i < frames; i++)
            scheduler.Step(FrameScheduler.FrameIntervalMs);
    }

    /// <summary>Test seam: the clock is process-wide, so a test that pins it puts it back.</summary>
    internal static void UnpinForTest() => Volatile.Write(ref _pinned, 0);
}
```

In `src/Darkraise.Win32UI/Graphics/FrameScheduler.cs`, old:

```csharp
    private const int FrameIntervalMs = 8;
```

New:

```csharp
    internal const int FrameIntervalMs = 8;
```

Old:

```csharp
    /// <summary>Called from Window.HandleMessage on WM_TIMER with TimerId.</summary>
    public void Tick()
    {
        long now = Environment.TickCount64;
        float deltaMs = _lastTickMs == 0 ? FrameIntervalMs : MathF.Min(now - _lastTickMs, 100f);
        _lastTickMs = now;

        // Transition-based controls (finite animations)
```

New:

```csharp
    /// <summary>Called from Window.HandleMessage on WM_TIMER with TimerId.</summary>
    public void Tick()
    {
        // A timer tick's timing is wall time, so under a pinned clock it moves nothing — not by its delta and not by
        // the cold-start frame below. AnimationClock.Advance is the only thing that steps a pinned clock.
        if (AnimationClock.IsPinned)
            return;
        long now = Environment.TickCount64;
        float deltaMs = _lastTickMs == 0 ? FrameIntervalMs : MathF.Min(now - _lastTickMs, 100f);
        _lastTickMs = now;
        Step(deltaMs);
    }

    /// <summary>
    /// Advances every registered animation by <paramref name="deltaMs"/>, drops the ones that finished, and
    /// invalidates the window once if any is still running.
    /// </summary>
    internal void Step(float deltaMs)
    {
        // Transition-based controls (finite animations)
```

The rest of the old `Tick` body (from the transition loop to `StopIfIdle();`) stays as it is and is now the body of `Step`.

- [ ] **Step 4: Run the tests to verify they pass**

```bash
csharpier format src/Darkraise.Win32UI/Graphics/AnimationClock.cs src/Darkraise.Win32UI/Graphics/FrameScheduler.cs tests/Darkraise.Win32UI.Tests/AnimationClockTests.cs
tools/test.sh --project win32ui AnimationClockTests
tools/test.sh --project win32ui FrameScheduler
tools/test.sh --project win32ui Transition
tools/warnings.sh win32ui Graphics/ > .superpowers/tmp/plan3-t1-warn-after.txt; diff .superpowers/tmp/plan3-t1-warn-before.txt .superpowers/tmp/plan3-t1-warn-after.txt && echo SAME
```

Expected: every run 0 failed (`FrameScheduler` covers `FrameSchedulerTests` and `ToastStackIdleTickTests`; `Transition` covers the transition and BoxTransition classes, which drive `Tick` on an unpinned clock); `SAME`.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise.Win32UI/Graphics/AnimationClock.cs src/Darkraise.Win32UI/Graphics/FrameScheduler.cs tests/Darkraise.Win32UI.Tests/AnimationClockTests.cs
git commit -m "feat(win32ui): add a pinnable animation clock"
```

---

### Task 2: Showcase captures: pinned clock, parked pointer, capture.sh --showcase

**Files:**
- Modify: `samples/Darkraise.Win32UIShowcase/ShowcaseCaptureHarness.cs:3-130` (usings, fields, `TryStart`, `RunTarget`, `Finish`), `:257-260` (imports)
- Modify: `tools/capture.sh` (whole file)
- Modify: `tools/lib.sh:5` (after `DEMO_EXE`)
- Create (git-ignored, not committed): `.superpowers/tmp/plan3-pngdiff.py` (used again by Tasks 3 and 8)

**Interfaces:**
- Consumes: Contract C1 (`AnimationClock.Pin`, `AnimationClock.Advance`)
- Produces: Contract C3; the showcase half of Contract C2

**Triage:** `ERR-56`

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 1 = 3

The showcase harness captures the launcher and then each app window in dark and light. It now pins the clock when it starts, parks the cursor outside each window right after the window is opened (the settle time lets the leave message arrive), advances one second before each capture, and puts the cursor back when it finishes. `tools/capture.sh --showcase` runs it, since the script runs only the demo today.

- [ ] **Step 1: Give capture.sh a showcase mode**

In `tools/lib.sh`, old:

```bash
DEMO_EXE="$ROOT/samples/Darkraise.Win32UIDemo/bin/Debug/net10.0-windows/Darkraise.Win32UIDemo.exe"
```

New:

```bash
DEMO_EXE="$ROOT/samples/Darkraise.Win32UIDemo/bin/Debug/net10.0-windows/Darkraise.Win32UIDemo.exe"
SHOWCASE_PROJ="$ROOT/samples/Darkraise.Win32UIShowcase/Darkraise.Win32UIShowcase.csproj"
```

Replace the whole of `tools/capture.sh` with:

```bash
#!/usr/bin/env bash
# Render demo pages to PNG headlessly through the demo's CaptureHarness and print the file paths.
# This is how a visual change gets looked at before it is reported as done.
#
#   tools/capture.sh Card                        one page by label (case-insensitive) or index
#   tools/capture.sh Card "Node graph" 12        several pages
#   tools/capture.sh --mode light --preset glass Card
#   tools/capture.sh --all                       every page (slow)
#   tools/capture.sh --no-build Card             demo was built already
#   tools/capture.sh --state dialog-ImageSize "Image Editor: Surfaces"   some states of a page with states
#   tools/capture.sh --showcase                  every Win32UI Showcase window, dark and light (no pages, no --mode)
# Options: --preset default|glass|scifi[,..]  --mode dark|light[,..]  --surface <SurfacePalette>  --radius <Radius>  --out DIR  --settle <ms>  --state <s>[,..]  --size <w>x<h>
# Two runs of the same pages write identical PNGs: both harnesses pin the animation clock and park the pointer.
set -uo pipefail
source "$(dirname "${BASH_SOURCE[0]}")/lib.sh"

PRESETS="default"; MODES="dark"; RADIUS=""; OUT=""; NOBUILD=""; PAGES=(); ALL=""; SETTLE=""; STATES=""; SIZE=""; SURFACE=""; SHOWCASE=""
while [ $# -gt 0 ]; do
  case "$1" in
    --preset) PRESETS="$2"; shift 2 ;;
    --mode) MODES="$2"; shift 2 ;;
    --radius) RADIUS="$2"; shift 2 ;;
    --out) OUT="$2"; shift 2 ;;
    --settle) SETTLE="$2"; shift 2 ;;
    --state) STATES="$2"; shift 2 ;;
    --size) SIZE="$2"; shift 2 ;;
    --surface) SURFACE="$2"; shift 2 ;;
    --showcase) SHOWCASE=1; shift ;;
    --no-build) NOBUILD=1; shift ;;
    --all) ALL=1; shift ;;
    -h|--help) sed -n '2,13p' "$0"; exit 0 ;;
    *) PAGES+=("$1"); shift ;;
  esac
done
if [ -n "$SHOWCASE" ]; then
  if [ -n "$ALL" ] || [ ${#PAGES[@]} -gt 0 ]; then echo "--showcase captures every showcase window and takes no pages or --all"; exit 2; fi
  PROJ="$SHOWCASE_PROJ"; IMAGE='Darkraise.Win32UIShowcase'
else
  if [ -z "$ALL" ] && [ ${#PAGES[@]} -eq 0 ]; then echo "usage: tools/capture.sh <page label|index>... (or --all, or --showcase)"; exit 2; fi
  PROJ="$DEMO_PROJ"; IMAGE='Darkraise.Win32UIDemo'
fi

STAMP=$(date +%Y%m%d-%H%M%S)
[ -z "$OUT" ] && OUT="$RUN_DIR/capture-$STAMP"
mkdir -p "$OUT"

if [ -z "$NOBUILD" ]; then
  "$ROOT/tools/build.sh" "$PROJ" >"$RUN_DIR/capture-build.log" 2>&1 || { tail -30 "$RUN_DIR/capture-build.log"; echo "$IMAGE build failed"; exit 1; }
fi

PAGE_CSV=""
if [ ${#PAGES[@]} -gt 0 ]; then PAGE_CSV=$(IFS=,; printf '%s' "${PAGES[*]}"); fi
START=$(date +%s)
DRUI_CAPTURE_DIR="$(winpath "$OUT")" DRUI_CAPTURE_PRESETS="$PRESETS" DRUI_CAPTURE_MODES="$MODES" \
DRUI_CAPTURE_PAGES="$PAGE_CSV" DRUI_RADIUS="$RADIUS" DRUI_CAPTURE_SETTLE_MS="$SETTLE" \
DRUI_CAPTURE_STATES="$STATES" DRUI_WINDOW_SIZE="$SIZE" DRUI_CAPTURE_SURFACE="$SURFACE" \
  timeout 300 dotnet run --project "$PROJ" --no-build >"$RUN_DIR/capture-run.log" 2>&1
RC=$?
kill_spawned_since "$IMAGE" "$START"

MANIFEST="$OUT/manifest.tsv"
if [ ! -f "$MANIFEST" ]; then
  echo "no manifest written (exit $RC); run log:"; tail -20 "$RUN_DIR/capture-run.log"; exit 1
fi
if grep -q "ERROR:" "$MANIFEST"; then echo "capture errors:"; grep "ERROR:" "$MANIFEST"; fi
N=$(grep -vc "ERROR:" "$MANIFEST")
if [ "$N" -eq 0 ]; then
  if [ -n "$SHOWCASE" ]; then echo "the showcase captured nothing"; else echo "no page matched: ${PAGE_CSV:-<all>} (labels are matched case-insensitively against the sidebar names)"; fi
  exit 1
fi
echo "captured $N page(s):"
WOUT=$(winpath "$OUT")
if [ -n "$SHOWCASE" ]; then
  while IFS=$'\t' read -r target mode file _; do
    case "$file" in ERROR:*) continue ;; esac
    printf '  %s/%s\n' "$target" "$mode"
    printf '%s\\%s\n' "$WOUT" "$file"
  done <"$MANIFEST"
else
  while IFS=$'\t' read -r preset mode idx label file _; do
    case "$file" in ERROR:*) continue ;; esac
    printf '  %s/%s  #%s  %s\n' "$preset" "$mode" "$idx" "$label"
    printf '%s\\%s\n' "$WOUT" "$file"
  done <"$MANIFEST"
fi
```

Run: `bash -n tools/capture.sh && tools/capture.sh --showcase Card; echo "exit $?"`

Expected: `--showcase captures every showcase window and takes no pages or --all`, then `exit 2`.

- [ ] **Step 2: Record two showcase runs on the unchanged harness**

```bash
tools/capture.sh --showcase --out .superpowers/tmp/plan3-t2-before-a
tools/capture.sh --showcase --no-build --out .superpowers/tmp/plan3-t2-before-b
for f in code-editor_dark code-editor_light datamanager_dark datamanager_light; do
  cmp -s .superpowers/tmp/plan3-t2-before-a/$f.png .superpowers/tmp/plan3-t2-before-b/$f.png && echo "$f same" || echo "$f differs"
done
```

Expected: each run prints `captured 10 page(s):` and ten paths. Record which pairs differ; this is evidence of ERR-56 (hover from the owner's cursor, wall-clock animation phases), not a gate.

- [ ] **Step 3: Pin, park and advance in the showcase harness**

In `samples/Darkraise.Win32UIShowcase/ShowcaseCaptureHarness.cs`, old:

```csharp
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;
```

New:

```csharp
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;
```

Old:

```csharp
    private static readonly (string Name, AppTheme Mode)[] Modes = [("dark", AppTheme.Dark), ("light", AppTheme.Light)];
```

New:

```csharp
    private static readonly (string Name, AppTheme Mode)[] Modes = [("dark", AppTheme.Dark), ("light", AppTheme.Light)];

    // Before every capture the animations advance by this much, in whole frames of a pinned clock: longer than any
    // finite animation (the longest motion token is 320 ms), so each has finished, and an endless one stands at a
    // phase that depends only on the walk, not on how the timers fell (ERR-56).
    private static readonly TimeSpan CaptureAdvance = TimeSpan.FromSeconds(1);

    // The owner's cursor, put back when the walk ends; the walk parks it outside each window it captures.
    private ScreenPoint? _cursorAtStart;
```

Old:

```csharp
        Directory.CreateDirectory(dir);
        var harness = new ShowcaseCaptureHarness(launcherWindow, dir);
```

New:

```csharp
        Directory.CreateDirectory(dir);
        // From here on only a capture moves an animation, so two runs capture the same frame of it.
        AnimationClock.Pin();
        var harness = new ShowcaseCaptureHarness(launcherWindow, dir);
        if (GetCursorPos(out var cursor))
            harness._cursorAtStart = cursor;
```

Old:

```csharp
        ThemeManager.SetTheme(mode);
        ForceRepaint(window);
        ScheduleAfter(
            targetIdx < 0 ? 400 : ShowcaseApps.All[targetIdx].CaptureSettleMs,
            () =>
            {
                ForceRepaint(window);
```

New:

```csharp
        // Out of the window now that it exists, so nothing on it is hovered; the settle time lets the leave arrive.
        ParkPointer(window);
        ThemeManager.SetTheme(mode);
        ForceRepaint(window);
        ScheduleAfter(
            targetIdx < 0 ? 400 : ShowcaseApps.All[targetIdx].CaptureSettleMs,
            () =>
            {
                AnimationClock.Advance(window, CaptureAdvance);
                ForceRepaint(window);
```

Old:

```csharp
        catch { }
        MessageLoop.Exit();
    }
```

New:

```csharp
        catch { }
        if (_cursorAtStart is { } cursor)
            SetCursorPos(cursor.X, cursor.Y);
        MessageLoop.Exit();
    }
```

Old:

```csharp
    private static void ForceRepaint(Window window)
    {
        // RDW_INVALIDATE | RDW_ERASE | RDW_ALLCHILDREN | RDW_UPDATENOW
        RedrawWindow(window.Handle, IntPtr.Zero, IntPtr.Zero, 0x0001 | 0x0004 | 0x0080 | 0x0100);
    }
```

New:

```csharp
    private static void ForceRepaint(Window window)
    {
        // RDW_INVALIDATE | RDW_ERASE | RDW_ALLCHILDREN | RDW_UPDATENOW
        RedrawWindow(window.Handle, IntPtr.Zero, IntPtr.Zero, 0x0001 | 0x0004 | 0x0080 | 0x0100);
    }

    // The real cursor stands wherever its owner left it, and a window under it shows hover. The primary screen's
    // last pixel is outside the window unless the window reaches that corner; then its first pixel is used.
    private static void ParkPointer(Window window)
    {
        int x = GetSystemMetrics(SmCxScreen) - 1;
        int y = GetSystemMetrics(SmCyScreen) - 1;
        if (GetWindowRect(window.Handle, out var rect) && x >= rect.Left && x < rect.Right && y >= rect.Top && y < rect.Bottom)
            (x, y) = (0, 0);
        SetCursorPos(x, y);
    }
```

Old:

```csharp
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool RedrawWindow(IntPtr hwnd, IntPtr lprcUpdate, IntPtr hrgnUpdate, uint flags);
}
```

New:

```csharp
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool RedrawWindow(IntPtr hwnd, IntPtr lprcUpdate, IntPtr hrgnUpdate, uint flags);

    private const int SmCxScreen = 0;
    private const int SmCyScreen = 1;

    [LibraryImport("user32.dll")]
    private static partial int GetSystemMetrics(int index);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetWindowRect(IntPtr hwnd, out ScreenRect rect);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetCursorPos(out ScreenPoint point);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetCursorPos(int x, int y);

    [StructLayout(LayoutKind.Sequential)]
    private record struct ScreenPoint(int X, int Y);

    [StructLayout(LayoutKind.Sequential)]
    private record struct ScreenRect(int Left, int Top, int Right, int Bottom);
}
```

- [ ] **Step 4: Write the PNG diff helper**

It prints the bounding box of the pixels two harness PNGs differ in, so a differing pair names its region.

```bash
mkdir -p .superpowers/tmp
cat > .superpowers/tmp/plan3-pngdiff.py <<'PY'
# Compares two capture-harness PNGs pixel by pixel and prints the bounding box of the pixels that differ.
# The harnesses write truecolour, filter 0, stored-deflate PNGs, so decoding needs only zlib.
import struct
import sys
import zlib


def load(path):
    data = open(path, "rb").read()
    pos, idat, width, height = 8, b"", 0, 0
    while pos < len(data):
        length, kind = struct.unpack(">I4s", data[pos : pos + 8])
        body = data[pos + 8 : pos + 8 + length]
        if kind == b"IHDR":
            width, height = struct.unpack(">II", body[:8])
        elif kind == b"IDAT":
            idat += body
        pos += 12 + length
    raw = zlib.decompress(idat)
    stride = 1 + width * 3
    return width, height, [raw[y * stride + 1 : (y + 1) * stride] for y in range(height)]


(wa, ha, a), (wb, hb, b) = load(sys.argv[1]), load(sys.argv[2])
if (wa, ha) != (wb, hb):
    print(f"size differs: {wa}x{ha} vs {wb}x{hb}")
    sys.exit(1)
xs, ys = [], []
for y in range(ha):
    if a[y] != b[y]:
        for x in range(wa):
            if a[y][x * 3 : x * 3 + 3] != b[y][x * 3 : x * 3 + 3]:
                xs.append(x)
                ys.append(y)
if not xs:
    print("identical pixels")
    sys.exit(0)
print(f"{len(xs)} pixels differ, x {min(xs)}..{max(xs)}, y {min(ys)}..{max(ys)}")
sys.exit(1)
PY
```

Expected: no output.

- [ ] **Step 5: Two runs give identical PNGs**

```bash
csharpier format samples/Darkraise.Win32UIShowcase/ShowcaseCaptureHarness.cs
tools/capture.sh --showcase --out .superpowers/tmp/plan3-t2-after-a
tools/capture.sh --showcase --no-build --out .superpowers/tmp/plan3-t2-after-b
for f in .superpowers/tmp/plan3-t2-after-a/*.png; do
  n=$(basename "$f"); cmp -s "$f" ".superpowers/tmp/plan3-t2-after-b/$n" && echo "$n same" || { echo "$n DIFFERS"; python -I .superpowers/tmp/plan3-pngdiff.py "$f" ".superpowers/tmp/plan3-t2-after-b/$n"; }
done
pwsh -NoProfile -File tools/orphans.ps1
```

Expected: both runs print `captured 10 page(s):`; the four pairs spec 9 names (`code-editor_dark`, `code-editor_light`, `datamanager_dark`, `datamanager_light`) print `same`; no darkraise process is listed. Any other differing pair (launcher, settings, dashboard) is reported with the region the helper prints, and the task continues. Open `code-editor_dark.png`, `code-editor_light.png`, `datamanager_dark.png` and `datamanager_light.png` from `.superpowers/tmp/plan3-t2-after-a` with the Read tool: the code editor's status bar no longer shows the "Running code analysis…" cell, the data manager's grid shows no hovered row, and nothing is half-faded. If one of the four named pairs differs, report it with its region and stop: the check is not loosened.

- [ ] **Step 6: Commit**

```bash
git add samples/Darkraise.Win32UIShowcase/ShowcaseCaptureHarness.cs tools/capture.sh tools/lib.sh
git commit -m "feat(capture): repeatable showcase captures"
```

---

### Task 3: Demo captures: pinned clock and parked pointer

**Files:**
- Modify: `samples/Darkraise.Win32UIDemo/CaptureHarness.cs:5-8` (usings), `:32-35` (fields), `:70-82` (`TryStart`), `:107-118` (`RunCell`), `:145-158` (`Capture`), `:200-210` (`RunState`), `:240-256` (`Finish`, `ForceRepaint`), `:465-471` (imports)

**Interfaces:**
- Consumes: Contract C1
- Produces: the demo half of Contract C2

**Triage:** `ERR-56`

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 0 - spec 0 - coupling 1 - risk 1 = 2

The demo's capture window is hidden, but the router can still map the live cursor into it after a scroll or zoom, so the harness parks the cursor once per page, before the page arrives. A page with states moves the cursor itself while entering one and puts it back. The clock advances right after navigation and right after a state is entered, so a layout-changing animation (a panel sliding open, a group expanding) has finished before the settle and the page's follow-up work (the editor canvas re-speccing) happens inside the settle, and again right before the capture, for what the settle started.

- [ ] **Step 1: Record two MultiSelect runs on the unchanged harness**

```bash
mkdir -p .superpowers/tmp
tools/capture.sh --mode dark,light --out .superpowers/tmp/plan3-t3-before-a MultiSelect
tools/capture.sh --no-build --mode dark,light --out .superpowers/tmp/plan3-t3-before-b MultiSelect
for f in .superpowers/tmp/plan3-t3-before-a/*.png; do
  n=$(basename "$f"); cmp -s "$f" ".superpowers/tmp/plan3-t3-before-b/$n" && echo "$n same" || echo "$n differs"
done
```

Expected: each run prints `captured 2 page(s):`. Record which pair differs (the Busy section's spinner phase follows wall time); this is evidence, not a gate.

- [ ] **Step 2: Pin, park and advance in the demo harness**

In `samples/Darkraise.Win32UIDemo/CaptureHarness.cs`, old:

```csharp
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;
using Darkraise.Win32UIDemo.ViewModels;
```

New:

```csharp
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;
using Darkraise.Win32UIDemo.ViewModels;
```

Old:

```csharp
    // How long a page gets between navigation and its capture. A page that starts an engine and opens a
    // document needs more than the default, which only covers the 150 ms page transition.
    private readonly int _settleMs;
    private readonly System.Text.StringBuilder _manifest = new();
```

New:

```csharp
    // How long a page gets between navigation and its capture, for the work it starts. A page that starts an engine
    // and opens a document needs more than the default. The page transition itself finishes in Capture's advance.
    private readonly int _settleMs;
    private readonly System.Text.StringBuilder _manifest = new();

    // Before every capture the animations advance by this much, in whole frames of a pinned clock: longer than any
    // finite animation (the longest motion token is 320 ms), so each has finished, and an endless one (a busy
    // spinner) stands at a phase that depends only on the walk, not on how the timers fell (ERR-56).
    private static readonly TimeSpan CaptureAdvance = TimeSpan.FromSeconds(1);

    // The owner's cursor, put back when the walk ends; the walk parks it outside the window.
    private ScreenPoint? _cursorAtStart;
```

Old:

```csharp
        Directory.CreateDirectory(dir);
        var harness = new CaptureHarness(window, shell, dir);
```

New:

```csharp
        Directory.CreateDirectory(dir);
        // From here on only Capture moves an animation, so two runs capture the same frame of it.
        AnimationClock.Pin();
        var harness = new CaptureHarness(window, shell, dir);
        if (GetCursorPos(out var cursor))
            harness._cursorAtStart = cursor;
```

Old:

```csharp
        // Apply theme axes, then navigate. Both mutate the live shell.
        ThemeManager.SetTheme(mode);
```

New:

```csharp
        // Out of the window before the page arrives, so nothing on it comes out hovered. A page with states may move
        // the cursor while it enters one; it puts the cursor back here.
        ParkPointer();

        // Apply theme axes, then navigate. Both mutate the live shell.
        ThemeManager.SetTheme(mode);
```

Old:

```csharp
        _ = _shell.NavigateAsync(_shell.Pages[page].Key);
```

New:

```csharp
        _ = _shell.NavigateAsync(_shell.Pages[page].Key);
        // Before the settle, so what the page's own animations change (a panel's slide, a group's height) is in place
        // while the page does its follow-up work, not only inside the capture.
        AnimationClock.Advance(_window, CaptureAdvance);
```

Old:

```csharp
                        RunState(page, states, index + 1, stem, prefix, label, done);
                        return;
                    }
                    ForceRepaint();
```

New:

```csharp
                        RunState(page, states, index + 1, stem, prefix, label, done);
                        return;
                    }
                    // The state's own animations finish before its settle, as a page's do after navigation.
                    AnimationClock.Advance(_window, CaptureAdvance);
                    ForceRepaint();
```

Old:

```csharp
        // Force a synchronous repaint (main window + native children), allow the
        // 150ms transition to settle, then capture and advance.
```

New:

```csharp
        // Force a synchronous repaint (main window + native children), give the page its settle time, then capture
        // and advance.
```

Old:

```csharp
    private void Capture(string stem, string prefix, string label)
    {
        ForceRepaint();
```

New:

```csharp
    private void Capture(string stem, string prefix, string label)
    {
        AnimationClock.Advance(_window, CaptureAdvance);
        ForceRepaint();
```

Old:

```csharp
        catch { }
        MessageLoop.Exit();
    }
```

New:

```csharp
        catch { }
        if (_cursorAtStart is { } cursor)
            SetCursorPos(cursor.X, cursor.Y);
        MessageLoop.Exit();
    }
```

Old:

```csharp
    private void ForceRepaint()
    {
        // RDW_INVALIDATE | RDW_ERASE | RDW_ALLCHILDREN | RDW_UPDATENOW
        RedrawWindow(_window.Handle, IntPtr.Zero, IntPtr.Zero, 0x0001 | 0x0004 | 0x0080 | 0x0100);
    }
```

New:

```csharp
    private void ForceRepaint()
    {
        // RDW_INVALIDATE | RDW_ERASE | RDW_ALLCHILDREN | RDW_UPDATENOW
        RedrawWindow(_window.Handle, IntPtr.Zero, IntPtr.Zero, 0x0001 | 0x0004 | 0x0080 | 0x0100);
    }

    // The capture window is hidden, but after a scroll or a zoom the router maps the live cursor into it, so a control
    // under the cursor could come out hovered. The primary screen's last pixel is outside the window unless the window
    // reaches that corner; then its first pixel is used.
    private void ParkPointer()
    {
        int x = GetSystemMetrics(SmCxScreen) - 1;
        int y = GetSystemMetrics(SmCyScreen) - 1;
        if (GetWindowRect(_window.Handle, out var rect) && x >= rect.Left && x < rect.Right && y >= rect.Top && y < rect.Bottom)
            (x, y) = (0, 0);
        SetCursorPos(x, y);
    }
```

Old:

```csharp
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool RedrawWindow(IntPtr hwnd, IntPtr lprcUpdate, IntPtr hrgnUpdate, uint flags);
}
```

New:

```csharp
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool RedrawWindow(IntPtr hwnd, IntPtr lprcUpdate, IntPtr hrgnUpdate, uint flags);

    private const int SmCxScreen = 0;
    private const int SmCyScreen = 1;

    [LibraryImport("user32.dll")]
    private static partial int GetSystemMetrics(int index);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetWindowRect(IntPtr hwnd, out ScreenRect rect);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetCursorPos(out ScreenPoint point);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetCursorPos(int x, int y);

    [StructLayout(LayoutKind.Sequential)]
    private record struct ScreenPoint(int X, int Y);

    [StructLayout(LayoutKind.Sequential)]
    private record struct ScreenRect(int Left, int Top, int Right, int Bottom);
}
```

- [ ] **Step 3: Two runs give identical PNGs**

```bash
csharpier format samples/Darkraise.Win32UIDemo/CaptureHarness.cs
tools/capture.sh --mode dark,light --out .superpowers/tmp/plan3-t3-after-a MultiSelect
tools/capture.sh --no-build --mode dark,light --out .superpowers/tmp/plan3-t3-after-b MultiSelect
for f in .superpowers/tmp/plan3-t3-after-a/*.png; do
  n=$(basename "$f"); cmp -s "$f" ".superpowers/tmp/plan3-t3-after-b/$n" && echo "$n same" || { echo "$n DIFFERS"; python -I .superpowers/tmp/plan3-pngdiff.py "$f" ".superpowers/tmp/plan3-t3-after-b/$n"; }
done
tools/capture.sh --mode dark --size 1800x1300 --state strip-Move,dialog-ImageSize "Image Editor: Surfaces"
pwsh -NoProfile -File tools/orphans.ps1
```

Expected: both MultiSelect runs print `captured 2 page(s):` and both pairs print `same`. The Surfaces run prints `captured 2 page(s):` with no `capture errors:` block (the pinned clock stalls no state). No darkraise process is listed. Open both `.superpowers/tmp/plan3-t3-after-a` PNGs with the Read tool: the MultiSelect page is complete, the Busy section shows its spinner, and nothing is mid-transition. If a pair differs, report it with the region the helper prints and stop: the check is not loosened.

- [ ] **Step 4: Commit**

```bash
git add samples/Darkraise.Win32UIDemo/CaptureHarness.cs
git commit -m "fix(demo): make demo captures repeatable"
```

---

### Task 4: A capture run never reaches the demo's saved theme

**Files:**
- Modify: `src/Darkraise.Win32UI/Application/DarkraiseApplication.cs:23` (field), `:255-265` (`OnThemeChanged`, new members after it)
- Modify: `samples/Darkraise.Win32UIDemo/CaptureHarness.cs:5` (using), `:27-30` (fields), `:63` (constructor), `TryStart`, `Finish`
- Test: `tests/Darkraise.Win32UI.Tests/ThemePersistenceSuspensionTests.cs` (create)
- Create (git-ignored, not committed): `.superpowers/tmp/plan3-killed-run.sh`

**Interfaces:**
- Consumes: nothing
- Produces: Contract C4

**Triage:** `ER-FR-02`

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 1 = 4

`DarkraiseApplication` saves the theme on every `ThemeManager.TokensChanged` when `PersistTheme` is set, and the demo harness changes the mode, radius and palette for its walk. A run killed at `capture.sh`'s timeout never reaches the harness's `Finish`, so the saved theme keeps the walk's values. The harness now holds a suspension scope for its whole run, so none of the walk's changes is saved.

- [ ] **Step 1: Show a killed run changing the saved palette**

Create `.superpowers/tmp/plan3-killed-run.sh`:

```bash
mkdir -p .superpowers/tmp
cat > .superpowers/tmp/plan3-killed-run.sh <<'SCRIPT'
#!/usr/bin/env bash
# One demo capture run killed at a timeout before its first capture, as tools/capture.sh's timeout kills a slow
# run. Prints the saved surface and mode before and after the run, then puts the owner's settings file back.
set -uo pipefail
cd "$(git rev-parse --show-toplevel)"
source tools/lib.sh
BIN=samples/Darkraise.Win32UIDemo/bin/Debug/net10.0-windows
SETTINGS="$BIN/settings.json"
BACKUP=.superpowers/tmp/plan3-settings-backup.json
OUTDIR=.superpowers/tmp/plan3-killed-run
mkdir -p "$OUTDIR"
had=0
if [ -f "$SETTINGS" ]; then cp "$SETTINGS" "$BACKUP"; had=1; fi
echo "before: $(rg -o --no-line-number '"(surface|mode)": "[A-Za-z]+"' "$SETTINGS" 2>/dev/null | tr '\n' ' ')"
START=$(date +%s)
DRUI_CAPTURE_DIR="$(winpath "$OUTDIR")" DRUI_CAPTURE_SURFACE=Ocean DRUI_CAPTURE_MODES=dark \
DRUI_CAPTURE_PAGES=MultiSelect DRUI_CAPTURE_SETTLE_MS=60000 timeout 15 "$BIN/Darkraise.Win32UIDemo.exe"
echo "run exit $?"
kill_spawned_since 'Darkraise.Win32UIDemo' "$START"
echo "after: $(rg -o --no-line-number '"(surface|mode)": "[A-Za-z]+"' "$SETTINGS" 2>/dev/null | tr '\n' ' ')"
if [ "$had" -eq 1 ]; then cp "$BACKUP" "$SETTINGS"; else rm -f "$SETTINGS"; fi
SCRIPT
bash -n .superpowers/tmp/plan3-killed-run.sh && echo SYNTAX-OK
tools/build.sh samples/Darkraise.Win32UIDemo/Darkraise.Win32UIDemo.csproj
bash .superpowers/tmp/plan3-killed-run.sh
```

Expected: `SYNTAX-OK`; the build succeeds; `run exit 124` (the timeout killed the demo 15 s in, 45 s before its first capture); the `after:` line reads `"surface": "Ocean"` while `before:` read another palette (the walk's palette was saved within a second, 300 ms after `SetSurface`). If `before:` already read Ocean, rerun with `DRUI_CAPTURE_SURFACE=Sepia` in the script. Report both lines.

- [ ] **Step 2: Write the failing tests**

Create `tests/Darkraise.Win32UI.Tests/ThemePersistenceSuspensionTests.cs`:

```csharp
namespace Darkraise.Win32UI.Tests;

using Darkraise.DependencyInjection;
using Darkraise.Settings;
using Darkraise.Win32UI.Application;
using Darkraise.Win32UI.Theming;

/// <summary>
/// ER-FR-02: a run that changes the theme for its own purposes (the demo's capture harness) holds
/// <see cref="DarkraiseApplication.SuspendThemePersistence"/> for its whole run, so its changes never reach the saved
/// theme, even when the run is killed before it could put them back.
/// </summary>
[Collection("ThemeManager")]
public sealed class ThemePersistenceSuspensionTests
{
    public ThemePersistenceSuspensionTests() =>
        ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private sealed class App : DarkraiseApplication
    {
        protected override void ConfigureServices(IServiceRegistry services) { }
    }

    private sealed class Section : IApplicationSettings<ThemeState>
    {
        public ThemeState Settings { get; } = new();

        public void Save() { }

        public Task SaveAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    [Fact]
    public void AThemeChangeWhileSuspended_LeavesTheSavedThemeAsItWas()
    {
        using var app = new App();
        var section = new Section();
        app.UseThemeSectionForTest(section);

        using (app.SuspendThemePersistence())
        {
            ThemeManager.SetSurface(SurfacePalette.Ocean);
            ThemeManager.SetTheme(AppTheme.Light);
            app.ThemeChangedForTest();
        }

        Assert.Equal(SurfacePalette.Neutral, section.Settings.Surface);
        Assert.Equal(ThemeMode.Dark, section.Settings.Mode);
    }

    [Fact]
    public void ScopesNest_ADoubleDisposeIsHarmless_AndTheNextChangeAfterTheLastScopeIsSaved()
    {
        using var app = new App();
        var section = new Section();
        app.UseThemeSectionForTest(section);
        var outer = app.SuspendThemePersistence();
        var inner = app.SuspendThemePersistence();

        inner.Dispose();
        inner.Dispose(); // must not release the outer scope as well
        ThemeManager.SetSurface(SurfacePalette.Ocean);
        app.ThemeChangedForTest();
        Assert.Equal(SurfacePalette.Neutral, section.Settings.Surface);

        outer.Dispose();
        ThemeManager.SetSurface(SurfacePalette.Slate);
        app.ThemeChangedForTest();
        Assert.Equal(SurfacePalette.Slate, section.Settings.Surface);
    }
}
```

- [ ] **Step 3: Run the tests to verify they fail**

Run: `tools/test.sh --project win32ui ThemePersistenceSuspensionTests`

Expected: the test project fails to build with CS1061 (`'ThemePersistenceSuspensionTests.App' does not contain a definition for 'UseThemeSectionForTest'`, and the same for `SuspendThemePersistence` and `ThemeChangedForTest`); no test runs.

- [ ] **Step 4: Write the implementation**

Record the warning baseline first:

```bash
tools/warnings.sh win32ui Application/ > .superpowers/tmp/plan3-t4-warn-before.txt; echo "exit $?"
```

In `src/Darkraise.Win32UI/Application/DarkraiseApplication.cs`, old:

```csharp
    private Action? _detachZoomPersistence;
```

New:

```csharp
    private Action? _detachZoomPersistence;
    private int _themePersistenceSuspensions;
```

Old:

```csharp
    private void OnThemeChanged()
    {
        if (_themeSection is null)
            return;
```

New:

```csharp
    private void OnThemeChanged()
    {
        // Suspended: the cached section is left as it is too, so the save at exit writes the theme from before.
        if (_themeSection is null || _themePersistenceSuspensions > 0)
            return;
```

Old:

```csharp
    private void RequestSettingsSave()
    {
```

New:

```csharp
    /// <summary>
    /// Stops the theme from being saved while the returned scope is open: a theme change made then neither updates
    /// the saved theme nor schedules a save, and the save at exit writes the theme as it was before the scope opened.
    /// For a run that changes the theme for its own purposes and may be killed before it can put it back, such as a
    /// capture harness. Scopes nest, and disposing one twice is harmless. A change made inside a scope is not saved
    /// when the last scope closes; the next change after that is. Call it on the UI thread. Has no effect unless
    /// <see cref="ApplicationConfiguration.PersistTheme"/> is set.
    /// </summary>
    public IDisposable SuspendThemePersistence()
    {
        _themePersistenceSuspensions++;
        return new ThemePersistenceScope(this);
    }

    /// <summary>Test seam: the theme section <see cref="OnThemeChanged"/> writes into, as a persisting run sets it.</summary>
    internal void UseThemeSectionForTest(IApplicationSettings<ThemeState> section) => _themeSection = section;

    /// <summary>Test seam: runs the handler a persisting run attaches to <see cref="ThemeManager.TokensChanged"/>.</summary>
    internal void ThemeChangedForTest() => OnThemeChanged();

    private sealed class ThemePersistenceScope(DarkraiseApplication application) : IDisposable
    {
        private DarkraiseApplication? _application = application;

        public void Dispose()
        {
            if (_application is null)
                return;
            _application._themePersistenceSuspensions--;
            _application = null;
        }
    }

    private void RequestSettingsSave()
    {
```

In `samples/Darkraise.Win32UIDemo/CaptureHarness.cs` (as Task 3 left it), old:

```csharp
using System.Runtime.InteropServices;
using Darkraise.Win32UI.Controls;
```

New:

```csharp
using System.Runtime.InteropServices;
using Darkraise.Win32UI.Application;
using Darkraise.Win32UI.Controls;
```

Old:

```csharp
    // DRUI_CAPTURE_SURFACE: a capture under another surface palette than the demo's own Neutral. The palette the
    // demo started with is put back at the end, because the demo persists its theme.
    private readonly SurfacePalette? _surface;
    private readonly SurfacePalette _surfaceAtStart;
```

New:

```csharp
    // DRUI_CAPTURE_SURFACE: a capture under another surface palette than the demo's own Neutral.
    private readonly SurfacePalette? _surface;

    // The demo saves its theme on every change. Held for the whole walk, so the modes, radius and palette the walk
    // sets never reach the saved theme, even when tools/capture.sh kills the run at its timeout (ER-FR-02).
    private IDisposable? _themePersistence;
```

Old:

```csharp
                : null;
        _surfaceAtStart = ThemeManager.Surface;
        _settleMs =
```

New:

```csharp
                : null;
        _settleMs =
```

Old:

```csharp
        var harness = new CaptureHarness(window, shell, dir);
        if (GetCursorPos(out var cursor))
```

New:

```csharp
        var harness = new CaptureHarness(window, shell, dir);
        harness._themePersistence = DarkraiseApplication.Current?.SuspendThemePersistence();
        if (GetCursorPos(out var cursor))
```

Old:

```csharp
    private void Finish()
    {
        if (_surface is not null)
            ThemeManager.SetSurface(_surfaceAtStart);
        try
```

New:

```csharp
    private void Finish()
    {
        // Nothing to put back: the walk's theme changes were never saved, and the save at exit writes the theme the
        // demo started with.
        _themePersistence?.Dispose();
        try
```

- [ ] **Step 5: Run the tests, then the killed run again**

```bash
csharpier format src/Darkraise.Win32UI/Application/DarkraiseApplication.cs tests/Darkraise.Win32UI.Tests/ThemePersistenceSuspensionTests.cs samples/Darkraise.Win32UIDemo/CaptureHarness.cs
tools/test.sh --project win32ui ThemePersistence
tools/test.sh --project win32ui DarkraiseApplication
tools/test.sh --project win32ui ThemeBootstrap
tools/warnings.sh win32ui Application/ > .superpowers/tmp/plan3-t4-warn-after.txt; diff .superpowers/tmp/plan3-t4-warn-before.txt .superpowers/tmp/plan3-t4-warn-after.txt && echo SAME
tools/build.sh samples/Darkraise.Win32UIDemo/Darkraise.Win32UIDemo.csproj
bash .superpowers/tmp/plan3-killed-run.sh
tools/capture.sh --mode dark --surface Ocean MultiSelect
pwsh -NoProfile -File tools/orphans.ps1
```

Expected: every test run 0 failed (`ThemePersistence` covers `ThemePersistenceTests` and the new `ThemePersistenceSuspensionTests`, `DarkraiseApplication` covers `DarkraiseApplicationTeardownTests`, `ThemeBootstrap` covers `ThemeBootstrapTests`); `SAME`; the killed run prints `run exit 124` and an `after:` line identical to its `before:` line; the full capture prints `captured 1 page(s):` and no `capture errors:`. Open its PNG with the Read tool: the page is drawn in the Ocean palette, so the walk still applies `--surface` while it no longer saves it. No darkraise process is listed.

- [ ] **Step 6: Commit**

```bash
git add src/Darkraise.Win32UI/Application/DarkraiseApplication.cs tests/Darkraise.Win32UI.Tests/ThemePersistenceSuspensionTests.cs samples/Darkraise.Win32UIDemo/CaptureHarness.cs
git commit -m "fix(win32ui): let captures suspend theme saving"
```

---

### Task 5: The canvas keeps a copy of its shown frame for offscreen captures

**Files:**
- Modify: `src/Darkraise.Imaging.Editor/Canvas/CanvasControl.cs:78` (fields), `:1659-1660` and `:1693-1696` (`PaintViewportContent`), `:1814` (new members after `PaintContentForTest`), `:2158-2161` and `:2197` (`ApplyFrame`), `:2345` (`Release`)
- Modify: `src/Darkraise.Imaging.Editor/ImageEditorWorkspace.cs:2506` (after `Canvas`)
- Test: `tests/Darkraise.Imaging.Editor.Tests/Canvas/PresentedFrameCopyTests.cs` (create)
- Test: `tests/Darkraise.Imaging.Editor.Tests/ImageEditorWorkspaceTests.cs` (one test added)

**Interfaces:**
- Consumes: nothing
- Produces: Contract C5

**Triage:** `ECO-8`

**Implementer:** dr-superpowers:impl-sonnet-high
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 2 = 5

An offscreen capture context has no render target manager, so it can neither allocate nor draw the canvas's retained bitmap, and the canvas paints a bare checkerboard. With the flag on, every frame that becomes the shown picture is copied (a new array each time, tightly packed at `_framePx`), in both the upload path and the no-bitmap path, and a context that cannot draw the bitmap draws the copy through `DrawImageData` at the bitmap's destination, pan offset, clip and sampling, as long as the copy's size is still the current spec's; a copy of an older size is not stretched, and a full frame is asked for instead. When no copy exists yet, such a paint asks for a full frame. Live painting is unchanged while the flag is off, because the copy is then always null.

- [ ] **Step 1: Write the failing tests**

Create `tests/Darkraise.Imaging.Editor.Tests/Canvas/PresentedFrameCopyTests.cs`:

```csharp
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Layout;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Canvas;

/// <summary>
/// ECO-8: an offscreen capture context (Window.CaptureClient) cannot allocate or draw the canvas's retained bitmap.
/// With <see cref="CanvasControl.KeepPresentedFrameCopy"/> on, the canvas keeps the last shown frame on the CPU and
/// draws it there through DrawImageData. <see cref="RecordingDrawingContext"/> is such a context: IDrawingContext's
/// defaults refuse to allocate a retained bitmap and to draw one.
/// </summary>
[Collection("ThemeManager")]
public sealed class PresentedFrameCopyTests
{
    private const int Width = 800;
    private const int Height = 600;

    private static CanvasControl NewCanvas() => new(post: action => action()) { Width = Width, Height = Height };

    // Big enough that scale 1 shows only part of it, so the frame is the whole 800 x 600 viewport.
    private static EditorDocument NewDocument(FakeDocumentSurface surface) => new(surface, "photo.jpg", post: action => action());

    private static FakeDocumentSurface NewSurface() => new() { CanvasSize = new SizeI(4000, 3000) };

    private static byte[] Pixels(byte fill) => Enumerable.Repeat(fill, Width * 4 * Height).ToArray();

    private static FakeFramePayload FullFrame(byte[] pixels) => new(pixels, Width * 4, new RectI(0, 0, Width, Height));

    private static RecordingDrawingContext Paint(CanvasControl canvas)
    {
        var ctx = new RecordingDrawingContext();
        canvas.PaintContentForTest(ctx, new Rectangle(0, 0, Width, Height));
        return ctx;
    }

    [Fact]
    public async Task WithTheCopyKept_AContextWithoutTheBitmap_DrawsTheLastShownFrame()
    {
        var surface = NewSurface();
        using var canvas = NewCanvas();
        await using var document = NewDocument(surface);
        canvas.KeepPresentedFrameCopy = true;
        canvas.Workspace = document;
        Assert.Equal(new SizeI(Width, Height), surface.LastSpec!.Value.OutputPixels);

        surface.Frames!.Emit(FullFrame(Pixels(0x11)));
        var latest = Pixels(0x5A);
        surface.Frames.Emit(FullFrame(latest));

        var image = Assert.Single(Paint(canvas).Images);
        Assert.Equal((Width, Height), (image.Width, image.Height));
        Assert.Equal((0f, 0f, (float)Width, (float)Height), (image.X, image.Y, image.W, image.H));
        Assert.True(Array.TrueForAll(image.Pixels, b => b == 0x5A));
        // A copy, not the engine's pooled buffer, which the next frame overwrites.
        Assert.NotSame(latest, image.Pixels);
        Assert.True(canvas.HasPresentedFrameCopy);
    }

    [Fact]
    public async Task WithoutTheCopy_TheContextStillDrawsNoFrame_AndAsksForNone()
    {
        var surface = NewSurface();
        using var canvas = NewCanvas();
        await using var document = NewDocument(surface);
        canvas.Workspace = document;
        surface.Frames!.Emit(FullFrame(Pixels(0x5A)));

        var ctx = Paint(canvas);

        Assert.Empty(ctx.Images);
        Assert.Equal(0, surface.Frames.FullFrameCount);
        Assert.False(canvas.HasPresentedFrameCopy);
    }

    [Fact]
    public async Task WithTheCopyKept_ButNoFrameYet_APaintAsksForAFullFrame()
    {
        var surface = NewSurface();
        using var canvas = NewCanvas();
        await using var document = NewDocument(surface);
        canvas.KeepPresentedFrameCopy = true; // before the document: there is nothing to ask yet
        canvas.Workspace = document;
        Assert.Equal(0, surface.Frames!.FullFrameCount);

        var ctx = Paint(canvas);

        Assert.Empty(ctx.Images);
        Assert.Equal(1, surface.Frames.FullFrameCount);
    }

    [Fact]
    public async Task TurningTheCopyOn_AsksForAFullFrame_AndTurningItOff_DropsTheCopy()
    {
        var surface = NewSurface();
        using var canvas = NewCanvas();
        await using var document = NewDocument(surface);
        canvas.Workspace = document;

        canvas.KeepPresentedFrameCopy = true;
        Assert.Equal(1, surface.Frames!.FullFrameCount);
        surface.Frames.Emit(FullFrame(Pixels(0x5A)));
        Assert.True(canvas.HasPresentedFrameCopy);

        canvas.KeepPresentedFrameCopy = false;

        Assert.False(canvas.HasPresentedFrameCopy);
        Assert.Empty(Paint(canvas).Images);
    }

    [Fact]
    public async Task AFrameOfAnotherSize_IsNotKept()
    {
        var surface = NewSurface();
        using var canvas = NewCanvas();
        await using var document = NewDocument(surface);
        canvas.KeepPresentedFrameCopy = true;
        canvas.Workspace = document;

        // A superseded spec's frame: one pixel wide, so its stride is not the current frame's.
        surface.Frames!.Emit(new FakeFramePayload(new byte[4], 4, new RectI(0, 0, 1, 1)));

        Assert.False(canvas.HasPresentedFrameCopy);
    }

    [Fact]
    public async Task DetachingTheDocument_DropsTheCopy()
    {
        var surface = NewSurface();
        using var canvas = NewCanvas();
        await using var document = NewDocument(surface);
        canvas.KeepPresentedFrameCopy = true;
        canvas.Workspace = document;
        surface.Frames!.Emit(FullFrame(Pixels(0x5A)));

        canvas.Workspace = null;

        Assert.False(canvas.HasPresentedFrameCopy);
    }

    [Fact]
    public async Task ACopyOfAnOlderSpecSize_IsNotStretched_AndAFullFrameIsAskedFor()
    {
        var surface = NewSurface();
        using var canvas = NewCanvas();
        await using var document = NewDocument(surface);
        canvas.KeepPresentedFrameCopy = true;
        canvas.Workspace = document;
        surface.Frames!.Emit(FullFrame(Pixels(0x5A)));
        Assert.Equal(0, surface.Frames.FullFrameCount);

        // A re-spec, as a panel sliding open or a window resize makes one; the copy is still 800 x 600.
        canvas.ArrangeOverride(new Rectangle(0, 0, 1024, 768));
        var ctx = Paint(canvas);

        Assert.Empty(ctx.Images);
        Assert.Equal(1, surface.Frames.FullFrameCount);
    }

    [Fact]
    public async Task ThePanOffsetMovesTheCopy_AsItMovesTheBitmap()
    {
        var surface = NewSurface();
        using var canvas = NewCanvas();
        await using var document = NewDocument(surface);
        canvas.KeepPresentedFrameCopy = true;
        canvas.Workspace = document;
        canvas.ApplyView(new CanvasViewState(1.0, new PointD(100, 50)));
        surface.Frames!.Emit(FullFrame(Pixels(0x5A)));

        canvas.ApplyView(new CanvasViewState(1.0, new PointD(90, 30)));

        var image = Assert.Single(Paint(canvas).Images);
        Assert.Equal((10f, 20f), (image.X, image.Y));
    }
}
```

In `tests/Darkraise.Imaging.Editor.Tests/ImageEditorWorkspaceTests.cs`, old:

```csharp
public sealed class ImageEditorWorkspaceTests
{
    [Fact]
    public async Task ASessionHoldsSeveralWorkspaces_EachWithItsOwnDispatcherAndStatus()
```

New (the new test becomes the class's first):

```csharp
public sealed class ImageEditorWorkspaceTests
{
    [Fact]
    public async Task KeepPresentedFrameCopy_IsTheCanvasCopy_AndNoCopyExistsBeforeAFrameIsShown()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();
        Assert.False(workspace.KeepPresentedFrameCopy);

        workspace.KeepPresentedFrameCopy = true;

        Assert.True(workspace.Canvas.KeepPresentedFrameCopy);
        Assert.False(workspace.HasPresentedFrameCopy);
    }

    [Fact]
    public async Task ASessionHoldsSeveralWorkspaces_EachWithItsOwnDispatcherAndStatus()
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `tools/test.sh --project editor PresentedFrameCopyTests`

Expected: the editor test project fails to build with CS1061 (`'CanvasControl' does not contain a definition for 'KeepPresentedFrameCopy'`, the same for `HasPresentedFrameCopy`, and for `ImageEditorWorkspace`); no test runs.

- [ ] **Step 3: Write the implementation**

In `src/Darkraise.Imaging.Editor/Canvas/CanvasControl.cs`, old:

```csharp
    private bool _bitmapFilled;
```

New:

```csharp
    private bool _bitmapFilled;
    private bool _keepPresentedFrameCopy;

    /// <summary>
    /// The last shown frame's pixels under <see cref="KeepPresentedFrameCopy"/>, tightly packed at their own size,
    /// which is <see cref="_framePx"/> as it was when the frame landed.
    /// </summary>
    private (byte[] Pixels, SizeI Size)? _presentedCopy;
```

Old:

```csharp
        if (_bitmap is { } owned && !ctx.CanDrawRetainedBitmap(owned))
            return;
```

New:

```csharp
        if (_bitmap is { } owned && !ctx.CanDrawRetainedBitmap(owned))
        {
            PaintPresentedCopy(ctx, viewport, workspace);
            return;
        }
```

Old:

```csharp
            {
                // Leave the field null so a later live paint retries cleanly.
                return;
            }
```

New:

```csharp
            {
                // Leave the field null so a later live paint retries cleanly.
                if (_keepPresentedFrameCopy)
                {
                    // A context that cannot allocate never reaches the full-frame request below, so without a copy to
                    // show, a capture-only run would wait for a frame nobody asked for.
                    if (_presentedCopy is null)
                        workspace.Frames?.RequestFullFrame();
                    else
                        PaintPresentedCopy(ctx, viewport, workspace);
                }
                return;
            }
```

Old:

```csharp
    internal void PaintContentForTest(IDrawingContext ctx, Rectangle contentArea) => OnPaintContent(ctx, contentArea);
```

New:

```csharp
    internal void PaintContentForTest(IDrawingContext ctx, Rectangle contentArea) => OnPaintContent(ctx, contentArea);

    /// <summary>
    /// Keeps a CPU copy of every frame that becomes the shown picture and draws it where the drawing context cannot
    /// draw the retained bitmap: the offscreen capture contexts, which have no render target manager. Off by default,
    /// because the copy costs one frame of memory and one copy per shown frame. Turning it on asks for a full frame,
    /// so a copy arrives without waiting for an edit; turning it off drops the copy.
    /// </summary>
    internal bool KeepPresentedFrameCopy
    {
        get => _keepPresentedFrameCopy;
        set
        {
            if (_keepPresentedFrameCopy == value)
                return;
            _keepPresentedFrameCopy = value;
            if (value)
                _workspace?.Frames?.RequestFullFrame();
            else
                _presentedCopy = null;
        }
    }

    /// <summary>True once a shown frame has been copied under <see cref="KeepPresentedFrameCopy"/>.</summary>
    internal bool HasPresentedFrameCopy => _presentedCopy is not null;

    // A new array every time: DrawImageData may cache its upload against the array reference, so reusing one array
    // could show an older frame. A frame whose size is not the current spec's belongs to a superseded spec.
    private void CopyShownFrame(IFramePayload payload)
    {
        if (!_keepPresentedFrameCopy)
            return;
        var size = _framePx;
        int rowBytes = size.Width * 4;
        var pixels = payload.PixelsBgra;
        if (size.Width <= 0 || size.Height <= 0 || payload.Stride != rowBytes || pixels.Length < rowBytes * size.Height)
            return;
        _presentedCopy = (pixels[..(rowBytes * size.Height)].ToArray(), size);
    }

    /// <summary>
    /// The kept copy, drawn where <see cref="PaintViewportContent"/> blits the retained bitmap: the same destination,
    /// pan offset, clip and sampling. Draws nothing without a copy, or with one whose size is not the current spec's.
    /// </summary>
    private void PaintPresentedCopy(IDrawingContext ctx, Rectangle viewport, EditorDocument workspace)
    {
        if (_presentedCopy is not { } copy)
            return;
        // A copy from before a re-spec (a resize, a zoom, a panel that slid open) would be stretched into the new
        // viewport; the capture shows the checkerboard instead and asks for the current frame.
        if (copy.Size != _framePx)
        {
            workspace.Frames?.RequestFullFrame();
            return;
        }
        var offset = PendingPanOffset;
        var offsetX = (float)(offset.X / DpiScale);
        var offsetY = (float)(offset.Y / DpiScale);
        var clip = ctx.SaveState();
        ctx.SetClip(viewport.X, viewport.Y, viewport.Width, viewport.Height);
        ctx.DrawImageData(
            copy.Pixels,
            copy.Size.Width,
            copy.Size.Height,
            viewport.X + offsetX,
            viewport.Y + offsetY,
            viewport.Width,
            viewport.Height,
            workspace.View.Scale > CrispAboveScale ? BitmapInterpolation.NearestNeighbor : BitmapInterpolation.Linear
        );
        ctx.RestoreState(clip);
    }
```

Old:

```csharp
            // No bitmap yet: this frame is still the current picture.
            _renderedView = _specView;
            return true;
```

New:

```csharp
            // No bitmap yet: this frame is still the current picture.
            _renderedView = _specView;
            CopyShownFrame(payload);
            return true;
```

Old:

```csharp
        _bitmapFilled = true;
```

New:

```csharp
        _bitmapFilled = true;
        CopyShownFrame(payload);
```

Old:

```csharp
        _renderedView = null;
        _specViewport = default;
```

New:

```csharp
        _renderedView = null;
        _presentedCopy = null;
        _specViewport = default;
```

In `src/Darkraise.Imaging.Editor/ImageEditorWorkspace.cs`, old:

```csharp
    public CanvasControl Canvas { get; }
```

New:

```csharp
    public CanvasControl Canvas { get; }

    /// <summary>
    /// Keeps a CPU copy of the picture the canvas last showed, so an offscreen capture of the window
    /// (<c>Window.CaptureClient</c>, whose drawing context cannot hold the canvas's GPU bitmap) shows the picture
    /// instead of a bare checkerboard. Off by default; while on, it costs one frame of memory (about 8 MB at 1080p)
    /// and one copy per shown frame. Live painting is the same either way. Set it before the workspace is shown.
    /// </summary>
    public bool KeepPresentedFrameCopy
    {
        get => Canvas.KeepPresentedFrameCopy;
        set => Canvas.KeepPresentedFrameCopy = value;
    }

    /// <summary>
    /// True once the canvas has kept a shown frame under <see cref="KeepPresentedFrameCopy"/>: a capture taken from
    /// then on shows the picture.
    /// </summary>
    public bool HasPresentedFrameCopy => Canvas.HasPresentedFrameCopy;
```

- [ ] **Step 4: Run the tests to verify they pass**

```bash
csharpier format src/Darkraise.Imaging.Editor/Canvas/CanvasControl.cs src/Darkraise.Imaging.Editor/ImageEditorWorkspace.cs tests/Darkraise.Imaging.Editor.Tests/Canvas/PresentedFrameCopyTests.cs tests/Darkraise.Imaging.Editor.Tests/ImageEditorWorkspaceTests.cs
tools/test.sh --project editor PresentedFrameCopyTests
tools/test.sh --project editor ImageEditorWorkspaceTests
tools/test.sh --project editor --shard Darkraise.Imaging.Editor.Tests.Canvas
```

Expected: every run 0 failed (the Canvas shard covers `CanvasControlTests`, `CanvasBackdropTests`, `CanvasCompareCaptureTests`, `ClippingDisplayTests` and the pump tests, whose paint and upload paths this task touches; the editor builds with `TreatWarningsAsErrors`, so a clean build means no new warning).

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise.Imaging.Editor/Canvas/CanvasControl.cs src/Darkraise.Imaging.Editor/ImageEditorWorkspace.cs tests/Darkraise.Imaging.Editor.Tests/Canvas/PresentedFrameCopyTests.cs tests/Darkraise.Imaging.Editor.Tests/ImageEditorWorkspaceTests.cs
git commit -m "feat(editor): keep a frame copy for captures"
```

---

### Task 6: The demo turns the frame copy on and waits for the picture

**Files:**
- Create: `samples/Darkraise.Win32UIDemo/ICaptureReady.cs`
- Modify: `samples/Darkraise.Win32UIDemo/CaptureHarness.cs` (`IsActive`, `TryStart`, the settle callback in `RunCell`, `FindStates` becomes `FindPart`, new `WhenReady`)
- Modify: `samples/Darkraise.Win32UIDemo/Demos/ImageEditorDemos.cs:219` (`EditorFrame`), `:311` (before `Stop`), `:387-389` (`EditorRun` constructor), `:426-427` (after `Opened`)
- Modify: `samples/Darkraise.Win32UIDemo/Demos/ImageEditorSurfacesDemo.cs:39` (`SurfacesFrame`), `:162` (after `States`)

**Interfaces:**
- Consumes: Contract C5 (`ImageEditorWorkspace.KeepPresentedFrameCopy`, `HasPresentedFrameCopy`)
- Produces: Contract C6

**Triage:** `ECO-8, ER-P-T70-b, ER-D-T70, ER-D-T91-c`

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 1 = 3

Every editor workspace the demo builds goes through `ImageEditorDemos.EditorRun`, which now sets the flag when the capture harness is running. A page whose picture arrives after it is on screen implements `ICaptureReady`; the harness waits for it (up to the state timeout), gives the page its settle time again so the fitted frame lands after the first one, and only then captures the page or enters its states. ER-P-T70-b, ER-D-T70 and ER-D-T91-c are this same capture limitation seen on the Develop canvas; the `panel-Develop` capture below is their check.

- [ ] **Step 1: Record the editor capture without the copy**

```bash
mkdir -p .superpowers/tmp
tools/capture.sh --mode dark --size 1800x1300 --out .superpowers/tmp/plan3-t6-before "Image Editor: Baseline"
```

Expected: `captured 1 page(s):`. Open the PNG with the Read tool: the canvas shows only the checkerboard (ECO-8 on the current code). Report what is seen.

- [ ] **Step 2: Add the readiness interface and the harness wait**

Create `samples/Darkraise.Win32UIDemo/ICaptureReady.cs`:

```csharp
namespace Darkraise.Win32UIDemo;

/// <summary>
/// A demo page whose picture arrives after the page is on screen, such as an image editor's canvas.
/// <see cref="CaptureHarness"/> finds it anywhere in the page's tree and waits for <see cref="WhenReadyAsync"/> before
/// the page's first capture.
/// </summary>
internal interface ICaptureReady
{
    /// <summary>Completes once the page shows what a capture of it should show.</summary>
    Task WhenReadyAsync();
}
```

In `samples/Darkraise.Win32UIDemo/CaptureHarness.cs` (as Tasks 3 and 4 left it), old:

```csharp
    /// <summary>Start the harness if DRUI_CAPTURE_DIR is set. Returns true if capture mode is active.</summary>
    public static bool TryStart(Window window, ShellViewModel shell)
```

New:

```csharp
    /// <summary>
    /// True once the harness has started. A page reads it while it is built, for a setting only a capture needs, such
    /// as the image editor's kept frame copy.
    /// </summary>
    internal static bool IsActive { get; private set; }

    /// <summary>Start the harness if DRUI_CAPTURE_DIR is set. Returns true if capture mode is active.</summary>
    public static bool TryStart(Window window, ShellViewModel shell)
```

Old:

```csharp
        Directory.CreateDirectory(dir);
        // From here on only Capture moves an animation, so two runs capture the same frame of it.
```

New:

```csharp
        Directory.CreateDirectory(dir);
        IsActive = true;
        // From here on only Capture moves an animation, so two runs capture the same frame of it.
```

Old:

```csharp
                var prefix = $"{presetName}\t{modeName}\t{page:D3}";
                if (FindStates(_window) is { } states)
                {
                    RunState(
                        states,
                        SelectStates(states.States),
                        0,
                        stem,
                        prefix,
                        label,
                        () => RunCell(presetIdx, modeIdx, pageIdx + 1)
                    );
                    return;
                }
                Capture(stem, prefix, label);
                RunCell(presetIdx, modeIdx, pageIdx + 1);
```

New:

```csharp
                var prefix = $"{presetName}\t{modeName}\t{page:D3}";
                WhenReady(
                    prefix,
                    label,
                    () =>
                    {
                        if (FindPart<ICaptureStates>(_window) is { } states)
                        {
                            RunState(
                                states,
                                SelectStates(states.States),
                                0,
                                stem,
                                prefix,
                                label,
                                () => RunCell(presetIdx, modeIdx, pageIdx + 1)
                            );
                            return;
                        }
                        Capture(stem, prefix, label);
                        RunCell(presetIdx, modeIdx, pageIdx + 1);
                    }
                );
```

Old:

```csharp
    private static ICaptureStates? FindStates(Control control)
    {
        if (control is ICaptureStates states)
            return states;
        if (control is ContainerControl container)
            foreach (var child in container.Children)
                if (FindStates(child) is { } found)
                    return found;
        return null;
    }
```

New:

```csharp
    private static T? FindPart<T>(Control control)
        where T : class
    {
        if (control is T part)
            return part;
        if (control is ContainerControl container)
            foreach (var child in container.Children)
                if (FindPart<T>(child) is { } found)
                    return found;
        return null;
    }

    // A page that says when its picture has arrived is waited for, then given its settle time again for what follows
    // the first picture (an editor's fitted frame lands just after its first one). A page that fails or never gets
    // there is recorded as an error and captured as it is, so the walk moves on.
    private void WhenReady(string prefix, string label, Action next)
    {
        if (FindPart<ICaptureReady>(_window) is not { } ready)
        {
            next();
            return;
        }
        Task waiting;
        try
        {
            waiting = ready.WhenReadyAsync().WaitAsync(StateTimeout);
        }
        catch (Exception ex)
        {
            waiting = Task.FromException(ex);
        }
        waiting.ContinueWith(
            t =>
                MessageLoop.BeginInvoke(() =>
                {
                    if (t.Exception is { } failure)
                        _manifest.AppendLine($"{prefix}\t{label} [ready]\tERROR: {failure.GetBaseException().Message}");
                    ScheduleAfter(_settleMs, next);
                }),
            TaskScheduler.Default
        );
    }
```

- [ ] **Step 3: Turn the copy on in the editor pages and report readiness**

In `samples/Darkraise.Win32UIDemo/Demos/ImageEditorDemos.cs`, old:

```csharp
            Documents = new DocumentRegistry();
            Workspace = new ImageEditorWorkspace(Session, Documents);
            var workspace = Workspace;
```

New:

```csharp
            Documents = new DocumentRegistry();
            Workspace = new ImageEditorWorkspace(Session, Documents);
            // An offscreen capture cannot draw the canvas's GPU bitmap, so under the capture harness the canvas keeps a
            // copy of the shown frame for it (ECO-8).
            Workspace.KeepPresentedFrameCopy = CaptureHarness.IsActive;
            var workspace = Workspace;
```

Old:

```csharp
        /// <summary>Completes once the sample picture is the active document; cancelled if this run is disposed first.</summary>
        public Task Opened { get; }
```

New:

```csharp
        /// <summary>Completes once the sample picture is the active document; cancelled if this run is disposed first.</summary>
        public Task Opened { get; }

        /// <summary>
        /// Completes once the sample picture is open and, when the canvas keeps a frame copy, once that copy exists, so
        /// a capture shows the picture. Throws when no copy arrives within ten seconds.
        /// </summary>
        public async Task WhenShownAsync()
        {
            await Opened;
            for (int i = 0; i < 200 && Workspace.KeepPresentedFrameCopy && !Workspace.HasPresentedFrameCopy; i++)
                await Task.Delay(50);
            if (Workspace.KeepPresentedFrameCopy && !Workspace.HasPresentedFrameCopy)
                throw new InvalidOperationException("The sample picture never reached the canvas.");
        }
```

Old:

```csharp
    private sealed class EditorFrame : LPC.StackPanel
```

New:

```csharp
    private sealed class EditorFrame : LPC.StackPanel, ICaptureReady
```

Old:

```csharp
        private void Stop()
        {
            if (_running is not { } running)
```

New:

```csharp
        // The capture harness waits for the running editor's picture before it captures the page.
        public Task WhenReadyAsync() => _running?.WhenShownAsync() ?? Task.CompletedTask;

        private void Stop()
        {
            if (_running is not { } running)
```

In `samples/Darkraise.Win32UIDemo/Demos/ImageEditorSurfacesDemo.cs`, old:

```csharp
    private sealed partial class SurfacesFrame : LPC.StackPanel, ICaptureStates
```

New:

```csharp
    private sealed partial class SurfacesFrame : LPC.StackPanel, ICaptureStates, ICaptureReady
```

Old:

```csharp
        public IReadOnlyList<string> States { get; }
```

New:

```csharp
        public IReadOnlyList<string> States { get; }

        // The capture harness waits for the editor's picture before it enters the first state.
        public Task WhenReadyAsync() => _run.WhenShownAsync();
```

- [ ] **Step 4: The editor captures show the picture**

```bash
csharpier format samples/Darkraise.Win32UIDemo/ICaptureReady.cs samples/Darkraise.Win32UIDemo/CaptureHarness.cs samples/Darkraise.Win32UIDemo/Demos/ImageEditorDemos.cs samples/Darkraise.Win32UIDemo/Demos/ImageEditorSurfacesDemo.cs
tools/capture.sh --mode dark,light --size 1800x1300 --out .superpowers/tmp/plan3-t6-pages "Image Editor: Baseline" "Image Editor: Subset" "Image Editor: Everything"
tools/capture.sh --no-build --mode dark,light --size 1800x1300 --state panel-Develop,strip-Brush,selection-zoomed --out .superpowers/tmp/plan3-t6-surfaces "Image Editor: Surfaces"
pwsh -NoProfile -File tools/orphans.ps1
```

Expected: the first run prints `captured 6 page(s):`, the second `captured 6 page(s):`, neither prints `capture errors:`, and no darkraise process is listed. Open all twelve PNGs with the Read tool. Each canvas shows the sample picture over the checkerboard: a gradient from rose at the left to sky blue at the bottom right, with an amber disc above and right of the centre (`ImageEditorDemos.SamplePath`). In `selection-zoomed` the picture is magnified with crisp pixels under the marquee. In both `panel-Develop` captures the Develop canvas shows the picture (ER-P-T70-b, ER-D-T70, ER-D-T91-c). Report what each PNG shows. If any canvas still shows only the checkerboard, report which and stop (systematic debugging: is `HasPresentedFrameCopy` true, did a frame reach `ApplyFrame`).

- [ ] **Step 5: Commit**

```bash
git add samples/Darkraise.Win32UIDemo/ICaptureReady.cs samples/Darkraise.Win32UIDemo/CaptureHarness.cs samples/Darkraise.Win32UIDemo/Demos/ImageEditorDemos.cs samples/Darkraise.Win32UIDemo/Demos/ImageEditorSurfacesDemo.cs
git commit -m "fix(demo): show the canvas picture in captures"
```

---

### Task 7: Changelog and editor README

**Files:**
- Modify: `CHANGELOG.md` (the `### Added` list under `## [Unreleased]`)
- Modify: `src/Darkraise.Imaging.Editor/README.md` (a section before `## Namespaces`)

**Interfaces:**
- Consumes: Contracts C1, C3, C4 and C5 (names only)
- Produces: nothing

**Triage:** none (documentation of the seams Tasks 1 to 6 added)

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 0 = 2

- [ ] **Step 1: Add the changelog entries**

In `CHANGELOG.md`, under `## [Unreleased]`, insert these bullets as the last items of the `### Added` list, directly before the first `### Changed` heading (keep the blank line before that heading):

```markdown
- `Darkraise.Win32UI`: `AnimationClock.Pin()` and `AnimationClock.Advance(window, duration)`, for a capture harness.
  Once pinned, a frame-timer tick advances no animation, and time moves only through `Advance`, in whole 8 ms frames,
  so two captures of the same state are identical.
- `Darkraise.Win32UI`: `DarkraiseApplication.SuspendThemePersistence()`, a scope during which theme changes are not
  saved. The Win32UI Demo's capture harness holds it for its whole run, so a run killed at its timeout no longer
  leaves the demo on the capture's mode or palette.
- `Darkraise.Imaging.Editor`: `ImageEditorWorkspace.KeepPresentedFrameCopy` and `HasPresentedFrameCopy`. The canvas
  keeps a CPU copy of the shown frame and draws it in an offscreen capture (`Window.CaptureClient`), which cannot
  draw its GPU bitmap, so captures show the picture. Off by default.
- `tools/capture.sh --showcase` captures every Win32UI Showcase window in dark and light. The demo and showcase
  capture harnesses pin the animation clock, park the pointer outside the window and put it back at the end, so two
  runs of the same page write identical PNGs.
```

- [ ] **Step 2: Add the README section**

In `src/Darkraise.Imaging.Editor/README.md`, insert this section directly before the line `## Namespaces`:

```markdown
## Offscreen captures

An offscreen capture of the window (`Window.CaptureClient`) draws through a context that cannot hold the canvas's
GPU bitmap, so the canvas shows a bare checkerboard there. A host that captures, such as a visual-test harness, sets
`workspace.KeepPresentedFrameCopy = true` before the workspace is shown: the canvas then keeps a CPU copy of every
frame it shows and draws that copy in the capture. `HasPresentedFrameCopy` turns true once the first copy exists,
which is when a capture shows the picture. The copy costs one frame of memory (about 8 MB at 1080p) and one copy per
shown frame; live painting is the same with it on or off.

```

- [ ] **Step 3: Check**

```bash
rg -n "AnimationClock.Pin|SuspendThemePersistence|KeepPresentedFrameCopy|capture.sh --showcase" CHANGELOG.md
rg -n "^## Offscreen captures|^## Namespaces" src/Darkraise.Imaging.Editor/README.md
```

Expected: four changelog lines, each above the first `### Changed` line number (`rg -n "^### Changed" CHANGELOG.md | head -1`); the README prints `## Offscreen captures` with a smaller line number than `## Namespaces`.

- [ ] **Step 4: Commit**

```bash
git add CHANGELOG.md src/Darkraise.Imaging.Editor/README.md
git commit -m "docs(changelog): note the capture seams"
```

---

### Task 8: Acceptance: identical captures and the picture in editor captures

**Files:**
- Create (git-ignored, not committed): `.superpowers/tmp/plan3-accept/` (the diff helper `.superpowers/tmp/plan3-pngdiff.py` is Task 2's)

**Interfaces:**
- Consumes: Contract C3 (`tools/capture.sh --showcase`), the commits of Tasks 1 to 7
- Produces: nothing

**Triage:** none (spec section 9's acceptance and spec 14's checks for this plan)

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 0 - spec 0 - coupling 1 - risk 0 = 1

This task changes no tracked file and commits nothing. A failed check is reported with its evidence and stops the task; nothing is loosened or retried into a pass.

- [ ] **Step 1: Check the PNG diff helper Task 2 wrote**

```bash
f=$(ls .superpowers/tmp/plan3-t3-after-a/*.png | head -1)
python -I .superpowers/tmp/plan3-pngdiff.py "$f" "$f"
```

Expected: `identical pixels` (a file compared with itself). If the helper is missing, write it again from Task 2 Step 4.

- [ ] **Step 2: Two consecutive MultiSelect runs**

```bash
A=.superpowers/tmp/plan3-accept
tools/capture.sh --mode dark,light --out $A/ms-a MultiSelect
tools/capture.sh --no-build --mode dark,light --out $A/ms-b MultiSelect
for f in $A/ms-a/*.png; do n=$(basename "$f"); cmp -s "$f" "$A/ms-b/$n" && echo "$n same" || { echo "$n DIFFERS"; python -I .superpowers/tmp/plan3-pngdiff.py "$f" "$A/ms-b/$n"; }; done
```

Expected: both runs print `captured 2 page(s):`; both pairs print `same`.

- [ ] **Step 3: Two consecutive showcase runs**

```bash
A=.superpowers/tmp/plan3-accept
tools/capture.sh --showcase --out $A/sc-a
tools/capture.sh --showcase --no-build --out $A/sc-b
for f in $A/sc-a/*.png; do n=$(basename "$f"); cmp -s "$f" "$A/sc-b/$n" && echo "$n same" || { echo "$n DIFFERS"; python -I .superpowers/tmp/plan3-pngdiff.py "$f" "$A/sc-b/$n"; }; done
```

Expected: both runs print `captured 10 page(s):`; `code-editor_dark.png`, `code-editor_light.png`, `datamanager_dark.png` and `datamanager_light.png` print `same` (spec 9's acceptance), and so do the other six. A differing pair outside the four named ones is reported with its region but does not fail spec 9's acceptance.

- [ ] **Step 4: The editor pages show the picture in dark and light**

```bash
A=.superpowers/tmp/plan3-accept
tools/capture.sh --mode dark,light --size 1800x1300 --out $A/editor "Image Editor: Baseline" "Image Editor: Everything"
tools/capture.sh --no-build --mode dark,light --size 1800x1300 --state panel-Develop --out $A/develop "Image Editor: Surfaces"
pwsh -NoProfile -File tools/orphans.ps1
```

Expected: `captured 4 page(s):` and `captured 2 page(s):`, no `capture errors:`, no darkraise process listed. Open the six PNGs with the Read tool: every canvas shows the rose-to-sky-blue gradient with the amber disc, in dark and in light. Report what each shows.

- [ ] **Step 5: Suites and warnings**

Run the suites in the background with a timeout and wait for them (the standing rule: a background task, not a sleep loop):

```bash
tools/test.sh --project win32ui -c Release --timeout 3600
tools/test.sh --project editor --timeout 3600
tools/warnings.sh win32ui Graphics/ Application/; echo "exit $?"
```

Expected: both suites 0 failed, the Win32UI one in Release as spec 14.2 asks (the editor suite runs in Release by default) (add `--exclude-trait Category=Corpus` if `tests/assets/verification/corpus` holds Git LFS pointer files instead of images; the reference-machine timing tests skip by name). The warnings run lists no warning in `Graphics/AnimationClock.cs`, `Graphics/FrameScheduler.cs` or `Application/DarkraiseApplication.cs` that `.superpowers/tmp/plan3-t1-warn-before.txt` and `.superpowers/tmp/plan3-t4-warn-before.txt` did not already list. Then `git status --short` lists no tracked change.

---

### Task 9: Close the Part E register rows

**Files:**
- Modify: `docs/superpowers/registers/2026-10-18-framework-closeout.md` (rows 5 and 11)
- Modify: `docs/superpowers/registers/2026-10-14-editor-redesign.md` (row 56)
- Modify: `docs/superpowers/registers/2026-10-13-editor-consumer-options.md` (row 8)
- Modify: `docs/superpowers/notes/2026-10-15-editor-redesign-followups.md` (four lines, listed below)
- Create (git-ignored, not committed): `.superpowers/tmp/plan3-close.sh`, `.superpowers/tmp/plan3-items.tsv`, `.superpowers/tmp/plan3-commits.txt`

**Interfaces:**
- Consumes: every earlier task's `**Triage:**` line and its commit subject (the `git commit -m "..."` line of its commit step).
- Produces: nothing

**Items:** 5

**Triage:** none (register close-out for Part E: spec section 13; closeout register rows 5 and 11)

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 2 - spec 0 - coupling 1 - risk 0 = 3

How the commits are found: the script reads this plan file (the one file under `docs/superpowers/plans/` whose first line starts `# Closeout plan 3`), takes each task's `**Triage:**` line and its `git commit -m "<subject>"` line, and looks the subject up in `git log --format='%h %s' master..HEAD`. Each item ID is matched to the commits of every task whose **Triage:** line names it. Before it writes anything, it checks that every item has a commit, and stops if one has none.

| Target | Row or line | Items |
|---|---|---|
| closeout register | row 5 | Part E as a whole: ERR-56, ECO-8 with its duplicates, ER-FR-02 |
| closeout register | row 11 | stays open; Part E's share appended to the existing note |
| editor-redesign register | row 56 | ERR-56 (done) |
| consumer-options register | row 8 | ECO-8 (done) |
| followups note | `- Task 70: cannot-verify 70-b` | ER-P-T70-b (= ECO-8) |
| followups note | `- Task 70: headless panel-Develop` | ER-D-T70 (= ECO-8) |
| followups note | `- Task 91: SelectionVersion.Next restarts` | ER-D-T91-c (= ECO-8); ER-D-T91-a and ER-D-T91-b left to closeout plan 4 |
| followups note | `- capture palette not restored` | ER-FR-02 |

- [ ] **Step 1: Write the close-out script**

```bash
mkdir -p .superpowers/tmp
cat > .superpowers/tmp/plan3-close.sh <<'SCRIPT'
#!/usr/bin/env bash
set -euo pipefail
cd "$(git rev-parse --show-toplevel)"
REG=C:/Users/Darkraise/.claude-alt2/plugins/cache/darkraise/dr-superpowers/1.34.1/scripts/register
PLAN=$(rg -l '^# Closeout plan 3' docs/superpowers/plans)
[ "$(printf '%s\n' "$PLAN" | wc -l)" -eq 1 ] || { echo "expected one plan file, got: $PLAN" >&2; exit 1; }
D=$(date +%F)
MAP=.superpowers/tmp/plan3-items.tsv
COMMITS=.superpowers/tmp/plan3-commits.txt
NOTE=docs/superpowers/notes/2026-10-15-editor-redesign-followups.md
CLOSEOUT=docs/superpowers/registers/2026-10-18-framework-closeout.md
ERREG=docs/superpowers/registers/2026-10-14-editor-redesign.md
ECOREG=docs/superpowers/registers/2026-10-13-editor-consumer-options.md

# 1. Item ID -> commit of each task whose **Triage:** line names it.
git log --format='%h %s' master..HEAD > "$COMMITS"
: > "$MAP"
items=""
while IFS= read -r line; do
  line=${line%$'\r'}
  case "$line" in
    '### Task '*) items="" ;;
    '**Triage:**'*) items=$(grep -oE '[A-Z]+(-[A-Za-z0-9]+)+' <<<"$line" | tr '\n' ' ' || true) ;;
    *'git commit -m "'*)
      subject=${line#*git commit -m \"}
      subject=${subject%%\"*}
      hash=$(awk -v s="$subject" 'substr($0, index($0, " ") + 1) == s { print $1; exit }' "$COMMITS")
      for id in $items; do printf '%s\t%s\n' "$id" "${hash:-MISSING}" >> "$MAP"; done
      ;;
  esac
done < "$PLAN"

# h ID [ID...]: the commits of the tasks naming any of these IDs, comma-separated.
h() { awk -F'\t' -v ids=" $* " 'index(ids, " " $1 " ") && !seen[$2]++ { out = out (out == "" ? "" : ", ") $2 } END { print out }' "$MAP"; }

# 2. Every item must have a commit; stop before writing anything otherwise.
missing=0
for group in ERR-56 ECO-8 ER-FR-02 ER-P-T70-b ER-D-T70 ER-D-T91-c; do
  got=$(h $group)
  case "$got" in ""|*MISSING*) echo "no commit for: $group (got '$got')" >&2; missing=1 ;; esac
done
[ "$missing" -eq 0 ] || exit 1
if grep -q 'by closeout plan 3' "$NOTE"; then echo "the followups note already carries plan 3 closings" >&2; exit 1; fi

# 3. The followups note: append to the end of each named line.
append() {
  local hits
  hits=$(awk -v p="$1" '{ sub(/\r$/, "") } index($0, p) == 1' "$NOTE" | wc -l)
  [ "$hits" -eq 1 ] || { echo "line prefix matched $hits lines: $1" >&2; exit 1; }
  awk -v p="$1" -v s="$2" '{ sub(/\r$/, "") } index($0, p) == 1 { $0 = $0 s } { print }' "$NOTE" > "$NOTE.tmp"
  mv "$NOTE.tmp" "$NOTE"
}
C=" — **Closed $D** by closeout plan 3:"
append "- Task 70: cannot-verify 70-b" "$C ER-P-T70-b is ECO-8, fixed: under the capture harness the canvas keeps a copy of its shown frame and draws it in the offscreen capture, and the panel-Develop capture shows the picture ($(h ECO-8))."
append "- Task 70: headless panel-Develop" "$C ER-D-T70 is ECO-8, fixed: the headless panel-Develop capture shows the picture ($(h ECO-8))."
append "- Task 91: SelectionVersion.Next restarts" "$C ER-D-T91-c is ECO-8, fixed: the Develop canvas shows the picture in a headless capture ($(h ECO-8)). ER-D-T91-a and ER-D-T91-b are left to closeout plan 4."
append "- capture palette not restored" "$C ER-FR-02 fixed: DarkraiseApplication.SuspendThemePersistence() keeps every theme change out of the saved theme while its scope is open, and the demo's capture harness holds it for the whole run, so a run killed at capture.sh's timeout leaves the saved mode and palette unchanged ($(h ER-FR-02))."

# 4. The closeout register.
bash "$REG" set "$CLOSEOUT" 5 done --assigned "$PLAN" --note "closeout plan 3 ($PLAN), closed $D: ERR-56 deterministic captures through AnimationClock.Pin/Advance, pointer parking and tools/capture.sh --showcase ($(h ERR-56)); ECO-8 canvas pixels in captures through ImageEditorWorkspace.KeepPresentedFrameCopy, which closes its duplicates ER-P-T70-b, ER-D-T70 and ER-D-T91-c ($(h ECO-8)); ER-FR-02 palette restore through DarkraiseApplication.SuspendThemePersistence ($(h ER-FR-02)); two consecutive MultiSelect and showcase captures are byte-identical, and the Image Editor pages show the picture in dark and light"
old11=$(awk -F'|' '$2 == " 11 " { sub(/^ /, "", $7); sub(/ $/, "", $7); print $7 }' "$CLOSEOUT")
[ -n "$old11" ] || { echo "closeout row 11 has no note to extend" >&2; exit 1; }
bash "$REG" set "$CLOSEOUT" 11 open --note "$old11; Part E's share written by closeout plan 3 ($PLAN) on $D: the followups-note lines of ER-P-T70-b, ER-D-T70, ER-D-T91-c and ER-FR-02, editor-redesign row 56 and consumer-options row 8"

# 5. The editor-redesign and consumer-options registers.
bash "$REG" set "$ERREG" 56 done --note "fixed by closeout plan 3 ($PLAN) on $D: both capture harnesses pin the animation clock (AnimationClock.Pin; a frame-timer tick then advances nothing) and advance one second in whole 8 ms frames before every capture (AnimationClock.Advance), park the cursor outside the window and put it back at the end; tools/capture.sh --showcase runs the showcase harness. Two consecutive runs of the MultiSelect page and the showcase code-editor and datamanager windows write byte-identical PNGs ($(h ERR-56))"
bash "$REG" set "$ECOREG" 8 done --note "fixed by closeout plan 3 ($PLAN) on $D: ImageEditorWorkspace.KeepPresentedFrameCopy (default false) makes the canvas keep a CPU copy of each shown frame and draw it through IDrawingContext.DrawImageData where the context cannot draw its retained bitmap, asking for a full frame when no copy exists yet; the demo's capture harness turns it on and waits for HasPresentedFrameCopy, so the Image Editor pages show the picture in dark and light captures ($(h ECO-8))"
echo "plan 3 close-out written"
SCRIPT
bash -n .superpowers/tmp/plan3-close.sh && echo SYNTAX-OK
```

Expected: `SYNTAX-OK`.

- [ ] **Step 2: Run it**

```bash
bash .superpowers/tmp/plan3-close.sh
```

Expected: the last line is `plan 3 close-out written`. If it stops with `no commit for: <ID>`, read `.superpowers/tmp/plan3-items.tsv` and the plan: either the task naming that ID has a different commit subject in the log than its `git commit -m` line (find the real commit with `git log --format='%h %s' master..HEAD`, report it, and stop), or no task names it (report BLOCKED with the ID). If it stops after it began writing (any other error), run `git checkout -- docs/superpowers/notes/2026-10-15-editor-redesign-followups.md docs/superpowers/registers/2026-10-18-framework-closeout.md docs/superpowers/registers/2026-10-14-editor-redesign.md docs/superpowers/registers/2026-10-13-editor-consumer-options.md` before running it again.

- [ ] **Step 3: Verify**

```bash
REG=C:/Users/Darkraise/.claude-alt2/plugins/cache/darkraise/dr-superpowers/1.34.1/scripts/register
rg -c 'by closeout plan 3' docs/superpowers/notes/2026-10-15-editor-redesign-followups.md
rg -n 'MISSING' docs/superpowers/notes/2026-10-15-editor-redesign-followups.md docs/superpowers/registers/2026-10-18-framework-closeout.md docs/superpowers/registers/2026-10-14-editor-redesign.md docs/superpowers/registers/2026-10-13-editor-consumer-options.md
bash "$REG" check docs/superpowers/registers/2026-10-14-editor-redesign.md
bash "$REG" check docs/superpowers/registers/2026-10-13-editor-consumer-options.md
bash "$REG" check docs/superpowers/registers/2026-10-18-framework-closeout.md
rg -n '^\| (5|11) \|' docs/superpowers/registers/2026-10-18-framework-closeout.md
rg -n '^\| 56 \|' docs/superpowers/registers/2026-10-14-editor-redesign.md
rg -n '^\| 8 \|' docs/superpowers/registers/2026-10-13-editor-consumer-options.md
```

Expected:
- the first `rg` prints `4`; the `MISSING` search prints nothing;
- the editor-redesign and consumer-options checks print `register: 0 errors`; the closeout check prints only `ERROR 1: Covers path does not exist: ...` (the known Covers-cell limitation recorded as closeout row 21) and `register: 1 errors`;
- closeout row 5 reads `done` with Assigned set to the plan path and a note naming ERR-56, ECO-8 and ER-FR-02 with hashes; row 11 reads `open`, its note begins with its previous text (Part A's share) and ends with Part E's share;
- editor-redesign row 56 and consumer-options row 8 read `done`, each with a hash.

- [ ] **Step 4: Commit**

```bash
git add -f docs/superpowers/notes/2026-10-15-editor-redesign-followups.md docs/superpowers/registers/2026-10-18-framework-closeout.md docs/superpowers/registers/2026-10-14-editor-redesign.md docs/superpowers/registers/2026-10-13-editor-consumer-options.md
git commit -m "docs(registers): close closeout plan 3 rows"
```
