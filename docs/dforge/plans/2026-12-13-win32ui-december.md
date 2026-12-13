# Win32UI December improvements implementation plan

> **For agentic workers:** REQUIRED SUB-SKILL: dforge:executing-plans. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Establish repeatable cards measurements before changing startup, field hints, numeric sorting or label layout.

**Architecture:** Diagnose timing at the scene boundary and verify one real paint per step. Keep changes local to existing controls, with typed numeric keys and one cached unwrapped measurement per label. Use real-control boards and measured work counts alongside existing regression suites.

**Tech Stack:** C#, .NET 10 Windows, xUnit v3, Microsoft Testing Platform, DirectWrite, Direct2D, NativeAOT, Git Bash and PowerShell 7.

**Spec:** docs/dforge/specs/2026-12-13-win32ui-december-design.md

**Host:** codex
**Routing policy:** codex-v5
**Execution:** inline — codex gpt-6.2-astra / medium — the highest weighted routing score is 7.
**Parallelism:** sequential — inline execution
**Task check:** none — the task's own tests
**Integration check:** `bash tools/test.sh --project all -c Release`
**CI:** `.github/workflows/ci.yml, .github/workflows/portable-tests.yml, .github/workflows/publish.yml` — platforms: Windows Git Bash, ubuntu-24.04, ubuntu-24.04-arm, macOS — local: `dotnet build "Darkraise Framework.slnx" -c Release -m:2`; `bash tools/test.sh --project win32ui --no-build -c Release --exclude-trait Category=Timing --exclude-trait Category=SystemFontDependent`; `bash tools/test.sh --project core --no-build -c Release --exclude-trait Category=Timing`; `bash tools/test.sh --project editor --no-build -c Release --exclude-trait Category=Timing` — uncovered: macOS
**Worktree setup:** none

**Plan review:** 2026-12-13 — native gpt-6.2-astra / high — executability 17 / coherence 18 / coverage 18 / assumptions 17 (round 2)

## Global Constraints

- **UI/UX depth:** feature — existing fields, sorting, theme startup and card layout. Read `docs/dforge/ui-ux/profile.md`. Implementation requires a passing `ui-proof check`.
- Owner decision “Approve all four but stabilize the benchmark before any other changes”. Tasks 1–2 are a hard prerequisite, including before writing later tests or taking board captures. An unavailable live desktop, unexplained missing paint or failed qualification pauses all downstream tasks.
- Owner decision “Include annotated state boards for the affected controls”. Store captures and raw measurements locally. Never attach user data. Use the isolated worktree on `feat/win32ui-december-scope`. Keep the primary checkout, retained hosted samples and unrelated JPEG fixture untouched.
- Run an interactive command only on a dedicated available Windows desktop. The runner can move the pointer. Coordinate shared build servers with the other programme. Do not run broad cleanup or kill another checkout's processes. Use separate local builds with `--disable-build-servers -m:2` when sharing the machine. No implicit push, merge or CI dispatch.
- Keep public APIs, saved formats, templates, Default and Flat unchanged except the approved fixes. No new dependencies, forced full invalidations, background getters, global size cache or unbounded history. Follow repository code style and warning policy. Run `bash "$DF/scripts/ui-lint" <edited UI paths>` after UI edits, where DF is the installed dforge plugin root.
- File map: the Scenes host observes events, SceneRunner owns validity and SceneRunnerTests drives fake sequences. ThemeManager owns explicit mode, TextBox owns the hint, DataGridColumn owns typed extraction and DataGrid owns the index permutation. Label owns the cache and DWriteTextMeasurer exposes a test-only observation point. The proof report indexes local evidence.
- Commands use Git Bash unless labeled PowerShell. Start at the worktree root. Use the current plugin root for DF. Run tests via the worktree's test host only. For each red step, a build or fixture issue unrelated to its assertion is not a red result. A missing planned internal member is an expected initial compile failure. Keep each step's exact command, output and exit status in the ledger.
- macOS | BSD sed -i requires a suffix argument. Write a temporary file and move it over the original.
- macOS | BSD date has no date -d. Use date -r with epoch input, awk or Node.
- macOS | BSD readlink lacks readlink -f before macOS 12.3. Resolve the directory with cd and pwd -P.

## Contracts

- **B1 — Observation.** The internal `StepFrames` in namespace `Darkraise.Win32UI.Scenes` exposes `void Begin(int index)`, `void Observe(FrameTimings frame)`, `FrameTimings? End()`, `int Count`, `int Index` and `long? FirstNumber`. Task 2 adds `FrameTimings? CompleteRedraw(Func<bool> redraw, bool requireDuringRedraw)` on the same type. Only events between Begin and End belong to a step. Reset on a new step. The host opens before the step clock, closes immediately after synchronous redraw, and keeps settlement separate. Scene diagnostics use `DR_CARDS_TRACE=1` only for failure analysis.
- **B2 — Qualification.** A1 and A2 must both pass. Keep per-attempt JSON, console logs and trace explanation under a new `artifacts/win32ui-december/<candidate>/` directory. Record the candidate SHA, binary SHA256, monitor scale, rendering mode, machine, scene identity, validity test output, and links to three consecutive passing reports in the ledger. No other task may substitute for this evidence. Use the same commands for the final comparison.
- **B3 — UI proof.** After B2, capture baseline controls before any control edit. Store paired images under `artifacts/win32ui-review/boards/{before,after}/`, then compose `startup.png`, `fields.png`, `grid.png`, `cards.png` in the parent. Retain captions, proof IDs, scale and the matching performance results. Task 7 uses the approved profile and every panel in the spec.
- **B4 — Tests.** In Git Bash define `P=tests/Darkraise.Win32UI.Tests/Darkraise.Win32UI.Tests.csproj`. For the named filter F run `dotnet build "$P" -c Release --disable-build-servers -m:2 && dotnet test --project "$P" -c Release --no-build -- --filter "$F"`. The plan's C# blocks are additions or replacements at the named anchors. Assertions use existing xUnit globals. Run Release JIT without a debugger or instrumentation for allocations.
- **B5 — Evidence.** A1–A2 unlock startup A3–A4, placeholders A5–A6, grid A7–A8 and label A9–A10. Each saves its own evidence and runs its named tests. Each control change is reversible independently. Task 7 joins the four board groups for A11. A later benchmark change invalidates B2 and requires a fresh qualification.

## Assumptions (evidence)

- Each step can yield one genuine paint without changing the workload — unverified — Task 1 verifies it. The December runs missed events at indices 44 and 57. `tests/Darkraise.Win32UI.Scenes/WindowSceneHost.cs:51` clears the observation before redraw. `src/Darkraise.Win32UI/Controls/Window.cs:2882` permits skipping an empty region. Neither proves the cause.
- `tests/Darkraise.Win32UI.Scenes/SceneRunner.cs:69` separates mutation, advance and paint. `SceneReport.cs:39` aggregates timing samples. Validate individual samples inside the runner. The JSON header reports physical pixels. The host checks logical dimensions.
- `tests/Darkraise.Win32UI.Scenes/Scenes/SceneData.cs:11` fixes the row count. The allocation evidence is a JIT probe, not a latency claim. `src/Darkraise.Win32UI/Controls/DataGridColumn.cs:48` lets callers replace the key.
- The 2026-12-13 build at 63f93b508 passed 106 focused tests. Debug Win32UI had 16,001 passes, 14 failures and 2 skips in `.dforge/suites/1797103864-594533.log`. Compare like configurations. Confirm LFS assets before interpreting failures and preserve the failure list. Timing, capture and imaging failures remain unresolved.
- The owner's handoff request ends this session at planning. Execution preferences remain for the executing session. The repository runs Windows scenes separately via workflow_dispatch. Linux and macOS cannot establish Win32UI behavior.

## Task index

1. Trace the missing cards frame on the original workload
2. Reject invalid samples and qualify the benchmark
3. Round-trip explicit and saved startup modes
4. Raise standard TextBox placeholder contrast
5. Materialize numeric keys once per grid sort
6. Reuse unwrapped label measurements and prove native work
7. Deliver the annotated boards and final comparisons

---

### Task 1: Trace the missing cards frame on the original workload

**Files:**
- Modify: `tests/Darkraise.Win32UI.Scenes/WindowSceneHost.cs`
- Modify: `tests/Darkraise.Win32UI.Scenes/SceneRunner.cs`
- Test: `tests/Darkraise.Win32UI.Tests/Scenes/SceneRunnerTests.cs`

