# Many-cards render cost Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: dforge:executing-plans. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Cut the paint work behind darkunel's 21-second launch lag: toasts stop repainting the window while they dwell, painting skips subtrees outside the visible rectangle, and a label asks for layout only when its natural size changes.

**Architecture:** Task 1 measures how much of the lag is paint before anything ships, and a stop rule sends the work back to the owner after part A when paint is under half of it. A adds a quiet-tick interface the frame scheduler honours, implemented by `Toast`. B carries a cull rectangle down `VisualTreeRenderer`'s recursion, switched on only from the window's two paint paths, with a per-control opt-out. C remembers a label's natural size inside `MeasureOverride` and skips the host layout when a change keeps it.

**Tech Stack:** C# / .NET 10, Darkraise.Win32UI (Direct2D retained renderer), xUnit v3 on Microsoft Testing Platform, Git Bash scripts, darkunel's Debug client with its worst-case fixture.

**Spec:** docs/dforge/specs/2026-11-20-many-cards-render-cost-design.md

**Execution:** inline — `claude --model opus --effort high` — Tasks 2 and 4 total 7 (risk 2 on the shared frame-scheduler and render paths)

**Parallelism:** sequential — inline execution

**Task check:** none — full suite every 3 tasks

**Integration check:** `tools/test.sh --project all`

**CI:** `.github/workflows/ci.yml, .github/workflows/portable-tests.yml, .github/workflows/publish.yml` — platforms: Windows Git Bash, uutils (ubuntu-latest), macOS — local: `tools/test.sh --project core --exclude-trait Category=Timing`; `tools/test.sh --project win32ui --exclude-trait Category=Timing --exclude-trait Category=SystemFontDependent`; `tools/test.sh --project editor --exclude-trait Category=Timing` — uncovered: uutils (ubuntu-latest), macOS

**Worktree setup:** none

**Plan review:** 2026-11-27 — dforge:judge-opus — executability 8 / coherence 15 / coverage 18 / assumptions 11 (round 1)

## Global Constraints

- Work lands on `darkunel/main` in this worktree (`D:/Repositories/Personal/darkraise-framework-darkunel`); never merge to framework `master`. Finish: merge into `darkunel/main`.
- Tests never create a real window or popup HWND: use the `*ForTest` seams (`Window.SetFrameSchedulerForTest`, `Window.SimulateHandleCreatedForTest`, `FrameScheduler.Step`, `VisualTreeRenderer.Render` into `RecordingDrawingContext`).
- Win32UI tests run through `tools/test.sh --project win32ui <filter text>`; raw Microsoft Testing Platform options follow a literal `--`; VSTest-syntax `--filter` cannot be combined with any other filter option.
- `Darkraise.Win32UI` builds with `TreatWarningsAsErrors` and `AnalysisLevel=latest-recommended`: no new warnings (A8), counted with `tools/warnings.sh win32ui` against Task 1's baseline file.
- Format every changed C# file with `csharpier format <files>` (the standalone CLI, printWidth 130; never `dotnet csharpier`).
- After any raw `dotnet build` or `dotnet test`, run `dotnet build-server shutdown` (the `tools/` scripts do it themselves).
- `docs/dforge` is gitignored: `git add -f` every plan, note, register and data file under it.
- darkunel is not modified, and its width pins stay in place for both A9 runs; darkunel builds against this worktree through its project reference.
- Before each scripted darkunel launch, delete `theme.json` and `settings.json` from `D:/Repositories/Personal/darkunel/darkunel-client/bin/Debug/net10.0-windows/`, or the palette changes between runs.
- Every darkunel process a task starts is killed by its Windows PID tree (`taskkill //F //T //PID <pid>` from Git Bash) before the task ends; never kill by process name.
- No code comment unless the WHY is non-obvious; never reference the task or the spec in a comment.
- Commits: `<type>(<scope>): <subject>`, subject ≤50 characters, imperative, no period.
- macOS: BSD `sed -i` requires a suffix argument, so GNU's `sed -i 's/a/b/' file` fails. Write a temporary file and `mv` it over the original.
- macOS: BSD `date` has no `date -d`. Use `date -r <epoch>` for epoch input, or compute the value in awk or Node.
- macOS: BSD `readlink` lacks `readlink -f` before macOS 12.3. Resolve the directory with `cd "$(dirname "$p")" && pwd -P`.
- uutils (ubuntu-latest): a lock built on `mkdir` failing when the directory exists does not exclude a second process. Create the lock file with `set -C` (noclobber), or use `flock`.
- uutils (ubuntu-latest): `timeout` signals only the command it started, so the command's children keep running. Run the command in its own process group (`setsid`) and signal the group.

## Contracts

