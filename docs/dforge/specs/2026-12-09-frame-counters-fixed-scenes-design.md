# Frame counters and fixed scenes — design

**Execution strategy:** sequential — inline execution
**Depth:** standard — interface

Epic M1 #3 of the framework improvement programme (`docs/dforge/specs/2026-12-06-framework-improvement-design.md`),
requirements R3, R4 and R63. Roadmap: `docs/dforge/roadmaps/framework-improvement.md`.

## Decisions

Each line is a question asked on 2026-12-09 and the owner's answer, quoted.

1. **Process.** "Fast mode, fast mode for this session, or the full dforge flow?" — "Full dforge flow (Recommended)".
2. **Baseline machine.** "Which machine's numbers are the baseline you will set the R6 budgets from?" — "Both
   (Recommended)": the script runs anywhere; a `ci.yml` dispatch runs it on a hosted Windows runner, for measuring
   from the Linux host and catching regressions per epic; the owner runs the same script on his Windows machine for
   the figures budgets are set from. Hosted runners have no GPU (Direct2D on the WARP software rasterizer), so their
   paint and present times are not what users see.
3. **Counter API.** "Who may read the per-frame counters?" — "Public API (Recommended)": a small public surface on
   the window, a switch and a per-frame reading an app can subscribe to; the scene runner uses the same API apps do.
4. **Runner build.** "How should the fixed-scene runner be compiled when it produces the figures the budgets are set
   from?" — "NativeAOT (Recommended)": published with NativeAOT for win-x64; a JIT run stays available for quick
   local looks but its figures do not count.
5. **CI scope.** "How much CI should the counters epic include?" — "A dispatch input only (Recommended)": a `ci.yml`
   dispatch input (`scenes=true`) publishes the runner with NativeAOT on a hosted Windows runner, runs the five
   scenes and uploads the report as an artifact. The later epic "CI for scenes and ratchet" keeps the rest of R7: the
   counters in the job summary, the native-reference ratchet, and running on a schedule or per epic.