**Interfaces:**
- Consumes: Original cards workload and B4.
- Produces: B1, a failing-step trace or documented reproduction conditions for Task 2.

**Items:** 4
**UI/UX:** OP-3
**Depends on:** none
**Evaluation:** files=1, spec=0, coupling=2, risk=2; weighted routing score=7

- [ ] **Step 1: Write the failing test**

Add to SceneRunnerTests. This isolates early versus missing, multiple, and out-of-step signals. No HWND in tests.

```csharp
[Fact]
public void ObservationHasOneStepOfHistory()
{
    var span = new StepFrames();
    span.Observe(FakeHost.Frame(1));
    span.Begin(44);
    Assert.Equal(44, span.Index);
    Assert.Null(span.End());
    span.Begin(45);
    var first = FakeHost.Frame(2);
    span.Observe(first);
    Assert.Equal(first, span.End());
    span.Observe(FakeHost.Frame(3));
    Assert.Equal(1, span.Count);
    Assert.Equal(2L, span.FirstNumber);
    span.Begin(46);
    Assert.Equal(0, span.Count);
    span.Observe(FakeHost.Frame(4));
    span.Observe(FakeHost.Frame(5));
    Assert.Equal(2, span.Count);
    Assert.Equal(4L, span.FirstNumber);
    Assert.Null(span.End());
}
```

- [ ] **Step 2: Run test to verify it fails**

B4 with `F='FullyQualifiedName~ObservationHasOneStepOfHistory'`. Expect missing StepFrames. First record the original candidate commit, Windows build, desktop, machine, renderer and scale. Run the default cards workload with the original build on the dedicated desktop and preserve both successes and failures. Use the B2 directory with a distinct original subdirectory. Do not shorten the run.

- [ ] **Step 3: Write the implementation**

Add this internal class after WindowSceneHost. It records only the first sample and the count. Diagnostic mode keeps the original return behavior during this investigation.

```csharp
internal sealed class StepFrames
{
    private bool _active;
    private FrameTimings? _first;
    internal int Index { get; private set; }
    internal int Count { get; private set; }
    internal long? FirstNumber => _first?.FrameNumber;

    internal void Begin(int index)
    {
        Index = index;
        Count = 0;
        _first = null;
        _active = true;
    }

    internal void Observe(FrameTimings frame)
    {
        if (_active && ++Count == 1)
            _first = frame;
    }

    internal FrameTimings? End()
    {
        _active = false;
        return Count == 1 ? _first : null;
    }
}
```

In WindowSceneHost keep _raised, replace the subscription with `window.FrameTimed += Observe;` and replace Paint with these members. Trace only the current step. Collect native context with the debugger outside qualification, avoiding slow logging during the mutation. The partial Native methods can live at file scope here beside StepFrames. Use the existing RECT and LibraryImport style.

```csharp
private readonly StepFrames _frames = new();
private readonly bool _trace = Environment.GetEnvironmentVariable("DR_CARDS_TRACE") == "1";
private int _afterStep;

private void Observe(FrameTimings frame)
{
    _raised = frame;
    _frames.Observe(frame);
}

internal void BeginStep(int index)
{
    _frames.Begin(index);
    _afterStep = 0;
}

internal void AfterStep() => _afterStep = _frames.Count;

public FrameTimings? Paint()
{
    int before = _frames.Count;
    var handle = _window.Handle;
    Native.RECT rect = default;
    bool dirty = _trace && Native.GetUpdateRect(handle, out rect, false);
    _raised = null;
    bool redraw = Native.RedrawWindow(handle, 0, 0, Native.RDW_UPDATENOW);
    _frames.End();
    if (_trace)
    {
        Console.Error.WriteLine(
            $"step={_frames.Index} stepEvents={_afterStep} preRedraw={before} total={_frames.Count} first={_frames.FirstNumber} last={_raised?.FrameNumber} dirty={dirty} rect={rect.Left},{rect.Top},{rect.Right},{rect.Bottom} redraw={redraw} visible={Native.IsWindowVisible(handle)} minimized={Native.IsIconic(handle)}");
    }
    return _raised;
}
```

Add `using System.Runtime.InteropServices;` before the namespace and append this file-scope type. The existing Native type is partial.

```csharp
internal static partial class Native
{
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetUpdateRect(nint hwnd, out RECT rect, [MarshalAs(UnmanagedType.Bool)] bool erase);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool IsWindowVisible(nint hwnd);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool IsIconic(nint hwnd);
}
```

In SceneRunner.RunScene insert `(host as WindowSceneHost)?.BeginStep(-1);` before the settle advance, and `(host as WindowSceneHost)?.BeginStep(index);` directly before beforeStep. Insert `(host as WindowSceneHost)?.AfterStep();` immediately after beforeAdvance for the diagnostic build only. Restrict this run to cards-50. Remove that timing perturbation in Task 2.

- [ ] **Step 4: Run test to verify it passes**

B4 with `F='FullyQualifiedName~SceneRunnerTests|FullyQualifiedName~CardsSceneTests|FullyQualifiedName~ScenesProjectTests'`. Require PASS. Publish the diagnostic candidate once. Use a fresh output folder for every attempt. In Git Bash:

```bash
set -euo pipefail
root="artifacts/win32ui-december/trace-$(date +%Y%m%d-%H%M%S)"
mkdir -p "$root"
dotnet publish tests/Darkraise.Win32UI.Scenes/Darkraise.Win32UI.Scenes.csproj -c Release -r win-x64 --disable-build-servers -m:2 -o "$root/bin"
DR_CARDS_TRACE=1 "$root/bin/win32ui-scenes.exe" --scene cards-50 --machine local --commit "$(git rev-parse HEAD)" --json "$root/run.json" >"$root/run.log" 2>&1
```

The diagnostic tree can be dirty. Retain `git diff` alongside its log. Inspect the failing index, including warm-up, and the previous frame. A single early event with no redraw event supports the early-clear hypothesis. Zero events require examining Window.DecidePaint, damage, visibility and pending updates with a debugger. More than one event is ambiguous. If no fault reproduces, compare clean versus occluded conditions with separate logs, without accepting an occluded run. Do not infer a fix from timings alone. Preserve any environmental precondition as a reproducible control experiment. If no explanation is established, stop before Task 2 and report the unresolved cause. Never change the workload to produce a pass.

- [ ] **Step 5: Commit**

```bash
git add -- tests/Darkraise.Win32UI.Scenes/{WindowSceneHost,SceneRunner}.cs tests/Darkraise.Win32UI.Tests/Scenes/SceneRunnerTests.cs
git commit -m "test(scenes): trace frame delivery across a cards step"
```

### Task 2: Reject invalid samples and qualify the benchmark

**Files:**
- Modify: `tests/Darkraise.Win32UI.Scenes/WindowSceneHost.cs`
- Modify: `tests/Darkraise.Win32UI.Scenes/SceneRunner.cs`
- Test: `tests/Darkraise.Win32UI.Tests/Scenes/SceneRunnerTests.cs`

**Interfaces:**
- Consumes: B1 and the trace verdict.
- Produces: B2 plus the unchanged control baseline for B3.

**Items:** 4
**UI/UX:** OP-3
**Depends on:** Task 1
**Evaluation:** files=1, spec=0, coupling=2, risk=2; weighted routing score=7

- [ ] **Step 1: Extend the test `tests/Darkraise.Win32UI.Tests/Scenes/SceneRunnerTests.cs::FailedScene_IsNamed_HasNoFigures_AndTheNextStillReports`**

Add these theory cases and corresponding switch arms. The fake numbers include settlement at index 0. Avoid breaking the next scene's sequence.

```csharp
[InlineData("warm-repeat", "frame 0")]
[InlineData("warm-missing", "frame 0")]
[InlineData("repeat", "frame 1")]
[InlineData("double", "frame 1")]
```

```csharp
case "warm-repeat":
    host.Script = i => FakeHost.Frame(i == 1 ? 1 : i + 1);
    break;
case "warm-missing":
    host.Script = i => i == 1 ? null : FakeHost.Frame(i + 1);
    break;
case "repeat":
    host.Script = i => FakeHost.Frame(i == FirstMeasured ? i : i + 1);
    break;
case "double":
    host.Script = i =>
    {
        var frames = new StepFrames();
        frames.Begin(i);
        frames.Observe(FakeHost.Frame(i + 1));
        if (i == FirstMeasured)
            frames.Observe(FakeHost.Frame(i + 2));
        return frames.End();
    };
    break;
```