- **Lag script** — `docs/dforge/notes/many-cards-lag/measure-lag.sh --label <before|after|probe> --theme <dark|light> --runs <n> [--timing]`. Per run it deletes the build folder's `theme.json`, `settings.json` and `logs/`, launches `DarkunelClient.exe` with `DARKUNEL_FIXTURE=worst-case` and `DARKUNEL_THEME=<theme>` (and, with `--timing`, `DARKRAISE_FRAME_TIMING=<file>`), waits up to 120 s for the line `Server returned 50 tunnel(s)` in `logs/<yyyy-MM-dd>.log`, kills the process tree, and appends one tab-separated row to `docs/dforge/notes/many-cards-lag/runs.tsv`: `label theme run lag_ms layout_ms paint_ms darkunel_commit framework_commit` (`layout_ms` and `paint_ms` are `-` without `--timing`). `lag_ms` is the timestamp of the `Server returned 50 tunnel(s)` line minus the timestamp of the last `[Fixture] Long entry:` line. Its last output line is `median <label> <theme> <lag_ms>`. Exit 0 when every run found both lines, 1 when a run timed out or a line was missing.
- **Timing probe lines** (Task 1, never committed) — one line per outermost `Window.PerformLayout` call and per `Window.HandleRetainedPaint` call, appended to the file `DARKRAISE_FRAME_TIMING` names: `HH:mm:ss.fff <layout|paint> <elapsed ms, 3 decimals>`, timestamped with `DateTime.Now` at the call's end (the clock darkunel's log uses).
- **Measurement note** — `docs/dforge/notes/2026-11-27-many-cards-lag.md`. Task 1 writes its line `Verdict: continue` or `Verdict: return-to-owner`; Task 4 reads it. `continue` means the median paint share of the lag window is at least 50%.
- **Quiet tick** — `internal interface IQuietFrameTickable : IFrameTickable { bool LastTickChangedVisuals { get; } }`, in `src/Darkraise.Win32UI/Graphics/FrameScheduler.cs`. `FrameScheduler.Step(float deltaMs)` ticks every registered control as today; a continuous control that implements it and reports `false` after its tick does not count toward the step's `InvalidateVisual()`.
- **Culling opt-out** — `internal virtual bool AllowsPaintCulling => true;` on `Control`.
- **Culling entry** — `internal static void Render(Control root, IDrawingContext ctx, int clientWidth, int clientHeight, bool cullToClient)` on `VisualTreeRenderer`; the public four-argument `Render` forwards with `cullToClient: false`.
- **Culling switch and counter** — on `VisualTreeRenderer`: `[ThreadStatic] internal static bool PaintCullingDisabled` (default `false`, turns culling off for every render on the thread) and `[ThreadStatic] internal static int CulledNodeCountForTest` (a running total of skipped nodes; tests read the difference across one render).

## Assumptions (evidence)

- The riskiest assumption — that paint is a large enough share of the launch lag for A and B to move it: unverified — Task 1 verifies it, and Task 4 opens with the owner's stop rule.
- `ScrollViewer` clips its children by style and scrolls by child offsets, so a cull rectangle reaches darkunel's list: `BoxStyle.ClipChildren` defaults to `true` (`src/Darkraise.Win32UI/Graphics/BoxStyle.cs:72`), `ScrollViewer.ComputeBoxStyle` does not override it (`src/Darkraise.Win32UI/Controls/ScrollViewer.cs:174`), and its arrange places children at `int yPos = -_vScroller.Offset` (`ScrollViewer.cs:854`); read 2026-11-27.
- `Card` and `StackPanel` are `Panel`s that do not clip (`Panel.ClipsContent` is `false`, `src/Darkraise.Win32UI/Controls/Panel.cs:163`), so they pass the rectangle on.
- "The render root starts with the window's client rectangle" is read as the window's two paint paths only — `Window.HandleRetainedPaint` and `Window.CaptureClient` (`src/Darkraise.Win32UI/Controls/Window.cs:2523` and `:2627`). The other `Render` callers (`Animate`, `Marquee`, `Popover`, `NotificationBanner`, `HostedControlSlot`, `DataGrid.HeaderHost`, `AvatarGroup`, `CodeDisplay.FindBar`, `Control.OnPaint`) render sub-roots at sizes that are not a window's client rectangle and keep today's uncull'd paint.
- The demo capture harness renders through `Window.CaptureClient` (`samples/Darkraise.Win32UIDemo/CaptureHarness.cs:383`, `samples/Darkraise.Win32UIShowcase/ShowcaseCaptureHarness.cs:164`), and two runs of the same pages write identical PNGs (`tools/capture.sh` header), so byte-identical captures before and after Task 5 prove culling changes no pixel.
- A toast dwell tick only advances `_elapsedMs`: `Toast.OnFrameTick` moves `_animProgress` only while it differs from `_animTarget` (`src/Darkraise.Win32UI/Controls/Toast.cs:321-354`).
- darkunel logs `[HH:mm:ss.fff] [Level] [Source] message` to `<exe dir>/logs/<yyyy-MM-dd>.log` (`darkunel-client/Services/SessionLogger.cs:71`, `:80`); the fixture's last line is `Long entry: …` from source `Fixture` (`darkunel-client/Shell/DebugScenes.cs:58`), and the end line is `Server returned {n} tunnel(s)` (`darkunel-client/Session/TunnelSession.cs:416`); read 2026-11-27.
- A label measures headlessly: `LabelMonoTests.Mono_MeasuresWithMonoFamily` calls `MeasureOverride` in the test suite (`tests/Darkraise.Win32UI.Tests/LabelMonoTests.cs:38`).
- Plan review round 1 scored assumptions 11 (borderline): its two code-claim findings were checked and fixed — the deck's 300 ms leave grace (`LeaveGraceMs`, `src/Darkraise.Win32UI/Controls/ToastStack.cs:56`) is now in Task 3's bounds, and the scrolled viewer's scrollbar thumb is matched by Task 4's spacer baseline; decision: keep the plan, no further round (cap 1).
- No task carries an `**Items:**` line: the covering register `docs/dforge/registers/2026-11-20-many-cards-render-cost.md` holds one row, the adjacent toast `Position` bug, already `deferred` for the owner to schedule; this plan does not answer it.
- Per-thread renderer state is the established pattern: `_pendingOverlayDecorations` is `[ThreadStatic]` (`src/Darkraise.Win32UI/Graphics/VisualTreeRenderer.cs:20-21`), which keeps a test that disables culling from leaking into tests running on other threads.

