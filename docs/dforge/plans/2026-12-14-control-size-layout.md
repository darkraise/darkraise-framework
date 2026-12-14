# Control Size Changes Reach Layout Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: dforge:executing-plans. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A run-time change of `Control.Width` or `Control.Height` is laid out once before the window next paints, with no added layout pass or allocation on existing paths, and the framework's placement code no longer goes through the public setters.

**Architecture:** An internal static `PendingHostLayout` keeps a per-thread set of hosts awaiting layout, flushed by one posted message and by each paint entry, and cleared whenever a pass of the recorded host ends. `Control` gets an internal authored-size operation (today's setter body) for sites that must not request. The public setters become that operation plus the request, in the last code commit, so it can be reverted alone.

**Tech Stack:** C#, .NET 10 Windows, xUnit v3 on the Microsoft Testing Platform, Direct2D, NativeAOT (the scenes runner), Git Bash and PowerShell 7.

**Spec:** docs/dforge/specs/2026-12-14-control-size-layout-design.md

**Execution:** inline — `claude --model opus --effort high` — the highest task total is 7 (Tasks 3 and 4 change code every layout pass and every size assignment runs through)

**Parallelism:** sequential — inline execution

**Task check:** none — the task's own tests

**Integration check:** `tools/test.sh --project core --exclude-trait Category=Corpus`

**CI:** `.github/workflows/ci.yml` — platforms: ubuntu-24.04, windows-latest — local: `tools/test.sh --project core --exclude-trait Category=Corpus`; `python3 tools/tool-tests.py` — uncovered: none

**Worktree setup:** none

**Plan review:** 2026-12-14 — dforge:judge-opus — executability 12 / coherence 15 / coverage 14 / assumptions 13 (round 1)

## Global Constraints

- **UI/UX depth:** feature. Read `docs/dforge/ui-ux/profile.md`. Implementation requires a passing `ui-proof check`. After editing a UI file run `bash "$DF/scripts/ui-lint" <edited UI paths>`, where `DF` is the dforge plugin root.
- Tests create no window (CLAUDE.md, Testing & Build Gotchas). Every test here uses a never-shown `Window`, `ArrangeForHostTest`, `TimeFrameForTest` and the test scheduler of K1; none calls `Show`, `CreateWindowExW` or `MessageLoop.Run`.
- `Control` and `ContainerControl` declare no new instance field. A field on `Window` is allowed; this plan adds none.
- A changed assignment allocates nothing once its host is recorded, and a flush allocates nothing.
- The synchronous `RequestHostLayout()` and every setter that calls it are unchanged. `X` and `Y` are out of scope. The DataGrid header fit accident keeps today's pixels (register row 5, deferred).
- Commit order: Tasks 1 to 6 change no pass count and make no request from a setter. Task 7's wiring of the two public setters is one commit of its own (`src/Darkraise.Win32UI/Controls/Control.cs` only), so it can be reverted alone.
- The work is committed in place on `feat/win32ui-december-scope`. No merge, no push of `master` or a tag, no change to the primary checkout, no `nightly.yml` dispatch. The branch is pushed once, in Task 9, with `ALLOW_PUSH=1`.
- Commands run in Git Bash from the worktree root unless labelled PowerShell. Focused tests: `bash tools/test.sh --project win32ui -c Release <filter text>` (the editor: `--project editor`). dforge scripts take minutes here and run one at a time, in the foreground for `next-step` and `in-flight`. `docs/dforge` needs `git add -f`. `python3` needs a shim and NativeAOT needs the Visual Studio installer folder on `PATH`: the December ledger folder's `handoff.md` says how (`bash "$DF/scripts/dforge-path" ledger docs/dforge/plans/2026-12-13-win32ui-december.md` prints the folder).
- Interactive steps (the boards, the scenes) need the foreground Windows desktop and may move the pointer. Stop only processes this session started (`tools/app.sh`, `pwsh -NoProfile -Command "Stop-Process -Id <pid> -Force"`). Never stage `artifacts/` or captures.
- A red step caused by a build or fixture problem unrelated to its assertion is not a red result. Do not weaken or skip a test to turn a run green. Keep each step's command, output and exit status in the ledger.
- Format edited C# files with `csharpier format <files>` (never `dotnet csharpier`). `tools/warnings.sh win32ui` must report no new warning.

## Contracts

- **K1 — `PendingHostLayout`.** `src/Darkraise.Win32UI/Controls/PendingHostLayout.cs`, `internal static class PendingHostLayout` in namespace `Darkraise.Win32UI.Controls`. Members:
  - `static void Request(Control source)`: the pending host layout request of spec §1.
  - `static void Clear(ContainerControl host)`: removes `host` from the calling thread's set; returns before reading any thread-static when `host.IsVisualNode`.
  - `static void Flush()`: the posted flush (every recorded host, at most two rounds).
  - `static void FlushFor(ContainerControl host)`: the paint-entry flush; when `host` is in the set, removes it and lays it out through `Control.LayoutHost`; otherwise does nothing.
  - `static TestScope InstallTestScheduler()`, and `sealed class TestScope : IDisposable` with `int PendingCount`, `bool IsPending(ContainerControl host)`, `int ScheduledFlushes` (empty to non-empty transitions since install) and `void Flush()`. `Dispose` empties the thread's set, removes the scheduler and zeroes the counters.
  - `readonly record struct Counters(int Recorded, int DroppedNoHost, int DroppedNoScheduler, int DroppedResolving, int DroppedSecondRound, int Flushed, int Posted, int ClearChecks)`, `static Counters CountersForTest` (the calling thread's) and `static void ResetCountersForTest()`. `Recorded` counts every `Request` that reached the set, a repeat for an already recorded host included; `Flushed` counts hosts laid out by `Flush` or `FlushFor`; `Posted` counts `MessageLoop.BeginInvoke` calls `Request` made (incremented on the line that calls it; under a test scope it stays 0); `ClearChecks` counts `Clear` calls that passed the `IsVisualNode` early return (incremented after that return, before the set is read).
- **K2 — Authored-size operation.** On `Control`: `internal bool SetAuthoredWidth(int value)` and `internal bool SetAuthoredHeight(int value)`. Each is the body of today's setter (explicit flag, authored value, arranged value, `UpdateBounds`) and returns true when the authored value or the explicit flag changed. Neither requests layout.
- **K3 — Paint-entry flush.** `internal void FlushPendingLayoutBeforePaint()` on `Window`: calls `PendingHostLayout.FlushFor(this)`. `HandleRetainedPaint` calls it first; tests call it where a real paint would run.
- **K4 — Pass-count harness.** `tests/Darkraise.Win32UI.Tests/SizeLayout/SizeLayoutPassCountTests.cs` holds the base counts as literals, measured in Task 1 at a tree whose `src` equals `102fb5a53`'s. `tests/Darkraise.Win32UI.Tests/SizeLayout/SizeLayoutTestHosts.cs` holds `CountingHost` (a non-visual `Panel` whose `PerformLayout` override arranges its `Layout` against `ClientBounds`, counts calls in `LayoutCount`, and does not call base; `OwnerWindow` is set to a never-shown `Window`), `BaseLayoutHost` (a non-visual `Panel` that keeps the base `PerformLayout`, with `OwnerWindow` set the same way) and `PassCounter` (subscribes `Window.FrameTimed`; `int Take()` calls `TimeFrameForTest(false)` and returns that frame's `FrameTimings.LayoutPasses`).
- **K5 — Evidence.** `artifacts/size-layout/base/` and `artifacts/size-layout/head/` hold the suite logs (`win32ui.log`, `editor.log`), the scenes reports and, under `bin/`, a copy of the NativeAOT scenes publish (`artifacts/scenes-bin`). Boards: `artifacts/win32ui-review/boards/size-layout/{before,after}/`, composed sheets `cards.png`, `grid.png`, `graph.png`, `code.png`, `shell.png`, `editor.png` in the parent. Nothing under `artifacts/` is committed.
- **K6 — Site resolutions.** Appendix A of the spec fixes the 31 placement sites. The run-time sites resolve as:

  | Site | Resolution | Passes against the base |
  |---|---|---|
  | `Sidebar.cs` snap in `SetCollapsed` (`Width = target;`), and both assignments in `OnFrameTick` | K2, no request | unchanged |
  | `GraphPanel.PerformLayout` | K2, no request | unchanged |
  | `Sidebar.ExpandedWidth`, `CollapsedWidth`, `ApplyStripMetrics` | public setter | one host pass at the flush when the value changes |
  | `SplitButton.ApplySize`, `TagsInput.OnThemeChanged`, `Textarea` resize drag | public setter, `RequestHostLayout()` follows | unchanged |
  | `FindReplaceBar.ApplyTokenSizes`, `StatusBar.ApplyTokenMetrics`, `TimelineStrip.OnThemeChanged` | public setter | absorbed by the window's batch-end pass of a theme change when one runs, else one host pass at the flush |
  | `ThemeSettings` (`Size` setter, `ApplySurfaceMode`), `RichTooltip.ApplyTokens`, `DramlBuilder` and generated `{Bind}` pushes, the editor's rulers | public setter | one host pass at the flush when the value changes |
  | `Toast.PerformLayout`, the editor's `ControlRow.ArrangeOverride` and `PlaceCommandSearch` | public setter (stays authored) | none while the value is unchanged; one further host pass when it changes outside a clearing pass |
  | `WindowDialog.ResizeToContent`, `ShowCore` | public setter | none: a `Window` is its own host and requests nothing |
  | `Control.Responsive.cs` | public setter | none: suppressed while `IsResolvingResponsive` |

## Assumptions (evidence)

- A layout already following an assignment is a pass of the recorded host, one posted flush plus the paint-entry flush reaches every host before it paints, and the six clearing points are sufficient — unverified — Task 1 verifies it with a trial wiring that is not committed, and stops the plan when a count it did not predict rises.
- `Width` and `Height` setters hold the bookkeeping K2 moves (`src/Darkraise.Win32UI/Controls/Control.cs`, `public int Width` and `public int Height`, read 2026-12-14); `UpdateBounds` returns while `IsResolvingResponsive`.
- The host walk is `RequestHostLayout()`'s (`Control.cs`, `protected void RequestHostLayout()`); `LayoutHost` and `BatchHostLayouts` are `internal static` on `Control`; `IsResolvingResponsive` is `internal static` (read 2026-12-14).
- `MessageLoop` is process-wide: `BeginInvoke` enqueues even with no dispatcher window, `CheckAccess()`, `IsRunning` and `IsPumpPending` are public statics (`src/Darkraise.Win32UI/Core/MessageLoop.cs`, read 2026-12-14).
- `FrameTimings.LayoutPasses` counts outermost layout passes of any container, visual nodes included, while a window subscribes `FrameTimed` (`src/Darkraise.Win32UI/Diagnostics/FrameTimings.cs:13`), so a local relayout and a host pass both count; the harness asserts totals.
- `Darkraise.Win32UI.Tests` references the scenes project and sees its internals (`SceneCatalog`, `ISceneHost`, `SceneRunner`; `tests/Darkraise.Win32UI.Tests/frame-counters-fixed-scenes.acceptance.cs:295` and `:689`).
- `tools/scenes.sh` publishes the NativeAOT runner to `artifacts/scenes-bin` and writes reports to `--out` (`tools/scenes.sh:86-88`); a copy of that folder runs on its own.
- `MenuPopup` is a `Control`, not a `ContainerControl`, so it is never a recorded host; content it hosts records its owner window (`src/Darkraise.Win32UI/Controls/MenuPopup.cs:14`). Its paint entry flushes its owner window's entry.
- `docs/dforge/gates.md` has no `Tier: task` gate, and CLAUDE.md fixes the integration check and the CI line of a framework plan (gate 15, `ci.yml`). macOS runs no Win32UI code, so no platform this plan touches is uncovered (spec, `## Decisions`, CI).
- The Win32UI and editor suites run only on this Windows host; the push run covers the core suite, the tool tests and the fixed scenes.
- Plan review round 1 (cap 1 at depth standard) scored executability 12 and assumptions 13, borderline. Decision: execute. All eight Important findings were fixed in the plan text before recording (the probe revert, the scene host's `Advance`, the harness flush, the `Posted` and `ClearChecks` counters, Task 6's Add/Remove check, A19's stop rule, and Task 5's per-site resolutions read from the code on 2026-12-14). The riskiest assumption stays guarded by Task 1's stop rule.

## Task index

1. Baseline counts, base evidence and the trial probe
2. The pending request core
3. Clearing points and the paint-entry flush
4. The authored-size operation and the self-size moves
5. Hosted slots, inline editors and the find bar leave the public setters
6. NodeGraph placement leaves the public setters
7. Wire the setters
8. Suites and performance against the base
9. Boards, proofs and the push run

---

### Task 1: Baseline counts, base evidence and the trial probe

**Files:**
- Create: `tests/Darkraise.Win32UI.Tests/SizeLayout/SizeLayoutPassCountTests.cs`
- Create: `tests/Darkraise.Win32UI.Tests/SizeLayout/SizeLayoutTestHosts.cs`

**Interfaces:**
- Consumes: nothing.
- Produces: K4 (the harness and its literals), K5 (`artifacts/size-layout/base/`, the before boards).

**Items:** 2, 4
**Depends on:** none
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 0 = 5

- [ ] **Step 1: Write the failing test**

Each test pins a count measured at this base tree; the measured values are written as literals in the test and in the ledger. None fails today, and none is run before Step 3. Step 4's probe shows they can fail: under the trial wiring the Sidebar tick test must fail.

- `SizeLayoutPassCountTests.cs::Scene_steps_run_the_base_pass_counts` (integration, theory over the five ids of `SceneCatalog.Ids`): given the scene driven for its first twenty steps by a private headless `ISceneHost` (its `Mount` adds the root to a never-shown `Window`, gives it a frame scheduler with `window.SetFrameSchedulerForTest(new FrameScheduler(window))` and calls `ArrangeForHostTest(960, 640)`; its `Advance` calls `AnimationClock.Advance(window, duration)`, as `WindowSceneHost.Advance` does, so the animation scene's steps tick its frame tickables (the empty `FakeHost.Advance` of `frame-counters-fixed-scenes.acceptance.cs` would tick nothing); the class runs in `[Collection(AnimationClockCollectionDefinition.Name)]` and pins nothing; its `Paint` returns the `FrameTimings` of `TimeFrameForTest(false)`), in the order `SceneRunner` drives one step (`BeginStep`, the step action or `Advance`, `Paint`), asserts the twenty `LayoutPasses` values equal the scene's literal `int[20]`; fails when a step gains or loses a layout pass.
- `SizeLayoutPassCountTests.cs::Sidebar_tick_under_a_panel_runs_the_base_pass_count` (integration): given a never-shown `Window` holding a `Panel` (a visual node after `ArrangeForHostTest(960, 640)`) that holds a `Sidebar` and a sibling, a collapse started, and `((IFrameTickable)sidebar).OnFrameTick(16f)` called five times with `PassCounter.Take()` after each, asserts the five counts equal the literal array; fails when a tick gains a pass.
- `SizeLayoutPassCountTests.cs::Textarea_drag_move_runs_the_base_pass_count` (integration): given a `Textarea` in a `StackPanel` in a never-shown arranged `Window` and one resize-drag move with a displacement, driven through the drag's own seam as `TextareaTests.cs:150-164` drives it (`LineHeightOverrideForTest = 20f`, `Resize = TextareaResize.Vertical`, `CursorScreenYForTests = 500`, `OnMouseDown(MouseButton.Left, ta.Width - 4, ta.Height - 4)`, then `CursorScreenYForTests = 510` and `OnMouseMove(ta.Width - 4, ta.Height - 4)`; the drag itself assigns `Height` and calls `RequestHostLayout()`, the test assigns nothing), asserts `PassCounter.Take()` equals the literal; fails when the move gains a pass.
- `SizeLayoutPassCountTests.cs::SplitButton_size_runs_the_base_pass_count` (integration): given a `SplitButton` in an arranged never-shown `Window` and `Size` changed once, asserts `PassCounter.Take()` equals the literal.
- `SizeLayoutPassCountTests.cs::Theme_change_runs_at_most_two_passes` (integration, `[Collection("ThemeManager")]`): given an arranged never-shown `Window` holding a `FindReplaceBar` and a `TagsInput` and one Dark to Light switch, asserts `PassCounter.Take()` equals the literal and is at most 2.
- `SizeLayoutPassCountTests.cs::Control_and_ContainerControl_keep_their_instance_field_counts` (unit): asserts `typeof(Control)` and `typeof(ContainerControl)` each declare (instance, public and non-public, `DeclaredOnly`) the literal number of fields measured now; fails when either gains a field.

- [ ] **Step 2: Capture the base evidence before any source change**

`git diff --stat 102fb5a53 -- src samples` must print nothing. Then:

1. Suites: `bash tools/test.sh --project win32ui -c Release > artifacts/size-layout/base/win32ui.log 2>&1` and the same with `--project editor` into `editor.log`, each as a background command with a 40 minute timeout. Record the pass, fail and skip counts and the failing test names in the ledger.
2. Scenes binary: `bash tools/scenes.sh cards-50 grid-sort-100k --out artifacts/size-layout/base/run-0`, then copy `artifacts/scenes-bin` to `artifacts/size-layout/base/bin`.
3. Before boards: with dforge:ui-ux and its Windows walkthrough, capture every state UI-1 lists for the six boards, in Dark and Light, into `artifacts/win32ui-review/boards/size-layout/before/panels/<board>-<state>.png` with a `.txt` caption beside each (contract IDs, commit, theme, preset, scale, window size). Use `bash tools/capture.sh --mode dark,light --preset default,flat --size 1200x800 --out <dir> <page>` for the pages a headless capture reaches (DataGrid, NodeGraph, CodeDisplay, Toast, Sidebar, TagsInput, StatusBar, the Image Editor pages) and the running demo (`tools/app.sh demo start`) for the interactive states. For the cards board's "edited", "width changed" and "resized" states, change `Text` and `Width` of a visible wrapped `Label` on the Card page through the public setters on the UI thread, as the December proof did, and capture without resizing the window first. For the label cards also capture 960x640 and 1600x1000, and 125%, 150% and 200% application zoom at 1200x800. A state that cannot be reached is logged as a gap, never drawn.

- [ ] **Step 3: Run the tests and record the literals**

Run: `bash tools/test.sh --project win32ui -c Release SizeLayoutPassCountTests`
Expected: a first run in which each test prints its measured values through `ITestOutputHelper` and fails against an empty expectation; write those values into the tests as literals and into the ledger; then PASS on every test in three consecutive runs with identical values.

- [ ] **Step 4: The trial probe (not committed)**

In the working tree only, add a naive version of the mechanism to `Control.cs`: a `[ThreadStatic] static List<ContainerControl>` of pending hosts; in the `Width` and `Height` setters, when the authored value or the explicit flag changed and `IsResolvingResponsive` is false, find the host by the walk of `RequestHostLayout()` and add it to the list when it is absent, when it is not the control itself and when it is a `Window`, has a handle or has an `OwnerWindow`; an `internal static void TrialFlush()` that copies the list, clears it and calls `LayoutHost` on each; and a removal of the host from the list at the end of `LayoutHost`, of the batch-end loop of `BatchHostLayouts`, of `ContainerControl.Add` and `Remove`, of the base `ContainerControl.PerformLayout` for a non-visual container, and of `Window.ArrangeClientArea`. In the harness (`SizeLayoutTestHosts.cs`, `PassCounter.Take` and the scene host's `Paint`), call `TrialFlush()` before each `TimeFrameForTest`; this edit is part of the probe and is reverted with it.

Run the harness, then the tests the spec's Appendix A lists as pinning today's behaviour (`ContainerControlTests`, `TagsInputTests`, `TextareaTests`, `DockPaneTests`, `OverflowTests`, `ResponsiveSuppressionTests`, `MarqueeTests`, `TransitionThemeRelayoutCycleTests`, `LayoutTimingTests`, `FixedScenesAcceptanceTests`), then `LabelRelayoutTests`. Also, in a scratch test that is not committed: a wrapped `Label` and a sibling in a vertical `StackPanel` under an arranged never-shown `Window`; assign the label a narrower `Width`, call `TrialFlush()`, and check the label has the wrapped height of the new width and the sibling's `Y` moved by the difference.

Expected rises, all predicted by K6: the Sidebar tick test (one more pass per tick), and any test that passes through `GraphPanel.PerformLayout`, `HostedControlSlot.Arrange`, `DataGrid.RenderHeaderControl`, `HeaderControlHit`, `ArrangeFindBar`, `PlaceLabelEditor` or the NodeGraph overlay sync methods. Record every test whose count changed and the site that caused it.

**Stop rule:** a count that rises at a site K6 and Appendix A do not name, the scratch geometry check failing, or a scene step count rising, stops the plan: revert the probe, write the finding to the ledger and ask the owner. Otherwise revert the probe: `git checkout -- src/Darkraise.Win32UI/Controls`, remove the `TrialFlush()` calls from `SizeLayoutTestHosts.cs` (and delete the scratch test), then confirm `git diff --stat -- src` prints nothing and `grep -rn TrialFlush tests src` prints nothing. (The harness files are new and untracked, so `git checkout` cannot restore them.)

- [ ] **Step 5: Run the harness again and commit**

Run: `bash tools/test.sh --project win32ui -c Release SizeLayoutPassCountTests`
Expected: PASS.

```bash
git add tests/Darkraise.Win32UI.Tests/SizeLayout/SizeLayoutPassCountTests.cs tests/Darkraise.Win32UI.Tests/SizeLayout/SizeLayoutTestHosts.cs
git commit -m "test(win32ui): pin the layout pass counts of the size paths at the base"
```

### Task 2: The pending request core

**Files:**
- Create: `src/Darkraise.Win32UI/Controls/PendingHostLayout.cs`
- Create: `tests/Darkraise.Win32UI.Tests/SizeLayout/PendingHostLayoutTests.cs`

**Interfaces:**
- Consumes: K4 (`CountingHost`).
- Produces: K1.

**Items:** 1
**UI/UX:** UX-2
**Depends on:** Task 1
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

All tests are synchronous, install the scheduler with `using var scope = PendingHostLayout.InstallTestScheduler();` unless they say otherwise, and call `PendingHostLayout.Request` directly (the setters are wired in Task 7). They fail today because `PendingHostLayout` does not exist.

- `PendingHostLayoutTests.cs::Request_records_the_attached_host_once` (unit): given a `CountingHost` with two visual-node children and `Request` called three times across the two children, asserts `scope.PendingCount == 1`, `scope.IsPending(host)`, `scope.ScheduledFlushes == 1`, `CountersForTest.Recorded == 3` and `host.LayoutCount` unchanged.
- `::Flush_lays_each_host_out_once_in_request_order` (unit): given two `CountingHost`s requested B then A, after `scope.Flush()` asserts each `LayoutCount` rose by 1, B's pass ran before A's (a shared sequence list), `scope.PendingCount == 0` and `CountersForTest.Flushed == 2`.
- `::Request_with_no_host_or_an_unattached_parent_is_dropped` (unit, neg): given a control with no parent and no owner window, and a child of a `Panel` that has no handle and no `OwnerWindow`, asserts `PendingCount == 0` and `CountersForTest.DroppedNoHost == 2`.
- `::A_window_does_not_record_itself` (unit, neg): given a never-shown `Window` after `ArrangeForHostTest(960, 640)` and `Request(window)`, asserts `PendingCount == 0` and `DroppedNoHost == 1`; given a non-visual `CountingHost` child of that window and `Request(child)`, asserts `IsPending(window)` and not `IsPending(child)`.
- `::Request_while_resolving_responsive_is_dropped` (unit, neg): given `Request` made inside the responsive scope the suppression tests use (`Responsive/ResponsiveSuppressionTests.cs:56-71`), asserts `PendingCount == 0` and `DroppedResolving == 1`.
- `::Without_a_scheduler_nothing_is_recorded` (unit, neg; no scope installed, after `ResetCountersForTest()`): given 1,000 `Request` calls on an attached child, asserts `CountersForTest.DroppedNoScheduler == 1000`, `Recorded == 0` and `Posted == 0` (A18: no `BeginInvoke`), that a scope installed afterwards reports `PendingCount == 0`, and that the host's `LayoutCount` is unchanged.
- `::A_throwing_pass_leaves_the_set_empty` (unit): given hosts A, B and C requested in that order where B's `PerformLayout` throws `InvalidOperationException`, asserts `scope.Flush()` throws it, A was laid out, C was not, `PendingCount == 0`, and a later `Request` raises `ScheduledFlushes` again.
- `::A_disposed_host_is_skipped` (unit): given a recorded host disposed before the flush, asserts its `LayoutCount` is unchanged after `Flush()` and `Flushed == 0`.
- `::Hosts_recorded_during_a_flush_get_one_further_round` (unit): given host A whose pass requests host B, and B whose pass requests A again, asserts one `Flush()` lays A out once and B once, `DroppedSecondRound == 1` and `PendingCount == 0`.
- `::Dispose_empties_the_set_and_zeroes_the_counters` (unit): given a recorded host and the scope disposed, asserts a new scope reports `PendingCount == 0` and `CountersForTest == default`.
- `::Requests_and_flushes_allocate_nothing_after_warm_up` (unit, Release): given one warm-up cycle, asserts 10,000 `Request` calls for a recorded host, then 1,000 cycles of `Request` and `scope.Flush()`, leave `GC.GetAllocatedBytesForCurrentThread()` unchanged.

- [ ] **Step 2: Run test to verify it fails**

Run: `bash tools/test.sh --project win32ui -c Release PendingHostLayoutTests`
Expected: the build fails with CS0103 for `PendingHostLayout`.

- [ ] **Step 3: Implement**

1. Create `PendingHostLayout` as K1 states. State is `[ThreadStatic]`: the pending list, a second list reused as the flush buffer (swap the two at the start of a round; never `ToArray`), the test scope, the counters and a "flush scheduled" flag.
2. `Request(Control source)`: when `Control.IsResolvingResponsive`, count `DroppedResolving` and return. Find the host by the walk of `Control.RequestHostLayout()`: the nearest ancestor that is not a visual node when it is a `ContainerControl`, else `source.OwnerWindow`. Drop with `DroppedNoHost` when there is none, when the walk stops at a non-container, when the host is `source` itself, or when the host is not attached (attached: it is a `Window`, or `Handle != IntPtr.Zero`, or `OwnerWindow` is not null). Then the scheduler rule: record when a test scope is installed on this thread, or when `MessageLoop.CheckAccess() && (MessageLoop.IsRunning || MessageLoop.IsPumpPending)`; otherwise count `DroppedNoScheduler`, record nothing and do not call `BeginInvoke`. Recording counts `Recorded`, adds the host when the list does not hold it, and on the empty to non-empty transition schedules one flush: under a test scope it only raises `ScheduledFlushes`; otherwise it calls `MessageLoop.BeginInvoke` with one cached static `Action` for `Flush` and counts `Posted` on that line.
3. `Flush()`: clear the scheduled flag; swap the lists so the set is empty before the first pass; inside try/finally that clears the buffer and leaves the set empty when a pass throws, lay out each host that is not disposed through `Control.LayoutHost`, counting `Flushed`; the exception propagates. When hosts were recorded during the round, run one further round the same way; hosts recorded during that second round are removed, counted in `DroppedSecondRound`, and named by type in one `Debug.WriteLine`.
4. `Clear` and `FlushFor` as K1 states. `Clear` is called by nothing yet (Task 3).
5. `TestScope` as K1 states. It is the only way a test reaches the set.
6. Must not change: `RequestHostLayout`, `LayoutHost`, `BatchHostLayouts`, and any setter.

- [ ] **Step 4: Run test to verify it passes**

Run: `bash tools/test.sh --project win32ui -c Release PendingHostLayoutTests`
Expected: PASS. Then `bash tools/warnings.sh win32ui src/Darkraise.Win32UI/Controls/PendingHostLayout.cs`: no warning.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/PendingHostLayout.cs tests/Darkraise.Win32UI.Tests/SizeLayout/PendingHostLayoutTests.cs
git commit -m "feat(win32ui): add the pending host layout request"
```

### Task 3: Clearing points and the paint-entry flush

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/Control.cs` (`LayoutHost`, `BatchHostLayouts`)
- Modify: `src/Darkraise.Win32UI/Controls/ContainerControl.cs` (`Add`, `Remove`, `PerformLayout`)
- Modify: `src/Darkraise.Win32UI/Controls/Window.cs` (`ArrangeClientArea`, `HandleRetainedPaint`)
- Modify: `src/Darkraise.Win32UI/Controls/Popover.cs`, `MenuPopup.cs`, `NotificationBanner.cs` (their `WM_PAINT` handlers)
- Test: `tests/Darkraise.Win32UI.Tests/SizeLayout/PendingHostLayoutTests.cs`

**Interfaces:**
- Consumes: K1, K4.
- Produces: K3.

**Items:** 1
**UI/UX:** UX-1, UX-2
**Depends on:** Task 2
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

Added tests in the same file, each under an installed scope; they fail today because nothing calls `Clear` and `FlushPendingLayoutBeforePaint` does not exist.

- `::RequestHostLayout_after_a_request_absorbs_it` (unit): given a recorded `CountingHost` and a child calling `RequestHostLayout()` (through a test subclass that exposes it), asserts `LayoutCount` rose by 1, `PendingCount == 0`, and `scope.Flush()` then lays out nothing.
- `::A_pass_on_the_base_PerformLayout_absorbs_it` (unit): given a recorded never-shown `Window` and `ArrangeForHostTest(960, 640)` run again, asserts `PendingCount == 0` and the flush runs no pass (`PassCounter.Take()` after the flush reports 0).
- `::A_direct_PerformLayout_on_an_override_that_skips_base_clears_nothing` (unit): given a recorded `CountingHost` and a direct `host.PerformLayout()`, asserts `IsPending(host)` still, and the flush lays it out once more.
- `::Add_and_Remove_on_a_recorded_host_absorb_it` (unit): given a recorded non-visual host on the base `PerformLayout` and a child added, asserts `PendingCount == 0`; the same for `Remove`.
- `::The_batch_end_pass_clears_a_request_made_inside_the_batch` (unit): given `Control.BatchHostLayouts` whose body calls `PendingHostLayout.Request(child)` and `LayoutHost(host)`, asserts the host's `LayoutCount` rose by exactly 1 and `PendingCount == 0` after the batch.
- `::A_request_made_during_a_pass_of_its_host_starts_no_further_pass` (unit, neg): given a `CountingHost` laid out through `Control.LayoutHost` whose pass calls `Request` for one of its children, asserts `PendingCount == 0` afterwards and `LayoutCount` rose by 1.
- `::A_visual_node_pass_reads_no_pending_state` (unit, neg): given a recorded `Window` arranged with `ArrangeForHostTest(960, 640)`, a nested visual-node `Panel` holding three visual-node children, and `ResetCountersForTest()`, then the `Panel`'s `PerformLayout()` called directly, asserts `CountersForTest.ClearChecks == 0` and `IsPending(window)` still true; as a positive control, a non-visual `BaseLayoutHost`'s `PerformLayout()` then raises `ClearChecks` to 1. Fails if the base `PerformLayout` calls `Clear` past the visual-node guard.
- `::The_paint_entry_lays_the_window_out_in_its_own_frame` (integration, A21): given an arranged never-shown `Window` with `FrameTimed` subscribed, a child `Label` whose text was lengthened and `Request(label)` made, asserts before the seam `IsPending(window)`; after `window.FlushPendingLayoutBeforePaint()` and `PassCounter.Take()`, the frame's `LayoutPasses` is 1, `IsPending(window)` is false, and `scope.Flush()` then runs no pass (`Take()` reports 0).

- [ ] **Step 2: Run test to verify it fails**

Run: `bash tools/test.sh --project win32ui -c Release PendingHostLayoutTests`
Expected: the build fails with CS1061 for `FlushPendingLayoutBeforePaint`.

- [ ] **Step 3: Implement**

1. Call `PendingHostLayout.Clear(host)` when a pass of `host` ends, at the six points of spec §1, each in a `finally` or after the `using (FrameTimer.EnterLayout(...))` block so a pass that returns early clears too: in `Control.LayoutHost` after `host.PerformLayout()` (the immediate branch only); in the batch-end loop of `BatchHostLayouts` after each `host.PerformLayout()`; in `ContainerControl.Add` and `Remove` after the block `using (FrameTimer.EnterLayout(this)) PerformLayout();`; in the base `ContainerControl.PerformLayout` on every exit path; in `Window.ArrangeClientArea` on every exit path. `Clear` itself returns first for a visual node, so the base `PerformLayout` of a nested container reads no thread-static.
2. Add K3 to `Window` beside `TimeFrameForTest`, and call it as the first statement of `HandleRetainedPaint`, before `MaySplitPaint` and `UpdateRegion.ReadWindow`.
3. In the `WM_PAINT` case of `Popover` and `NotificationBanner`, call `PendingHostLayout.FlushFor(this)` before the paint handler; in `MenuPopup`, call it for `OwnerWindow` when that is not null.
4. Must not change: the order of `FrameTimer.EnterLayout` scopes, any pass count (run the K4 harness), and `Marquee`'s rule that paint does not re-enter host layout when nothing is pending.

- [ ] **Step 4: Run test to verify it passes**

Run: `bash tools/test.sh --project win32ui -c Release PendingHostLayoutTests`, then `SizeLayoutPassCountTests`, `MarqueeTests`, `LayoutTimingTests`, `ContainerControlTests`.
Expected: PASS, with the K4 literals unchanged.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/Control.cs src/Darkraise.Win32UI/Controls/ContainerControl.cs src/Darkraise.Win32UI/Controls/Window.cs src/Darkraise.Win32UI/Controls/Popover.cs src/Darkraise.Win32UI/Controls/MenuPopup.cs src/Darkraise.Win32UI/Controls/NotificationBanner.cs tests/Darkraise.Win32UI.Tests/SizeLayout/PendingHostLayoutTests.cs
git commit -m "feat(win32ui): clear a pending layout request when its host is laid out or painted"
```

### Task 4: The authored-size operation and the self-size moves

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/Control.cs` (`public int Width`, `public int Height`)
- Modify: `src/Darkraise.Win32UI/Controls/Sidebar.cs` (`SetCollapsed` snap, `OnFrameTick`)
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/GraphPanel.cs` (`PerformLayout`)
- Create: `tests/Darkraise.Win32UI.Tests/SizeLayout/AuthoredSizeTests.cs`

**Interfaces:**
- Consumes: K1 (`InstallTestScheduler`, `CountersForTest`, in its test only).
- Produces: K2.

**Items:** 3
**UI/UX:** UX-3
**Depends on:** Task 2
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

They fail today because `SetAuthoredWidth` and `SetAuthoredHeight` do not exist.

- `AuthoredSizeTests.cs::SetAuthoredWidth_does_what_the_setter_did` (unit, theory over `(start explicit?, start value, assigned value)` rows `(false, 0, 120)`, `(true, 120, 120)`, `(true, 120, 80)`, `(true, 120, 0)`, and an arranged-only control at 120 assigned 120): asserts `Width`, `HasExplicitWidth` and the authored width (read through a test subclass exposing `AuthoredWidth`) equal what the public setter gives on a twin control for the same row, and the return value is `true, false, true, true, true` for the five rows. The same theory for `SetAuthoredHeight`.
- `AuthoredSizeTests.cs::The_public_setters_still_request_nothing` (unit, neg; scope installed): given `Width` and `Height` assigned on an attached child, asserts `CountersForTest.Recorded == 0`. (Task 7 inverts this test.)
- `AuthoredSizeTests.cs::Sidebar_snap_and_ticks_keep_the_authored_width` (unit): given a `Sidebar` collapsed with a zero transition duration, asserts `Width == CollapsedWidth` and `HasExplicitWidth`; given an animated collapse driven by `OnFrameTick` to completion, the same.

- [ ] **Step 2: Run test to verify it fails**

Run: `bash tools/test.sh --project win32ui -c Release AuthoredSizeTests`
Expected: the build fails with CS1061 for `SetAuthoredWidth`.

- [ ] **Step 3: Implement**

1. Add K2 to `Control`. Each method computes `changed` (the value differs from the stored authored value, or `value > 0` differs from the explicit flag) before writing, then runs the setter's body unchanged, comments included, and returns `changed`. The public setters become a call to the method with the result discarded: `set => SetAuthoredWidth(value);`. No request is made in this task.
2. In `Sidebar.cs`, replace the three assignments K6 names (`Width = target;` in the snap branch of `SetCollapsed`; `Width = _animFromWidth + ...` and `Width = _animToWidth;` in `OnFrameTick`) with `SetAuthoredWidth(...)`.
3. In `GraphPanel.PerformLayout`, replace `Width = measured.Width; Height = measured.Height;` with the two K2 calls.
4. Must not change: `Sidebar.ExpandedWidth`, `CollapsedWidth` and `ApplyStripMetrics` (public setter, K6), `RelayoutRail`, and any pass count.

- [ ] **Step 4: Run test to verify it passes**

Run: `bash tools/test.sh --project win32ui -c Release AuthoredSizeTests`, then `SizeLayoutPassCountTests`, `SidebarTests`, `NodeGraph`.
Expected: PASS, the K4 literals unchanged.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/Control.cs src/Darkraise.Win32UI/Controls/Sidebar.cs src/Darkraise.Win32UI/Controls/NodeGraph/GraphPanel.cs tests/Darkraise.Win32UI.Tests/SizeLayout/AuthoredSizeTests.cs
git commit -m "refactor(win32ui): give Control an authored-size operation that requests no layout"
```

### Task 5: Hosted slots, inline editors and the find bar leave the public setters

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/HostedControlSlot.cs` (`Arrange`)
- Modify: `src/Darkraise.Win32UI/Controls/InlineEditorHost.cs` (`FocusTextEditor`)
- Modify: `src/Darkraise.Win32UI/Controls/DataGrid.Editing.cs` (`FocusCompositeEditor`)
- Modify: `src/Darkraise.Win32UI/Controls/DataGrid.HeaderHost.cs` (`RenderHeaderControl`, `HeaderControlHit`)
- Modify: `src/Darkraise.Win32UI/Controls/CodeDisplay.FindBar.cs` (`ArrangeFindBar`)
- Create: `tests/Darkraise.Win32UI.Tests/SizeLayout/SizeLayoutPlacementTests.cs`

**Interfaces:**
- Consumes: K2.
- Produces: nothing later tasks call.

**Items:** 3
**UI/UX:** UX-3
**Depends on:** Task 4
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 2 = 6

- [ ] **Step 1: Write the failing test**

- `SizeLayoutPlacementTests.cs::A_hosted_control_with_no_explicit_size_stays_unsized_after_paint` (integration, A9; theory over a DataGrid body cell control, a TreeView row control and an inline `TextBox` editor): given the control hosted with no explicit size and the owner painted once through its existing headless render seam and hit-tested once, asserts `HasExplicitWidth` and `HasExplicitHeight` are false and the control's arranged size equals the slot's; fails today because `HostedControlSlot.Arrange` and `FocusTextEditor` assign through the public setter, which sets both flags.
- `::A_hosted_control_with_an_explicit_size_keeps_it` (integration, A9): given a cell control authored at 40x20 in a larger cell, asserts after paint it is arranged 40x20 and centred, as today; passes today and fails if the captured intent is lost.
- `::The_number_editor_and_the_find_bar_are_not_marked_explicit` (integration): given a DataGrid number editor opened under a never-shown arranged `Window`, and a `CodeDisplay` with its find bar opened and painted once, asserts the number editor and the find bar report `HasExplicitWidth` and `HasExplicitHeight` false and are arranged at the editor rectangle and at the bar's measured size; fails today because `FocusCompositeEditor` and `ArrangeFindBar` use the public setter.
- `::A_centred_header_control_keeps_todays_fit` (integration, Preserve): given a DataGrid column with centre header alignment hosting a `CheckBox`, painted twice and hit-tested once, asserts the control's arranged size and offset after each equal the values measured at the base (literals, recorded before the edit), and `HasExplicitWidth` is true; passes today and fails if Preserve stops recording the size.

- [ ] **Step 2: Run test to verify it fails**

Run: `bash tools/test.sh --project win32ui -c Release SizeLayoutPlacementTests`
Expected: FAIL on the first and third tests with `HasExplicitWidth` true; the second and fourth pass.

- [ ] **Step 3: Implement**

1. **Drop** at the four sites by deleting the two assignments; no `SetVisualBoundsSilently` is needed at any of them, because each assignment pair is followed directly by `ArrangeOverride(new Rectangle(0, 0, w, h))` with the same size, nothing reads the size in between, and the base `Control.ArrangeOverride` (which `TextBox.ArrangeOverride` calls first) writes `_width` and `_height` before anything else. What the deleted setter did besides (its `UpdateBounds` repaint) is covered at each site:
   - `HostedControlSlot.Arrange`: it runs inside `Render` or the hit-test of the owner's paint; no repaint is needed.
   - `InlineEditorHost.FocusTextEditor`: `Open`, its only caller, calls `_owner.Invalidate()` after it.
   - `DataGrid.FocusCompositeEditor`: it runs right after `EditorHost.Open(editor, rect)`, which invalidates the grid.
   - `CodeDisplay.ArrangeFindBar`: it is reached through `UpdateLayout`, from `CodeDisplay.Rendering.cs` (inside a paint) and from `EnsureInputLayout` and `EnsureCaretVisible` in `CodeDisplay.Input.cs`, which only pre-compute metrics before the next paint; that paint runs `UpdateLayout`, and so `ArrangeFindBar`, again. The bar's measured size changes only when its own content changes, which invalidates through the bar's own setters. No `Invalidate()` is added (read 2026-12-14).
2. **Preserve** in `DataGrid.RenderHeaderControl` and `HeaderControlHit`: replace `control.Width = useW; control.Height = useH;` with `control.SetAuthoredWidth(useW); control.SetAuthoredHeight(useH);`.
3. Keep `HostedControlSlot.CaptureIntent`, `Forget`, `Intent` and `Fit`, and `InlineEditorHost.Open`'s `_slot.CaptureIntent(editor)`. Update the two comments that say consumers overwrite `Width` and `Height` every render (`HostedControlSlot.cs`, above `_intent`; `InlineEditorHost.Open`'s summary) to say the slot arranges without marking the control explicit.
4. For each Drop target that is a container (the composite number editor, the find bar), check `ContainerControl.RequestHostLayoutIfNeeded`: it returned early while both explicit flags were set. Run the K4 harness and `DataGrid`, `InlineEditorHostTests` and `CodeDisplay` find-bar tests; a pass count that rises on `Add` or `Remove` inside those targets is fixed by using K2 at that site in place of Drop, and the choice is written to the ledger.

- [ ] **Step 4: Run test to verify it passes**

Run: `bash tools/test.sh --project win32ui -c Release SizeLayoutPlacementTests`, then `SizeLayoutPassCountTests`, `DataGrid`, `TreeView`, `InlineEditorHostTests`, `CodeDisplayFind`.
Expected: PASS, the K4 literals unchanged.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/HostedControlSlot.cs src/Darkraise.Win32UI/Controls/InlineEditorHost.cs src/Darkraise.Win32UI/Controls/DataGrid.Editing.cs src/Darkraise.Win32UI/Controls/DataGrid.HeaderHost.cs src/Darkraise.Win32UI/Controls/CodeDisplay.FindBar.cs tests/Darkraise.Win32UI.Tests/SizeLayout/SizeLayoutPlacementTests.cs
git commit -m "refactor(win32ui): place hosted controls and editors without the public size setters"
```

### Task 6: NodeGraph placement leaves the public setters

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/GraphZoomControls.cs` (`ToolbarGrid.PerformLayout`)
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Overlay.cs` (`SyncPanelBounds`, `SyncOverlayBounds`, `SyncNodeToolbars`, `SyncEdgeToolbars`)
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.LabelEdit.cs` (`PlaceLabelEditor`)
- Test: `tests/Darkraise.Win32UI.Tests/SizeLayout/SizeLayoutPlacementTests.cs`

**Interfaces:**
- Consumes: K2.
- Produces: nothing later tasks call.

**Items:** 3
**UI/UX:** UX-3
**Depends on:** Task 5
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

Added tests in `SizeLayoutPlacementTests.cs`, which Task 5 creates.

- `::NodeGraph_chrome_is_placed_without_being_marked_explicit` (integration): given a `NodeGraph` under a never-shown `Window` arranged at 960x640 with a minimap, zoom controls, one selected node with a toolbar, one selected edge with a toolbar and a node label editor open, asserts the minimap, the overlay layer, each zoom toolbar button, both toolbars and the label editor report `HasExplicitWidth` and `HasExplicitHeight` false, and their bounds equal the literals measured at the base before the edit (minimap size, overlay size 960x640 less the graph's insets, toolbar measured sizes, label editor rectangle); fails today because every one of these sites uses the public setter.
- `::The_label_editor_follows_zoom_and_pan` (integration): given the open node label editor and the viewport zoomed from 1.0 to 2.0 and panned by (50, 30), asserts the editor's bounds equal the literals measured at the base for each state; passes today and fails if Drop loses the size.

- [ ] **Step 2: Run test to verify it fails**

Run: `bash tools/test.sh --project win32ui -c Release SizeLayoutPlacementTests`
Expected: FAIL on `NodeGraph_chrome_is_placed_without_being_marked_explicit` with `HasExplicitWidth` true.

- [ ] **Step 3: Implement**

1. `ToolbarGrid.PerformLayout`: delete `Children[index].Width = Tokens.Cell; Children[index].Height = Tokens.Cell;`; the `ArrangeOverride` that follows carries the same size.
2. `SyncPanelBounds` (minimap), `SyncOverlayBounds`, `SyncNodeToolbars` and `SyncEdgeToolbars`: replace each `Width`/`Height` pair with `SetVisualBoundsSilently(target.X, target.Y, w, h)` (for the overlay, `SetVisualBoundsSilently(0, 0, Width, Height)` in place of the four assignments). Confirm each call path ends in an `Invalidate()` (`AddPanel` and `RepositionPanelHosting` do); add `Invalidate()` after the sync where a path has none.
3. `PlaceLabelEditor`: in its three branches, compute the rectangle and replace the `X`, `Y`, `Width`, `Height` assignments with one `SetVisualBoundsSilently(x, y, w, h)` followed by the existing arrange of the editor; keep the `Invalidate()` the method already makes.
4. For each Drop target of this task that is a container (the node and edge toolbars, the `ToolbarGrid` buttons when any is a `ContainerControl`, the label editor when it is one, the minimap panel and the overlay layer), check `ContainerControl.RequestHostLayoutIfNeeded`: it returned early while both explicit flags were set, and these targets are no longer marked explicit. Run the K4 harness and the `NodeGraph` tests with an `Add` or `Remove` inside each container target (open a toolbar, add a minimap child); a pass count that rises is fixed by using K2 at that site in place of Drop, and the choice is written to the ledger.
5. Must not change: `GraphMinimap.MeasureOverride` (it returns the arranged size), `GraphPanel` (Task 4), hit-testing through `OverlayChildAt`.

- [ ] **Step 4: Run test to verify it passes**

Run: `bash tools/test.sh --project win32ui -c Release SizeLayoutPlacementTests`, then `SizeLayoutPassCountTests`, `NodeGraph`.
Expected: PASS, the K4 literals unchanged.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/NodeGraph/GraphZoomControls.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Overlay.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.LabelEdit.cs tests/Darkraise.Win32UI.Tests/SizeLayout/SizeLayoutPlacementTests.cs
git commit -m "refactor(win32ui): place NodeGraph chrome without the public size setters"
```

### Task 7: Wire the setters

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/Control.cs` (`public int Width`, `public int Height`)
- Create: `tests/Darkraise.Win32UI.Tests/SizeLayout/SizeLayoutSetterTests.cs`
- Modify: `tests/Darkraise.Win32UI.Tests/SizeLayout/SizeLayoutPassCountTests.cs`, `AuthoredSizeTests.cs`, `SizeLayoutPlacementTests.cs`
- Modify: `CLAUDE.md` (Win32UI Contracts), `docs/win32ui/extending-controls.md`

**Interfaces:**
- Consumes: K1, K2, K3, K4, K6.
- Produces: nothing later tasks call.

**Items:** 1, 2, 3
**UI/UX:** UX-1, UX-2, UX-3
**Depends on:** Task 3, Task 5, Task 6
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 2 = 6

- [ ] **Step 1: Write the failing test**

Every test installs the scheduler. Each negative test first makes one changed `Width` assignment on an attached sibling and asserts `CountersForTest.Recorded == 1`, then calls `ResetCountersForTest()` and `scope.Flush()`; that positive control is what fails today, because the setters request nothing.

- `SizeLayoutSetterTests.cs::A_narrower_wrapped_label_moves_its_sibling_at_the_flush` (integration, A1): given a wrapped `Label` and a sibling in a vertical `StackPanel` under a `CountingHost` with `ClientBounds` 400x600, laid out once, and the label's `Width` set from 300 to 150, asserts `host.LayoutCount` unchanged before the flush; after `scope.Flush()`, the label's `Height` equals `label.Measure(new Size(150, int.MaxValue)).Height` and the sibling's `Y` rose by the height difference.
- `::Many_assignments_under_one_host_cost_one_pass` (unit, A2): given `Width` and `Height` assigned on each of five children of one `CountingHost`, asserts `PendingCount == 1` and after the flush `LayoutCount` rose by exactly 1.
- `::An_explicit_host_pass_absorbs_the_assignment` (unit, A3): given an assignment followed by `RequestHostLayout()` from a child, asserts one pass and none at the flush; given an assignment under a never-shown `Window` followed by `ArrangeForHostTest(960, 640)`, the same; given an assignment followed by a direct `PerformLayout()` on a `CountingHost`, asserts the flush runs one more.
- `::Assignments_that_must_not_lay_out` (unit, neg, A4): asserts no pass and the named counter for each of: the current authored value re-asserted (no counter moves); a detached control (`DroppedNoHost`); a child of an unattached parent (`DroppedNoHost`); an assignment inside the responsive scope (`DroppedResolving`); an assignment to a child made from inside its host's pass through `Control.LayoutHost` (`PendingCount == 0` after the pass, `LayoutCount` rose by 1).
- `::Width_zero_clears_the_explicit_size` (unit, A5): given a child authored at `Width = 200` in a stretching vertical `StackPanel` 400 wide, and `Width = 0`, asserts `HasExplicitWidth` false at once and, after the flush, `Width == 400`.
- `::A_window_sizing_itself_records_nothing` (unit, neg, A6): given a never-shown arranged `Window` assigned `Width = 800` and `Height = 500`, asserts `Recorded == 0`; given a non-visual `CountingHost` child of the window assigned a `Width`, asserts `IsPending(window)` and not `IsPending(child)`.
- `::Sites_that_laid_out_nothing_now_cost_one_pass` (integration, A11; theory over `Sidebar.ExpandedWidth` changed while expanded, a Draml `{Bind}` push to `Width` built with `DramlView.Parse("""<View><Stack><Panel Width="{Bind W}" /><Label Text="x" /></Stack></View>""", vm)` on a one-property view model like `DramlTests.StateViewModel` and pushed by `vm.W = 300` after `W = 240`, and `RichTooltip` tokens re-applied after a density change), each with the changed control's nearest non-visual ancestor a `CountingHost`: asserts `CountersForTest.Recorded >= 1`, `host.LayoutCount` unchanged before the flush and risen by exactly 1 after `scope.Flush()`, and `PendingCount == 0`.
- `::Size_assignments_allocate_nothing` (unit, Release, A16): given one warm-up cycle, asserts 10,000 changed `Width` and `Height` assignments on attached children after the first has recorded the host, then 1,000 cycles of one changed assignment and `scope.Flush()`, leave `GC.GetAllocatedBytesForCurrentThread()` unchanged.
- `SizeLayoutPlacementTests.cs::Painting_and_hit_testing_hosts_requests_nothing` (integration, neg, A7): given a DataGrid with hosted cell controls and header controls, a TreeView with hosted row controls and a `CodeDisplay` with its find bar open, each under a never-shown `Window` arranged with `ArrangeForHostTest(960, 640)`, painted and hit-tested one hundred times each after the positive control, asserts `Recorded == 0` and `PassCounter.Take() == 0`.
- `SizeLayoutPlacementTests.cs::Drop_and_Preserve_methods_request_nothing` (integration, neg, A8; theory over the methods Appendix A marks Drop or Preserve, each reached through its public trigger: begin a text edit, begin a number edit, paint a header control, hit-test a header control, open the find bar, lay out the zoom toolbar, resize the graph, hover a node with a toolbar, select an edge with a toolbar, open then pan and zoom a label editor): asserts `Recorded == 0` after the trigger, following the positive control.
- `AuthoredSizeTests.cs::The_public_setters_still_request_nothing`: renamed `The_public_setters_request_when_the_authored_size_changes` and inverted: a changed `Width` gives `Recorded == 1`, a changed `Height` a second, re-asserting either gives no third, and `SetAuthoredWidth` with a new value gives none.
- `SizeLayoutPassCountTests.cs`: every test installs the scheduler and, before each `PassCounter.Take()` (the headless scene host's `Paint` does the same), calls `window.FlushPendingLayoutBeforePaint()` and then `scope.Flush()`, so the passes the posted flush would add for any other host count in that frame; after each `Take()` it asserts `scope.PendingCount == 0`; the literals are unchanged (A10, A14).

- [ ] **Step 2: Run test to verify it fails**

Run: `bash tools/test.sh --project win32ui -c Release SizeLayout`, then `AuthoredSizeTests`.
Expected: FAIL in every `SizeLayoutSetterTests` test, in the two placement tests at their positive control, and in the inverted `AuthoredSizeTests` test, each because `Recorded` is 0; `SizeLayoutPassCountTests` passes.

- [ ] **Step 3: Implement**

1. In `Control.cs`, the two public setters become: call the K2 method and, when it returns true, call `PendingHostLayout.Request(this)`. Nothing else in the file changes. This is the commit of Step 5a.
2. In CLAUDE.md, Win32UI Contracts, add one bullet: assigning `Width` or `Height` is an authored size, laid out once before the next paint (no manual layout call), re-asserting the same value does nothing, and code that places a child arranges it (`ArrangeOverride`) and does not assign its size, since an assignment that changes costs one host pass. Change the bullet "A control that changes its own desired size walks to the render host and calls `PerformLayout()`" only to add "an explicit `Width` or `Height` assignment needs no such call". In `docs/win32ui/extending-controls.md`, add the same rule where it describes sizing a child, with one sentence on a thread with no message loop (no automatic layout, as before).

- [ ] **Step 4: Run test to verify it passes**

Run: `bash tools/test.sh --project win32ui -c Release SizeLayout`, `AuthoredSizeTests`, `PendingHostLayoutTests`, then the pinning tests of Task 1 Step 4, then `bash tools/test.sh --project editor -c Release ControlRow` and `ImageEditorWorkspace`.
Expected: PASS, the K4 literals unchanged. No existing test outside `tests/Darkraise.Win32UI.Tests/SizeLayout/` is expected to change (A19): the pinning tests of Appendix A drive `SplitButton`, `TagsInput`, `Textarea`, the `Sidebar` tick, `Marquee`, theme changes, responsive suppression and the scenes, whose counts K6 holds unchanged, and Tasks 4 to 6 moved every site the Task 1 probe saw rise. A test outside `SizeLayout/` that fails after the wiring stops the task: write the test, its counts and the site to the ledger, and ask the owner; do not edit the test.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/Control.cs
git commit -m "feat(win32ui): lay out a changed Width or Height before the next paint"
git add tests/Darkraise.Win32UI.Tests/SizeLayout CLAUDE.md docs/win32ui/extending-controls.md
git commit -m "test(win32ui): prove the size request and document the sizing rule"
```


### Task 8: Suites and performance against the base

**Files:**
- Modify: `tests/Darkraise.Tests/Portability/win32ui-native-references.json` (only if the measured file differs, with the reason in the ledger)

**Interfaces:**
- Consumes: K5 (the base logs and `base/bin`), K4.
- Produces: K5 (`artifacts/size-layout/head/`).

**Items:** 2
**Depends on:** Task 7
**Evaluation:** files 0 - spec 2 - coupling 1 - risk 1 = 4

- [ ] **Step 1: No new test, because this task runs the existing suites and measurements and changes no behaviour; `tests/Darkraise.Tests/Portability/Win32UINativeReferenceTests.cs` and the K4 harness are the checks it reads**

- [ ] **Step 2: Run the suites at the head (A19)**

Run, each in the background with a 40 minute timeout: `bash tools/test.sh --project win32ui -c Release > artifacts/size-layout/head/win32ui.log 2>&1`, the same for `--project editor`, and `bash tools/test.sh --project core -c Release Win32UINativeReferenceTests`.
Expected: every test that passes in the base logs passes at the head; the failing names at the head are a subset of the base's. A new failure is fixed in the task that caused it (a new commit), never skipped; a fix that would edit an existing test goes to the owner first (A19). If `Win32UINativeReferenceTests` reports a difference, copy the measured file it names over the baseline, in a commit that names the reason.

- [ ] **Step 3: Measure cards-50 and grid-sort-100k, base and head interleaved (A15)**

Publish the head: `bash tools/scenes.sh cards-50 grid-sort-100k --out artifacts/size-layout/head/run-0`, then copy `artifacts/scenes-bin` to `artifacts/size-layout/head/bin`. On the foreground desktop, with no other build running, run the two binaries alternately three times each (base, head, base, head, base, head), each with the argument vector `tools/scenes.sh` passes for `cards-50 grid-sort-100k --out <dir>`, into `base/run-1..3` and `head/run-1..3`. From the six `scenes.json` files take, per scene, the median of the three frame medians and of the three action medians.
Expected: each head median is at most 5% above the base's, and each scene's `passes=` equals the base's. Over 5%: run one more interleaved set of three; still over, stop and report the figures to the owner. Record the twelve medians, the spread and the machine state in the ledger.

- [ ] **Step 4: Commit when the baseline changed**

Only if Step 2 changed the native-reference baseline:

```bash
git add tests/Darkraise.Tests/Portability/win32ui-native-references.json
git commit -m "test(win32ui): move the native-reference baseline with the size layout change"
```

### Task 9: Boards, proofs and the push run

**Files:**
- Create: `docs/dforge/ui-ux/proofs/2026-12-14-control-size-layout.md`
- Create: `docs/dforge/ui-ux/proofs/2026-12-14-control-size-layout.judge.md`
- Modify: `docs/dforge/ui-ux/proofs/2026-12-13-win32ui-december.md` and its `.judge.md`

**Interfaces:**
- Consumes: K5 (the before boards, the head evidence), every earlier task's results.
- Produces: the two proof reports and the green push run.

**Items:** 4
**UI/UX:** UI-1, UI-2, UX-1, UX-2, UX-3
**Depends on:** Task 8
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: No new test, because this task records the automated assertions of Tasks 1 to 8 and live observations and changes no executable behaviour**

- [ ] **Step 2: Capture the after boards and compose (A12, A13, A20)**

Repeat Task 1 Step 1.3 at the head into `.../size-layout/after/panels/`, with the same pages, states, sizes, themes, presets and zoom levels, and the same file names. For the cards board's "width changed" state assign `Width` and capture after the next paint with no resize: the label has the wrapped height of its new width (UX-1). For A13, on the shell board's page switch Dark to Light and Default to Flat in the running demo and compare each listed control's size (FindReplaceBar, TagsInput, StatusBar, TimelineStrip, RichTooltip) with a fresh launch in that theme and preset. Walk UX-3 by pointer and by keyboard: open an inline editor and type; click a header and a cell control; open the find bar and resize the editor; open a NodeGraph label editor and pan, zoom and drag; hover and select nodes and edges; drag the minimap grip; raise three toasts; collapse and expand the Sidebar.

Compose the six sheets with the PowerShell composition script of the December plan (`docs/dforge/plans/2026-12-13-win32ui-december.md`, Task 7 Step 2), with its board list changed to `'cards','grid','graph','code','shell','editor'` and `BEFORE`, `AFTER` and `SHEET` set to the two `panels` parents and `artifacts/win32ui-review/boards/size-layout`. Compare each before and after panel pixel for pixel (`ImageData` comparison or `magick compare -metric AE`); list every differing region with its cause. Expected (OP-1): differences only where UX-1 corrects stale geometry and in the animated or caret regions the December proof lists (sort arrow, caret strip, dark editor border).

- [ ] **Step 3: Write, stamp and judge this spec's proof**

Write `docs/dforge/ui-ux/proofs/2026-12-14-control-size-layout.md` on the template of `skills/ui-ux/references/walkthrough.md` in the dforge plugin: one entry per contract ID (UI-1, UI-2, UX-1 to UX-3, OP-1 to OP-7) linking its boards, its tests by name with their results, the Task 8 medians, and every gap. Then:

```bash
bash "$DF/scripts/ui-proof" stamp docs/dforge/ui-ux/proofs/2026-12-14-control-size-layout.md
```

Obtain the feature-depth judge review as dforge:ui-ux directs (judge floor `dforge:judge-opus`), then expect exit 0 from:

```bash
bash "$DF/scripts/ui-proof" check --base 102fb5a53 --spec docs/dforge/specs/2026-12-14-control-size-layout-design.md
```

- [ ] **Step 4: Capture, stamp and judge the December proof again (A22)**

Every commit of this plan changed a UI file, so the December proof is stale. Repeat its captures at the head as its own plan's Task 7 says, update `docs/dforge/ui-ux/proofs/2026-12-13-win32ui-december.md` (its UX-4 note now records that an assigned `Width` takes the wrapped height at the next paint), stamp it, obtain its judge review, and expect exit 0 from `bash "$DF/scripts/ui-proof" check --base 63f93b508 --spec docs/dforge/specs/2026-12-13-win32ui-december-design.md`.

- [ ] **Step 5: Commit, push for CI and read the runs**

```bash
git add -f -- docs/dforge/ui-ux/proofs/2026-12-14-control-size-layout.md docs/dforge/ui-ux/proofs/2026-12-14-control-size-layout.judge.md docs/dforge/ui-ux/proofs/2026-12-13-win32ui-december.md docs/dforge/ui-ux/proofs/2026-12-13-win32ui-december.judge.md
git commit -m "docs(win32ui): record the size layout walkthrough and renew the December proof"
ALLOW_PUSH=1 git push origin feat/win32ui-december-scope
bash tools/ci-wait.sh --event push "$(git rev-parse HEAD)"
bash tools/ci-dispatch.sh --expect-step "Fixed scenes" --expect-step "Scene budgets" scenes=true
```

Expected: the push run is green (gates 5, 15 and 16), the scenes dispatch's `Scene budgets` step reports `budget: within`, and each scene's `passes=` in the downloaded `scenes-report` equals the base's (the December scenes run 49260509966). A red job is diagnosed and fixed in a new commit, pushed again; `budget: over` is dispatched once more, and over twice goes to the owner. Record both run ids in the ledger and in both proof reports.