In the same test class, test the real StepFrames operation called by WindowSceneHost.Paint. These inputs capture the distinction between pre-redraw, synchronous redraw, both, neither, failed native calls and an external-only policy. Pin the observed diagnostic sequence to its corresponding row, recording the failing index in the ledger.

```csharp
[Theory]
[InlineData(true, false, true, false, true)]
[InlineData(false, true, true, false, true)]
[InlineData(true, true, true, false, false)]
[InlineData(false, false, true, false, false)]
[InlineData(false, true, false, false, false)]
[InlineData(true, false, true, true, false)]
[InlineData(false, true, true, true, true)]
public void RealRedrawBoundary(bool early, bool during, bool success, bool strict, bool valid)
{
    var frames = new StepFrames();
    frames.Begin(44);
    if (early)
        frames.Observe(FakeHost.Frame(45));
    int calls = 0;
    var result = frames.CompleteRedraw(() =>
    {
        calls++;
        if (during)
            frames.Observe(FakeHost.Frame(early ? 46 : 45));
        return success;
    }, strict);
    Assert.Equal(1, calls);
    Assert.Equal(valid, result.HasValue);
    if (valid)
        Assert.Equal(45L, result!.Value.FrameNumber);
    int count = frames.Count;
    frames.Observe(FakeHost.Frame(99));
    Assert.Equal(count, frames.Count);
}
```

- [ ] **Step 2: Run test to verify it fails**

B4 with `F='FullyQualifiedName~SceneRunnerTests'`. Expect missing CompleteRedraw. To isolate the runner failure before adding this theory, run the extended faulty-scene cases alone first. The warm-repeat case currently passes through to measurement without rejecting the repeated warm-up number, so the assertion requiring failure at frame 0 fails.

- [ ] **Step 3: Write the implementation**

Apply the early-event correction only if the trace demonstrates it. When the cause is exclusively external, document the demonstrated desktop condition and keep the original redraw-only expectation. A zero-event internal failure requires a trace-specific amendment and failing reproduction before proceeding. This plan never treats a paint-free step as valid.

In SceneRunner replace the block from `if (host.Paint() is not` through the measured Fault test, leaving frames.Add and actions.Add inside the measured block. Check continuity at warm-up too, retaining the existing measured Fault checks. Remove the AfterStep call for clean qualification. Preserve the event count check irrespective of trace mode.

```csharp
if (host.Paint() is not { } timings)
    return Failure(scene, $"frame {index} raised no FrameTimings or multiple events");
if (previous is { } prior && timings.FrameNumber != prior + 1)
    return Failure(scene, $"frame {index} has FrameNumber {timings.FrameNumber} after {prior}");
if (index >= options.Warmup)
{
    if (Fault(timings, previous) is { } fault)
        return Failure(scene, $"frame {index} {fault}");
```

Add to StepFrames in WindowSceneHost.cs. End remains the only place accepting a unique observed frame. On native failure or an exception, close the scope. A strict redraw requires the sole event during redraw.

```csharp
internal FrameTimings? CompleteRedraw(Func<bool> redraw, bool requireDuringRedraw)
{
    int before = Count;
    bool success;
    FrameTimings? sample;
    try { success = redraw(); }
    finally { sample = End(); }
    return success && (!requireDuringRedraw || before == 0) ? sample : null;
}
```

In WindowSceneHost delete _raised, _afterStep, Observe, AfterStep and the diagnostic Paint implementation. Subscribe with `window.FrameTimed += _frames.Observe;` and cache the redraw delegate in the constructor via `_redraw = Redraw;`. Do not allocate a capturing delegate on every frame. Delete _trace. Leave only these new host members and the Task 1 _frames field. Drop trace-only native declarations and imports. Preserve the exact Task 1 binary and trace. If the evidence establishes solely external loss, change RequireDuringRedraw to true and document the prerequisite in the qualification record. Otherwise use false only after the early-event diagnosis. Retain the BeginStep calls in SceneRunner.

```csharp
private readonly Func<bool> _redraw;
private const bool RequireDuringRedraw = false;

internal void BeginStep(int index) => _frames.Begin(index);

private bool Redraw() => Native.RedrawWindow(_window.Handle, 0, 0, Native.RDW_UPDATENOW);

public FrameTimings? Paint() => _frames.CompleteRedraw(_redraw, RequireDuringRedraw);
```

- [ ] **Step 4: Run test to verify it passes**

Run B4 with `F='FullyQualifiedName~SceneRunnerTests|FullyQualifiedName~ScenesProjectTests|FullyQualifiedName~CardsSceneTests|FullyQualifiedName~SceneReportTests|FullyQualifiedName~ScenesProcessTests'`. Expect all to pass with the next scene still reporting after any failure. Compare a live trace with the reproducing case. Require one actual event per step. Any unaccounted event stops qualification.

- [ ] **Step 5: Commit the candidate before qualifying it**

```bash
git add -- tests/Darkraise.Win32UI.Scenes/{WindowSceneHost,SceneRunner}.cs tests/Darkraise.Win32UI.Tests/Scenes/SceneRunnerTests.cs
git commit -m "fix(scenes): enforce one genuine timing per cards step"
```

- [ ] **Step 6: Require three consecutive complete reports**

PowerShell 7 from the worktree. Run only with an available interactive desktop. A new attempt directory prevents overwrites. The built-in host checks logical size. Confirm the actual monitor, machine, visible state and stable scale. Keep the raw reports. Never continue a failed series.

```powershell
$ErrorActionPreference = 'Stop'
$sha = git rev-parse HEAD
$out = Join-Path $PWD "artifacts/win32ui-december/$sha/$([guid]::NewGuid())"
[void][IO.Directory]::CreateDirectory($out)
dotnet publish tests/Darkraise.Win32UI.Scenes/Darkraise.Win32UI.Scenes.csproj -c Release -r win-x64 --disable-build-servers -m:2 -o "$out/bin"
if ($LASTEXITCODE) { throw 'Publish failed' }
$exe = "$out/bin/win32ui-scenes.exe"
$hash = (Get-FileHash $exe).Hash
$hash | Set-Content "$out/sha256.txt"
$env:DR_CARDS_TRACE = '0'
$env:DARKRAISE_SCENES_HEADER_ONLY = '0'
$machine = [Environment]::MachineName
$signature = $null
foreach ($n in 1..3) {
    if ((Get-FileHash $exe).Hash -ne $hash) { throw 'Binary changed' }
    & $exe --scene cards-50 --machine $machine --commit $sha --json "$out/$n.json" *> "$out/$n.log"
    if ($LASTEXITCODE) { throw "Attempt $n failed. Preserve $out." }
    $doc = Get-Content -Raw "$out/$n.json" | ConvertFrom-Json
    $s = $doc.scenes[0]
    $key = "$($doc.clientWidth),$($doc.clientHeight),$($doc.scale),$($doc.softwareRender)"
    if ($n -eq 1) { $signature = $key }
    if ($doc.schema -ne 1 -or $doc.build -ne 'nativeaot' -or $doc.commit -ne $sha -or
        $doc.machine -ne $machine -or $key -ne $signature -or $doc.scenes.Count -ne 1 -or
        $s.id -ne 'cards-50' -or $s.failed -ne $false -or $s.controls -ne 1852 -or
        $s.frames -ne 200 -or $s.warmup -ne 30 -or $s.paint.median -le 0 -or
        $s.present.median -le 0 -or !$s.action -or !$s.layout -or !$s.frame) {
        throw "Invalid attempt $n in $out"
    }
    $s | Select-Object id,frames,warmup,action,layout,paint,frame
}
Write-Output "Qualified $sha in $out"
```

Verify A1 and A2 in the ledger before capturing B3 baseline. Retain original vs corrected evidence and record separate p10, median and p90, never add action to frame. **Stop here if either check fails.** Afterwards capture all before panels via B3 using the capture and walkthrough instructions in the profile and Task 7, from the unchanged controls at this exact qualified SHA.

### Task 3: Round-trip explicit and saved startup modes