## Task index

1. Measure the launch lag and its paint share
2. Quiet ticks in the frame scheduler
3. Toast dwell ticks stay quiet
4. Cull rectangle in the visual tree renderer
5. Window paint paths cull; painting-state controls opt out
6. Label skips relayout when its natural size holds
7. Measure the launch lag after the change

---

### Task 1: Measure the launch lag and its paint share

**Files:**
- Create: `docs/dforge/notes/many-cards-lag/measure-lag.sh`
- Create: `docs/dforge/notes/many-cards-lag/runs.tsv` (written by the script)
- Create: `docs/dforge/notes/many-cards-lag/warnings-before.txt`
- Create: `docs/dforge/notes/2026-11-27-many-cards-lag.md`
- Modify, then revert (never committed): `src/Darkraise.Win32UI/Controls/Window.cs`

**Interfaces:**
- Consumes: none
- Produces: Lag script, Timing probe lines and Measurement note (Contracts)

**Depends on:** none

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 0 = 5

- [ ] **Step 1: No new test, because this task ships no framework code: it measures the unchanged framework, and the script's own exit status (1 when a run misses either log line) is the check on every run.**

- [ ] **Step 2: Write the lag script**

1. Write `measure-lag.sh` to the Lag script contract. Launch the exe through PowerShell so the script holds the Windows PID: `powershell -NoProfile -Command "(Start-Process -FilePath '<exe>' -PassThru).Id"` with the environment variables exported first; kill with `taskkill //F //T //PID <pid>` once the end line appears or 120 s pass.
2. Parse timestamps from the bracketed `HH:mm:ss.fff` prefix; take the last `[Fixture] Long entry:` line and the first `Server returned 50 tunnel(s)` line after it.
3. With `--timing`, sum the `layout` and `paint` probe lines whose timestamps fall inside `[fixture line, server line]` into `layout_ms` and `paint_ms`.
4. Record `git -C D:/Repositories/Personal/darkunel rev-parse --short HEAD` and this worktree's `git rev-parse --short HEAD` in every row.

- [ ] **Step 3: Baseline on the unchanged framework**

Run: `dotnet build D:/Repositories/Personal/darkunel/darkunel-client/DarkunelClient.csproj -c Debug; dotnet build-server shutdown`
Run: `bash docs/dforge/notes/many-cards-lag/measure-lag.sh --label before --theme dark --runs 5` then the same with `--theme light`
Expected: exit 0 each; ten `before` rows in `runs.tsv`, each `lag_ms` positive.
Run: `tools/warnings.sh win32ui > docs/dforge/notes/many-cards-lag/warnings-before.txt`

- [ ] **Step 4: Probe layout against paint**

1. Temporarily add the Timing probe to `Window.cs`: in `Window.PerformLayout` (outermost call only — a depth counter skips re-entrant calls) and around the whole body of `HandleRetainedPaint`, write one probe line per call to the file `DARKRAISE_FRAME_TIMING` names, only when that variable is set.
2. Rebuild darkunel as in Step 3, then run: `bash docs/dforge/notes/many-cards-lag/measure-lag.sh --label probe --theme dark --runs 3 --timing`
Expected: exit 0; three `probe` rows with numeric `layout_ms` and `paint_ms`.
3. Revert the probe: `git checkout -- src/Darkraise.Win32UI/Controls/Window.cs`. Expected: `git status --short src` prints nothing.