6. **Approach.** "Which approach should the counters epic take for hosting and driving the five fixed scenes?" —
   "Dedicated scene runner (Recommended)": a NativeAOT-publishable executable under `tests/`, scenes built in code
   from seeded data, a real window stepped frame by frame, medians and spread printed plus a JSON report, wrapped by
   `tools/scenes.sh`. One new test-side project, none under `src/`. Rejected: a mode of the Win32UI Demo (scenes
   drift whenever a demo page changes; the demo's start-up is part of every run) and timing tests in the test suite
   (no real window, no present time, JIT figures only).

Finish: keep

## 1. Problem

The programme sets its performance budgets from measured baselines (programme spec §3), and nothing measures a
frame today. `Window` has only `PaintCountersForTest` (`src/Darkraise.Win32UI/Controls/Window.cs`), which counts
paints and is internal. The one recorded figure, 45 to 140 ms for a whole-window relayout of about 1,460 controls
(`docs/dforge/registers/2026-11-20-many-cards-render-cost.md` row 8), was taken by hand in the darkunel client, whose
fixture is not in this repository. Every M3 epic and half of M4 wait for a baseline (programme spec §10).

This epic adds the permanent per-frame counter (R3) and a runner that drives five fixed scenes in a real window and
prints medians with their spread (R4, R63). It optimises nothing.

## 2. What the code does today

- **Layout** has no single entry and no queue. A pass runs at once, at each call site, on the UI thread:
  `Window.FillChildren` and `ArrangeClientArea`, `ContainerControl.PerformLayout`, `Control.LayoutHost` (reached from
  `RequestHostLayout`), the flush of `BatchHostLayouts`, and 64 direct `PerformLayout()` calls in 48 files. Several
  passes can run between two paints, and none runs inside `WM_PAINT`.
- **Paint** of a window is `HandleRetainedPaint`: `BeginDraw`, `RenderFrame` (which calls
  `VisualTreeRenderer.Render`), `EndDraw`, on an HWND render target created by `D2DRenderTargetManager` with
  `RetainContents`.
- **Present** has no call of its own. There is no swap chain: `EndDraw` flushes Direct2D's batched commands and
  presents.
- **Record** does not exist. Controls draw straight into the context; the recorded scene is M3's (R11).
- **Popups** (`Popover` and `Tooltip`, `MenuPopup`, `NotificationBanner`) own their window and their paint path.
- **Driving a window from outside:** `AnimationClock.Pin()` and `AnimationClock.Advance(Window, TimeSpan)` are
  public; a synchronous repaint is not (the demo's capture harness calls `RedrawWindow` with `RDW_UPDATENOW` itself);
  `MessageLoop` has `Run`, `BeginInvoke`, `Invoke` and `Exit`. `MotionSettings.AnimationsEnabled` reads the system
  setting and its only override is internal.
- **No Win32UI app is published with NativeAOT in CI,** and no project under `tests/` that references
  `Darkraise.Win32UI` sets `PublishAot`.

## 3. Design

### 3.1 The counter (R3)

Public, in `Darkraise.Win32UI.Diagnostics`:

```csharp
public readonly record struct FrameTimings(
    long FrameNumber,      // 1 for the window's first painted frame, then +1
    TimeSpan Layout,       // outermost layout passes since the previous frame
    int LayoutPasses,      // how many of them
    TimeSpan Record,       // TimeSpan.Zero until the scene pipeline records (R11)
    TimeSpan Paint,        // BeginDraw to the start of EndDraw
    TimeSpan Present,      // the EndDraw call
    bool IsPartial);       // the frame repainted a region, not the whole client area
```

`Window` gets `public event Action<FrameTimings>? FrameTimed`, in the style of its other events. The counter is on
exactly while the event has a subscriber; there is no second switch.

- **A frame** is one `WM_PAINT` of the window that painted (`PaintKind` other than `None`). The event is raised on
  the UI thread after `EndDraw`, once per frame. A paint that fails or loses the device still reports its frame.
- **Layout** is the wall time of every outermost layout pass run on the UI thread for the window or a host inside it
  since the previous frame was reported. A pass that runs inside another is part of it and is not counted again.
  A scope is entered at `Window.FillChildren`, the body of the virtual `ContainerControl.PerformLayout`,
  `Control.LayoutHost` and the flush of `BatchHostLayouts`; a per-thread depth tells the outermost scope from a
  nested one. Passes that no paint follows stay accumulated for the next frame.
- **What Layout does not count.** 30 files override `PerformLayout` without calling the base body (`Panel` and
  `ScrollViewer` among them). Such an override is counted when it runs through `LayoutHost`, the batch flush,
  `FillChildren` or inside a counted pass, which is how a host layout request and a window relayout reach it; a
  direct call of it outside those scopes is not counted, and neither is work that is not a layout pass
  (`ScrollViewer.ScrollTo` repositions its children without one). No override is edited and `PerformLayout` keeps
  its signature. The XML documentation of `Layout` states the limit, and A6 holds the floor for the 50-card case.
- **Paint** runs from `BeginDraw` to the start of `EndDraw`. **Present** is the `EndDraw` call. Until R14 gives
  presentation its own call, Present includes Direct2D's command flush; the XML documentation of both says so.
  Both are CPU wall time on the UI thread, not GPU time.
- **Record** is `TimeSpan.Zero` and stays in the contract so that R11 changes a value, not the type.
- **Off costs one check.** A paint tests the window's event field. A layout scope tests one static count of the
  windows that have a subscriber; while it is zero nothing else runs. While it is not zero, the outermost pass is
  attributed to the `Window` that owns the control being laid out (`OwnerWindow`), and a pass whose owner has no
  subscriber, or that has no owning `Window`, reads no timestamp. With no subscriber on a window, no timestamp is
  read and no accumulator is written for it. Timestamps come from `Stopwatch.GetTimestamp()` through one internal
  seam, so a test can count the reads and supply a fake clock.
- The arithmetic lives in one internal type, `FrameTimer` (one per window): layout scope enter and exit, paint
  begin, paint end, present end. `Window` only calls it. Tests drive it and the window's layout seams without a
  window handle.
- **Popup windows report nothing** in this epic. Their paint paths are separate code, no fixed scene opens a popup,
  and M6's popup host contract (R23) replaces those paths.

`MotionSettings` gets a public override, `public static bool? Override { get; set; }` (null follows the system
setting; a change that flips the effective value raises `Changed`), because the animation scene must do the same
work on a Windows Server runner as on a desktop (A19). The internal test seam `AnimationsEnabledForTests` stays and
keeps precedence over it, so no existing test changes.

### 3.2 The runner (R4, R63)

`tests/Darkraise.Win32UI.Scenes/Darkraise.Win32UI.Scenes.csproj`: an executable `win32ui-scenes`, `net10.0-windows`,
`PublishAot`, referencing `Darkraise` and `Darkraise.Win32UI` only, through their public API (it is granted no
internals, so it measures what an app can). It is in the solution and is not packed. It grants its own internals to
`Darkraise.Win32UI.Tests`, which references it as `Darkraise.Tests` references the AOT check app.

It starts through `DarkraiseApplication.RunAot`, queues the walk from `OnStarted` with `MessageLoop.BeginInvoke`
and ends with `MessageLoop.Exit(code)`; the queue and the exit are `samples/Darkraise.Win32UIGuiVerify`'s, which
starts through `Run`. Its `Configure` fixes the theme (`Theme` dark, `Surface` neutral, `PersistTheme` false,
every other axis at its default); before the application starts it calls `AnimationClock.Pin()` and sets
`MotionSettings.Override = true`; it parks the pointer outside the window as the capture harness does.

**One window, one scene at a time.** The window is the application's root window, the one `OnStarted` receives
(`DarkraiseApplication` is the only public way to start the message loop), with a client area of 960 by 640 logical
pixels: it fits a 1024 by 768 runner desktop at 100% and a 1920 by 1080 desktop at 150%. Each scene builds its tree
from seeded data and is mounted into that window after the previous scene's tree is removed, as the checks of
`samples/Darkraise.Win32UIGuiVerify` are. `FrameNumber` therefore runs on across scenes; the runner pairs a step with
the `FrameTimings` raised during the paint it forced. A scene settles by advancing the clock one second and
painting, then runs its frames:

1. apply the scene's step;
2. `AnimationClock.Advance(window, 16 ms)`;
3. `window.Invalidate()` and `RedrawWindow(handle, RDW_UPDATENOW)`, declared in the runner as the capture harness
   declares it;
4. take the `FrameTimings` the window raised for that paint.

The `Frames` column counts measured frames. `--warmup` frames (default 30) run the same steps before them and are
discarded; `--frames N` replaces the count of every chosen scene.

| Id | Tree | Step | Frames | Action time |
|---|---|---|---|---|
| `cards-50` | a `ScrollViewer` over a `WrapPanel` of 50 cards, each from one fixed recipe, at least 1,400 controls in all | the text of one label in card 25 alternates between a short and a long string | 200 | yes |
| `list-scroll` | a `ScrollViewer` over a vertical stack of 2,000 rows (an icon and two labels in a panel) | `ScrollTo` 120 pixels further, back to 0 at the end | 200 | yes |
| `animation` | a grid of 24 `Spinner`, 24 indeterminate `ProgressBar` and 12 `Skeleton` | none: the clock advance is the step | 200 | no |
| `code-edit-10mb` | a `CodeDisplay`, `ReadOnly` false, holding 10,485,760 characters of generated source, caret in the middle line | `TypeText("x")` | 50 | yes |
| `grid-sort-100k` | a `DataGrid` of 100,000 seeded rows and six columns | `SortBy` the next column, alternating direction, so every step reorders | 50 | yes |

**Action time** is the wall time of the step call itself (the text change, `ScrollTo`, `TypeText`, `SortBy`); every
scene with a step has one. It holds work no counter sees (a scroll's repositioning of 2,000 rows, an edit, a sort)
and any layout pass the step runs at once, which `Layout` reports too. The runner measures it and reports it beside
the counters; it is not part of `frame`.

**Output.** For each scene and each of layout, record, paint, present, their sum (`frame`) and, where the scene has
one, `action`: the median, the 10th and the 90th percentile in milliseconds to three decimals, and the median of
`LayoutPasses`, beside the scene's control count and its measured and warm-up frame counts. The median of an even
count is the mean of the two middle values; a percentile is nearest-rank (the value at position ⌈p × n / 100⌉ of
the sorted values). The header names the build (`nativeaot` or `jit`, from
`RuntimeFeature.IsDynamicCodeSupported`), the commit passed by `--commit`, the client size in pixels, the monitor
scale, the Windows version, the processor name and count, and whether `DRUI_SOFTWARE_RENDER` forces software
rendering. A JIT run adds the line `figures from a JIT build do not count`. `--json FILE` writes the same content
with `"schema": 1` through a source-generated `JsonSerializerContext`.

**Command line.** `win32ui-scenes [--scene <id>[,<id>…]] [--frames N] [--warmup N] [--commit SHA] [--json FILE]
[--list]`. Exit 0 when every chosen scene reported; 2 for an unknown scene id, a malformed number or an unknown
option, before any window exists; 1 when a scene fails, and the message names it: an exception, a client area that
is not 960 by 640 logical pixels, a frame for which the window raised no `FrameTimings`, or 300 seconds without
finishing, checked between frames. A failed scene prints no figures; the scenes after it still run. A call that
never returns is not the runner's to end: `tools/scenes.sh` runs it under `timeout 1800`.

### 3.3 Script, CI and the kept baseline

- **`tools/scenes.sh [scene ids] [--frames N] [--jit] [--out DIR] [--keep] [--from FILE]`.** On Windows it
  publishes the runner with NativeAOT for win-x64 in Release (a trim or AOT warning fails it), runs it under
  `timeout 1800` with the commit of `HEAD`, prints the table and writes `scenes.json` under `--out`, then shuts the
  build server down. `--jit` builds Release and runs under the JIT instead. `--keep` appends the report as one line
  to `tests/Darkraise.Win32UI.Scenes/results.jsonl` and refuses a `jit` report. `--keep --from FILE` appends an
  existing report (the dispatch's artifact) under the same refusal; it builds and runs nothing and works on every
  system. Off Windows any other use exits 2 with a message naming the dispatch below, and builds nothing.
- **`ci.yml` dispatch input `scenes`** (boolean). A job on `windows-latest` checks out, runs `tools/scenes.sh --out`
  in a step named `Fixed scenes`, and uploads `scenes.json` and the table as artifact `scenes-report`. From the
  Linux host: `tools/ci-dispatch.sh --expect-step "Fixed scenes" scenes=true`. Nothing runs it on a push; the
  job summary, a schedule and the ratchet are the later epic's (decision 5).
- **Baselines.** The hosted runner's report at the epic's last commit is downloaded from the artifact and appended
  to `results.jsonl` with `tools/scenes.sh --keep --from`. The owner's machine is the other baseline (decision 2):
  the owner runs `tools/scenes.sh --keep` there; that run is an owner check in the register, not an acceptance
  statement.

### 3.4 Documents

`CHANGELOG.md` (Added: `FrameTimings`, `Window.FrameTimed`, `MotionSettings.Override`), `CLAUDE.md` (the script
among the build commands, the dispatch input in the CI section, `Diagnostics/` and the runner in the architecture
lists) and a `Frame timings` section in `src/Darkraise.Win32UI/README.md` with a sample that a test holds equal to
its body, as `CodecDocumentationTests` does for the imaging README.

## 4. Out of scope

- Any budget (R6), the job summary, a schedule and the native-reference ratchet (R7, R5), captures (R62).
- Any change that makes a frame cheaper. A cost this epic's scenes expose is recorded, not fixed.
- Frames of popup windows; GPU timing; Linux and macOS.
- Making CS1591 an error for `Darkraise.Win32UI`: the project suppresses it (`NoWarn`), so gate 8's first clause
  cannot be met for a public type there until the documentation work of M15 (Hardening, "documentation complete"
  in the roadmap) lifts it. Every public declaration this epic adds carries its XML documentation (A20), and the
  register holds the gap for the owner.

## 5. Testing

- **`Darkraise.Win32UI.Tests`** (Windows dispatch, no window handle): `FrameTimer` with a fake clock (A1 to A5,
  A7), the window's layout seams against it (A3, A6), `MotionSettings.Override` (A19), the runner's statistics,
  arguments, report, scene trees and failure reporting through its internals (A8 to A13, A23), the documentation
  file and the project references (A20, A22), the README sample (A21).
- **`tools/tests`** (Linux host): `tools/scenes.sh` off Windows and the `--keep` refusal (A14, A15), the workflow's
  `scenes` input and job (A16).
- **The dispatch** is the only check of the real window path: `WM_PAINT` wiring, the NativeAOT publish and the
  five scenes end to end (A17, A18).
- The Win32UI suite does not run on this host: the plan compiles Win32UI on Linux
  (`-p:EnableWindowsTargeting=true`) and runs its tests through `windows=true`.

## Acceptance

A1. [test, high] While `Window.FrameTimed` has a subscriber, each painted frame raises it exactly once, with `FrameNumber` one higher than the frame before (1 for the first), `Record` equal to `TimeSpan.Zero`, and `Layout`, `Paint` and `Present` equal to the differences of the fake clock's readings at the scope boundaries.
A2. [test, neg, high] While `Window.FrameTimed` has no subscriber, a layout pass and a painted frame read the timestamp source zero times and raise nothing.
A3. [test, high] A layout pass that runs inside another adds nothing of its own: `Layout` is the duration of the outermost pass and `LayoutPasses` is 1.
A4. [test, high] Three outermost layout passes followed by one painted frame give one `FrameTimings` whose `LayoutPasses` is 3 and whose `Layout` is the sum of the three; the next frame, with no pass before it, reports `Layout` zero and `LayoutPasses` 0.
A5. [test, high] A frame that repaints a region reports `IsPartial` true, and a frame that repaints the whole client area reports it false.
A6. [test, medium] Changing one label's text in the `cards-50` tree, with a subscriber and the real clock, reports a `Layout` that is at least 90% of the wall time of the call that changed it and no more than that wall time. Q: is 90% of the triggering call's wall time the right floor for what the layout counter must cover, given that layout has no single entry point?
A7. [test, neg, high] A subscriber added after layout passes have run receives a first frame whose `Layout` counts only passes that began after it subscribed.
A8. [test, high] `win32ui-scenes --list` prints exactly `cards-50`, `list-scroll`, `animation`, `code-edit-10mb` and `grid-sort-100k`, one per line, and exits 0 without creating a window.
A9. [test, high] Built without a window, `cards-50` holds 50 cards and at least 1,400 controls, `code-edit-10mb` holds a document of 10,485,760 characters, `grid-sort-100k` holds 100,000 rows and six columns, and building any scene twice gives the same control count and the same data.
A10. [test, medium] `list-scroll` is a `ScrollViewer` over 2,000 rows that are not virtualized, and its step scrolls 120 pixels. Q: should the long-list scene scroll a hand-built list of 2,000 rows in a `ScrollViewer` (what apps build today, paint-culled but all in the tree) and not the row-virtualized `DataGrid`, which `grid-sort-100k` already exercises?
A11. [test, high] For the series 1 to 10 the runner's statistics give median 5.5, 10th percentile 1 and 90th percentile 9; for 1 to 5 they give 3, 1 and 5.
A12. [test, neg, high] An unknown scene id, `--frames 0`, `--frames x` and an unknown option each exit 2 with a message naming the argument, before any window is created.
A13. [test, high] The JSON report holds `"schema": 1`, the build, the commit, the client size, the scale and, for each scene, its frame and warm-up counts, its control count and the median, 10th and 90th percentile of each counter; the runner's own reader reads it back to equal values.
A14. [test, neg, high] Off Windows `tools/scenes.sh` without `--from` exits 2, names the `scenes=true` dispatch, and starts no build.
A15. [test, neg, high] `tools/scenes.sh --keep --from FILE` appends a report whose build is `nativeaot` to `results.jsonl` as one line, and for a report whose build is `jit` appends nothing and exits non-zero.
A16. [test, high] `ci.yml` declares the boolean dispatch input `scenes` and a `windows-latest` job that runs only when it is set, whose step `Fixed scenes` runs `tools/scenes.sh` and whose upload step names the artifact `scenes-report`; no job triggered by a push runs it.
A17. [demo, high] `tools/ci-dispatch.sh --expect-step "Fixed scenes" scenes=true` on the pushed branch exits 0: the runner is published with NativeAOT with no trim or AOT warning, and the artifact's table shows, for each of the five scenes, a median with its 10th and 90th percentile for layout, record, paint, present and frame, and for action in every scene but `animation`, with build `nativeaot`.
A18. [demo, high] `tests/Darkraise.Win32UI.Scenes/results.jsonl` holds the hosted runner's report of all five scenes at the epic's last commit.
A19. [test, medium] With `MotionSettings.Override` set to true, `MotionSettings.AnimationsEnabled` is true whatever the system setting says; set back to null it follows the system setting again; a change of the effective value raises `Changed` once. Q: may the framework expose a public override of the system's reduced-motion setting, which the runner needs so that the animation scene does the same work on a Windows Server runner (where animations may be off) as on a desktop?
A20. [test, high] Every public type and member this epic adds to `Darkraise.Win32UI` has an XML documentation comment, checked over the built assembly's documentation file.
A21. [test, high] The `Frame timings` section of `src/Darkraise.Win32UI/README.md` holds a sample equal to the test body between `// README:frame-timings` and `// README:end`.
A22. [test, neg, high] The runner's project references `Darkraise` and `Darkraise.Win32UI` only, and `Darkraise.Win32UI` grants it no internals.
A23. [test, neg, high] A scene run while the window's client area is not 960 by 640 logical pixels, or in which a frame raised no `FrameTimings`, is reported as failed by name with no figures, the scenes after it still report, and the run's exit code is 1.

## Riskiest assumption

That a GitHub-hosted `windows-latest` runner shows a real Direct2D window in which `RedrawWindow` with
`RDW_UPDATENOW` delivers `WM_PAINT`, so the runner sees one `FrameTimings` per step, and that a Win32UI app
publishes and runs there with NativeAOT. Nothing in CI does either today (§2), and this host cannot try it.
unverified — the plan's first task verifies it: the first task is the counter's paint wiring, a runner with one
trivial scene and the `scenes` dispatch input, pushed and dispatched before any other scene is written. If the
hosted runner cannot paint, the fallback is decision 2's other half alone (the owner's machine), asked of the owner
before the plan goes on.