**Files:**
- Modify: `src/Darkraise.Win32UI/Theming/ThemeManager.cs`
- Test: `tests/Darkraise.Win32UI.Tests/ThemePersistenceTests.cs`
- Test: `tests/Darkraise.Win32UI.Tests/ThemeBootstrapTests.cs`

**Interfaces:**
- Consumes: B2 success and B3 before images, B4.
- Produces: A3 and A4 startup evidence for B3.

**Items:** 1
**UI/UX:** UI-1, UX-1
**Depends on:** Task 2
**Evaluation:** files=1, spec=0, coupling=1, risk=2; weighted routing score=6

- [ ] **Step 1: Write the failing test**

First block in ThemePersistenceTests. The prior explicit or System choice currently leaks into CaptureState. Second block in ThemeBootstrapTests uses its private test directory. Require saved System even if Windows currently resolves to the configured theme.

```csharp
[Theory]
[InlineData(ThemeMode.Dark, AppTheme.Light, ThemeMode.Light)]
[InlineData(ThemeMode.Light, AppTheme.Dark, ThemeMode.Dark)]
[InlineData(ThemeMode.System, AppTheme.Light, ThemeMode.Light)]
[InlineData(ThemeMode.System, AppTheme.Dark, ThemeMode.Dark)]
public void ExplicitInitializationReplacesPriorChoice(ThemeMode prior, AppTheme theme, ThemeMode expected)
{
    try
    {
        ThemeManager.Apply(new ThemeState { Mode = prior }, notify: false);
        ThemeManager.Initialize(theme, preset: ThemePreset.Flat);
        var state = ThemeManager.CaptureState();
        Assert.Equal(expected, state.Mode);
        ThemeManager.Initialize();
        Assert.Equal(ThemeMode.Dark, ThemeManager.Mode);
        ThemeManager.Apply(state, notify: false);
        Assert.Equal((theme, expected, ThemePreset.Flat),
            (ThemeManager.Theme, ThemeManager.Mode, ThemeManager.Preset));
    }
    finally { ThemeManager.Initialize(); }
}
```

```csharp
[Fact]
public void BothBootstrapsStaySilentAndSavedSystemWins()
{
    var config = new ApplicationConfiguration { Theme = AppTheme.Light };
    var options = new SettingsOptions
    {
        FilePath = Path.Combine(_dir, "startup.json"),
        TypeInfoResolver = ThemeStateJsonContext.Default,
    };
    var store = new SettingsStore(options);
    var section = store.Section<ThemeState>("theme");
    int events = 0;
    void Count() => events++;
    ThemeManager.TokensChanged += Count;
    try
    {
        ThemeBootstrap.InitializeFromConfiguration(config);
        Assert.Equal(ThemeMode.Light, ThemeManager.CaptureState().Mode);
        ThemeManager.Initialize();
        ThemeBootstrap.ApplyStartupTheme(store, section, config);
        Assert.Equal(ThemeMode.Light, ThemeManager.CaptureState().Mode);
        section.Settings.Mode = ThemeMode.System;
        section.Save();
        var reopened = new SettingsStore(options);
        ThemeBootstrap.ApplyStartupTheme(reopened, reopened.Section<ThemeState>("theme"), config);
        Assert.Equal(ThemeMode.System, ThemeManager.CaptureState().Mode);
        Assert.Equal(0, events);
    }
    finally { ThemeManager.TokensChanged -= Count; }
}
```

- [ ] **Step 2: Run test to verify it fails**

B4 with `F='FullyQualifiedName~ThemePersistenceTests|FullyQualifiedName~ThemeBootstrapTests'`. Expect Light captured as Dark and stale System on reinitialization.

- [ ] **Step 3: Write the implementation**

Insert immediately after `Theme = theme;` in Initialize only. Match SetTheme without calling its notifying setter. Keep the single RebuildTokens and existing Apply and CaptureState semantics.

```csharp
Mode = theme == AppTheme.Dark ? ThemeMode.Dark : ThemeMode.Light;
```

- [ ] **Step 4: Run test to verify it passes**

B4 with `F='FullyQualifiedName~ThemePersistenceTests|FullyQualifiedName~ThemeBootstrapTests|FullyQualifiedName~ThemeManagerTests|FullyQualifiedName~WindowThemeAxisTests|FullyQualifiedName~PresetTests'`. Check new cases are discovered and the existing tests pass. Save mode pairs, silent event count and the corresponding startup images for B3.

- [ ] **Step 5: Commit**

```bash
git add -- src/Darkraise.Win32UI/Theming/ThemeManager.cs tests/Darkraise.Win32UI.Tests/{ThemeBootstrapTests,ThemePersistenceTests}.cs
git commit -m "fix(win32ui): capture explicitly initialized theme mode"
```

### Task 4: Raise standard TextBox placeholder contrast

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/TextBox.cs`
- Modify: `docs/win32ui/design-system.md`
- Test: `tests/Darkraise.Win32UI.Tests/ContrastFloorTests.cs`

**Interfaces:**
- Consumes: B2, B3 baseline, B4 and deterministic initialization.
- Produces: A5 and A6 paint evidence and 48 measured pairs for B3.

**Items:** 3
**UI/UX:** UI-2, UX-2
**Depends on:** Task 2, Task 3
**Evaluation:** files=1, spec=0, coupling=1, risk=1; weighted routing score=4

- [ ] **Step 1: Write the failing test**

Insert in ContrastFloorTests using its existing AllPalettes and AssertContrastAtLeast. The Flat preset is distinct from a TextBox with its own Flat chrome disabled by a wrapper.

```csharp
[Theory]
[MemberData(nameof(AllPalettes))]
public void StandardHintPaintAndFocusRules(SurfacePalette palette)
{
    try
    {
        foreach (var mode in new[] { AppTheme.Dark, AppTheme.Light })
        foreach (var preset in new[] { ThemePreset.Default, ThemePreset.Flat })
        {
            ThemeManager.Initialize(mode, surface: palette, preset: preset);
            using var field = new Controls.TextBox { Placeholder = "Hint", Width = 260, Height = 36 };
            var ctx = new RecordingDrawingContext();
            field.OnPaintContent(ctx, new Layout.Rectangle(0, 0, 250, 32));
            var hint = Assert.Single(ctx.Texts, text => text.Text == "Hint");
            Color fill = field.CurrentBoxStyle.Background ?? throw new InvalidOperationException("Missing fill");
            AssertContrastAtLeast(hint.Color, fill, 4.5, $"{preset}/{mode}/{palette}");
            Assert.Equal(ThemeManager.Current.ForegroundMuted, hint.Color);
            foreach (var state in new[] { (Enabled: false, Flat: false, Inline: false),
                (Enabled: true, Flat: true, Inline: false), (Enabled: true, Flat: false, Inline: true) })
            {
                using var exempt = new Controls.TextBox
                {
                    Placeholder = "Hint", Width = 260, Height = 36,
                    Enabled = state.Enabled, Flat = state.Flat, InlineHost = state.Inline,
                };
                var other = new RecordingDrawingContext();
                exempt.OnPaintContent(other, new Layout.Rectangle(0, 0, 250, 32));
                Assert.Equal(ThemeManager.Current.ForegroundSubtle,
                    Assert.Single(other.Texts, t => t.Text == "Hint").Color);
            }
            field.OnGotFocus();
            Assert.False(field.PlaceholderVisible);
            field.PlaceholderWhileFocused = true;
            Assert.True(field.PlaceholderVisible);
            field.Text = "value";
            Assert.False(field.PlaceholderVisible);
            field.Text = "";
            Assert.True(field.PlaceholderVisible);
            field.PlaceholderWhileFocused = false;
            Assert.False(field.PlaceholderVisible);
            field.OnLostFocus();
            Assert.True(field.PlaceholderVisible);
        }
    }
    finally { ThemeManager.Initialize(); }
}
```

- [ ] **Step 2: Run test to verify it fails**

B4 with `F='FullyQualifiedName~StandardHintPaintAndFocusRules'`. The field currently supplies ForegroundSubtle below 4.5. Verify failure at the painted foreground check.

- [ ] **Step 3: Write the implementation**

In TextBox.OnPaintContent replace the color argument immediately after Placeholder with `Enabled && !Flat && !InlineHost ? Tokens.ForegroundMuted : Tokens.ForegroundSubtle,`. A Flat preset with standard chrome still gets the readable hint. Wrapper-owned Flat and inline hosts retain their own background policy. Leave visibility, validation, disabled treatment and entered text alone. In design-system.md section 3 move standard TextBox placeholders into the ForegroundMuted description and remove them from the ForegroundSubtle row. In the accessibility paragraph of section 10 replace the blanket placeholder exemption and obsolete claim of no automated checks with:

> Standard TextBox placeholders use ForegroundMuted on SurfaceSunken. ContrastFloorTests checks the rendered hint against the field fill at 4.5:1 across every built-in surface palette in both modes and presets. ForegroundSubtle remains available for decorative marks and disabled hints. Check custom surfaces and wrapper-owned fills separately.

- [ ] **Step 4: Run test to verify it passes**

B4 with `F='FullyQualifiedName~ContrastFloorTests|FullyQualifiedName~TextBox|FullyQualifiedName~FocusRingContrastTests'`. Verify all 12 palette cases, four combinations each. Record palette, mode, preset, actual foreground, fill and unrounded ratio with ColorHelper.GetLuminance and GetContrastRatio for the B3 table. Check retained focus, inline field backgrounds, selected text, error and read-only states on the board. Do not infer custom palette compliance.

- [ ] **Step 5: Commit**

```bash
git add -- src/Darkraise.Win32UI/Controls/TextBox.cs tests/Darkraise.Win32UI.Tests/ContrastFloorTests.cs docs/win32ui/design-system.md
git commit -m "fix(win32ui): use readable standard field placeholders"
```

### Task 5: Materialize numeric keys once per grid sort

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/DataGridColumn.cs`
- Modify: `src/Darkraise.Win32UI/Controls/DataGrid.cs`
- Test: `tests/Darkraise.Win32UI.Tests/DataGridSortByTests.cs`