- [ ] **Step 5: Write the measurement note**

Write `docs/dforge/notes/2026-11-27-many-cards-lag.md`: the darkunel and framework commits; the `before` medians per theme; per probe run the lag window, `layout_ms`, `paint_ms`, their shares of the window and the unaccounted remainder; the median paint share; and the line `Verdict: continue` when that median is at least 50%, else `Verdict: return-to-owner`.

- [ ] **Step 6: Commit**

```bash
git add -f docs/dforge/notes/many-cards-lag/measure-lag.sh docs/dforge/notes/many-cards-lag/runs.tsv docs/dforge/notes/many-cards-lag/warnings-before.txt docs/dforge/notes/2026-11-27-many-cards-lag.md
git commit -m "docs(perf): measure the many-cards launch lag"
```

### Task 2: Quiet ticks in the frame scheduler

**Files:**
- Modify: `src/Darkraise.Win32UI/Graphics/FrameScheduler.cs` (`Step`, and the new interface beside `IFrameTickable`)
- Test: `tests/Darkraise.Win32UI.Tests/FrameSchedulerTests.cs`

**Interfaces:**
- Consumes: none
- Produces: Quiet tick (Contracts)

**Depends on:** none

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Win32UI.Tests/FrameSchedulerTests.cs::Step_InvalidatesOnlyWhenATickChangedVisuals` (unit, a theory): a `Window { Width = 100, Height = 100 }` with a `new FrameScheduler(window)`; registered continuous probes all have `OwnerWindow = window`; one `scheduler.Step(8f)`; asserts `window.InvalidateVisualCountForTest` per row, and that every registered probe was ticked once. Rows: (a) one quiet probe reporting `false` → `0`; (b) one quiet probe reporting `true` → `1`; (c) a quiet probe reporting `false` plus a plain `IFrameTickable` probe → `1`; (d) a quiet probe reporting `false` plus a test control registered with `scheduler.Register` whose `BoxTransition.IsAnimating` is `true` → `1` — the control's `ComputeBoxStyle` reads a flag; the test flips the flag and calls the protected `InvalidateBoxStyle(animate: true)` through a public test method on the subclass, and asserts `BoxTransition.IsAnimating` before the step. Fails today because `IQuietFrameTickable` does not exist, and once it exists row (a) still counts `1`.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project win32ui FrameSchedulerTests`
Expected: FAIL (build error: `IQuietFrameTickable` not found)

- [ ] **Step 3: Implement**

1. Declare `IQuietFrameTickable` as the Contracts entry states, with a summary saying a `false` report means the tick moved nothing a paint would show.
2. In `FrameScheduler.Step`, the continuous loop sets `ticked = true` after `OnFrameTick` unless the control is an `IQuietFrameTickable` whose `LastTickChangedVisuals` is `false`. The transition loop, the orphan removal, the single `_owner.InvalidateVisual()` and `StopIfIdle()` stay as they are.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project win32ui FrameSchedulerTests`
Expected: PASS, the existing `FrameSchedulerTests` included

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise.Win32UI/Graphics/FrameScheduler.cs tests/Darkraise.Win32UI.Tests/FrameSchedulerTests.cs
git add src/Darkraise.Win32UI/Graphics/FrameScheduler.cs tests/Darkraise.Win32UI.Tests/FrameSchedulerTests.cs
git commit -m "perf(win32ui): skip repaint after quiet frame ticks"
```