**Interfaces:**
- Consumes: B2, B3, B4 and existing SceneData.Rows.
- Produces: A7 and A8 reports for B3 and the numeric portion of R73/P7 only.

**Items:** 2
**UI/UX:** UX-3, OP-2
**Depends on:** Task 2, Task 4
**Evaluation:** files=1, spec=0, coupling=2, risk=2; weighted routing score=7

- [ ] **Step 1: Write the failing test**

Add these members to DataGridSortByTests with `using Darkraise.Win32UI.Scenes;`. Measure only the synchronous call. Alternate Name first and warm Price once, then measure four Price calls. The reference grid replaces its numeric getter to force the original object comparator.

```csharp
[Fact]
public void WarmPriceBudget()
{
    var rows = SceneData.Rows();
    using var grid = new DataGrid();
    int reads = 0;
    grid.Columns.Add(DataGridColumn.Number<GridRow>("Price", r => { reads++; return r.Price; }, (_, _) => { }));
    grid.Columns.Add(DataGridColumn.Text<GridRow>("Name", r => r.Name, (_, _) => { }));
    grid.ItemsSource = rows;
    Assert.Equal(100_000, rows.Count);
    var measurements = new (int Reads, long Bytes)[4];
    for (int trial = -1; trial < measurements.Length; trial++)
    {
        grid.SortBy(1, SortDirection.Ascending);
        reads = 0;
        long start = GC.GetAllocatedBytesForCurrentThread();
        grid.SortBy(0, SortDirection.Ascending);
        long bytes = GC.GetAllocatedBytesForCurrentThread() - start;
        if (trial < 0)
            continue;
        Console.WriteLine($"trial={trial} reads={reads} allocated={bytes}");
        measurements[trial] = (reads, bytes);
        var seen = new bool[rows.Count];
        double prior = double.NegativeInfinity;
        for (int i = 0; i < rows.Count; i++)
        {
            int source = grid.SourceIndexForTest(i);
            Assert.False(seen[source]);
            seen[source] = true;
            Assert.True(rows[source].Price >= prior);
            prior = rows[source].Price;
        }
    }
    Assert.All(measurements, result =>
    {
        Assert.Equal(rows.Count, result.Reads);
        Assert.True(result.Bytes < 2_097_152, $"{result.Bytes} bytes");
    });
}

[Fact]
public void ReportColumnTimes()
{
    var scene = GridSortScene.Build();
    using var grid = (DataGrid)scene.Root;
    for (int i = 0; i < 12; i++)
        scene.Step(i);
    for (int column = 0; column < 6; column++)
    {
        var times = new double[20];
        for (int trial = 0; trial < times.Length; trial++)
        {
            int index = trial * 6 + column;
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            scene.Step(index);
            times[trial] = System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        }
        Array.Sort(times);
        Console.WriteLine($"{grid.Columns[column].Header} medianMs={(times[9] + times[10]) / 2} p90Ms={times[17]}");
    }
}

private sealed class PriceRow(double number)
{
    public double Price { get; set; } = number;
}

[Fact]
public void NumberOrderMatchesObjectPathIncludingMissingValues()
{
    var first = new PriceRow(4);
    object[] rows = [first, null!, new PriceRow(double.NaN), new PriceRow(4),
        "other", new PriceRow(double.NegativeInfinity), new PriceRow(double.PositiveInfinity)];
    using var grid = new DataGrid();
    using var reference = new DataGrid();
    static DataGridColumn Column() => DataGridColumn.Number<PriceRow>("Price", r => r.Price, (_, _) => { });
    grid.Columns.Add(Column());
    var slow = Column();
    slow.SortKey = o => o is PriceRow p ? p.Price : null;
    reference.Columns.Add(slow);
    grid.ItemsSource = reference.ItemsSource = rows;
    grid.SelectedIndex = reference.SelectedIndex = 0;
    int changes = 0;
    grid.SortChanged += (_, _) => changes++;
    foreach (var direction in new SortDirection?[] { SortDirection.Ascending, SortDirection.Descending, null, SortDirection.Ascending })
    {
        grid.SortBy(0, direction);
        reference.SortBy(0, direction);
        Assert.Equal(reference.FocusedCellForTest, grid.FocusedCellForTest);
        Assert.Equal(0, grid.SelectedIndex);
        Assert.Equal(direction, grid.Columns[0].SortDirection);
        for (int i = 0; i < rows.Length; i++)
            Assert.Equal(reference.SourceIndexForTest(i), grid.SourceIndexForTest(i));
        first.Price = -100;
    }
    Assert.Equal(4, changes);
    grid.ItemsSource = new[] { new PriceRow(10), new PriceRow(2) };
    grid.Columns[0].SortKey = o => -((PriceRow)o).Price;
    grid.SortBy(0, SortDirection.Ascending);
    Assert.Equal(0, grid.SourceIndexForTest(0));
    grid.Columns[0].SortKey = null;
    grid.SortBy(0, SortDirection.Ascending);
    Assert.Equal(0, grid.SourceIndexForTest(0));
}

[Fact]
public void GetterFailurePreservesOrderAndCancelsEdit()
{
    int reads = 0;
    var failure = new ApplicationException("price");
    using var grid = new DataGrid { Width = 400, Height = 300 };
    grid.Columns.Add(DataGridColumn.Text<Row>("Name", r => r.Name, (_, _) => { }));
    grid.Columns.Add(DataGridColumn.Number<Row>("Price", _ => { reads++; throw failure; }, (_, _) => { }));
    grid.ItemsSource = new[] { new Row("one", "") };
    int events = 0;
    grid.SortChanged += (_, _) => events++;
    grid.SortBy(1, SortDirection.Ascending);
    Assert.Equal(0, reads);
    Assert.Equal(1, events);
    grid.ItemsSource = Rows();
    grid.SortBy(0, SortDirection.Descending);
    grid.BeginEditForTest(0, 0);
    Assert.True(grid.IsEditingForTest);
    int[] before = Enumerable.Range(0, 4).Select(grid.SourceIndexForTest).ToArray();
    var ex = Assert.Throws<InvalidOperationException>(() => grid.SortBy(1, SortDirection.Ascending));
    Assert.Same(failure, ex.InnerException);
    Assert.Equal(before, Enumerable.Range(0, 4).Select(grid.SourceIndexForTest).ToArray());
    Assert.False(grid.IsEditingForTest);
    Assert.Null(grid.Columns[0].SortDirection);
    Assert.Equal(SortDirection.Ascending, grid.Columns[1].SortDirection);
    Assert.Equal(2, events);
    grid.SortsItems = false;
    grid.SortBy(1, SortDirection.Descending);
    Assert.Equal(3, events);
}
```

- [ ] **Step 2: Run test to verify it fails**

B4 with `F='FullyQualifiedName~DataGridSortByTests'`. Expect millions of reads in WarmPriceBudget. The behavioral controls must already pass. After adding only the tests and before editing the sorter, run the following from Git Bash with phase=before. Repeat with phase=after on the candidate. Use the same host and build. If the test host captures stdout, use the detailed test log to confirm six column summaries and four warm measurements. Archive all four original measurements before asserting the budgets. The original budget failure is expected, whereas ReportColumnTimes must succeed.

```bash
phase=before
dest="artifacts/win32ui-december/grid-$phase-$(date +%Y%m%d-%H%M%S)"
mkdir -p "$dest"
dotnet test --project "$P" -c Release --no-build -- --filter 'FullyQualifiedName~ReportColumnTimes|FullyQualifiedName~WarmPriceBudget' --output Detailed > "$dest/sort.log" 2>&1
```
 Check the original order, actual edit start and exception shape before changing sorting.

- [ ] **Step 3: Write the implementation**

DataGridColumn keeps the public writable SortKey. Add the following adjacent to it. In Number<T> only, replace `where T : class => new()` with `where T : class { var column = new DataGridColumn`, preserving the entire existing initializer through its closing semicolon. Append the second block to close the method. Compare delegates by identity so a replaced or cleared key always uses the public path.

```csharp
private Func<object, object?>? _factoryKey;
private Func<object?, double?>? _numberReader;
internal Func<object?, double?>? NumberReader =>
    ReferenceEquals(SortKey, _factoryKey) ? _numberReader : null;
```

```csharp
    column._factoryKey = column.SortKey;
    column._numberReader = o => o is T row ? get(row) : null;
    return column;
}
```

In DataGrid.ApplySort insert after filling indices and before capturing getter. Keep all earlier guards. Nullable double values are unboxed, the two arrays and optional mask live only through this sort. Preserve Array.Sort comparison semantics for NaN, nulls and ties. Force the original path for public key replacements, text and dates. The original comparer maps an IndexOutOfRangeException to ArgumentException. Preserve that distinction as well.

```csharp
if (count > 1 && column.NumberReader is { } read)
{
    var keys = new double[count];
    bool[]? missing = null;
    try
    {
        for (int i = 0; i < count; i++)
        {
            if (read(_itemsSource[i]) is double key)
                keys[i] = key;
            else
                (missing ??= new bool[count])[i] = true;
        }
    }
    catch (IndexOutOfRangeException)
    {
        throw new ArgumentException("The sort key accessed an invalid index.");
    }
    catch (Exception error)
    {
        throw new InvalidOperationException("Failed to compare two elements in the array.", error);
    }
    Array.Sort(indices, (a, b) =>
    {
        int result = missing is not null && (missing[a] || missing[b])
            ? missing[b].CompareTo(missing[a])
            : keys[a].CompareTo(keys[b]);
        return direction == SortDirection.Descending ? -result : result;
    });
    _sortedIndices = indices;
    return;
}
```

- [ ] **Step 4: Run test to verify it passes**

Run B4 with `F='FullyQualifiedName~DataGrid'`. Capture per-trial bytes and reads in test output after the counter window. For timings separately repeat the six columns of GridSortScene with Stopwatch.GetTimestamp around each SortBy, group by column and save median and p90. Keep timing observations outside the allocation window. Compare with the baseline and unchanged mixed workload. Save arrow, edit and selected-row evidence. Leave the other R73 responsibilities open.

- [ ] **Step 5: Commit**

```bash
git add -- src/Darkraise.Win32UI/Controls/{DataGridColumn,DataGrid}.cs tests/Darkraise.Win32UI.Tests/DataGridSortByTests.cs
git commit -m "perf(win32ui): extract built-in numeric sort keys once"
```

### Task 6: Reuse unwrapped label measurements and prove native work

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/Label.cs`
- Modify: `src/Darkraise.Win32UI/Graphics/Direct2D/DWriteTextMeasurer.cs`
- Test: `tests/Darkraise.Win32UI.Tests/Scenes/CardsSceneTests.cs`
- Test: `tests/Darkraise.Win32UI.Tests/LabelRelayoutTests.cs`

**Interfaces:**
- Consumes: Qualified B2 baseline, B3 reference captures and B4.
- Produces: A9 geometry and A10 per-identity native evidence.

**Items:** 4
**UI/UX:** UX-4, OP-3
**Depends on:** Task 2, Task 5
**Evaluation:** files=2, spec=0, coupling=1, risk=2; weighted routing score=7

- [ ] **Step 1: Write the failing test**

In CardsSceneTests add `using Darkraise.Win32UI.Graphics.Direct2D;` and `using Darkraise.Win32UI.Layout;`. Observe only successful native layouts in the scope of a label. Attach before building the scene. Always detach before constructing reference controls. Use the existing Walk helper. Force the edit to exercise the setter and panel remeasure, counting both.

```csharp
[Fact]
public void EditedCardReusesOtherLabelLayouts()
{
    var offer = new Size(960, int.MaxValue);
    var hits = new Dictionary<Label, int>();
    Label.NativeLayoutObserved = l => hits[l] = hits.GetValueOrDefault(l) + 1;
    try
    {
        var scene = CardsScene.Build();
        using var root = (ScrollViewer)scene.Root;
        var panel = Assert.IsType<WrapPanel>(Assert.Single(root.Children));
        var labels = Walk(panel).OfType<Label>().ToArray();
        Assert.Equal(900, labels.Length);
        var target = Assert.Single(labels, l => l.Text == "Value 25.1");
        var size = panel.Measure(offer);
        Assert.All(labels, label => Assert.True(hits.GetValueOrDefault(label) > 0));
        hits.Clear();
        Assert.Equal(size, panel.Measure(offer));
        Assert.All(labels, label => Assert.False(hits.ContainsKey(label)));
        hits.Clear();
        scene.Step(0);
        var edited = panel.Measure(offer);
        Assert.True(hits.GetValueOrDefault(target) > 0);
        Assert.All(labels.Where(l => l != target), l => Assert.False(hits.ContainsKey(l)));
        Label.NativeLayoutObserved = null;
        var bounds = new Rectangle(0, 0, edited.Width, edited.Height);
        panel.ArrangeOverride(bounds);
        var candidateBounds = Walk(panel).Select(c => c.Bounds).ToArray();
        Label.BypassMeasureCache = true;
        var reference = CardsScene.Build();
        using var other = (ScrollViewer)reference.Root;
        reference.Step(0);
        var fresh = Assert.IsType<WrapPanel>(Assert.Single(other.Children));
        Assert.Equal(fresh.Measure(offer), edited);
        fresh.ArrangeOverride(bounds);
        Assert.Equal(Walk(fresh).Select(c => c.Bounds).ToArray(), candidateBounds);
    }
    finally { Label.NativeLayoutObserved = null; Label.BypassMeasureCache = false; }
}

[Fact]
public void CachedMetricsTrackActualInputs()
{
    using var label = new Label { Text = "iiii WWWW", MaxWidth = 180 };
    foreach (var wrap in new[] { false, true, false })
    foreach (var mono in new[] { false, true })
    foreach (int weight in new[] { 400, 700 })
    foreach (int width in new[] { 50, 300 })
    {
        label.Wrap = wrap;
        label.Mono = mono;
        label.FontWeight = weight;
        using var fresh = new Label
        {
            Text = label.Text, Wrap = wrap, Mono = mono, FontWeight = weight, MaxWidth = 180,
        };
        var offer = new Size(width, 400);
        var actual = label.Measure(offer);
        Label.BypassMeasureCache = true;
        try { Assert.Equal(fresh.Measure(offer), actual); }
        finally { Label.BypassMeasureCache = false; }
    }
}
```

Add these members to LabelRelayoutTests. Restore the bypass before each actual layout and after each reference pass. Force a scrollbar in a visual-only viewer, without creating a window.

```csharp
[Fact]
public void WidthAndMetricsMoveTheNextSibling()
{
    using var left = new Label { Text = "i" };
    using var right = new Label { Text = "end" };
    var stack = new StackLayout(Orientation.Horizontal, 4);
    var bounds = new Rectangle(0, 0, 600, 60);
    stack.Arrange([left, right], bounds, default);
    int original = right.X;
    left.Text = "Wider WWWWWW";
    stack.Arrange([left, right], bounds, default);
    Assert.True(right.X > original);
    Assert.Equal(left.X + left.Width + 4, right.X);
    left.FontWeight = 700;
    left.Mono = true;
    stack.Arrange([left, right], bounds, default);
    var actual = (left.Bounds, right.Bounds);
    Label.BypassMeasureCache = true;
    try
    {
        using var a = new Label { Text = left.Text, Mono = true, FontWeight = 700 };
        using var b = new Label { Text = "end" };
        stack.Arrange([a, b], bounds, default);
        Assert.Equal((a.Bounds, b.Bounds), actual);
    }
    finally { Label.BypassMeasureCache = false; }
}