### Task 3: Toast dwell ticks stay quiet

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/Toast.cs` (`IFrameTickable.OnFrameTick`, class declaration)
- Test: `tests/Darkraise.Win32UI.Tests/ToastDwellRepaintTests.cs` (new)

**Interfaces:**
- Consumes: Quiet tick (Contracts)
- Produces: none

**Depends on:** Task 2

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

Each test wires a window as `ToastStackAutoCloseTests.WireWindow` does (`Window { Width = 800, Height = 600 }`, `SetFrameSchedulerForTest(new FrameScheduler(window))`, `SimulateHandleCreatedForTest()`), drives time only through `window.FrameScheduler!.Step(16f)`, and removes its toasts in `finally`.

- `ToastDwellRepaintTests.cs::DwellFramesDoNotRepaintTheWindow` (unit): a toast from `Toast.Show(window, "Connected", duration: TimeSpan.FromSeconds(4))`, stepped until its enter tween settles (opacity 1); asserts `window.InvalidateVisualCountForTest` is unchanged across a further 3,000 ms of steps, and `LeavingForTest` is `false`; fails today because every step that ticks the toast invalidates the window.
- `ToastDwellRepaintTests.cs::TheToastStillLeavesOnceItsDurationElapses` (unit): the same toast stepped past 4,000 ms of dwell; asserts `LeavingForTest` is `true` and that `InvalidateVisualCountForTest` grows on the steps after the leave begins, until the toast is removed from `window.Children`; passes today: it guards the dwell clock and the leave tween against the quiet report.
- `ToastDwellRepaintTests.cs::AHoveredDeckFreezesTheDwellAndResumesAfter` (unit): under `Toast.StackBehavior = ToastStackBehavior.Stack` (restored in `finally`), two toasts with a 4 s duration, settled, 1,000 ms of dwell stepped, then the pointer moved onto the front card through an `InputRouter` set with `SetInputRouterForTest` (as `ToastStackAutoCloseTests` does) so `Stack.TimersPaused` is `true`; asserts neither toast is leaving after 10,000 ms of steps while hovered; then the pointer moved off the deck, and asserts neither is leaving after 2,900 ms of further steps and both are leaving after 3,600 ms (the 3,000 ms of remaining dwell plus the deck's 300 ms leave grace, `LeaveGraceMs` in `ToastStack.cs`, plus margin); passes today: it guards the hover freeze.
- `ToastDwellRepaintTests.cs::ChangingDurationMidDwellTakesEffect` (unit): a settled toast with a 4 s duration and 1,000 ms of dwell stepped, then `Duration = TimeSpan.FromMilliseconds(1500)`; asserts `LeavingForTest` is `true` after 600 ms more of steps; passes today: it guards the polled `Duration`.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project win32ui ToastDwellRepaintTests`
Expected: FAIL in `DwellFramesDoNotRepaintTheWindow` (the count grows each dwell step); the other three pass

- [ ] **Step 3: Implement**

1. `Toast` implements `IQuietFrameTickable` explicitly; `LastTickChangedVisuals` returns a private flag set by every `OnFrameTick`.
2. The flag is `true` when that tick moved `_animProgress` (enter or leave tween), `false` otherwise — a dwell tick, and the tick that calls `BeginLeave()` (the leave tween moves from the next tick on).
3. Unchanged: the dwell accounting, the `Stack?.TimersPaused` check, `SuspendDwell`, `ResumeDwell`, `StartAnim`, `StopAnim`, `BeginLeave`, `DismissNow`, the 8 ms timer, and the existing tests that pump `OnFrameTick` directly.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project win32ui 'ToastDwellRepaintTests|ToastStackTests|ToastStackAutoCloseTests|NotificationTests'`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise.Win32UI/Controls/Toast.cs tests/Darkraise.Win32UI.Tests/ToastDwellRepaintTests.cs
git add src/Darkraise.Win32UI/Controls/Toast.cs tests/Darkraise.Win32UI.Tests/ToastDwellRepaintTests.cs
git commit -m "perf(win32ui): keep toast dwell ticks quiet"
```

- [ ] **Step 6: Full suite (every 3 tasks)**

Run: `tools/test.sh --project all` (background, `--timeout 3600`)
Expected: exit 0

### Task 4: Cull rectangle in the visual tree renderer

**Files:**
- Modify: `src/Darkraise.Win32UI/Graphics/VisualTreeRenderer.cs` (`Render`, `RenderNode`, `RenderBoxModel`)
- Modify: `src/Darkraise.Win32UI/Controls/Control.cs` (new `AllowsPaintCulling`)
- Test: `tests/Darkraise.Win32UI.Tests/PaintCullingTests.cs` (new)

**Interfaces:**
- Consumes: Measurement note (Contracts) — its `Verdict:` line
- Produces: Culling opt-out, Culling entry, Culling switch and counter (Contracts)

**Depends on:** Task 1

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 0: Apply the owner's stop rule**

Read the `Verdict:` line of `docs/dforge/notes/2026-11-27-many-cards-lag.md`. On `Verdict: return-to-owner`, build nothing more: run `bash D:/Repositories/Personal/darkraise-ai-plugins/plugins/dforge/scripts/auto-run stop --reason "paint is under half the launch lag (Task 1); owner decides on B and C"`, then dforge:handoff, naming the note. On `Verdict: continue`, go on.

- [ ] **Step 1: Write the failing test**

Fixture (shared helper in the file): a `ScrollViewer` holding a `StackPanel` of `Card`s; each card holds two `Label`s and a `Button` and keeps its default shadowed style; the gap between neighbouring cards exceeds 32 px (the overscan for an unfocused card), and the viewer is sized and scrolled with `ScrollTo` so that exactly three whole cards lie inside it. "Draw calls" means `Rects.Count + Texts.Count + Shadows.Count + Images.Count + Gradients.Count` on a fresh `RecordingDrawingContext` after one `VisualTreeRenderer.Render(viewer, ctx, viewer.Width, viewer.Height, cullToClient: true)`.