[Fact]
public void WrappedResizeGainsAndLosesVerticalScroll()
{
    using var viewer = new ScrollViewer { IsVisualNode = true, Width = 160, Height = 80 };
    var value = new Label { Text = "short", Wrap = true };
    viewer.Add(value);
    viewer.PerformLayout();
    Assert.Equal(0, viewer.MaxScrollY);
    value.Text = string.Concat(Enumerable.Repeat("long words ", 80));
    viewer.PerformLayout();
    Assert.True(viewer.MaxScrollY > 0);
    var actual = (viewer.MaxScrollY, value.Bounds);
    Label.BypassMeasureCache = true;
    try
    {
        using var reference = new ScrollViewer { IsVisualNode = true, Width = 160, Height = 80 };
        var copy = new Label { Text = value.Text, Wrap = true };
        reference.Add(copy);
        reference.PerformLayout();
        Assert.Equal((reference.MaxScrollY, copy.Bounds), actual);
    }
    finally { Label.BypassMeasureCache = false; }
    value.Text = "short";
    viewer.PerformLayout();
    Assert.Equal(0, viewer.MaxScrollY);
}
```

- [ ] **Step 2: Run test to verify it fails**

B4 with `F='FullyQualifiedName~CardsSceneTests'`. Expect the observer to be missing. Add just the instrumentation below and wrap the existing uncached call through MeasureNative. Run again before caching. Confirm all 900 cold identities appear and unchanged work fails. If any cold identity is absent, investigate that first.

- [ ] **Step 3: Write the implementation**

In DWriteTextMeasurer add this member and invoke it inside the existing try after successful layout.GetMetrics in MeasureText and before returning the result. Do not retain a COM object. The callback is thread-local and null on ordinary paths.

```csharp
[ThreadStatic]
internal static Action? LayoutCreatedForTest;
```

```csharp
LayoutCreatedForTest?.Invoke();
```

In Label import `Darkraise.Win32UI.Graphics.Direct2D`. Add these members. Only the test path installs the observer and restores the previous one. The cache stores raw intrinsic measurements. Recompute insets, explicit dimensions, wrapping and constraints on every call. The existing _naturalSize continues to represent the last MeasureOverride pass.

```csharp
[ThreadStatic]
internal static Action<Label>? NativeLayoutObserved;

[ThreadStatic]
internal static bool BypassMeasureCache;

private readonly record struct MeasureKey(
    string Text, string Family, float Size, int Weight, float Scale, IntPtr Collection);
private (MeasureKey Key, float Width, float Height)? _lastText;

private (float Width, float Height) MeasureNative(float size, float width)
{
    var observer = NativeLayoutObserved;
    if (observer is null)
        return ThemeRenderer.MeasureText(Text, ResolvedFontFamily, size, FontWeight, width, wordWrap: Wrap);
    var previous = DWriteTextMeasurer.LayoutCreatedForTest;
    DWriteTextMeasurer.LayoutCreatedForTest = () => observer(this);
    try
    {
        return ThemeRenderer.MeasureText(Text, ResolvedFontFamily, size, FontWeight, width, wordWrap: Wrap);
    }
    finally { DWriteTextMeasurer.LayoutCreatedForTest = previous; }
}

private (float Width, float Height) IntrinsicText(float size, float width)
{
    if (Wrap || BypassMeasureCache)
        return MeasureNative(size, width);
    var family = FontRegistry.ResolveMonoFallback(ResolvedFontFamily);
    var key = new MeasureKey(Text, family, size, FontWeight,
        OwnerWindow?.DpiScale ?? 1f, FontRegistry.CollectionFor(family));
    if (_lastText is { } hit && hit.Key == key)
        return (hit.Width, hit.Height);
    var result = MeasureNative(size, width);
    _lastText = (key, result.Width, result.Height);
    return result;
}
```

Replace the one `var (tw, th)` assignment in MeasureUnclamped with `var (tw, th) = IntrinsicText(fontSize, maxWidth);`. For the observer-only red run use `MeasureNative(fontSize, maxWidth)` instead. Add `_lastText = null;` after the change guard in Text and Wrap setters so an empty, pinned or wrapping change releases the old string even if a host never asks for another measure. The non-wrapped width parameter is always 10000f. Reconsider the key if that invariant changes.

- [ ] **Step 4: Run test to verify it passes**

B4 with `F='FullyQualifiedName~CardsSceneTests|FullyQualifiedName~Label|FullyQualifiedName~FontRegistryTests|FullyQualifiedName~ManyCards|FullyQualifiedName~ScrollViewer'`. Require the positive cold control and zero warm unrelated native calls. In a fresh isolated test process verify late registration using a licensed local TTF whose family is absent from Windows and whose measured width differs from fallback. Set DR_PRIVATE_TTF to its absolute path. Apply the persisted font override directly because SetFontFamily validates installed families. The private file is a proof prerequisite, never an installed font. A missing or indistinguishable fixture blocks A9. Do not register the font for the shared suite. Use PowerShell 7 with a runtime at least as new as the test target:

```powershell
$ErrorActionPreference = 'Stop'
$bin = Resolve-Path tests/Darkraise.Win32UI.Tests/bin/Release/net10.0-windows
foreach ($lib in 'Darkraise','Darkraise.Win32UI') {
    [void][Reflection.Assembly]::LoadFrom((Join-Path $bin "$lib.dll"))
}
$path = (Resolve-Path -LiteralPath $env:DR_PRIVATE_TTF).Path
$registry = [Darkraise.Win32UI.Graphics.Direct2D.FontRegistry]
$label = [Darkraise.Win32UI.Controls.Label]
$family = $registry.GetMethod('ReadFamilyName',[Reflection.BindingFlags]'Static,NonPublic').Invoke($null,@($path))
if (!$family -or $registry::IsFamilyInstalled($family)) { throw 'Require a private noninstalled family' }
$state = [Darkraise.Win32UI.Theming.ThemeState]::new()
$state.FontFamily = $family
[Darkraise.Win32UI.Theming.ThemeManager]::Apply($state,$false)
if ([Darkraise.Win32UI.Theming.ThemeManager]::Current.FontFamily -ne $family) { throw 'Override rejected' }
$observer = $label.GetField('NativeLayoutObserved',[Reflection.BindingFlags]'Static,NonPublic')
$bypass = $label.GetField('BypassMeasureCache',[Reflection.BindingFlags]'Static,NonPublic')
$offer = [Darkraise.Win32UI.Layout.Size]::new(9000,400)
$l = $label::new()
$l.Text = 'iiii WWWW width test 0123456789' * 5
$before = $l.Measure($offer)
if ($registry::RegisterFontFile($path) -ne $family) { throw 'Registration failed' }
$script:hits = 0
$observer.SetValue($null,[Action[Darkraise.Win32UI.Controls.Label]]{param($sender) $script:hits++ })
try { $after = $l.Measure($offer) } finally { $observer.SetValue($null,$null) }
if ($script:hits -lt 1) { throw 'No native remeasurement' }
$bypass.SetValue($null,$true)
try {
    $fresh = $label::new()
    $fresh.Text = $l.Text
    $expected = $fresh.Measure($offer)
    if ($before.Width -eq $expected.Width) { throw 'Fixture does not distinguish fallback' }
    if (!$after.Equals($expected)) { throw 'Stale metrics' }
} finally { $bypass.SetValue($null,$false) }
$l.Dispose()
$fresh.Dispose()
```

Compare a long sibling-moving edit, a same-size edit, removal, explicit width, padding, a scrollbar transition and DPI changes against a rebuilt equivalent at each profile scale. Capture bounds and clips on B3. Match the live B2 run procedure after the change and record the spread. No fixed latency claim.

- [ ] **Step 5: Commit**

```bash
git add -- src/Darkraise.Win32UI/{Controls/Label,Graphics/Direct2D/DWriteTextMeasurer}.cs tests/Darkraise.Win32UI.Tests/{Scenes/CardsSceneTests,LabelRelayoutTests}.cs
git commit -m "perf(win32ui): reuse unwrapped label metrics with native work checks"
```

### Task 7: Deliver the annotated boards and final comparisons

**Files:**
- Create: `docs/dforge/ui-ux/proofs/2026-12-13-win32ui-december.md`
- Create: `docs/dforge/ui-ux/proofs/2026-12-13-win32ui-december.judge.md`

**Interfaces:**
- Consumes: B2–B5 and all focused results.
- Produces: A11, proof report, judge result, final suite comparison.

**Items:** 1, 2, 3, 4
**UI/UX:** UI-1, UI-2, UX-1, UX-2, UX-3, UX-4, OP-1, OP-2, OP-3
**Depends on:** Task 2, Task 3, Task 4, Task 5, Task 6
**Evaluation:** files=1, spec=0, coupling=2, risk=1; weighted routing score=5

- [ ] **Step 1: No new test, because this task records the existing automated assertions and live observations without changing executable behavior**

Run the A1–A10 checks and approved UI contract. Use dforge:ui-ux and its Windows walkthrough. At the B2 boundary record only baseline images before any control edit. At Task 7 repeat the same interactions for after images. Store original local captures in `.dforge/ui-ux/win32ui-december/` and paired copies in B3. Use a fresh child directory per run. With the same scale and window placement, render the real gallery pages as an initial reference:

```bash
phase=before   # use after at Task 7
dest="artifacts/win32ui-review/boards/$phase/$(date +%Y%m%d-%H%M%S)"
mkdir -p "$dest/panels"
for surface in Neutral Sand; do
    bash tools/capture.sh --out "$dest/gallery-$surface" --surface "$surface" --mode dark,light --preset default,flat --size 1200x800 TextBox DataGrid Card || exit 1
done
printf '%s\n' "$dest"
git rev-parse HEAD > "$dest/commit.txt"
dotnet run --project samples/Darkraise.Win32UIDemo/Darkraise.Win32UIDemo.csproj
```

Save both printed attempt paths for composition. Keep the live demo PID and time bound in the report. A headless launch page cannot prove interactive states. Use an isolated settings file for saved System. Use the running demo. Open its theme settings, select Default and then Flat in separate passes, choose Light and Dark explicitly and relaunch for System with an isolated settings section. Record the effective choice and captured Mode at the debugger breakpoint in ThemeManager.CaptureState. For TextBox, capture an empty field, hover, Tab into it, type, select all, delete and Tab out. At a paused debugger set PlaceholderWhileFocused, IsReadOnly, Enabled and HasError one at a time on that same field, invalidate and resume. Restore each altered property. For the grid, select a row, record its source index, focus a cell, click a numeric header repeatedly through both directions and reset, start editing, then request a sort and inspect the cancelled edit. Repeat navigation by keyboard, using Ctrl+Up for header focus. For Card, in the debugger select a visible Label on the gallery page, change Text through the short and long CardsScene values and an equal-width mono example, then resize to the narrow viewport. Use normal public setters on the UI thread and allow the next paint. If a state cannot be reached, log it as unverifiable under the walkthrough policy. No synthetic or relabeled screenshot counts. Never scroll the performance workload to make a screenshot. Use a separate visible card fixture.

- [ ] **Step 2: Compare each panel and annotate real captures**

Walk the profile at 960×640, 1200×800 and 1600×1000 logical pixels in Default/Flat × Light/Dark, checking 100%, 125%, 150% and 200% scale for field and label geometry. Repeat by pointer and keyboard. Use empty, large, unbroken, RTL, accented and emoji text. Capture keyboard focus, invalid and read-only examples, preserving the labels. Use side-by-side equal-scale crops with headings outside the controls. Label ID, state, actual mode, preset, viewport, DPI, before/after build and evidence path. Save these four annotated PNGs in B3:

- UI-1, UX-1 — startup.png pairs Light, Dark and saved System with effective and captured values for both presets.
- UI-2, UX-2 — fields.png shows empty, hover, focused hidden and retained, filled, cleared, read-only, disabled and invalid. Include Light Sand and Light Neutral, foreground, fill and ratios plus the linked 48-row table.
- UX-3, OP-2 — grid.png shows unsorted, ascending, descending, reset, selected row, focus, active edit and cancelled edit. Mark source identity, indicator and warm results.
- UX-4, OP-3 — cards.png compares short, long, same-size and constrained edits, including sibling movement. Mark before/after bounds, the 900 cold signals and warm counts.

For each sheet save equal-size real control crops at both phases under panels with identical <board>-<state>.png names. Use state names such as fields-empty and grid-descending. Save an adjacent <board>-<state>.txt per crop with its contract IDs, build, theme, scale and relevant observed values. Keep sheet filenames unique for extra viewport sets. In Windows PowerShell 7 set BEFORE and AFTER to the two attempt paths and SHEET to the output directory. Run once for the primary set and repeat in distinct subdirectories for additional matrices. This composition only juxtaposes captured pixels and separately authored captions.

```powershell
Add-Type -AssemblyName System.Drawing
$ErrorActionPreference = 'Stop'
$dest = $env:SHEET
[void][IO.Directory]::CreateDirectory($dest)
foreach ($board in 'startup','fields','grid','cards') {
    $files = @(Get-ChildItem "$env:BEFORE/panels" -Filter "$board-*.png" | Sort-Object Name)
    if (!$files.Count) { throw "No panels for $board" }
    $canvas = [Drawing.Bitmap]::new(2048, 780 * $files.Count)
    $g = [Drawing.Graphics]::FromImage($canvas)
    $g.Clear([Drawing.Color]::White)
    $font = [Drawing.Font]::new('Segoe UI',12)
    try {
        for ($i=0; $i -lt $files.Count; $i++) {
            $size = $null
            foreach ($phase in 'BEFORE','AFTER') {
                $attempt = [Environment]::GetEnvironmentVariable($phase)
                $path = Join-Path "$attempt/panels" $files[$i].Name
                $caption = Get-Content -Raw ([IO.Path]::ChangeExtension($path,'txt'))
                $img = [Drawing.Image]::FromFile($path)
                try {
                    if ($img.Width -gt 1000 -or $img.Height -gt 680 -or ($size -and !$size.Equals($img.Size))) { throw "Check crop $path" }
                    $size = $img.Size
                    $x = if ($phase -eq 'BEFORE') { 12 } else { 1036 }
                    $y = $i * 780
                    $g.DrawString("$phase $caption", $font, [Drawing.Brushes]::Black, [Drawing.RectangleF]::new($x,$y,1000,90))
                    $g.DrawImageUnscaled($img, $x, ($y+90))
                } finally { $img.Dispose() }
            }
        }
        $canvas.Save((Join-Path $dest "$board.png"),[Drawing.Imaging.ImageFormat]::Png)
    } finally { $font.Dispose(); $g.Dispose(); $canvas.Dispose() }
}
```

Check each caption for clipping, every required state against the matrix and the before and after file lists for exact parity. OP-1 requires the entire walkthrough. Link original captures, controls used, keyboard and pointer observations, timing reports and assertions to each ID. Missing states are gaps. Do not invent a passing result.

- [ ] **Step 3: Verify and record**

Run `bash tools/test.sh --project all -c Release`, then `bash tools/test.sh --project win32ui` for like-for-like comparison. Check every error against the preserved log. Report outstanding failures and block a clean finish while checks are red. In the report follow the exact template in `skills/ui-ux/references/walkthrough.md`. Stamp, obtain the feature-depth judge review, then check the branch against the original base. Stop only tracked demo processes. Never stage captures or generated artifacts.

```bash
report=docs/dforge/ui-ux/proofs/2026-12-13-win32ui-december.md
bash "$DF/scripts/ui-proof" stamp "$report"
```

After the required UI review, expect exit 0:

```bash
bash "$DF/scripts/ui-proof" check --base 63f93b508 --spec docs/dforge/specs/2026-12-13-win32ui-december-design.md
```

- [ ] **Step 4: Commit the evidence index after verification**

```bash
git add -f -- docs/dforge/ui-ux/proofs/2026-12-13-win32ui-december{,.judge}.md
git commit -m "docs(win32ui): record control walkthrough and measured results"
```