- `PaintCullingTests.cs::AScrolledListPaintsNoMoreThanItsVisibleCards` (unit): the fixture with 50 cards; asserts its draw calls are at most those of a baseline viewer that holds only the three cards that show — the same viewer at the same scroll offset with each of the other 47 cards replaced by a childless default-style `Panel` of the card's size, so the layout and the scrollbar thumb are identical and only the 47 cards' own paint is missing — and that `CulledNodeCountForTest` grew by at least 47; fails today because the five-argument `Render` does not exist, and every card paints without culling.
- `PaintCullingTests.cs::StillPainted` (unit, a theory): the 50-card fixture with one probe card whose first label reads `probe`; asserts `ctx.Texts` contains `probe` for each row: (a) the probe card partly inside the view; (b) the viewer scrolled so that the probe card's top edge lies 20 px below the view's bottom edge (wholly outside, within the 32 px overscan); (c) the probe card off-view inside an `Animate` wrapper (an `IVisualEffect`); (d) the probe card off-view inside a test container whose `GetChildRenderTransform()` returns a non-null transform; (e) an off-view probe leaf — a `Label` subclass reading `probe` whose `AllowsPaintCulling` override returns `false` (a leaf, because an opted-out container still passes the rectangle to its children, which would be culled); (f) the probe card off-view with `PaintCullingDisabled = true` (reset in `finally`); fails today because the five-argument `Render` and `AllowsPaintCulling` do not exist (after them, rows hold; the test pins them against over-culling).
- `PaintCullingTests.cs::TheFourArgumentRenderNeverCulls` (unit): the 50-card fixture rendered through the public four-argument `Render`; asserts `CulledNodeCountForTest` did not change and `ctx.Texts` holds every card's labels; fails today because `CulledNodeCountForTest` does not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project win32ui PaintCullingTests`
Expected: FAIL (build error: no `Render` overload with five arguments)

- [ ] **Step 3: Implement**

1. `Control.AllowsPaintCulling` as Contracts states.
2. `VisualTreeRenderer`: the Culling entry and Culling switch and counter as Contracts state. With `cullToClient` true and the switch off, the root starts with the rectangle `(0, 0, clientWidth, clientHeight)`; otherwise there is none and nothing culls.
3. Carry an optional cull rectangle down the recursion with one convention: the rectangle `RenderNode(child, …)` receives is in the coordinates of the child's parent — the same space as `child.X` and `child.Y`. `RenderNode` tests the child against it (item 4), then translates it by `(-child.X, -child.Y)` into the child's own local space and hands that to `RenderBoxModel`, which uses it for the child's children:
   - a node whose style sets `ClipChildren` intersects its local rectangle with its padding box (the inset the clip code already computes from `EffectiveBorderThickness`) before rendering children;
   - a node that is neither clipping nor in effect space passes its local rectangle unchanged to each child's `RenderNode`;
   - an `IVisualEffect` node, a node with a non-null `GetChildRenderTransform()`, and anything already in effect space pass none to their children; the Ping dual-render pass of `Animate` passes none too.
   The render root has no parent: its rectangle `(0, 0, clientWidth, clientHeight)` is already in its own local space and goes straight to `RenderBoxModel`.
4. In `RenderNode`, after the existing visibility and `GraphNodeHost` checks: when a rectangle is present, `node.AllowsPaintCulling` is true, the node is not an `IVisualEffect` and its `GetChildRenderTransform()` is null (both can paint outside their own box), and the node's box `(X, Y, Width, Height)` inflated on every side by its overscan does not intersect the rectangle, return before `SaveState` and add one to `CulledNodeCountForTest`. The node paints nothing — chrome, content, foreground, focus ring, children — and so registers no pending overlay decoration.
5. Overscan: `max(32, shadow reach + focus ring reach)` from `node.CurrentBoxStyle`. Shadow reach is the largest, over its non-inset shadows, of `max(|OffsetX|, |OffsetY|) + BlurRadius + SpreadRadius`; focus ring reach is `FocusRing.Offset + EffectiveFocusRingWidth` when `FocusRing` is set, else 0. Taking the largest side for all four sides can only paint more than the spec's per-side reach.
6. Unchanged: `PaintOverlayLayer`, `ContainsVisibleTopmostOverlay`, `IsOverlayScopeBoundary`, layout, hit-testing, focus and visibility.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project win32ui 'PaintCullingTests|VisualEffectRenderTests|BoxModelRendererTests|OverflowRenderTests|RenderPipelineAuditTests'`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise.Win32UI/Graphics/VisualTreeRenderer.cs src/Darkraise.Win32UI/Controls/Control.cs tests/Darkraise.Win32UI.Tests/PaintCullingTests.cs
git add src/Darkraise.Win32UI/Graphics/VisualTreeRenderer.cs src/Darkraise.Win32UI/Controls/Control.cs tests/Darkraise.Win32UI.Tests/PaintCullingTests.cs
git commit -m "perf(win32ui): cull subtrees outside the view"
```

### Task 5: Window paint paths cull; painting-state controls opt out

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/Window.cs` (`HandleRetainedPaint`, `CaptureClient`)
- Modify: `src/Darkraise.Win32UI/Controls/Chart.cs`, `src/Darkraise.Win32UI/Controls/DataGrid.cs`, `src/Darkraise.Win32UI/Controls/ListBox.cs`, `src/Darkraise.Win32UI/Controls/ImageView.cs` (one override each)
- Test: `tests/Darkraise.Win32UI.Tests/PaintCullingTests.cs`

**Interfaces:**
- Consumes: Culling opt-out, Culling entry, Culling switch and counter (Contracts)
- Produces: none

**Depends on:** Task 4

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 2 = 6

- [ ] **Step 1: Write the failing test**

- `PaintCullingTests.cs::ControlsThatSettleStateWhilePaintingAreNeverCulled` (unit): a `ScrollViewer` holding a `StackPanel` whose first child is a spacer `Panel` twice the viewer's height and whose second child is the control under test with an explicit `Width = 200, Height = 100` (so no row exits early at the zero-size check in `RenderNode`), rendered once with `cullToClient: true`; asserts the growth of `CulledNodeCountForTest` per row: `Chart` → 0, `DataGrid` → 0, `ListBox` → 0, `ImageView` → 0, a plain `Panel` → 1; fails today because the four controls inherit `AllowsPaintCulling => true` and are culled.

- [ ] **Step 2: Capture the pixel baseline, then run the test to verify it fails**

Run, before any edit: `tools/capture.sh --mode dark,light Card` and `tools/capture.sh --showcase` (background, timeout 1800 s); copy every printed PNG into the scratchpad as `baseline/`.
Run: `tools/test.sh --project win32ui ControlsThatSettleStateWhilePaintingAreNeverCulled`
Expected: FAIL on the four control rows (each reports 1)

- [ ] **Step 3: Implement**

1. `Window.HandleRetainedPaint` and `Window.CaptureClient` call `VisualTreeRenderer.Render(this, ctx, w, h, cullToClient: true)`.
2. `Chart`, `DataGrid`, `ListBox` and `ImageView` override `AllowsPaintCulling` to return `false`, each with a one-line comment: the control settles state while it paints, so a skipped paint would leave that state stale.

- [ ] **Step 4: Run test to verify it passes, and compare pixels**

Run: `tools/test.sh --project win32ui PaintCullingTests`
Expected: PASS
Run the two captures of Step 2 again and compare each PNG with its baseline copy using `cmp`.
Expected: every pair identical. A differing pair is a culling defect: find the over-culled node before continuing.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise.Win32UI/Controls/Window.cs src/Darkraise.Win32UI/Controls/Chart.cs src/Darkraise.Win32UI/Controls/DataGrid.cs src/Darkraise.Win32UI/Controls/ListBox.cs src/Darkraise.Win32UI/Controls/ImageView.cs tests/Darkraise.Win32UI.Tests/PaintCullingTests.cs
git add src/Darkraise.Win32UI/Controls/Window.cs src/Darkraise.Win32UI/Controls/Chart.cs src/Darkraise.Win32UI/Controls/DataGrid.cs src/Darkraise.Win32UI/Controls/ListBox.cs src/Darkraise.Win32UI/Controls/ImageView.cs tests/Darkraise.Win32UI.Tests/PaintCullingTests.cs
git commit -m "perf(win32ui): cull window paints off the view"
```

### Task 6: Label skips relayout when its natural size holds

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/Label.cs` (`InvalidateAndRelayout`, `MeasureOverride`, setters of `Text`, `FontSizeKind`, `FontWeight`, `Mono`, `Wrap`)
- Test: `tests/Darkraise.Win32UI.Tests/LabelRelayoutTests.cs` (new)

**Interfaces:**
- Consumes: none
- Produces: none

**Depends on:** Task 4 (for its Step 0 stop rule only: C is built after B and only on `Verdict: continue`; it uses none of Task 4's code)

**Evaluation:** files 1 - spec 2 - coupling 0 - risk 2 = 5

- [ ] **Step 1: Write the failing test**

Each test places the label in a counting host — a `Panel` subclass whose `PerformLayout` override counts and calls `base.PerformLayout()`, as `LabelMonoTests.CountingLayoutHost` does — calls `host.PerformLayout()` once so the label is measured, then reads the count before and after one property change.

- `LabelRelayoutTests.cs::ASameSizeTextChangeRequestsNoHostLayout` (unit): a `Label { Text = "00", Mono = true }`, unpinned and not wrapping; asserts `Text = "11"` adds 0 layouts, and `Text = "000"` then adds exactly 1; fails today because every unpinned text change requests a host layout.
- `LabelRelayoutTests.cs::ChangesThatKeepTodaysLayoutRequest` (unit, a theory): asserts the layouts added per row: (a) a wrapping label (`Wrap = true`, `Width = 200`, `HasExplicitHeight` false), `"aa"` → `"bb"`: 1; (b) an unpinned label, `""` → `"x"`: 1; (c) an unpinned label, `"x"` → `""`: 1; (d) an unpinned label, `FontSizeKind` `Md` → `Lg`: 1; (e) an unpinned label, `FontWeight` normal → 700 on text `"Weight"`: 1; (f) a label never measured (the host's `PerformLayout` not called first, its count read after `host.Add`), mono `"00"` → `"11"`: 1; (g) a pinned label (`Width = 120`, not wrapping), `"00"` → `"000"`: 0; passes today: it guards each path the spec keeps.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project win32ui LabelRelayoutTests`
Expected: FAIL in `ASameSizeTextChangeRequestsNoHostLayout` (1 layout where 0 is expected)

- [ ] **Step 3: Implement**

1. One private helper returns the label's own measure at an unbounded offer (`new Size(int.MaxValue, int.MaxValue)`): the empty-text branch, the `+2`, the `fontSize + 4` height floor and the box insets included. `MeasureOverride` computes its result through that helper (clamping width to the offer as today) and records the unbounded result in a nullable field — the only place it is recorded; it is null until the first measure.
2. `InvalidateAndRelayout` keeps today's code for every case, except: when the change came from `Text`, `FontSizeKind`, `FontWeight` or `Mono`, the label does not wrap, has no explicit width, and the remembered size is not null, it computes the helper's size for the new state, and when that equals the remembered size it calls `Invalidate()` without `RequestHostLayout()`.
3. The `Wrap` setter keeps today's unconditional path.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project win32ui 'LabelRelayoutTests|LabelMonoTests|LabelEllipsisTests|LabelVAlignTests|InvalidationHygieneTests|HostMeasureInvalidationTests'`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise.Win32UI/Controls/Label.cs tests/Darkraise.Win32UI.Tests/LabelRelayoutTests.cs
git add src/Darkraise.Win32UI/Controls/Label.cs tests/Darkraise.Win32UI.Tests/LabelRelayoutTests.cs
git commit -m "perf(win32ui): relayout a label only on size change"
```

- [ ] **Step 6: Full suite (every 3 tasks)**

Run: `tools/test.sh --project all` (background, `--timeout 3600`)
Expected: exit 0

### Task 7: Measure the launch lag after the change

**Files:**
- Modify: `docs/dforge/notes/many-cards-lag/runs.tsv`
- Modify: `docs/dforge/notes/2026-11-27-many-cards-lag.md`
- Create: `docs/dforge/notes/many-cards-lag/warnings-after.txt`

**Interfaces:**
- Consumes: Lag script, Measurement note (Contracts)
- Produces: none

**Depends on:** Task 1, Task 5, Task 6

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 0 = 4

- [ ] **Step 1: No new test, because this task changes no code: it runs Task 1's script on the finished framework, and the script exits 1 on any run that misses a log line.**

- [ ] **Step 2: Measure**

Run: `dotnet build D:/Repositories/Personal/darkunel/darkunel-client/DarkunelClient.csproj -c Debug; dotnet build-server shutdown`
Run: `bash docs/dforge/notes/many-cards-lag/measure-lag.sh --label after --theme dark --runs 5` then the same with `--theme light`
Expected: exit 0 each; ten `after` rows; the darkunel commit in every `after` row equals the one in the `before` rows.

- [ ] **Step 3: Warnings and suite (A8)**

Run: `tools/warnings.sh win32ui > docs/dforge/notes/many-cards-lag/warnings-after.txt` and `diff docs/dforge/notes/many-cards-lag/warnings-before.txt docs/dforge/notes/many-cards-lag/warnings-after.txt`
Expected: no line only in the after file.
Run: `tools/test.sh --project all` (background, `--timeout 3600`)
Expected: exit 0

- [ ] **Step 4: Record**

Append an "After" section to the note: both commits, the `after` medians per theme beside the `before` medians, and the change in milliseconds and percent per theme. State plainly when a median did not move.

- [ ] **Step 5: Commit**

```bash
git add -f docs/dforge/notes/many-cards-lag/runs.tsv docs/dforge/notes/many-cards-lag/warnings-after.txt docs/dforge/notes/2026-11-27-many-cards-lag.md
git commit -m "docs(perf): measure the launch lag after the fix"
```
