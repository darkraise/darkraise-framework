# Frame counters and fixed scenes Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: dforge:executing-plans. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Give `Darkraise.Win32UI` a permanent per-frame counter (`Window.FrameTimed` reporting layout, record, paint and present time) and a NativeAOT runner that drives five fixed scenes in a real window and prints medians with their spread, wrapped by `tools/scenes.sh` and a `scenes` dispatch of `ci.yml`, with the hosted runner's report kept as the first baseline.

**Architecture:** One internal `FrameTimer` per window holds the arithmetic (layout scopes, paint begin and end, present end); `Window` raises `FrameTimed` after `EndPaint`, and six layout entry points open a scope that costs one static read while no window has a subscriber. The runner (`tests/Darkraise.Win32UI.Scenes`, executable `win32ui-scenes`) uses only the public API: its scene loop talks to an `ISceneHost`, which the application implements over the root window and tests implement with a fake. `tools/scenes.sh` publishes and runs it on Windows and appends a report to `results.jsonl` through `tools/scenes/keep.py`.

**Tech Stack:** .NET 10 (`net10.0-windows`, NativeAOT for win-x64), Win32 and Direct2D through `Darkraise.Win32UI`, xUnit v3 (`tests/Darkraise.Win32UI.Tests`), bash (Git Bash on Windows), Python 3 `unittest` (`tools/tests`), GitHub Actions (`windows-latest`).

**Spec:** docs/dforge/specs/2026-12-09-frame-counters-fixed-scenes-design.md

**Execution:** inline — `claude --model opus --effort high` — Tasks 2, 4 and 10 score 7 (a shared paint path, a shared motion setting, the shared workflow)

**Parallelism:** sequential — inline execution

**Task check:** none — full suite every 3 tasks

**Integration check:** `bash .dforge/sdd/2026-12-09-frame-counters-fixed-scenes/integration-check.sh`

**CI:** `.github/workflows/ci.yml .github/workflows/portable-tests.yml .github/workflows/publish.yml` — platforms: GitHub-hosted ubuntu-24.04, Windows Git Bash, macOS — local: `tools/test.sh --project core --exclude-trait Category=Corpus`; `python3 -m unittest discover -s tools/tests -v` — uncovered: Windows Git Bash, macOS

**Early CI:** after task 10 — consented 2026-12-09

**Worktree setup:** none — the plan works in place in `/root/repositories/darkraise-framework-improvement`

**Plan review:** 2026-12-09 — dforge:judge-opus — executability 14 / coherence 17 / coverage 18 / assumptions 14 (round 1)

## Global Constraints

- Nothing changes under `src/Darkraise/Data`, `Darkraise.Jobs.EFCore`, `Darkraise.DataProvider.EFCore*`, `src/Darkraise/Imaging` or the editor. Nothing changes in `src/Darkraise` at all: this epic's `src` changes are in `src/Darkraise.Win32UI` only.
- The epic optimises nothing (spec section 4). A cost a scene exposes is recorded in the task's ledger line, not fixed. No override of `PerformLayout` is edited and `PerformLayout` keeps its signature.
- New public surface is exactly `Darkraise.Win32UI.Diagnostics.FrameTimings`, `Window.FrameTimed` and `MotionSettings.Override` (Contracts C1, C3, C5). Every other type this plan adds to `src` is `internal`. Each of the three has an XML documentation comment from the commit that adds it.
- The runner (`tests/Darkraise.Win32UI.Scenes`) references `Darkraise` and `Darkraise.Win32UI` only and uses their public API only; `Darkraise.Win32UI` grants it no internals. It declares the Win32 functions it needs itself.
- Tests never create a window handle. `new Window()` without `Show()` and the `*ForTest` seams are the only way a test of this plan reaches a window; the real paint path is checked only by the `scenes=true` dispatch.
- Every test class of this plan that subscribes to `Window.FrameTimed`, turns a `FrameTimer` on, or sets a `MotionSettings` seam or `MotionSettings.Override` carries `[Collection("ThemeManager")]`, so those tests never run beside each other (they share one static count and one static setting).
- Local test runs. The Win32UI suite as a whole does not run on this Linux host (`tools/test.sh` refuses it), but its executable runs one class: build with Contracts C0 `BUILD`, run with C0 `RUN`. A test that fails here with `DllNotFoundException` for `user32`, `d2d1`, `dwrite` or another Windows library is "Windows only": say so in the task's ledger line and leave its failing and passing runs to the `windows=true` dispatch (Tasks 10 and 16). Any other local failure is real. Each new test is seen failing before its implementation wherever it runs here; for a Windows-only test the build error (a missing type or member) is the failing run.
- Builds and test runs on this host run under the memory cap with an explicit timeout: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout <s> <command>`, with `-m:2` on a build. This checkout is a linked worktree: pass `--disable-build-servers` to every `dotnet build` and `dotnet publish`, and do not run `dotnet build-server shutdown` (it would end the build servers of the sessions working in the sibling worktrees). `tools/test.sh` and `tools/build.sh` apply both rules themselves. Never run two core suites at once (earlyoom ends both, exit 143).
- The Integration check exits non-zero today for failures foreign to this epic (Git A12, the imaging `a27` guards and the tooling acceptance tests that rerun the core host among them). Its script prints one `FAIL <test>` line per failed test; a failure in a class this plan added or changed is this plan's, every other one is reported in the ledger line and not fixed. The four failing CI tests and the M2 review findings wait for the owner's ruling and are not touched.
- This session is worktree-isolated: the guard refuses `bash -c '... git ...'` and any line that chains a git command with another command. Run every git command as its own plain call from `/root/repositories/darkraise-framework-improvement`. `fd` is not installed: use `rg --files`.
- Format every changed C# file with `csharpier format <files>` (standalone CLI, printWidth 130), never `dotnet csharpier`.
- Comments: none by default; one only where the reason is not obvious from the code. Existing comments stay unless their code goes or they become wrong. XML documentation comments on public members are required, not optional.
- Commits: `<type>(<scope>): <subject>`, subject at most 50 characters, imperative, no period, no attribution line. `docs/dforge` is git-ignored: its files are staged with `git add -f`. `.dforge/` and `.superpowers/` stay untracked.
- Pushes: only to `origin feat/frame-counters-fixed-scenes`, only with Contracts C14's command, only in Tasks 10, 11 and 16 (and after a fix one of their runs asks for). Never `master`, never a tag, never force, never `feat/framework-improvement` (its origin copy belongs to the M2 merge preparation), no merge (`Finish: keep`), no other worktree (`Worktree: in-place`). Each push starts a push run of the portable suite, which fails on this branch for the foreign failures above; it is not waited for.
- The Early CI run of this plan is Task 10's own push and dispatches (C14). §Early CI's generic `git push -u origin <branch>` and bare `gh workflow run ci.yml` are not made: with no input the workflow runs only the portable job, which this epic does not change. Task 10 writes the `Early CI: dispatched run <id> at <sha7>` and `Early CI: green run <id>` or `Early CI: red run <id> — …` ledger lines for its `scenes=true` run.
- The run is unattended: nothing is asked of the owner. A choice the spec does not settle goes up the ruling ladder and is recorded with `scripts/auto-run ruling add`. Kill only processes this session started; wait for long commands as background tasks, never in a sleep loop.
- The preflight of 2026-12-09 warned of 13% free disk space. A build that fails for lack of space is a blocker to report, not to work around by deleting files this session did not create.
- Windows Git Bash: a native program (`git.exe`, `jq.exe`) given a path built from `$PWD`, `$(pwd)` or `$TMPDIR` gets a POSIX form it cannot open, or has its argument rewritten when path conversion is on (`MSYS_NO_PATHCONV` unset). Convert the path with `cygpath -m` before the call, and feed `jq` a file on stdin in a script that exports `MSYS_NO_PATHCONV`.
- Windows Git Bash: the same directory is `/c/Users/x` in the shell and `C:/Users/x` from a native tool, so a string comparison never matches. Normalise both sides with `cygpath -m`, or compare with `-ef`.
- Windows Git Bash: files a Windows tool wrote, and native program output, end lines with `\r`, which `read`, `awk` and `[ = ]` keep. Pipe through `tr -d '\r'` before comparing or parsing.
- Windows Git Bash: `awk -v name=value` processes backslash escapes in the value, so a regex or a Windows path changes. Pass the value in the environment and read `ENVIRON["NAME"]`.
- Windows Git Bash: Node's `import()` of an absolute `D:/x/y.mjs` reads `d:` as a URL scheme and fails. Import with `import(pathToFileURL(path).href)`.
- macOS: BSD `sed -i` requires a suffix argument, so GNU's `sed -i 's/a/b/' file` fails. Write a temporary file and `mv` it over the original.
- macOS: BSD `date` has no `date -d`. Use `date -r <epoch>` for epoch input, or compute the value in awk or Node.
- macOS: BSD `readlink` lacks `readlink -f` before macOS 12.3. Resolve the directory with `cd "$(dirname "$p")" && pwd -P`.

## Contracts

Spec sections are cited as §n, acceptance statements as A<n>. "Elapsed(a, b)" is `Stopwatch.GetElapsedTime(a, b)` of two clock readings. In a test contract every `FakeClock` value (`Now`, `Step`, an advance, the arguments of Elapsed) is in milliseconds and Elapsed(a, b) is `FakeClock.Elapsed(a, b)` (C2): one stopwatch tick is a nanosecond on this Linux host, so a difference of a few raw ticks would truncate to `TimeSpan.Zero` and a duration assertion would pass against a stub.

- **C0 Local commands.**
  - `BUILD`: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1500 dotnet build tests/Darkraise.Win32UI.Tests/Darkraise.Win32UI.Tests.csproj -p:EnableWindowsTargeting=true --disable-build-servers -m:2 -v:q -nologo` (expected: `0 Warning(s)`, `0 Error(s)`).
  - `RUN <Class>`: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 600 dotnet tests/Darkraise.Win32UI.Tests/bin/Debug/net10.0-windows/Darkraise.Win32UI.Tests.dll --filter-class "<namespace>.<Class>"`. It ends with `Test run summary: Passed!` or `Failed!` and the `total`, `failed`, `succeeded` counts.
  - `TOOLS <module>`: `timeout 600 python3 -m unittest -v tools/tests/<module>.py`; the whole folder is `timeout 1500 python3 -m unittest discover -s tools/tests -v`.
- **C1 `FrameTimings`** (Task 1). `src/Darkraise.Win32UI/Diagnostics/FrameTimings.cs`, namespace `Darkraise.Win32UI.Diagnostics`: `public readonly record struct FrameTimings(long FrameNumber, TimeSpan Layout, int LayoutPasses, TimeSpan Record, TimeSpan Paint, TimeSpan Present, bool IsPartial);` with a `<summary>` and one `<param>` element per parameter.
- **C2 `FrameTimer`** (Task 1; the host overload in Task 3). `src/Darkraise.Win32UI/Diagnostics/FrameTimer.cs`, `internal sealed class FrameTimer`:
  - `internal static int SubscribedWindows { get; }`: how many timers are on, kept with `Interlocked`.
  - `internal Func<long> Clock { get; set; }`, default `Stopwatch.GetTimestamp`: the only source of timestamps.
  - `internal bool IsOn { get; }`; `internal void TurnOn()` (off to on: adds one to the count and clears the accumulated layout); `internal void TurnOff()` (on to off: takes one from the count); both do nothing when the state is already theirs; `internal void Retire()`: `TurnOff()`, after which `TurnOn()` does nothing.
  - `internal static LayoutScope EnterLayout(FrameTimer? timer)`; `internal readonly struct LayoutScope : IDisposable`. A per-thread depth tells the outermost scope; the outermost scope of a timer that is on reads the clock on entry and on `Dispose`, adds Elapsed(entry, exit) to that timer's layout and one to its passes; a nested scope, a null timer or a timer that is off reads nothing. A scope whose timer was off on entry adds nothing even if the timer is turned on before it ends.
  - `internal static LayoutScope EnterLayout(ContainerControl host)` (Task 3): returns `default` without touching the depth when `SubscribedWindows` is 0; otherwise calls the overload above with the timer of `host as Window ?? host.OwnerWindow ?? host.FindOwnerWindow()` (null when there is no window), resolving the window only for an outermost scope.
  - `internal void BeginPaint()`, `internal void EndPaint()`, `internal void EndPresent()`: one clock read each. `internal FrameTimings CompleteFrame(bool isPartial)`: `FrameNumber` 1 for the timer's first completed frame and one more each time; `Layout` and `LayoutPasses` are what accumulated since the previous completed frame and are then cleared; `Record` is `TimeSpan.Zero`; `Paint` is Elapsed(BeginPaint, EndPaint); `Present` is Elapsed(EndPaint, EndPresent).
  - Test helper (Task 1): `tests/Darkraise.Win32UI.Tests/Diagnostics/FakeClock.cs`, `internal sealed class FakeClock`, which counts in milliseconds: `long Now { get; set; }`, `long Step { get; set; }` (added to `Now` after each read; default 0), `int Reads { get; }`, `void Advance(long milliseconds)`, `long Read()` (returns `Now * TicksPerMillisecond`, counts the read, then adds `Step`), `static readonly long TicksPerMillisecond = Stopwatch.Frequency / 1000` and `static TimeSpan Elapsed(long from, long to)` (returns `Stopwatch.GetElapsedTime(from * TicksPerMillisecond, to * TicksPerMillisecond)`, so `Elapsed(100, 350)` is 250 ms on every host).
- **C3 `Window`** (Task 2). In `src/Darkraise.Win32UI/Controls/Window.cs`: `public event Action<FrameTimings>? FrameTimed` with explicit accessors (the first handler calls `FrameTimer.TurnOn()`, removing the last calls `FrameTimer.TurnOff()`); `internal FrameTimer FrameTimer { get; }`; `internal void TimeFrameForTest(bool isPartial)`, which does nothing while the event has no handler and otherwise calls `BeginPaint`, `EndPaint`, `EndPresent` and then the same private `ReportFrame(bool isPartial)` the paint handler calls; `UnsubscribeFromAmbientChanges()` becomes `internal` and also calls `FrameTimer.Retire()`.
- **C4 Layout scope sites** (Task 3), each `using (FrameTimer.EnterLayout(<the container>))` around the named code: the body of `Window.ArrangeClientArea`; the body of the virtual `ContainerControl.PerformLayout`; the `PerformLayout()` call in `ContainerControl.Insert` (which `Add` reaches) and the one in `ContainerControl.Remove`; the `host.PerformLayout()` call in `Control.LayoutHost`; each `host.PerformLayout()` call of the flush in `Control.BatchHostLayouts`.
- **C5 `MotionSettings.Override`** (Task 4). `public static bool? Override { get; set; }` in `src/Darkraise.Win32UI/Theming/MotionSettings.cs`. The effective value of `AnimationsEnabled` is the cached read (the seam `AnimationsEnabledForTests` or the system) when `AnimationsEnabledForTests` is set or `Override` is null, and `Override` otherwise. The setter raises `Changed` once when the effective value differs before and after. `Refresh` always updates the cached read and raises `Changed` only when the effective value differs before and after.
- **C6 The runner project** (Task 5). `tests/Darkraise.Win32UI.Scenes/Darkraise.Win32UI.Scenes.csproj`: `OutputType` `Exe`, `TargetFramework` `net10.0-windows`, `AssemblyName` `win32ui-scenes`, `RootNamespace` `Darkraise.Win32UI.Scenes`, `ImplicitUsings`, `Nullable`, `LangVersion` `latest`, `IsPackable` `false`, `TreatWarningsAsErrors`, `AnalysisLevel` `latest-recommended`, `IsAotCompatible`, `PublishAot`, `InvariantGlobalization`, `AllowUnsafeBlocks`; project references `../../src/Darkraise/Darkraise.csproj` and `../../src/Darkraise.Win32UI/Darkraise.Win32UI.csproj` and no package; `<InternalsVisibleTo Include="Darkraise.Win32UI.Tests" />`. `Darkraise Framework.slnx` lists it in `/tests/`, and `tests/Darkraise.Win32UI.Tests/Darkraise.Win32UI.Tests.csproj` references it with a plain `ProjectReference`, so its executable is copied beside the tests.
- **C7 Command line** (Task 5; spec §3.2). `win32ui-scenes [--scene <id>[,<id>…]] [--frames N] [--warmup N] [--commit SHA] [--machine NAME] [--json FILE] [--list]`.
  - `internal sealed record RunnerArguments(IReadOnlyList<string> Scenes, int? Frames, int Warmup, string Commit, string Machine, string? JsonPath, bool List)`; `internal static bool TryParse(string[] args, IReadOnlyList<string> knownIds, out RunnerArguments? arguments, out string? error)`. Defaults: every known id in catalog order, `Frames` null, `Warmup` 30, `Commit` and `Machine` empty. `--frames` takes an integer of 1 or more, `--warmup` 0 or more. An error names the offending argument text.
  - `internal static int Program.Run(string[] args, TextWriter output, TextWriter error, Func<RunnerArguments, int> start)`: 2 with the error on `error` for a bad argument, without calling `start`; for `--list` the ids one per line on `output` and 0, without calling `start`; otherwise `start(arguments)`. `Main` is `[STAThread] static int Main(string[] args)`.
  - Exit codes: 0 every chosen scene reported; 1 a scene failed; 2 a bad argument.
  - `DARKRAISE_SCENES_HEADER_ONLY=1` (Task 9): after the arguments are accepted and when `--list` is not given, the runner prints the header lines that need no window and exits 0; it writes no JSON even with `--json`.
- **C8 Scenes** (Task 5 the types, Tasks 8, 11 and 12 the scenes). In `tests/Darkraise.Win32UI.Scenes/Scenes/SceneCatalog.cs`:
  - `internal sealed record BuiltScene(Control Root, Action<int> Step, bool ActionIsAdvance = false)`: `Step` receives the frame's index counted from 0 across warm-up and measured frames.
  - `internal sealed record SceneDefinition(string Id, int Frames, Func<BuiltScene> Build)`.
  - `internal static class SceneCatalog` with `IReadOnlyList<SceneDefinition> All` and `IReadOnlyList<string> Ids`. Each entry is written on one line of the form `new SceneDefinition("<id>", <frames>, <Class>.Build),` (Task 13's test reads these lines). Final order and counts: `cards-50` 200, `list-scroll` 200, `animation` 200, `code-edit-10mb` 50, `grid-sort-100k` 50.
  - `internal static class SceneTree` with `static int Count(Control root)`: the root plus every descendant reached through `ContainerControl.Children`.
  - `internal static class SceneData` (Task 11) with `static string Source()` (exactly 10,485,760 characters) and `static List<GridRow> Rows()` (100,000 rows); `internal sealed record GridRow(int Id, string Name, string City, int Quantity, double Price, string Status)`. Both use `new Random(20261209)` and nothing else that varies.
- **C9 Scene loop** (Task 7). `tests/Darkraise.Win32UI.Scenes/ISceneHost.cs`:
  ```csharp
  internal interface ISceneHost
  {
      (int Width, int Height) LogicalClientSize { get; }
      void Mount(Control root);
      void Unmount();
      void Advance(TimeSpan duration);
      FrameTimings? Paint();
  }
  ```
  `Paint` forces the pending paint and returns the `FrameTimings` the window raised during it, or null when it raised none. `internal sealed record RunOptions(int? Frames, int Warmup, string? JsonPath, TimeSpan SceneLimit)`; `internal static int SceneRunner.Run(ISceneHost host, IReadOnlyList<SceneDefinition> scenes, RunOptions options, ReportHeader header, TextWriter output)` returns 0 or 1. Constants: client area 960 by 640, settle advance 1 second, frame advance 15 milliseconds, default `SceneLimit` 300 seconds.
- **C10 Report** (Task 6). In `tests/Darkraise.Win32UI.Scenes/SceneReport.cs`:
  - `internal sealed record Summary(double Median, double P10, double P90)` (milliseconds, rounded to three decimals).
  - `internal sealed record SceneResult(string Id, bool Failed, string? Error, int Controls, int Frames, int Warmup, double PartialShare, double LayoutPasses, double? LayoutShare, Summary? Layout, Summary? Record, Summary? Paint, Summary? Present, Summary? Frame, Summary? Action)`; a failed scene has every `Summary` null. `static SceneResult FromFrames(string id, int controls, int warmup, IReadOnlyList<FrameTimings> frames, IReadOnlyList<TimeSpan> actions)` and `static SceneResult Failure(string id, string error)`. `LayoutShare` is the median over the frames of `Layout / action` and is set only for `cards-50`.
  - `internal sealed record ReportHeader(string Build, string Machine, string Commit, int ClientWidth, int ClientHeight, double Scale, string Windows, string Processor, int ProcessorCount, bool SoftwareRender)`; `static string CurrentBuild()` is `nativeaot` when `System.Runtime.JitInfo.GetCompiledMethodCount()` is 0 and `jit` otherwise.
  - `internal sealed record SceneReport(int Schema, ReportHeader Header, IReadOnlyList<SceneResult> Scenes)` with `Schema` 1.
  - JSON (`ReportJson.Write(string path, SceneReport report)`, `ReportJson.Read(string path)`, through a source-generated `JsonSerializerContext`, indented, camel-case names): top-level `schema`, `build`, `machine`, `commit`, `clientWidth`, `clientHeight`, `scale`, `windows`, `processor`, `processorCount`, `softwareRender`, `scenes`; each scene `id`, `failed`, `error`, `controls`, `frames`, `warmup`, `partialShare`, `layoutPasses`, `layoutShare`, and `layout`, `record`, `paint`, `present`, `frame`, `action`, each an object of `median`, `p10`, `p90` or null.
  - Text (`ReportTable.WriteHeader(TextWriter, ReportHeader, bool withWindow)`, `ReportTable.WriteScene(TextWriter, SceneResult)`): header lines `build: <jit|nativeaot>`, then for `jit` the line `figures from a JIT build do not count`, then `machine: <name>`, `commit: <sha>`, `windows: <version>`, `processor: <name> x<count>`, `software render: <yes|no>`, and with a window `client: <w>x<h> px` and `scale: <n>`. A scene that reported prints one line of fields separated by one space, in this order: `<id>`, `controls=<n>`, `frames=<n>`, `warmup=<n>`, then `layout=`, `record=`, `paint=`, `present=`, `frame=` and `action=`, each followed by `<median>/<p10>/<p90>` formatted `0.000` with the invariant culture, then `passes=<median of LayoutPasses, formatted 0.0>`, `partial=<PartialShare, formatted 0.000>` and, when `LayoutShare` is set, `layout/action=<LayoutShare, formatted 0.000>`. A failed scene prints the single line `FAILED <id>: <error>`.
  - `internal static class SceneStatistics` with `static double Median(IReadOnlyList<double> values)` (the mean of the two middle values for an even count) and `static double Percentile(IReadOnlyList<double> values, int percentile)` (nearest rank: the value at position ⌈p × n / 100⌉ of the sorted values, counted from 1).
- **C11 `tools/scenes.sh`** (Task 10; `--keep` and `--from` in Task 13). `tools/scenes.sh [scene ids] [--frames N] [--jit] [--out DIR] [--machine NAME] [--keep] [--from FILE]`, mode 100755, sourcing `tools/lib.sh`. The scene ids are one comma-separated argument. Default `--out` is `artifacts/scenes`. It writes `<out>/scenes.json` and `<out>/scenes.txt` (the runner's standard output). Exit: the runner's code; 1 when the publish or build fails or `--keep` is refused; 2 for bad usage and, off Windows, for every use without `--from`, with a message on standard error that contains `scenes=true`.
- **C12 Keeping a report** (Task 13). `tools/scenes/keep.py <report.json> <results.jsonl>` appends the report as one compact JSON line and exits 0, or prints `keep refused: <reason>` on standard error and exits 1 leaving the file unchanged. The results file is `tests/Darkraise.Win32UI.Scenes/results.jsonl`, or the file `DARKRAISE_SCENES_RESULTS` names.
- **C13 The workflow** (Task 10). In `.github/workflows/ci.yml`: dispatch inputs `scenes` (boolean, default false) and `scenes_args` (string, default `''`); job `scenes` with `if: github.event_name == 'workflow_dispatch' && inputs.scenes`, `runs-on: windows-latest`, `timeout-minutes: 60`; its step `Fixed scenes` and its upload of artifact `scenes-report`. The concurrency group becomes `ci-${{ github.ref }}-${{ github.event_name }}-${{ inputs.references }}-${{ inputs.corpus }}-${{ inputs.bench }}-${{ inputs.bench_rows }}-${{ inputs.fuzz }}-${{ inputs.aot }}-${{ inputs.scenes }}-${{ inputs.scenes_args }}-${{ inputs.fuzz != '' && github.run_id || '' }}`. The `portable` job's `if` becomes `github.event_name != 'workflow_dispatch' || (inputs.references == '' && !inputs.bench && inputs.fuzz == '' && !inputs.scenes)`.
- **C14 Push and dispatch.** The pushed branch is `origin feat/frame-counters-fixed-scenes`.
  - Push: `ALLOW_PUSH=1 git push origin HEAD:refs/heads/feat/frame-counters-fixed-scenes` (its own Bash call).
  - Scenes dispatch: `CI_DISPATCH_BRANCH=feat/frame-counters-fixed-scenes tools/ci-dispatch.sh --expect-step "Fixed scenes" scenes=true [scenes_args="<value>"]`, as a background Bash call with `timeout` 5400000; it prints the run's URL and exits 0 only when the whole run is green and the step succeeded.
  - Windows dispatch: `CI_DISPATCH_BRANCH=feat/frame-counters-fixed-scenes tools/ci-dispatch.sh windows=true`, as a background Bash call with `timeout` 9000000, started only after the scenes dispatch of the same commit has ended (two dispatches of one commit started together cannot be told apart). Its exit code is non-zero while the portable job fails for the foreign failures; the result this plan reads is the `windows` job's step `Win32UI tests`, from `gh run view <id> --json jobs`, and for a failed step the failing test names from `gh run view <id> --log-failed`.
  - Artifact: `gh run download <id> -n scenes-report -D <scratchpad dir>`.
- **C15 Workspace.** The plan's workspace is `.dforge/sdd/2026-12-09-frame-counters-fixed-scenes` (what `scripts/sdd-workspace docs/dforge/plans/2026-12-09-frame-counters-fixed-scenes.md` prints). It holds `integration-check.sh`; Task 1 writes `baseline-failures.txt` there (the `FAIL` lines of the Integration check before any change), and Task 16 compares against it.

## Assumptions (evidence)

- Riskiest assumption (spec): a GitHub-hosted `windows-latest` runner shows a real Direct2D window in which `RedrawWindow` with `RDW_UPDATENOW` delivers `WM_PAINT`, and a Win32UI app publishes and runs there with NativeAOT. unverified — Task 10 verifies it. The spec names the plan's first task as the verifying step; Rule S does not allow that work in one task, so it is Tasks 1 to 10 in order with nothing else before the dispatch (ruling, Opus, 2026-12-09, `.dforge/rulings-preexec-1796777947-2131312-29284-2-report.md`, item `first-task-split`), and the Early CI line names Task 10. If the hosted runner cannot paint, Task 10 stops the plan there and puts the spec's fallback (the owner's machine alone) on the pending list.
- Ruling (Opus, 2026-12-09, `.dforge/rulings-preexec-1796777947-2131312-29284-1-report.md`): the workflow gets a second input, `scenes_args`, validated in the job and passed through the environment, so that the spec's short run of the two heavy scenes at `--frames 3` can be dispatched; a `scenes` dispatch runs alone (the `portable` job skips it and the job's first step refuses any other input), because `tools/ci-dispatch.sh` exits with the whole run's code and A17 needs exit 0.
- Ruling (Opus, 2026-12-09, report 2, item `a24-header`): A24's child process reaches the header through `DARKRAISE_SCENES_HEADER_ONLY=1`; the same ruling makes Task 10 also dispatch `windows=true`, so the tests of Tasks 1 to 9 run on Windows before the remaining scenes are written.
- Planning decision: the spec's "one trivial scene" is `cards-50`, the scene whose step is the plainest invalidation there is (one label's text), so no throwaway scene is written and the first dispatch already reads A6's ratio. The layout scopes (Task 3) therefore come before the runner.
- Planning decision: the pushes of Tasks 10, 11 and 16 are made inside the unattended run. The owner approved a spec whose acceptance statements A6, A17 and A18 are dispatches of the pushed branch and whose Riskiest assumption prescribes the two early ones (decision 12, `Early CI: first — consented 2026-12-09`), and the project's standing rule allows a `feat/**` branch to be pushed for CI with `ALLOW_PUSH=1`. The branch is pushed under its own name, as the Game formats epic pushed `feat/game-format-project-defects`, so origin's `feat/framework-improvement` (still `142ce67f1`, handoff of 2026-12-09) is not moved.
- Planning decision: A20 is checked where each public member is added (Tasks 1, 2 and 4 extend one test class), because the comments exist from the first commit and a test written in Task 14 could not be seen failing.
- Planning decision: `Refresh` under an override is tested by priming the cached read to the opposite of the system value through the existing seam, clearing the seam without invalidating the cache, then setting `Override`: the code before the change raises `Changed`, the code after does not, and reading with `Override` set back to null shows the cache was updated.
- Planning decision: `--keep` is checked by `tools/scenes/keep.py`, as `tools/benchmarks/run.py ledger` checks a bench report; `tools/scenes.sh` refuses `--keep` with exit 2 before it builds anything when `python3` is not on the path (the owner's Windows machine needs it; every other tool of the repository already calls `python3`).
- The Win32UI test project compiles on this host: C0 `BUILD` without `--disable-build-servers` ended with 0 warnings and 0 errors in 38 s on 2026-12-09.
- The Win32UI test executable runs one class on this host: on 2026-12-09 `--filter-class` runs of `EasingTests` (14), `MotionSettingsTests` (4), `DataGridSortByTests` (16), `SpinnerTests` (4) and `ScrollViewerOverflowTests` (5) passed, while `HostTestSeamsTests` failed 3 of 19, `CodeDisplayEditTests` 11 of 15 and `CardHeaderTests` 9 of 16, each with `DllNotFoundException` for `d2d1.dll` (text measurement). Which of this plan's tests need Windows is therefore unknown until each is run; the Global Constraints say what to do.
- Moving the CS1591 suppression into folder rules works and surfaces nothing unexpected: on 2026-12-09, with `CS1591` removed from the project's `NoWarn`, a root `.editorconfig` section `[src/Darkraise.Win32UI/**.cs]` at `none` and `src/Darkraise.Win32UI/Diagnostics/.editorconfig` at `error`, the build of `src/Darkraise.Win32UI/Darkraise.Win32UI.csproj` reported exactly two errors, `CrashDump.cs(12,5)` and `(13,5)` (`DumpKind.Normal` and `DumpKind.WithDataSegs`); the files were restored afterwards.
- `Darkraise.Win32UI.xml` is copied beside the tests (`tests/Darkraise.Win32UI.Tests/bin/Debug/net10.0-windows/Darkraise.Win32UI.xml`, listed 2026-12-09), so a test finds it with `Path.ChangeExtension(typeof(Window).Assembly.Location, ".xml")`.
- The test assembly arms `MotionSettings.AnimationsEnabledForTests = true` for every test (`tests/Darkraise.Win32UI.Tests/MotionSettingsScope.cs`, `MotionTestBaseline`, read 2026-12-09), which is why C5 lets the seam win and why A19's tests clear the seam themselves and restore it.
- `HandleRetainedPaint` returns early for `PaintKind.None` after its own `EndPaint`, runs `rt.BeginDraw()` … `rt.EndDraw(...)` and then a second `NativeMethods.EndPaint` at its end; `UnsubscribeFromAmbientChanges` runs on `WM_CLOSE` and on `WM_DESTROY` and only removes static event handlers (`src/Darkraise.Win32UI/Controls/Window.cs`, read 2026-12-09), so it can be called on a window that never had a handle.
- Public API the runner needs exists (read by an Explore pass on 2026-12-09, declarations quoted with their lines): `DarkraiseApplication.RunAot(string[])`, `Configure(ApplicationConfiguration)`, `OnStarted(Window)`, `ConfigureServices(IServiceRegistry)` (abstract); `ApplicationConfiguration.RootViewModelFactory`, `Theme`, `Surface`, `PersistTheme`, `WindowWidth`, `WindowHeight`, `ApplicationName`; `DataTemplateBinder.RegisterAot<TViewModel, TView>()` with `ViewBase<TViewModel>.BuildView`; `MessageLoop.BeginInvoke(Action)` and `Exit(int)`; `AnimationClock.Pin()` and `Advance(Window, TimeSpan)`; `Window.Handle`, `DpiScale`, `MonitorScale`, `Add`, `Remove`; `ScrollViewer.ScrollTo(int)`, `ScrollY`, `MaxScrollY`; `WrapPanel`; `Card.Header`; `Label.Text`; `Icon.Kind`; `Panel` with `Layout = new StackLayout(Orientation, int)`; `Spinner`; `ProgressBar.IsIndeterminate`; `Skeleton`; `CodeDisplay.Code`, `ReadOnly`, `GoToLine(int)` (1-based), `CaretLine` (0-based), `TypeText(string)`; `DataGrid.Columns`, `ItemsSource`, `SortBy(int, SortDirection?)`, `SortChanged`; `DataGridColumn.Text<T>` and `Number<T>`. `Run` and `RunAot` return void and the exit code arrives in `Environment.ExitCode`.
- Not public, so the runner declares or hard-codes them: `RedrawWindow`, `GetClientRect`, `SetWindowPos`, `GetWindowRect`, `GetSystemMetrics` and `SetCursorPos` (the capture harness's copies are private, `samples/Darkraise.Win32UIDemo/CaptureHarness.cs`); the scheduler's 15 ms frame (`FrameScheduler.FrameIntervalMs` is internal); a root window's `Width` and `Height` setters move it to the screen origin, so the client area is set with `SetWindowPos`.
- `Card.Header` is text and adds no child control, and neither `Card.cs` nor `ScrollViewer.cs` creates a child control of its own (read 2026-12-09, by the planner and by the plan review); `WrapPanel` and `Panel` hold only what is added, and `Label` and `Icon` are not containers. The counts 1,852 (Task 8) and 8,002 (Task 12) rest on that; a count that differs on its first run names the control that adds a child in the ledger line and the number is corrected to what `SceneTree.Count` returns (A9 asks for at least 1,400).
- `DataGrid` and `CodeDisplay` derive from `Control` and have no `Children`, so `SceneTree.Count` is 1 for those two scenes; the spec's control count is reported as that.
- Whether `CodeDisplay.TypeText` inserts without focus, and whether setting `Code` to 10 MB and sorting 100,000 rows stay within the 300-second limit on a hosted runner, is unverified — Task 11 verifies it with the short dispatch the spec prescribes.
- `tools/tests/test_workflows.py` and `tools/tests/test_fuzz_harness_acceptance.py` each pin the concurrency group and the `portable` condition as constants (`CONCURRENCY_GROUP`, `PORTABLE_SKIP`; read 2026-12-09), so Task 10 changes both files with the workflow.
- `tools/ci-dispatch.sh` needs origin's copy of the dispatched branch to be `HEAD` and accepts `CI_DISPATCH_BRANCH` for a local branch pushed under another name (`tools/ci-dispatch.sh`, header and lines 29 to 36, read 2026-12-09); `gh` is signed in on this host (handoff of 2026-12-08).
- `docs/dforge/gates.md` has no gate with `Tier: task`, and `.dforge/suites.tsv` (read 2026-12-09) holds no passing row for the core suite (every run exited 1 on foreign failures), so the Task check line is rule 4. The Integration check is the core suite through a script that also prints the failed names, because `scripts/task-step` does not read `tools/test.sh`'s `failed <name>` lines.
- `artifacts/` is git-ignored (`.gitignore:65`, checked 2026-12-09), so the script's default `--out` leaves the tree clean.
- Ruling (Opus, 2026-12-09, `.dforge/rulings-preexec-1796777947-2131312-29284-3-report.md`, item `a18-bookkeeping-commits`): A18's "last commit that changes anything other than that file" is read as the branch's last commit that changes anything outside `tests/Darkraise.Win32UI.Scenes/results.jsonl` and `docs/dforge/`. The files under `docs/dforge/` are dforge's own records (the register's State column is set to `done` after the final review, which comes after Task 16) and no build, test or workflow input of the scenes run reads them (`rg docs/dforge` over the project, props, targets and solution files, `tools/lib.sh`, `tools/ci-dispatch.sh` and `ci.yml` found nothing, 2026-12-09), so the measured build is the same before and after such a commit. The exclusion is by path: a commit that touches any other file moves A18's commit. Register row 2's note shows the owner the reading.
- Register row 4 (the owner runs `tools/scenes.sh --keep` on his Windows machine) is the owner's step after the epic and no task of this plan; it is recorded as deferred in the register.

## Task index

1. Frame timer arithmetic
2. Window.FrameTimed and the paint wiring
3. Layout scopes at the layout entry points
4. MotionSettings.Override
5. The runner project and its command line
6. Statistics and the report
7. The scene loop and its failures
8. The cards-50 scene
9. The application, the window host and the header-only run
10. tools/scenes.sh, the scenes dispatch and the first runs
11. The two heavy scenes and their short run
12. The list-scroll and animation scenes
13. Keeping a report
14. The documentation rule for Diagnostics
15. Documents
16. End-of-epic runs and the kept baseline

---

### Task 1: Frame timer arithmetic

**Files:**
- Create: `src/Darkraise.Win32UI/Diagnostics/FrameTimings.cs`
- Create: `src/Darkraise.Win32UI/Diagnostics/FrameTimer.cs`
- Create: `tests/Darkraise.Win32UI.Tests/Diagnostics/FakeClock.cs`
- Test: `tests/Darkraise.Win32UI.Tests/Diagnostics/FrameTimerTests.cs`
- Test: `tests/Darkraise.Win32UI.Tests/Diagnostics/DiagnosticsDocumentationTests.cs`

**Interfaces:**
- Consumes: nothing.
- Produces: C1, C2 (all but the `ContainerControl` overload), the `FakeClock` helper, `baseline-failures.txt` (C15).

**Items:** 1

**Depends on:** none

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 0 = 5

- [ ] **Step 1: Write the failing test**

Before anything else, record the baseline: run the Integration check once (background task, about 15 minutes) and save its `FAIL` lines, sorted, to `.dforge/sdd/2026-12-09-frame-counters-fixed-scenes/baseline-failures.txt`.

Both test classes carry `[Collection("ThemeManager")]`. Each test makes its own `FrameTimer` with `Clock = clock.Read` on a fresh `FakeClock`, and turns it off in `finally`.

- `tests/Darkraise.Win32UI.Tests/Diagnostics/FrameTimerTests.cs::Frame_ReportsTheClockDifferences` (unit): given a timer that is on, `Now` 100 at `BeginPaint`, 350 at `EndPaint`, 400 at `EndPresent`, asserts `CompleteFrame(false)` equals `new FrameTimings(1, TimeSpan.Zero, 0, TimeSpan.Zero, Elapsed(100, 350), Elapsed(350, 400), false)`, that the clock was read 3 times, and that a second frame driven the same way has `FrameNumber` 2; fails today because `FrameTimer` and `FrameTimings` do not exist.
- `tests/Darkraise.Win32UI.Tests/Diagnostics/FrameTimerTests.cs::OffTimer_ReadsNoTimestamp` (unit): given a timer never turned on, a `using (FrameTimer.EnterLayout(timer)) { }` and a `using (FrameTimer.EnterLayout((FrameTimer?)null)) { }`, asserts `clock.Reads` is 0; fails today because `FrameTimer` does not exist.
- `tests/Darkraise.Win32UI.Tests/Diagnostics/FrameTimerTests.cs::NestedScope_CountsOnce` (unit): given a timer that is on, an outer scope entered at `Now` 0, an inner scope of the same timer entered at 10 and left at 30, the outer left at 100, then a frame, asserts `LayoutPasses` is 1, `Layout` is Elapsed(0, 100) and the two scopes read the clock exactly twice; fails today because `FrameTimer` does not exist.
- `tests/Darkraise.Win32UI.Tests/Diagnostics/FrameTimerTests.cs::NestedScopeOfAnotherTimer_IsPartOfTheOuterPass` (unit): given two timers that are on, a scope of the second entered and left inside a scope of the first, then a frame of each, asserts the first reports `LayoutPasses` 1 and the second `LayoutPasses` 0 with `Layout` zero; fails today because `FrameTimer` does not exist.
- `tests/Darkraise.Win32UI.Tests/Diagnostics/FrameTimerTests.cs::ThreePasses_Accumulate_ThenClear` (unit): given three outermost scopes lasting 10, 20 and 30 ms, then a frame, asserts `LayoutPasses` 3 and `Layout` equal to Elapsed(0, 10) + Elapsed(0, 20) + Elapsed(0, 30); asserts the next frame, with no scope before it, has `Layout` `TimeSpan.Zero` and `LayoutPasses` 0; fails today because `FrameTimer` does not exist.
- `tests/Darkraise.Win32UI.Tests/Diagnostics/FrameTimerTests.cs::IsPartial_IsCarried` (unit): asserts `CompleteFrame(true).IsPartial` is true and `CompleteFrame(false).IsPartial` is false; fails today because `FrameTimer` does not exist.
- `tests/Darkraise.Win32UI.Tests/Diagnostics/FrameTimerTests.cs::TurnOn_DropsWhatCameBefore` (unit): given a timer that is off, one complete scope, a second scope during which `TurnOn()` is called, then after it a scope of 10 ms and a frame, asserts `LayoutPasses` 1 and `Layout` Elapsed(0, 10); fails today because `FrameTimer` does not exist.
- `tests/Darkraise.Win32UI.Tests/Diagnostics/FrameTimerTests.cs::SubscribedWindows_FollowsOnAndOff` (unit): with `before = FrameTimer.SubscribedWindows`, asserts the count is `before + 1` after `TurnOn()` called twice, `before` after `TurnOff()` called twice, and still `before` after `Retire()` followed by `TurnOn()`, with `IsOn` false at the end; fails today because `FrameTimer` does not exist.
- `tests/Darkraise.Win32UI.Tests/Diagnostics/DiagnosticsDocumentationTests.cs::NewPublicApi_IsDocumented` (unit): a theory over documentation ids, first row `T:Darkraise.Win32UI.Diagnostics.FrameTimings`; given `Darkraise.Win32UI.xml` beside the assembly of `Window`, asserts the member with that name has a non-empty `summary`, and for the `FrameTimings` row also seven non-empty `param` elements named `FrameNumber`, `Layout`, `LayoutPasses`, `Record`, `Paint`, `Present`, `IsPartial`; fails today because the documentation file has no such member.

- [ ] **Step 2: Run test to verify it fails**

Run: C0 `BUILD`
Expected: FAIL with CS0246 for `FrameTimer`, `FrameTimings` and `FakeClock` once `FakeClock.cs` is missing; write `FakeClock.cs` as part of the test code, then the remaining errors name only the two `src` types.

- [ ] **Step 3: Implement**

1. `FrameTimings.cs`: the record struct of C1. Its comments state, per the spec: `FrameNumber` is 1 for the first frame reported and one more each time; `Layout` is the wall time of the outermost layout passes run since the previous reported frame, and does not count a `PerformLayout` override called directly outside the counted entry points nor work that is not a layout pass (a scroll's repositioning of children); `Record` is `TimeSpan.Zero` until the scene pipeline records; `Paint` runs from `BeginDraw` to the start of `EndDraw`; `Present` is the `EndDraw` call and includes Direct2D's command flush until presentation has its own call; both are CPU wall time on the UI thread, not GPU time; `IsPartial` is true when the frame repainted a region and not the whole client area.
2. `FrameTimer.cs`: C2 without the `ContainerControl` overload. One static count changed with `Interlocked`, a `[ThreadStatic]` depth and a `[ThreadStatic]` field for the timer the open outermost scope is timing (null when that scope reads nothing). `LayoutScope` records whether it raised the depth, so `default(LayoutScope).Dispose()` does nothing. `TurnOn` clears the accumulated layout and passes; a scope open at that moment is not timed because its entry read nothing.
3. No change to any other file. `Darkraise.Win32UI` must still build with 0 warnings.

- [ ] **Step 4: Run test to verify it passes**

Run: C0 `BUILD`, then C0 `RUN` with `Darkraise.Win32UI.Tests.Diagnostics.FrameTimerTests` and with `Darkraise.Win32UI.Tests.Diagnostics.DiagnosticsDocumentationTests`
Expected: PASS, 8 tests and 1 test.

- [ ] **Step 5: Commit**

`git commit -m "feat(win32ui): add the frame timer"` (A1 to A5 and A7 at the timer; register row 1).

### Task 2: Window.FrameTimed and the paint wiring

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/Window.cs` (the event beside `public event Action<int, int>? Resized;`, `HandleRetainedPaint`, `UnsubscribeFromAmbientChanges`)
- Test: `tests/Darkraise.Win32UI.Tests/Diagnostics/WindowFrameTimedTests.cs`
- Test: `tests/Darkraise.Win32UI.Tests/Diagnostics/DiagnosticsDocumentationTests.cs`

**Interfaces:**
- Consumes: C1, C2, `FakeClock`.
- Produces: C3.

**Items:** 1

**Depends on:** Task 1

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

Before any edit, run C0 `BUILD` and C0 `RUN` with `Darkraise.Win32UI.Tests.WindowPendingInvalidationTests` and with `Darkraise.Win32UI.Tests.PartialPaintTests`, and note each class's total and failed counts: they are Step 4's guards.

`WindowFrameTimedTests` carries `[Collection("ThemeManager")]`. Each test makes `new Window()` (never shown), sets `window.FrameTimer.Clock = clock.Read`, and removes its handlers in `finally`.

- `tests/Darkraise.Win32UI.Tests/Diagnostics/WindowFrameTimedTests.cs::Frame_RaisesTheEventOnce_WithConsecutiveNumbers` (unit): given one handler collecting into a list and a `FakeClock` with `Now` 1000 and `Step` 7, two calls of `TimeFrameForTest(false)`, asserts the list holds exactly two values, `new FrameTimings(1, TimeSpan.Zero, 0, TimeSpan.Zero, Elapsed(1000, 1007), Elapsed(1007, 1014), false)` and one with `FrameNumber` 2, `Paint` Elapsed(1021, 1028) and `Present` Elapsed(1028, 1035); fails today because `Window` has no `FrameTimed`, `FrameTimer` or `TimeFrameForTest`.
- `tests/Darkraise.Win32UI.Tests/Diagnostics/WindowFrameTimedTests.cs::NoSubscriber_ReadsNothingAndRaisesNothing` (unit): given no handler, `TimeFrameForTest(false)`; then a handler added and removed, and `TimeFrameForTest(false)` again; asserts `clock.Reads` is 0 both times, the removed handler was never called and `window.FrameTimer.IsOn` is false; fails today because the members do not exist.
- `tests/Darkraise.Win32UI.Tests/Diagnostics/WindowFrameTimedTests.cs::IsPartial_FollowsTheFrame` (unit): asserts the value raised by `TimeFrameForTest(true)` has `IsPartial` true and the one raised by `TimeFrameForTest(false)` has it false; fails today because the members do not exist.
- `tests/Darkraise.Win32UI.Tests/Diagnostics/WindowFrameTimedTests.cs::Subscribers_AreCountedPerWindow` (unit): with `before = FrameTimer.SubscribedWindows`, asserts the count is `before + 1` after two handlers are added to one window, `before + 1` after one is removed, and `before` after the other is removed; fails today because the members do not exist.
- `tests/Darkraise.Win32UI.Tests/Diagnostics/WindowFrameTimedTests.cs::TornDownWindow_LeavesTheCount` (unit): given a window with one handler, `window.UnsubscribeFromAmbientChanges()`, asserts `FrameTimer.SubscribedWindows` is back to its value before the handler, stays there when the handler is then removed, and stays there when another handler is added; fails today because `UnsubscribeFromAmbientChanges` is private and does not retire the timer.
- Extend `tests/Darkraise.Win32UI.Tests/Diagnostics/DiagnosticsDocumentationTests.cs::NewPublicApi_IsDocumented` with the row `E:Darkraise.Win32UI.Controls.Window.FrameTimed`: asserts a non-empty `summary`; fails today because the event does not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: C0 `BUILD`
Expected: FAIL with CS1061 or CS0122 for `FrameTimed`, `FrameTimer`, `TimeFrameForTest` and `UnsubscribeFromAmbientChanges`.

- [ ] **Step 3: Implement**

1. The event of C3 with a private backing delegate field. `add`: combine, and when the field was null call `FrameTimer.TurnOn()`. `remove`: remove, and when the field becomes null call `FrameTimer.TurnOff()`. Its XML comment says: the counter is on exactly while the event has a subscriber; the event is raised on the UI thread once per painted frame, after the paint has ended; the handler's own time is in no counter; a handler that invalidates or lays out the window causes the next frame; popup windows report nothing.
2. `private void ReportFrame(bool isPartial)`: `FrameTimer.CompleteFrame(isPartial)` and invoke the field. `TimeFrameForTest` as C3 says.
3. `HandleRetainedPaint`: read the field once (`bool timed = <field> is not null`) inside the branch that paints. When timed: `FrameTimer.BeginPaint()` immediately before `rt.BeginDraw()`, `FrameTimer.EndPaint()` immediately before `rt.EndDraw(out _, out _)`, `FrameTimer.EndPresent()` immediately after it returns, and `ReportFrame(kind == PaintKind.Partial)` after the method's final `NativeMethods.EndPaint(Handle, in ps)`, so a handler that throws leaves no update region unvalidated. The `PaintKind.None` early return reports nothing. A frame whose `EndDraw` failed or lost the device is still reported; the device-loss branch is unchanged. With no subscriber the method reads no timestamp and does nothing new beyond the one field test.
4. `UnsubscribeFromAmbientChanges` becomes `internal` and calls `FrameTimer.Retire()`. Its comment about idempotence stays true: `Retire` twice is one retire.
5. `PaintCountersForTest` and every other member of `Window` are unchanged.

- [ ] **Step 4: Run test to verify it passes**

Run: C0 `BUILD`, then C0 `RUN` with `Darkraise.Win32UI.Tests.Diagnostics.WindowFrameTimedTests`, with `Darkraise.Win32UI.Tests.Diagnostics.DiagnosticsDocumentationTests` and, as guards of the paint path's neighbours, with `Darkraise.Win32UI.Tests.WindowPendingInvalidationTests` and `Darkraise.Win32UI.Tests.PartialPaintTests`
Expected: the two new classes PASS (5 tests, 2 theory rows); the two guard classes give the counts noted at the start of Step 1.

- [ ] **Step 5: Commit**

`git commit -m "feat(win32ui): report frame timings from the window"` (A1, A2, A5 at the window; register row 1).

### Task 3: Layout scopes at the layout entry points

**Files:**
- Modify: `src/Darkraise.Win32UI/Diagnostics/FrameTimer.cs` (the `ContainerControl` overload of `EnterLayout`)
- Modify: `src/Darkraise.Win32UI/Controls/Window.cs` (`ArrangeClientArea`)
- Modify: `src/Darkraise.Win32UI/Controls/ContainerControl.cs` (`PerformLayout`, `Insert`, `Remove`)
- Modify: `src/Darkraise.Win32UI/Controls/Control.cs` (`LayoutHost`, `BatchHostLayouts`)
- Test: `tests/Darkraise.Win32UI.Tests/Diagnostics/LayoutTimingTests.cs`

**Interfaces:**
- Consumes: C2, C3, `FakeClock`.
- Produces: C4 and the last overload of C2.

**Items:** 1

**Depends on:** Task 2

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 2 = 6

- [ ] **Step 1: Write the failing test**

Before any edit, run C0 `BUILD` and C0 `RUN` with `Darkraise.Win32UI.Tests.ContainerControlTests`, `Darkraise.Win32UI.Tests.StackLayoutTests` and `Darkraise.Win32UI.Tests.HostMeasureInvalidationTests`, and note each class's total and failed counts: they are Step 4's guards.

`LayoutTimingTests` carries `[Collection("ThemeManager")]`. It declares two private containers: `Probe : ContainerControl` with `public Action? OnLayout` and `public override void PerformLayout() => OnLayout?.Invoke();` (an override that does not call the base, as `Panel`'s does not), and `Plain : ContainerControl` with no override. Each test builds `new Window()`, adds its containers, sets `window.FrameTimer.Clock = clock.Read`, subscribes a collecting handler after the tree is built unless it says otherwise, and reads the result with `window.TimeFrameForTest(false)`.

- `tests/Darkraise.Win32UI.Tests/Diagnostics/LayoutTimingTests.cs::NestedHostLayout_IsOneOutermostPass` (unit): given an outer `Probe` whose `OnLayout` advances the clock 5 ms, calls `Control.LayoutHost(inner)` and advances 5 more, and an inner `Probe` whose `OnLayout` advances 20, one `Control.LayoutHost(outer)` and a frame, asserts `LayoutPasses` 1 and `Layout` Elapsed(0, 30); fails today because no layout entry point opens a scope, so `LayoutPasses` is 0.
- `tests/Darkraise.Win32UI.Tests/Diagnostics/LayoutTimingTests.cs::ThreePasses_ThenNone` (unit): given a `Probe` whose `OnLayout` advances 10 ms and three `Control.LayoutHost(probe)` calls, asserts the frame has `LayoutPasses` 3 and `Layout` three times Elapsed(0, 10), and the next frame has `LayoutPasses` 0 and `Layout` zero; fails today because `LayoutPasses` is 0.
- `tests/Darkraise.Win32UI.Tests/Diagnostics/LayoutTimingTests.cs::EachEntryPoint_IsCountedOnce` (unit): a theory, each row one action after the handler is subscribed and asserting the frame's `LayoutPasses` exactly: `Control.LayoutHost(probe)` 1; `Control.BatchHostLayouts(() => { Control.LayoutHost(probe); Control.LayoutHost(probe); })` 1; `plain.PerformLayout()` 1; `plain.Add(new Plain())` 1; `plain.Remove(child)` 1 for a child added before subscribing; `window.ArrangeForHostTest(960, 640)` on a window whose only child is a `Probe` 1; fails today because every row reports 0.
- `tests/Darkraise.Win32UI.Tests/Diagnostics/LayoutTimingTests.cs::WindowWithoutSubscriber_ReadsNoTimestamp` (unit): given two windows, the second with a handler (so the static count is not zero) and the first with none, every action of the theory above run on the first window's tree, asserts the first window's `clock.Reads` is 0 and the second window's handler, after a frame, reports `LayoutPasses` 0; passes before and after, a guard: it fails for an implementation that reads a timestamp, or credits a subscribed window, for a pass whose own window has no subscriber.
- `tests/Darkraise.Win32UI.Tests/Diagnostics/LayoutTimingTests.cs::SubscriberAddedLater_SeesOnlyLaterPasses` (unit): given two `Control.LayoutHost(probe)` calls, then the handler subscribed, then one more call and a frame, asserts `LayoutPasses` 1; fails today because `LayoutPasses` is 0.
- `tests/Darkraise.Win32UI.Tests/Diagnostics/LayoutTimingTests.cs::ContainerWithoutWindow_IsLeftAlone` (unit): given another window with a handler and a `Plain` that is in no window, `plain.Add(new Plain())` and `plain.PerformLayout()`, asserts no exception and that the other window's next frame reports `LayoutPasses` 0; fails today because the `ContainerControl` overload does not exist (the test names `FrameTimer.EnterLayout(plain)` in a third call, which must return a scope that reads nothing).

- [ ] **Step 2: Run test to verify it fails**

Run: C0 `BUILD`, then C0 `RUN` with `Darkraise.Win32UI.Tests.Diagnostics.LayoutTimingTests`
Expected: the build fails on `FrameTimer.EnterLayout(plain)` until the overload is declared; with a declaration that returns `default`, the run FAILS in `NestedHostLayout_IsOneOutermostPass`, `ThreePasses_ThenNone`, `EachEntryPoint_IsCountedOnce` and `SubscriberAddedLater_SeesOnlyLaterPasses` with `LayoutPasses` 0.

- [ ] **Step 3: Implement**

1. `FrameTimer.EnterLayout(ContainerControl host)` as C2 says: one read of the static count first; the owner window is looked up only when the per-thread depth is 0.
2. The six sites of C4, each a `using` around exactly the named call or body. In `ContainerControl.PerformLayout` the scope wraps the whole body, early returns included. In `Window.ArrangeClientArea` it wraps the whole body. In `Insert` and `Remove` it wraps only the `PerformLayout();` statement. In `LayoutHost` it wraps the `host.PerformLayout();` of the unbatched branch. In `BatchHostLayouts` it wraps each `host.PerformLayout();` of the flush loop.
3. No `PerformLayout` override changes, `Window.PerformLayout` and `FillChildren` included (they reach `ArrangeClientArea` or the base body).

- [ ] **Step 4: Run test to verify it passes**

Run: C0 `BUILD`, then C0 `RUN` with `Darkraise.Win32UI.Tests.Diagnostics.LayoutTimingTests`, and as guards with `Darkraise.Win32UI.Tests.ContainerControlTests`, `Darkraise.Win32UI.Tests.StackLayoutTests` and `Darkraise.Win32UI.Tests.HostMeasureInvalidationTests`
Expected: `LayoutTimingTests` PASS (6 tests, 6 theory rows); the guard classes give the counts noted at the start of Step 1.

- [ ] **Step 5: Commit**

`git commit -m "feat(win32ui): time the outermost layout passes"` (A3, A4, A7 through the window; register row 1).

### Task 4: MotionSettings.Override

**Files:**
- Modify: `src/Darkraise.Win32UI/Theming/MotionSettings.cs`
- Test: `tests/Darkraise.Win32UI.Tests/MotionSettingsOverrideTests.cs`
- Test: `tests/Darkraise.Win32UI.Tests/Diagnostics/DiagnosticsDocumentationTests.cs`

**Interfaces:**
- Consumes: nothing.
- Produces: C5.

**Items:** 2

**Depends on:** none

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

`MotionSettingsOverrideTests` carries `[Collection("ThemeManager")]`. Every test saves `AnimationsEnabledForTests`, and in `finally` sets `Override` to null, restores the seam and calls `InvalidateCacheForTests()`. "The system value" is read by the test itself with `NativeMethods.SystemParametersInfo(NativeConstants.SPI_GETCLIENTAREAANIMATION, 0, ref enabled, 0)`; the tests that read it are Windows only.

- `tests/Darkraise.Win32UI.Tests/MotionSettingsOverrideTests.cs::Override_IsIgnoredWhileTheTestSeamIsSet` (unit): given the assembly's baseline (the seam true) and a `Changed` counter, `Override = false`, asserts `AnimationsEnabled` is true and `Changed` was raised 0 times; fails today because `Override` does not exist.
- `tests/Darkraise.Win32UI.Tests/MotionSettingsOverrideTests.cs::Override_BeatsTheSystemSetting` (unit): given the seam cleared, the cache invalidated, `system` read and a `Changed` counter, asserts in order: `Override = !system` makes `AnimationsEnabled` equal `!system` with 1 raise; assigning `!system` again leaves 1; `Override = null` makes `AnimationsEnabled` equal `system` with 2 raises; `Override = system` leaves `AnimationsEnabled` at `system` with 2 raises; fails today because `Override` does not exist.
- `tests/Darkraise.Win32UI.Tests/MotionSettingsOverrideTests.cs::Refresh_RaisesNothingUnderAnOverride_AndStillUpdatesTheCache` (unit): given `system` read, the seam set to `!system`, `InvalidateCacheForTests()` called and `AnimationsEnabled` read once (the cache now holds `!system`), the seam then cleared without invalidating the cache, `Override = true` and a `Changed` counter started after that, asserts `Refresh()` raises 0 times and `AnimationsEnabled` is true; then `Override = null` and asserts `AnimationsEnabled` equals `system`; fails today because `Override` does not exist (and, written against today's `Refresh`, the cache flip would raise `Changed`).
- Extend `tests/Darkraise.Win32UI.Tests/Diagnostics/DiagnosticsDocumentationTests.cs::NewPublicApi_IsDocumented` with the row `P:Darkraise.Win32UI.Theming.MotionSettings.Override`: asserts a non-empty `summary`; fails today because the property does not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: C0 `BUILD`
Expected: FAIL with CS0117 for `MotionSettings.Override`.

- [ ] **Step 3: Implement**

1. `Override` as C5 says. `AnimationsEnabled` returns `Override` when the seam is null and `Override` is set, and otherwise the cached read exactly as today (`_animationsEnabled ??= ReadFromOs()`).
2. The setter computes the effective value before and after the assignment and raises `Changed` once when they differ.
3. `Refresh` reads the next value into the cache as today and raises `Changed` only when the effective value before and after differ; with no override and no seam change this is today's behaviour.
4. `ReadFromOs`, `InvalidateCacheForTests`, `Clamp` and the seam are unchanged. The property's XML comment says: null follows the system setting; a value replaces it for the process; it exists so that a run on a machine with animations switched off (a Windows Server runner) does the same work as a desktop.

- [ ] **Step 4: Run test to verify it passes**

Run: C0 `BUILD`, then C0 `RUN` with `Darkraise.Win32UI.Tests.MotionSettingsOverrideTests`, `Darkraise.Win32UI.Tests.MotionSettingsTests`, `Darkraise.Win32UI.Tests.WindowMotionSettingsTests` and `Darkraise.Win32UI.Tests.Diagnostics.DiagnosticsDocumentationTests`
Expected: `Override_IsIgnoredWhileTheTestSeamIsSet`, `MotionSettingsTests` (4) and the documentation rows PASS here; the two tests that read the system value fail here with `DllNotFoundException` or `EntryPointNotFoundException` for `user32` (Windows only); `WindowMotionSettingsTests` gives the same counts as before the task.

- [ ] **Step 5: Commit**

`git commit -m "feat(win32ui): add MotionSettings.Override"` (A19; register row 2).

### Task 5: The runner project and its command line

**Files:**
- Create: `tests/Darkraise.Win32UI.Scenes/Darkraise.Win32UI.Scenes.csproj`
- Create: `tests/Darkraise.Win32UI.Scenes/Program.cs`
- Create: `tests/Darkraise.Win32UI.Scenes/RunnerArguments.cs`
- Create: `tests/Darkraise.Win32UI.Scenes/Scenes/SceneCatalog.cs`
- Modify: `Darkraise Framework.slnx` (the `/tests/` folder)
- Modify: `tests/Darkraise.Win32UI.Tests/Darkraise.Win32UI.Tests.csproj` (one `ProjectReference`)
- Test: `tests/Darkraise.Win32UI.Tests/Scenes/RunnerArgumentsTests.cs`
- Test: `tests/Darkraise.Win32UI.Tests/Scenes/ScenesProjectTests.cs`

**Interfaces:**
- Consumes: nothing.
- Produces: C6, C7 (without the header-only variable), the types of C8 with an empty `SceneCatalog.All`.

**Items:** 2

**Depends on:** none

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

Test classes of the runner live in namespace `Darkraise.Win32UI.Tests.Scenes` and find the repository root as `TokenGalleryCoverageTests` does (walk up from `AppContext.BaseDirectory` to the folder holding `Darkraise Framework.slnx`). `Program.Run` is called with `StringWriter`s and a `start` delegate that counts its calls and returns 0.

- `tests/Darkraise.Win32UI.Tests/Scenes/RunnerArgumentsTests.cs::BadArguments_ExitTwo_NamingTheArgument_BeforeAnythingStarts` (unit): a theory over `["--scene", "nope"]` (names `nope`), `["--frames", "0"]`, `["--frames", "x"]` (each names `--frames`), `["--warmup", "-1"]` (names `--warmup`), `["--json"]` (names `--json`) and `["--bogus"]` (names `--bogus`), each run through `Program.Run` (`nope` is in no catalog, so the id row needs no known ids of its own); asserts the result is 2, the error text contains the named text, `output` is empty and `start` was called 0 times; fails today because the project does not exist.
- `tests/Darkraise.Win32UI.Tests/Scenes/RunnerArgumentsTests.cs::Defaults_AndEveryOption` (unit): given `TryParse([], ["a", "b"], …)`, asserts `Scenes` is `["a", "b"]`, `Frames` null, `Warmup` 30, `Commit` and `Machine` empty, `JsonPath` null, `List` false; given `["--scene", "b,a", "--frames", "3", "--warmup", "0", "--commit", "abc", "--machine", "m", "--json", "r.json"]`, asserts `Scenes` `["b", "a"]`, `Frames` 3, `Warmup` 0, `Commit` `abc`, `Machine` `m`, `JsonPath` `r.json`; fails today because `RunnerArguments` does not exist.
- `tests/Darkraise.Win32UI.Tests/Scenes/RunnerArgumentsTests.cs::List_PrintsTheCatalogIds_AndStartsNothing` (unit): given `Program.Run(["--list"], …)`, asserts the result is 0, `output`'s lines equal `SceneCatalog.Ids` in order, `error` is empty and `start` was called 0 times; fails today because `Program.Run` does not exist. (Task 12 extends it with the five ids.)
- `tests/Darkraise.Win32UI.Tests/Scenes/ScenesProjectTests.cs::Project_ReferencesTheFrameworkOnly` (unit): given the project file parsed as XML, asserts its `ProjectReference` file names are exactly `Darkraise.csproj` and `Darkraise.Win32UI.csproj`, it has no `PackageReference`, `PublishAot`, `IsAotCompatible` and `TreatWarningsAsErrors` are each one element with value `true`, `AssemblyName` is `win32ui-scenes`, and its only `InternalsVisibleTo` is `Darkraise.Win32UI.Tests`; given the built runner assembly, asserts every referenced assembly is `Darkraise`, `Darkraise.Win32UI` or a file of the runtime directory; fails today because the project file does not exist.
- `tests/Darkraise.Win32UI.Tests/Scenes/ScenesProjectTests.cs::Win32UI_GrantsTheRunnerNoInternals` (unit): asserts the `InternalsVisibleToAttribute` names of `typeof(Window).Assembly` contain neither `win32ui-scenes` nor `Darkraise.Win32UI.Scenes`, and that `src/Darkraise.Win32UI/Darkraise.Win32UI.csproj` has exactly one `InternalsVisibleTo`, `Darkraise.Win32UI.Tests`; passes before and after, a guard (A22's second half).
- `tests/Darkraise.Win32UI.Tests/Scenes/ScenesProjectTests.cs::Solution_ListsTheRunner` (unit): asserts `Darkraise Framework.slnx` has a `Project` whose `Path` is `tests/Darkraise.Win32UI.Scenes/Darkraise.Win32UI.Scenes.csproj`; fails today because it has none.

- [ ] **Step 2: Run test to verify it fails**

Run: C0 `BUILD`
Expected: FAIL with CS0246 for `RunnerArguments`, `Program` and `SceneCatalog` (the reference does not exist yet).

- [ ] **Step 3: Implement**

1. The project file of C6, modelled on `tests/Darkraise.AotTests/Darkraise.AotTests.csproj` (forward-slash paths).
2. `RunnerArguments.cs` and `Program.cs` as C7 says. `Program.Main` calls `Run(args, Console.Out, Console.Error, start)` with a `start` that, in this task, returns 1 after writing `no window host yet` to the error stream (Task 9 replaces it). `Run` passes `SceneCatalog.Ids` as the known ids.
3. `Scenes/SceneCatalog.cs`: the three types and `SceneTree` of C8; `All` is an empty collection expression for now.
4. One `<Project Path="tests/Darkraise.Win32UI.Scenes/Darkraise.Win32UI.Scenes.csproj" />` line in the solution's `/tests/` folder, after the `Darkraise.Win32UI.Tests` line; one `<ProjectReference Include="..\Darkraise.Win32UI.Scenes\Darkraise.Win32UI.Scenes.csproj" />` in the test project, beside its other references (that file uses backslashes).

- [ ] **Step 4: Run test to verify it passes**

Run: C0 `BUILD`, then C0 `RUN` with `Darkraise.Win32UI.Tests.Scenes.RunnerArgumentsTests` and `Darkraise.Win32UI.Tests.Scenes.ScenesProjectTests`; then `rg --files tests/Darkraise.Win32UI.Tests/bin/Debug/net10.0-windows -g 'win32ui-scenes*'`
Expected: PASS (3 tests with 6 theory rows; 3 tests); the listing shows the runner's executable and `win32ui-scenes.dll` beside the tests.

- [ ] **Step 5: Commit**

`git commit -m "test(scenes): add the fixed-scene runner project"` (A12, A22; register row 2).

### Task 6: Statistics and the report

**Files:**
- Create: `tests/Darkraise.Win32UI.Scenes/SceneStatistics.cs`
- Create: `tests/Darkraise.Win32UI.Scenes/SceneReport.cs`
- Test: `tests/Darkraise.Win32UI.Tests/Scenes/SceneStatisticsTests.cs`
- Test: `tests/Darkraise.Win32UI.Tests/Scenes/SceneReportTests.cs`

**Interfaces:**
- Consumes: C1, C6.
- Produces: C10.

**Items:** 2

**Depends on:** Task 1, Task 5

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 0 = 5

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Win32UI.Tests/Scenes/SceneStatisticsTests.cs::MedianAndPercentiles` (unit): a theory; for the values 1 to 10 asserts `Median` 5.5, `Percentile(…, 10)` 1 and `Percentile(…, 90)` 9; for 1 to 5 asserts 3, 1 and 5; for the unsorted `[5, 1, 4, 2, 3]` asserts 3, 1 and 5; for the single value `[7]` asserts 7, 7 and 7; fails today because `SceneStatistics` does not exist.
- `tests/Darkraise.Win32UI.Tests/Scenes/SceneReportTests.cs::FromFrames_SummarisesInMilliseconds` (unit): given three `FrameTimings` whose `Layout` is 1, 2 and 3 ms, `Paint` 4, 5 and 6 ms, `Present` 1 ms each, `Record` zero, `LayoutPasses` 1, 1 and 2, `IsPartial` true, true and false, actions of 2, 2 and 4 ms, id `cards-50`, controls 10 and warm-up 30, asserts `Frames` 3, `Layout` `new Summary(2, 1, 3)`, `Paint` `new Summary(5, 4, 6)`, `Present` `new Summary(1, 1, 1)`, `Record` `new Summary(0, 0, 0)`, `Frame` `new Summary(8, 6, 10)`, `Action` `new Summary(2, 2, 4)`, `LayoutPasses` 1, `PartialShare` 0.667 and `LayoutShare` 0.75; the same input with id `animation` gives `LayoutShare` null; fails today because `SceneResult` does not exist.
- `tests/Darkraise.Win32UI.Tests/Scenes/SceneReportTests.cs::Json_HoldsTheSchema_AndReadsBack` (unit): given a report with a full header and two scenes (one from `FromFrames`, one from `Failure("list-scroll", "boom")`) written with `ReportJson.Write` to a temporary file, asserts through `JsonDocument` that `schema` is the number 1, that `build`, `machine`, `commit`, `clientWidth`, `clientHeight` and `scale` hold the header's values, that the first scene has `frames`, `warmup`, `controls` and, under each of `layout`, `record`, `paint`, `present`, `frame` and `action`, the numbers `median`, `p10` and `p90`, that the second scene has `failed` true, `error` `boom` and `layout` null; and asserts `ReportJson.Read` returns a header equal to the written one and scenes equal element by element; fails today because `ReportJson` does not exist.
- `tests/Darkraise.Win32UI.Tests/Scenes/SceneReportTests.cs::Text_PrintsTheHeaderAndTheRows` (unit): given a header with build `jit`, asserts `WriteHeader(…, withWindow: false)` prints the lines `build: jit` and `figures from a JIT build do not count` and no line starting `client:` or `scale:`, and with `withWindow: true` and build `nativeaot` prints `build: nativeaot`, `client: 960x640 px` and no JIT line; asserts `WriteScene` of the `FromFrames` result above prints exactly the line `cards-50 controls=10 frames=3 warmup=30 layout=2.000/1.000/3.000 record=0.000/0.000/0.000 paint=5.000/4.000/6.000 present=1.000/1.000/1.000 frame=8.000/6.000/10.000 action=2.000/2.000/4.000 passes=1.0 partial=0.667 layout/action=0.750`, that the same result with id `animation` prints the same fields without `layout/action=`, and of the failure prints exactly `FAILED list-scroll: boom`; fails today because `ReportTable` does not exist.
- `tests/Darkraise.Win32UI.Tests/Scenes/SceneReportTests.cs::CurrentBuild_IsJitUnderTheTestHost` (unit): asserts `ReportHeader.CurrentBuild()` is `jit`; fails today because `ReportHeader` does not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: C0 `BUILD`
Expected: FAIL with CS0246 or CS0103 for `SceneStatistics`, `SceneResult`, `ReportJson`, `ReportTable` and `ReportHeader`.

- [ ] **Step 3: Implement**

1. `SceneStatistics` as C10 says, on a sorted copy of its input.
2. `SceneReport.cs`: the records, `FromFrames` (each summary is median, 10th and 90th percentile of the per-frame values in milliseconds, each rounded to three decimals with `Math.Round(value, 3)`; `Frame` is per frame the sum of the four counters; `PartialShare` the share of frames with `IsPartial`, rounded to three decimals; `LayoutPasses` the median of the passes; `LayoutShare` per frame `Layout / action`, 0 for an action of zero, median rounded to three decimals, only when the id is `cards-50`), `Failure`, `CurrentBuild`, `ReportJson` and `ReportTable` with the exact strings of C10.
3. The JSON context is a `partial class` deriving from `JsonSerializerContext` with `[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]` and `[JsonSerializable]` for the document type. The document on disk is flat (the header's fields at the top level beside `schema` and `scenes`), so `ReportJson` maps `SceneReport` to and from a private document record. A `PublishAot` project has reflection-based JSON switched off under the JIT too, so nothing may fall back to it.
4. Numbers are written with the invariant culture everywhere.

- [ ] **Step 4: Run test to verify it passes**

Run: C0 `BUILD`, then C0 `RUN` with `Darkraise.Win32UI.Tests.Scenes.SceneStatisticsTests` and `Darkraise.Win32UI.Tests.Scenes.SceneReportTests`
Expected: PASS (4 theory rows; 4 tests).

- [ ] **Step 5: Commit**

`git commit -m "test(scenes): add the statistics and the report"` (A11, A13; register row 2).

### Task 7: The scene loop and its failures

**Files:**
- Create: `tests/Darkraise.Win32UI.Scenes/ISceneHost.cs`
- Create: `tests/Darkraise.Win32UI.Scenes/SceneRunner.cs`
- Test: `tests/Darkraise.Win32UI.Tests/Scenes/SceneRunnerTests.cs`

**Interfaces:**
- Consumes: C1, C8, C10.
- Produces: C9.

**Items:** 2

**Depends on:** Task 5, Task 6

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 0 = 5

- [ ] **Step 1: Write the failing test**

`SceneRunnerTests` declares a private `FakeHost : ISceneHost`: `LogicalClientSize` settable (default 960 by 640); it records `Mount`, `Unmount` and each `Advance` duration; `Paint` returns `new FrameTimings(n, 1 ms, 1, zero, 2 ms, 1 ms, false)` with `n` counting up from 1 across the whole run, unless a `Func<int, FrameTimings?> Script` (given the call's index) says otherwise. Scenes are `new SceneDefinition(id, 2, () => new BuiltScene(new Panel(), step))` with a counting `step`. Options are `new RunOptions(null, 1, jsonPath, TimeSpan.FromSeconds(300))` unless a row changes them.

- `tests/Darkraise.Win32UI.Tests/Scenes/SceneRunnerTests.cs::HealthyScenes_ReportAndExitZero` (unit): given scenes `a` and `b`, asserts the result is 0; each scene's step ran 3 times with indices 0, 1 and 2; the host saw, per scene, one `Mount`, one `Advance` of 1 second followed by three of 15 milliseconds, and one `Unmount`; the output has a row holding `a` and a row holding `b` and no `FAILED` line; the JSON file read back holds both scenes with `Failed` false, `Frames` 2 and `Warmup` 1; fails today because `SceneRunner` does not exist.
- `tests/Darkraise.Win32UI.Tests/Scenes/SceneRunnerTests.cs::FailedScene_IsNamed_HasNoFigures_AndTheNextStillReports` (unit): a theory, each row breaking scene `a` only and asserting: the result is 1; the output has a line starting `FAILED a: ` that contains the row's text and no other line holding figures for `a`; the JSON entry of `a` has `Failed` true and every summary null; `Unmount` was called for `a`; scene `b` reports with `Failed` false. Rows: `Paint` returns null on `a`'s second measured frame (text `FrameTimings`); a measured frame whose `FrameNumber` skips one (text `FrameNumber`); a measured frame with `Paint` zero (text `Paint`); with `Present` zero (text `Present`); with `Record` of 1 ms (text `Record`); `a`'s step throws `InvalidOperationException("boom")` (text `boom`); `a`'s `Build` throws `InvalidOperationException("no build")` (text `no build`); fails today because `SceneRunner` does not exist.
- `tests/Darkraise.Win32UI.Tests/Scenes/SceneRunnerTests.cs::WrongClientArea_FailsEveryScene` (unit): given `LogicalClientSize` 800 by 600, asserts the result is 1, both scenes print `FAILED <id>: ` with a message containing `960 by 640` and `800 by 600`, no scene was built or mounted, and both JSON entries have `Failed` true; fails today because `SceneRunner` does not exist.
- `tests/Darkraise.Win32UI.Tests/Scenes/SceneRunnerTests.cs::SceneOverItsLimit_FailsWithFramesAndSeconds` (unit): given `SceneLimit` of zero, asserts scene `a` fails with a message containing `0 frames` and `seconds`, and the result is 1; fails today because `SceneRunner` does not exist.
- `tests/Darkraise.Win32UI.Tests/Scenes/SceneRunnerTests.cs::Json_IsWrittenAsEachSceneEnds` (unit): given scene `b` whose `Build` reads the JSON file, asserts that read already holds scene `a`; fails today because `SceneRunner` does not exist.
- `tests/Darkraise.Win32UI.Tests/Scenes/SceneRunnerTests.cs::FramesOption_ReplacesEveryCount` (unit): given `Frames` 5 and warm-up 0 in the options, asserts each step ran 5 times and each JSON entry has `Frames` 5 and `Warmup` 0; fails today because `SceneRunner` does not exist.
- `tests/Darkraise.Win32UI.Tests/Scenes/SceneRunnerTests.cs::AdvanceIsTheAction_WhenTheSceneSaysSo` (unit): given a scene built with `ActionIsAdvance: true` and a host whose `Advance` of 15 ms sleeps 20 ms while its step does nothing, asserts the scene's `Action.Median` is at least 15; given the same scene with `ActionIsAdvance: false`, asserts it is below 15; fails today because `SceneRunner` does not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: C0 `BUILD`
Expected: FAIL with CS0246 for `ISceneHost`, `SceneRunner` and `RunOptions`.

- [ ] **Step 3: Implement**

1. `ISceneHost.cs` as C9.
2. `SceneRunner.Run`, per scene, in this order: when `host.LogicalClientSize` is not 960 by 640, the scene fails with `the client area is <w> by <h> logical pixels, not 960 by 640` and nothing is built. Otherwise start a `Stopwatch`; `Build()`; `SceneTree.Count(root)`; `host.Mount(root)`; settle with `host.Advance(1 s)` and `host.Paint()` (its result is not checked); then warm-up plus measured frames, each: time `built.Step(index)`, time `host.Advance(15 ms)`, `host.Paint()`. The action time is the step's, or the advance's when `ActionIsAdvance`. A frame for which `Paint` returns null fails the scene (`frame <n> raised no FrameTimings`), warm-up frames included. For a measured frame also: `FrameNumber` must be one more than that of the paint before it in this scene (the last warm-up frame, or the settle paint when the warm-up is 0; the check is skipped only when that settle paint returned null), `Paint` and `Present` greater than zero and `Record` zero; each failure message names the counter and the frame. Before each frame, the first included, an elapsed time of `SceneLimit` or more fails the scene with `stopped after <n> frames and <s> seconds` (`n` counts measured frames finished). An exception fails the scene with its message. In `finally`, when the root was mounted: `host.Unmount()`, then `GC.Collect()` and `GC.WaitForPendingFinalizers()`.
3. As each scene ends: `ReportTable.WriteScene` to `output`, and when `JsonPath` is set the whole report so far is written again with `ReportJson.Write`. The header is written once before the first scene with `withWindow: true`.
4. The result is 1 when any scene failed, otherwise 0. The loop pumps no messages and creates no window: everything it touches is the host.

- [ ] **Step 4: Run test to verify it passes**

Run: C0 `BUILD`, then C0 `RUN` with `Darkraise.Win32UI.Tests.Scenes.SceneRunnerTests`
Expected: PASS (6 tests and 7 theory rows). `new Panel()` needs no window; if a row fails here with `DllNotFoundException`, replace the panel in the test by a bare `ContainerControl` subclass.

- [ ] **Step 5: Commit**

`git commit -m "test(scenes): add the scene loop and its checks"` (A23; register row 2).

### Task 8: The cards-50 scene

**Files:**
- Create: `tests/Darkraise.Win32UI.Scenes/Scenes/CardsScene.cs`
- Modify: `tests/Darkraise.Win32UI.Scenes/Scenes/SceneCatalog.cs`
- Test: `tests/Darkraise.Win32UI.Tests/Scenes/CardsSceneTests.cs`

**Interfaces:**
- Consumes: C8.
- Produces: the `cards-50` entry of C8.

**Items:** 2

**Depends on:** Task 5

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 0 = 4

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Win32UI.Tests/Scenes/CardsSceneTests.cs::Holds50Cards_AndAtLeast1400Controls` (unit): given `CardsScene.Build()`, asserts the root is a `ScrollViewer` with one child, a `WrapPanel` with exactly 50 children, each a `Card`; `SceneTree.Count(root)` is 1,852; and `SceneCatalog.All` holds an entry with id `cards-50` and `Frames` 200; fails today because `CardsScene` does not exist.
- `tests/Darkraise.Win32UI.Tests/Scenes/CardsSceneTests.cs::BuildsTheSameTreeTwice` (unit): given two builds walked depth-first, asserts the two sequences of (type name, `Label.Text` or `Card.Header` or empty) are equal; fails today because `CardsScene` does not exist.
- `tests/Darkraise.Win32UI.Tests/Scenes/CardsSceneTests.cs::Step_AlternatesOneLabelOfCard25` (unit): given one build and the texts of all its labels, asserts that after `Step(0)` exactly one label's text differs, that label is a descendant of the panel's child at index 24 and its new text is longer than 40 characters; and that after `Step(1)` every text equals the first reading; fails today because `CardsScene` does not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: C0 `BUILD`
Expected: FAIL with CS0103 for `CardsScene`.

- [ ] **Step 3: Implement**

1. `CardsScene.Build()`: a `ScrollViewer` holding one `WrapPanel` (`HSpacing` and `VSpacing` 12) holding 50 cards. Card `n` (1 to 50) is a `Card` with `Header` `Card <n>` and `Width` 296, holding nine rows; row `r` (1 to 9) is a `Panel` with `Layout = new StackLayout(Orientation.Horizontal, 8)` holding an `Icon` (`Kind` chosen from a fixed array of nine `IconKind` values by `r`), a `Label` with text `Field <r>` and a `Label` with text `Value <n>.<r>`. That is 37 controls a card and 1,852 in all with the panel and the viewer.
2. The step: the value label of row 1 of card 25 gets a fixed 60-character string when the frame index is even and its original text when it is odd.
3. Add the catalog line `new SceneDefinition("cards-50", 200, CardsScene.Build),` (the form C8 fixes).

- [ ] **Step 4: Run test to verify it passes**

Run: C0 `BUILD`, then C0 `RUN` with `Darkraise.Win32UI.Tests.Scenes.CardsSceneTests` and `Darkraise.Win32UI.Tests.Scenes.RunnerArgumentsTests`
Expected: PASS (3 tests; the list test now prints one id). If building the tree needs `d2d1` here, the three tests are Windows only.

- [ ] **Step 5: Commit**

`git commit -m "test(scenes): add the 50-card scene"` (A9 for `cards-50`; register row 2).

### Task 9: The application, the window host and the header-only run

**Files:**
- Create: `tests/Darkraise.Win32UI.Scenes/ScenesApp.cs`
- Create: `tests/Darkraise.Win32UI.Scenes/WindowSceneHost.cs`
- Create: `tests/Darkraise.Win32UI.Scenes/Native.cs`
- Create: `tests/Darkraise.Win32UI.Scenes/README.md`
- Modify: `tests/Darkraise.Win32UI.Scenes/Program.cs` (`Main`'s `start`)
- Test: `tests/Darkraise.Win32UI.Tests/Scenes/ScenesProcessTests.cs`

**Interfaces:**
- Consumes: C3, C5, C7, C8, C9, C10.
- Produces: the runnable executable of C7, the header-only variable included.

**Items:** 2

**Depends on:** Task 2, Task 4, Task 7, Task 8

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

`ScenesProcessTests` starts the runner copied beside the tests (`win32ui-scenes.exe` on Windows, `win32ui-scenes` elsewhere, under `AppContext.BaseDirectory`) as `tests/Darkraise.Tests/Testing/Containment/FixtureProcess.cs` starts its fixture: redirected output and error, `UseShellExecute` false, a 60-second limit after which the process tree is killed and the test fails.

- `tests/Darkraise.Win32UI.Tests/Scenes/ScenesProcessTests.cs::HeaderOnly_ReportsTheJitBuild_AndOpensNothing` (integration): given the child started with `DARKRAISE_SCENES_HEADER_ONLY=1` and the arguments `--machine test --commit abc --json <a temporary path>`, asserts exit code 0, standard output holding the lines `build: jit`, `figures from a JIT build do not count`, `machine: test` and `commit: abc` and no line starting `client:`, and that the temporary path does not exist afterwards; fails today because `Main`'s `start` prints `no window host yet` and returns 1.
- `tests/Darkraise.Win32UI.Tests/Scenes/ScenesProcessTests.cs::HeaderOnly_LeavesArgumentHandlingAlone` (integration): given the same variable, asserts `--bogus` exits 2 with `--bogus` on standard error and an empty standard output, and `--list` exits 0 printing exactly `SceneCatalog.Ids`, one per line; passes before and after, a guard that the variable is read only after the arguments are accepted and never for `--list`.

- [ ] **Step 2: Run test to verify it fails**

Run: C0 `BUILD`, then C0 `RUN` with `Darkraise.Win32UI.Tests.Scenes.ScenesProcessTests`
Expected: `HeaderOnly_ReportsTheJitBuild_AndOpensNothing` FAILS with exit code 1.

- [ ] **Step 3: Implement**

1. `Native.cs`: `internal static partial class Native` with `LibraryImport` declarations of `RedrawWindow`, `GetClientRect`, `GetWindowRect`, `SetWindowPos`, `GetSystemMetrics` and `SetCursorPos` (`user32.dll`), a `RECT` struct, and the constants it passes: `RDW_UPDATENOW = 0x0100`, `SWP_NOMOVE = 0x0002`, `SWP_NOZORDER = 0x0004`, `SWP_NOACTIVATE = 0x0010`, `SM_CXSCREEN = 0`, `SM_CYSCREEN = 1`.
2. `WindowSceneHost : ISceneHost` over the root window. Its constructor resizes the window until the client rectangle is `round(960 × DpiScale)` by `round(640 × DpiScale)` pixels: read the outer and client rectangles, call `SetWindowPos` with the outer size plus the difference and `SWP_NOMOVE | SWP_NOZORDER | SWP_NOACTIVATE`, at most three times. `LogicalClientSize` is the client rectangle divided by `DpiScale`, rounded. It parks the pointer at the bottom-right screen pixel, or at (0, 0) when that pixel is inside the window, as `CaptureHarness.ParkPointer` does. It subscribes one handler to `window.FrameTimed` that stores the value. `Paint()` clears the stored value, calls `RedrawWindow(handle, 0, 0, RDW_UPDATENOW)` and returns what was stored. `Advance` is `AnimationClock.Advance(window, duration)`; `Mount` is `window.Add(root)`; `Unmount` is `window.Remove(root)`.
3. `ScenesApp : DarkraiseApplication`: `ConfigureServices` registers nothing; `Configure` sets `ApplicationName` `win32ui-scenes`, `Theme` `AppTheme.Dark`, `Surface` `SurfacePalette.Neutral`, `PersistTheme` false, `WindowWidth` 960, `WindowHeight` 640, `RootViewModelFactory = _ => new RootScreen()` and calls `DataTemplateBinder.RegisterAot<RootScreen, RootView>()`; `RootScreen : DarkraiseScreen` is empty and `RootView : ViewBase<RootScreen>` returns `new Panel()`. `OnStarted` queues with `MessageLoop.BeginInvoke`: build the host, complete the header (client size in pixels, `window.MonitorScale`), run `SceneRunner.Run` with the chosen scenes and `new RunOptions(arguments.Frames, arguments.Warmup, arguments.JsonPath, TimeSpan.FromSeconds(300))`, catch any exception as exit code 1 with its text on the error stream, then `MessageLoop.Exit(code)`.
4. `Program.Main`'s `start`: build the header that needs no window (`ReportHeader.CurrentBuild()`, the machine and commit arguments, `Environment.OSVersion.VersionString`, the `PROCESSOR_IDENTIFIER` environment variable or an empty string, `Environment.ProcessorCount`, and whether `DRUI_SOFTWARE_RENDER` is `1` or `true`). When `DARKRAISE_SCENES_HEADER_ONLY` is `1`: `ReportTable.WriteHeader(…, withWindow: false)` and return 0. Otherwise call `AnimationClock.Pin()`, set `MotionSettings.Override = true`, run `new ScenesApp(arguments, header).RunAot([])` and return `Environment.ExitCode`.
5. `README.md` (short): what the runner is, the command line of C7 with its exit codes, the five scene ids, the header-only variable and that it exists for the suite's child-process test, and that figures count only from a NativeAOT build run through `tools/scenes.sh`.
6. No test of this task opens a window; the window host is checked by Task 10's dispatch.

- [ ] **Step 4: Run test to verify it passes**

Run: C0 `BUILD`, then C0 `RUN` with `Darkraise.Win32UI.Tests.Scenes.ScenesProcessTests`
Expected: PASS (2 tests). If the child cannot start on this host, the two tests are Windows only and the build with 0 warnings (the AOT and trim analyzers run in it) is this task's local check.

- [ ] **Step 5: Commit**

`git commit -m "test(scenes): run the scenes in a real window"` (A24; register row 2).

### Task 10: tools/scenes.sh, the scenes dispatch and the first runs

**Files:**
- Create: `tools/scenes.sh` (mode 100755)
- Modify: `.github/workflows/ci.yml` (the dispatch inputs, the concurrency group, the `portable` job's `if`, a new job `scenes`)
- Modify: `tools/tests/test_workflows.py` (`CONCURRENCY_GROUP`, `PORTABLE_SKIP`)
- Modify: `tools/tests/test_fuzz_harness_acceptance.py` (the same two constants)
- Test: `tools/tests/test_scenes.py`

**Interfaces:**
- Consumes: C7, C14.
- Produces: C11 (without `--keep` and `--from`), C13.

**Items:** 2

**Depends on:** Task 3, Task 9

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

Before any edit, run C0 `TOOLS test_workflows`, C0 `TOOLS test_fuzz_harness_acceptance` and C0 `TOOLS test_aot_matrix_acceptance` and note the failing test names, if any: they are Step 4's comparison.

`test_scenes.py` imports the workflow helpers of `test_workflows.py` (`read`, `top_level_block`, `jobs`, `job_value`, `steps`, `step_script`) and `eval_condition` of `test_aot_matrix_acceptance.py` through `sys.path.insert(0, HERE)`, as `test_aot_matrix_acceptance.py` does. Script tests run `["bash", SCRIPT, *args]` with a `PATH` that starts with a temporary directory holding a `dotnet` stub that appends its arguments to a log file.

- `tools/tests/test_scenes.py::ScenesScriptTests::test_off_windows_refuses_and_builds_nothing` (integration): for each of the argument lists `[]`, `["cards-50", "--frames", "3"]`, `["--jit"]` and `["--out", <a temporary directory>]`, asserts the exit code is 2, standard error contains `scenes=true`, and the stub's log does not exist; fails today because `tools/scenes.sh` does not exist.
- `tools/tests/test_scenes.py::ScenesScriptTests::test_bad_usage_exits_2` (integration): asserts `["--bogus"]` and `["--frames"]` exit 2 with the option's text on standard error and no stub call; fails today because the script does not exist.
- `tools/tests/test_scenes.py::ScenesScriptTests::test_script_is_executable_and_parses` (unit): asserts `bash -n tools/scenes.sh` exits 0 and `git ls-files -s tools/scenes.sh` starts with `100755`; fails today because the script does not exist.
- `tools/tests/test_scenes.py::ScenesWorkflowTests::test_inputs` (unit): asserts the `on` block declares `scenes` with `type: boolean` and `default: false`, and `scenes_args` with `type: string` and `default: ''`; fails today because neither input exists.
- `tools/tests/test_scenes.py::ScenesWorkflowTests::test_job_runs_alone_on_windows` (unit): asserts job `scenes` has `if` equal to `github.event_name == 'workflow_dispatch' && inputs.scenes`, `runs-on` `windows-latest` and `timeout-minutes` `60`; that its first step has `if: ${{ inputs.windows || inputs.macos || inputs.corpus || inputs.references != '' || inputs.bench || inputs.fuzz != '' || inputs.aot }}`, `shell: bash`, and a script holding `::error::scenes runs alone: unset windows, macos, corpus, references, bench, fuzz and aot` and the line `exit 1`; that `eval_condition` of the job's `if` is false for a push and for a dispatch without `scenes`, and true for a dispatch with `scenes` true; fails today because the job does not exist.
- `tools/tests/test_scenes.py::ScenesWorkflowTests::test_arguments_reach_the_script_through_the_environment` (unit): asserts every line of the job that mentions `inputs.scenes_args` is exactly `SCENES_ARGS: ${{ inputs.scenes_args }}`; that the step after the checkout holds that line and a script containing `^([a-z0-9][a-z0-9-]*(,[a-z0-9][a-z0-9-]*)*)?( ?--frames [0-9]+)?$` (a scene id starts with a letter or a digit, so no option passes as an id); and that this pattern, compiled in the test, accepts `""`, `cards-50`, `code-edit-10mb,grid-sort-100k --frames 3` and `--frames 3` and refuses `--out x`, `--keep`, `--jit`, `a;b` and `$(x)`; fails today because the job does not exist.
- `tools/tests/test_scenes.py::ScenesWorkflowTests::test_fixed_scenes_step_and_upload` (unit): asserts the job has exactly one step named `Fixed scenes`, with `shell: bash`, the env line above and a script that runs `tools/scenes.sh` with `--out "$RUNNER_TEMP/scenes"` as its last arguments; an upload step using `actions/upload-artifact@v4` with `if: always()`, `name: scenes-report` and `path: ${{ runner.temp }}/scenes`; and a last step that runs `dotnet build-server shutdown || true` under `if: always()`; fails today because the job does not exist.
- `tools/tests/test_scenes.py::ScenesWorkflowTests::test_nothing_runs_it_on_a_push` (unit): asserts the concurrency group contains `${{ inputs.scenes }}` and `${{ inputs.scenes_args }}`; the `portable` job's `if` contains `!inputs.scenes`; `tools/scenes.sh` is named in no job of `ci.yml` other than `scenes` and in neither `portable-tests.yml` nor `publish.yml`; fails today because the group and the condition do not name the input.
- Existing tests: `tools/tests/test_workflows.py` and `tools/tests/test_fuzz_harness_acceptance.py` assert the old group and the old `portable` condition; their constants change to C13's strings in this task, and they must pass again after it.

- [ ] **Step 2: Run test to verify it fails**

Run: C0 `TOOLS test_scenes`
Expected: FAIL (the script and the job do not exist).

- [ ] **Step 3: Implement**

1. `tools/scenes.sh`: a header comment giving the usage line of C11 and its exit codes (the form `tools/test.sh` uses, printed by `-h`); `set -uo pipefail`; `source "$(dirname "${BASH_SOURCE[0]}")/lib.sh"`; `cd` to the repository root. Parse the options (an unknown option or a missing value is exit 2 with the option on standard error). Then, when `ON_WINDOWS` is empty: print `tools/scenes.sh runs the scenes on Windows only; from here use: tools/ci-dispatch.sh --expect-step "Fixed scenes" scenes=true` on standard error and exit 2, before any `dotnet` call.
2. On Windows: the machine is `hosted` when `GITHUB_ACTIONS` is `true`, otherwise the `--machine` value. Without `--jit`: `timeout 1500 dotnet publish tests/Darkraise.Win32UI.Scenes/Darkraise.Win32UI.Scenes.csproj -c Release -r win-x64 -o artifacts/scenes-bin "${BUILD_FLAGS[@]}" -m:2 -v q -nologo` (a trim or AOT warning is an error through the project's settings; a failure calls `build_server_shutdown` and exits 1) and the executable is `artifacts/scenes-bin/win32ui-scenes.exe` (outside `--out`, so the uploaded directory holds only `scenes.json` and `scenes.txt`; `artifacts/` is git-ignored). With `--jit`: `timeout 1200 dotnet build` of the project in Release and the executable is `tests/Darkraise.Win32UI.Scenes/bin/Release/net10.0-windows/win32ui-scenes.exe`. Then `build_server_shutdown`.
3. Run (after `mkdir -p "$OUT"`): `timeout 1800 "$EXE" [--scene <ids>] [--frames <n>] --commit "$(git rev-parse HEAD)" --machine "$MACHINE" --json "$(winpath "$OUT/scenes.json")" | tee "$OUT/scenes.txt"`, taking the runner's code from `PIPESTATUS`; on 124 print `the runner was ended by the timeout after 1800 seconds` on standard error. Exit with the runner's code.
4. `ci.yml`: the two inputs after `aot`; the group and the `portable` condition of C13 (the comment above the group gains a clause saying a scenes dispatch has its own group). The job `scenes`, after the `aot` job: the refusal step of the test above; `actions/checkout@v4` with `lfs: false`; the validation step (`env: SCENES_ARGS`, `shell: bash`, the pattern assigned to a variable in single quotes because it holds a space, `pattern='<the pattern>'`, then `[[ "$SCENES_ARGS" =~ $pattern ]] || { echo "::error::scenes_args must be scene ids and an optional --frames N"; exit 1; }`); `actions/setup-dotnet@v4` with `dotnet-version: 10.0.x`; the step `Fixed scenes` (`shell: bash`, `env: SCENES_ARGS`, `run: tools/scenes.sh $SCENES_ARGS --out "$RUNNER_TEMP/scenes"`, unquoted on purpose so that the validated value splits into arguments); the upload (`if: always()`, `name: scenes-report`, `path: ${{ runner.temp }}/scenes`, `retention-days: 90`, `if-no-files-found: warn`); the build-server step.
5. The two constants in the two existing test files.
6. Stage the script with its mode before Step 4, because `test_script_is_executable_and_parses` reads the index: `git add tools/scenes.sh`, then `git update-index --chmod=+x tools/scenes.sh` (each its own call).

- [ ] **Step 4: Run test to verify it passes**

Run: C0 `TOOLS test_scenes`, C0 `TOOLS test_workflows`, C0 `TOOLS test_fuzz_harness_acceptance` and C0 `TOOLS test_aot_matrix_acceptance`
Expected: PASS, except the tests noted as failing at the start of Step 1 for a reason foreign to this task.

- [ ] **Step 5: Commit**

`git commit -m "chore(ci): add the fixed scenes dispatch"` (A14, A16; register row 2).

- [ ] **Step 6: Push and run the scenes dispatch (the Early CI run)**

1. C14 push, then the C14 scenes dispatch with no `scenes_args` (the catalog holds `cards-50` alone). Write `Early CI: dispatched run <id> at <sha7>` to the ledger when the run's URL is printed.
2. When it ends, download the artifact (C14) and read `scenes.txt` and `scenes.json`. Green means: the publish step raised no warning, the header says `build: nativeaot`, `machine: hosted` and a client of 960 by 640 logical pixels at the printed scale, and `cards-50` reports medians for layout, record, paint, present, frame and action. Write `Early CI: green run <id>` and, in the task's ledger line, the scale, the median frame time and `layoutShare` (A6 asks for at least 0.9 in the final run).
3. Red: write `Early CI: red run <id> — <job>/<step>` and debug with dforge:systematic-debugging before anything else; a fix is committed, pushed and dispatched again, at most three times. If the run shows that the hosted runner cannot create or paint the window (no desktop, no `WM_PAINT` for `RDW_UPDATENOW`, or a NativeAOT failure that is not this plan's code), stop: `scripts/auto-run decision add --id hosted-runner-cannot-paint --question "The hosted runner cannot run the scenes: <evidence>. Go on with the owner's machine as the only baseline (spec, Riskiest assumption)?" --options "stop and ask the owner | go on without the hosted baseline" --task 10`, and no later task starts before its ruling.
4. A `layoutShare` below 0.9 is not fixed here: record the figure and add `scripts/auto-run decision add --id a6-layout-share --question "cards-50 reports Layout / action = <x>, below A6's 0.9: <which work the counter misses>" --options "add the missing entry point as a scope site | record it and go on" --task 10`.

- [ ] **Step 7: Run the Windows suite on the same commit**

Start the C14 Windows dispatch in the background and go on to Task 11 while it runs. When it ends, read the `Win32UI tests` step as C14 says. A failing test of a class this plan added or changed (namespaces `Darkraise.Win32UI.Tests.Diagnostics` and `.Scenes`, `MotionSettingsOverrideTests`) is fixed, with its own commit, before the task then in hand is closed; any other failure is reported in that task's ledger line and not fixed.

### Task 11: The two heavy scenes and their short run

**Files:**
- Create: `tests/Darkraise.Win32UI.Scenes/Scenes/SceneData.cs`
- Create: `tests/Darkraise.Win32UI.Scenes/Scenes/CodeEditScene.cs`
- Create: `tests/Darkraise.Win32UI.Scenes/Scenes/GridSortScene.cs`
- Modify: `tests/Darkraise.Win32UI.Scenes/Scenes/SceneCatalog.cs`
- Test: `tests/Darkraise.Win32UI.Tests/Scenes/HeavySceneTests.cs`

**Interfaces:**
- Consumes: C8, C13, C14.
- Produces: `SceneData` and the `code-edit-10mb` and `grid-sort-100k` entries of C8.

**Items:** 2, 3

**Depends on:** Task 10

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 0 = 4

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Win32UI.Tests/Scenes/HeavySceneTests.cs::Source_Is10485760Characters_AndTheSameTwice` (unit): asserts `SceneData.Source().Length` is 10,485,760, that it holds more than 100,000 `'\n'` characters and no `'\r'`, and that a second call returns an ordinal-equal string; fails today because `SceneData` does not exist.
- `tests/Darkraise.Win32UI.Tests/Scenes/HeavySceneTests.cs::Rows_Are100000_AndTheSameTwice` (unit): asserts `SceneData.Rows().Count` is 100,000, the `Id` values are 1 to 100,000 in order, and a second call returns a sequence-equal list; fails today because `SceneData` does not exist.
- `tests/Darkraise.Win32UI.Tests/Scenes/HeavySceneTests.cs::GridScene_Holds100000RowsAndSixColumns` (unit): given `GridSortScene.Build()`, asserts the root is a `DataGrid` with 6 columns and an `ItemsSource` of 100,000 items, and the catalog entry `grid-sort-100k` has `Frames` 50; fails today because `GridSortScene` does not exist.
- `tests/Darkraise.Win32UI.Tests/Scenes/HeavySceneTests.cs::GridStep_SortsTheNextColumn_AlternatingDirection` (unit): given one build with a handler on `SortChanged` collecting (index of the column in `Columns`, direction), asserts steps 0 to 6 give (0, Ascending), (1, Descending), (2, Ascending), (3, Descending), (4, Ascending), (5, Descending), (0, Ascending); fails today because `GridSortScene` does not exist.
- `tests/Darkraise.Win32UI.Tests/Scenes/HeavySceneTests.cs::CodeScene_HoldsTheDocument_WithTheCaretInTheMiddle` (unit): given `CodeEditScene.Build()`, asserts the root is a `CodeDisplay` with `ReadOnly` false, `Code.Length` 10,485,760 and `CaretLine` equal to the line count divided by 2 (the line count is the number of `'\n'` characters plus one), and the catalog entry `code-edit-10mb` has `Frames` 50; fails today because `CodeEditScene` does not exist.
- `tests/Darkraise.Win32UI.Tests/Scenes/HeavySceneTests.cs::CodeStep_TypesOneCharacter` (unit): given one build, asserts `Code.Length` is 10,485,761 after `Step(0)` and 10,485,762 after `Step(1)`; fails today because `CodeEditScene` does not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: C0 `BUILD`
Expected: FAIL with CS0103 for `SceneData`, `GridSortScene` and `CodeEditScene`.

- [ ] **Step 3: Implement**

1. `SceneData.Source()`: lines of generated source built with a `StringBuilder` of capacity 10,485,760 from `new Random(20261209)`: each line is one of eight fixed statement templates with a seeded identifier and number, ended by `'\n'`; the last line is cut or padded with spaces so the length is exactly 10,485,760 and the last character is not `'\n'` (a `'\n'` the cut leaves there becomes a space), so the line count is the number of `'\n'` characters plus one. `SceneData.Rows()`: 100,000 `GridRow`s with `Id` counting from 1 and the other five fields drawn from the same seed (names and cities from fixed arrays of 32 strings, `Quantity` 0 to 999, `Price` rounded to two decimals, `Status` one of four strings).
2. `GridSortScene.Build()`: a `DataGrid` with six columns built with `DataGridColumn.Text<GridRow>` and `DataGridColumn.Number<GridRow>`, one per field of `GridRow`, each sortable, and `ItemsSource = SceneData.Rows()`. The step calls `grid.SortBy(index % 6, index % 2 == 0 ? SortDirection.Ascending : SortDirection.Descending)`.
3. `CodeEditScene.Build()`: a `CodeDisplay` with `ReadOnly = false` and `Code = SceneData.Source()`, then `GoToLine(lineCount / 2 + 1)` (the method is 1-based, `CaretLine` 0-based). The step calls `TypeText("x")`.
4. The two catalog lines, after `cards-50` for now: `new SceneDefinition("code-edit-10mb", 50, CodeEditScene.Build),` and `new SceneDefinition("grid-sort-100k", 50, GridSortScene.Build),`.

- [ ] **Step 4: Run test to verify it passes**

Run: C0 `BUILD`, then C0 `RUN` with `Darkraise.Win32UI.Tests.Scenes.HeavySceneTests`
Expected: the two `SceneData` tests PASS here; the four scene tests pass here or are Windows only.

- [ ] **Step 5: Commit**

`git commit -m "test(scenes): add the editor and grid scenes"` (A9 for the two scenes; register rows 2 and 3).

- [ ] **Step 6: Push and run the short dispatch**

1. C14 push, then the C14 scenes dispatch with `scenes_args="code-edit-10mb,grid-sort-100k --frames 3"`.
2. Green: both scenes report figures. Record in the ledger line each scene's median frame and action time and the run's whole duration, and from them the time the default 50 measured and 30 warm-up frames will take; that estimate must be below 300 seconds a scene.
3. A scene that fails on the 300-second limit, or whose estimate is above it, is not made cheaper (spec section 4): `scripts/auto-run decision add --id heavy-scene-over-limit --question "<scene> needs <s> seconds for 80 frames on the hosted runner, above the 300-second limit" --options "lower that scene's default frame count | raise the limit for that scene | report it as failed on hosted runners" --task 11`, and Task 12 waits for the ruling. Any other red run is debugged and fixed as in Task 10 Step 6.
4. A `TypeText` that inserts nothing in the real window (the scene would fail with "raised no FrameTimings") is fixed in the runner by giving the editor focus: `WindowSceneHost.Mount` calls the public `Window.SetFocus(root)` when the mounted root is a `CodeDisplay` (a control has no public focus method of its own; read 2026-12-09).

### Task 12: The list-scroll and animation scenes

**Files:**
- Create: `tests/Darkraise.Win32UI.Scenes/Scenes/ListScrollScene.cs`
- Create: `tests/Darkraise.Win32UI.Scenes/Scenes/AnimationScene.cs`
- Modify: `tests/Darkraise.Win32UI.Scenes/Scenes/SceneCatalog.cs`
- Test: `tests/Darkraise.Win32UI.Tests/Scenes/LightSceneTests.cs`
- Test: `tests/Darkraise.Win32UI.Tests/Scenes/RunnerArgumentsTests.cs`

**Interfaces:**
- Consumes: C8.
- Produces: the `list-scroll` and `animation` entries and the final order of C8.

**Items:** 2, 3

**Depends on:** Task 11

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 0 = 4

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Win32UI.Tests/Scenes/LightSceneTests.cs::ListScroll_Is2000RowsThatAllExist` (unit): given `ListScrollScene.Build()`, asserts the root is a `ScrollViewer` with one child, a `Panel` with exactly 2,000 children, each a `Panel` holding an `Icon` and two `Label`s; `SceneTree.Count(root)` is 8,002 (nothing is virtualized: every row is a control); the catalog entry `list-scroll` has `Frames` 200; fails today because `ListScrollScene` does not exist.
- `tests/Darkraise.Win32UI.Tests/Scenes/LightSceneTests.cs::ListScrollStep_Scrolls120Pixels_AndWrapsToZero` (unit): given the scene's root added to `new Window()` and laid out with `window.ArrangeForHostTest(960, 640)`, asserts `ScrollY` is 120 after `Step(0)` and 240 after `Step(1)`; then, after `ScrollTo(MaxScrollY)`, asserts the next step leaves `ScrollY` at 0; fails today because `ListScrollScene` does not exist.
- `tests/Darkraise.Win32UI.Tests/Scenes/LightSceneTests.cs::Animation_Holds60AnimatedControls` (unit): given `AnimationScene.Build()`, asserts the tree holds exactly 24 `Spinner`, 24 `ProgressBar` (every one with `IsIndeterminate` true) and 12 `Skeleton`, that `ActionIsAdvance` is true, and the catalog entry `animation` has `Frames` 200; fails today because `AnimationScene` does not exist.
- `tests/Darkraise.Win32UI.Tests/Scenes/LightSceneTests.cs::LightScenes_BuildTheSameTreeTwice` (unit): a theory over `cards-50`, `list-scroll` and `animation`; asserts two builds from the catalog give the same `SceneTree.Count` and the same depth-first sequence of type names; fails today because two of the three ids are not in the catalog.
- Extend `tests/Darkraise.Win32UI.Tests/Scenes/RunnerArgumentsTests.cs::List_PrintsTheCatalogIds_AndStartsNothing` with the assertion that the printed lines are exactly `cards-50`, `list-scroll`, `animation`, `code-edit-10mb`, `grid-sort-100k` in that order; fails today because the catalog holds three ids in another order.

- [ ] **Step 2: Run test to verify it fails**

Run: C0 `BUILD`
Expected: FAIL with CS0103 for `ListScrollScene` and `AnimationScene`.

- [ ] **Step 3: Implement**

1. `ListScrollScene.Build()`: a `ScrollViewer` holding one `Panel` with `Layout = new StackLayout(Orientation.Vertical, 0)` holding 2,000 rows; row `i` is a `Panel` with `Layout = new StackLayout(Orientation.Horizontal, 8)` and `Height` 32 holding an `Icon`, a `Label` `Row <i>` and a `Label` `Detail <i>`. The step: `int next = viewer.ScrollY + 120; viewer.ScrollTo(next > viewer.MaxScrollY ? 0 : next);`.
2. `AnimationScene.Build()`: a `WrapPanel` holding 24 `Spinner`, then 24 `ProgressBar { IsIndeterminate = true, Width = 120 }`, then 12 `Skeleton { Width = 120, Height = 16 }`; the step does nothing and the scene is built with `ActionIsAdvance: true`.
3. `SceneCatalog.All` in the final order of C8, one line an entry.

- [ ] **Step 4: Run test to verify it passes**

Run: C0 `BUILD`, then C0 `RUN` with `Darkraise.Win32UI.Tests.Scenes.LightSceneTests`, `Darkraise.Win32UI.Tests.Scenes.RunnerArgumentsTests`, `Darkraise.Win32UI.Tests.Scenes.CardsSceneTests` and `Darkraise.Win32UI.Tests.Scenes.ScenesProcessTests`
Expected: PASS here or Windows only for the tests that lay out labels; `RunnerArgumentsTests` passes here.

- [ ] **Step 5: Commit**

`git commit -m "test(scenes): add the list and animation scenes"` (A8, A9, A10; register rows 2 and 3).

### Task 13: Keeping a report

**Files:**
- Create: `tools/scenes/keep.py`
- Modify: `tools/scenes.sh` (`--keep`, `--from`)
- Test: `tools/tests/test_scenes.py`

**Interfaces:**
- Consumes: C8 (the catalog lines), C10 (the JSON), C11.
- Produces: C12 and the rest of C11.

**Items:** 2

**Depends on:** Task 12

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

The tests build a report in Python with the keys of C10: `schema` 1, `build` `nativeaot`, `machine` `hosted`, a 40-digit `commit`, and the five scenes at 200, 200, 200, 50 and 50 frames with warm-up 30, `failed` false and number summaries. They run `["bash", SCRIPT, "--keep", "--from", report]` with `DARKRAISE_SCENES_RESULTS` naming a file in a temporary directory.

- `tools/tests/test_scenes.py::ScenesKeepTests::test_keep_from_appends_one_line` (integration): asserts exit code 0 and that the results file holds exactly one line, which parses to the report; a second, different report appends a second line and leaves the first unchanged; and the stub `dotnet` was never called; fails today because the script knows no `--keep`.
- `tools/tests/test_scenes.py::ScenesKeepTests::test_keep_refusals` (integration): with `subTest` over a report with `build` `jit`; one whose `list-scroll` has `failed` true; one without `animation`; one whose `code-edit-10mb` has `frames` 3; one whose `cards-50` has `warmup` 0; one with an empty `machine`; one with `schema` 2; a file that is not JSON; a path that does not exist; asserts each exits 1, prints a line starting `keep refused: ` on standard error, and leaves the results file absent (or, appended after one good report, unchanged); fails today because the script knows no `--keep`.
- `tools/tests/test_scenes.py::ScenesKeepTests::test_keep_usage` (integration): asserts `["--from", report]` without `--keep` exits 2; `["--keep"]` without `--from` exits 2 off Windows with `scenes=true` on standard error (A14 still holds); fails today because the script knows neither option.
- `tools/tests/test_scenes.py::ScenesKeepTests::test_default_counts_match_the_catalog` (unit): given the lines of `tests/Darkraise.Win32UI.Scenes/Scenes/SceneCatalog.cs` matching `new SceneDefinition\("([a-z0-9-]+)", (\d+),`, asserts the ids and counts in file order equal `keep.py`'s `DEFAULT_FRAMES` items (`cards-50` 200, `list-scroll` 200, `animation` 200, `code-edit-10mb` 50, `grid-sort-100k` 50) and that `keep.py`'s `DEFAULT_WARMUP` is 30; fails today because `tools/scenes/keep.py` does not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: C0 `TOOLS test_scenes`
Expected: the four new tests FAIL; the tests of Task 10 still pass.

- [ ] **Step 3: Implement**

1. `tools/scenes/keep.py`: `DEFAULT_FRAMES` (an ordered mapping) and `DEFAULT_WARMUP`; `main(argv)` reads the report and refuses, with `keep refused: <reason>` and exit 1: a file it cannot read or that is not a JSON object; `schema` other than 1; `build` other than `nativeaot`; an empty `machine`; a scene with `failed` true; a scene list whose ids are not exactly the five of `DEFAULT_FRAMES`; a scene whose `frames` or `warmup` differs from the defaults. Otherwise it appends `json.dumps(report, separators=(",", ":"))` and a newline to the results file (creating it) and exits 0.
2. `tools/scenes.sh`: `--keep` and `--from FILE`. `--from` without `--keep` is exit 2. With `--keep`, before anything else: `command -v python3` or exit 2 with `--keep needs python3 on the path`. The results file is `${DARKRAISE_SCENES_RESULTS:-tests/Darkraise.Win32UI.Scenes/results.jsonl}`. `--keep --from FILE` runs `python3 tools/scenes/keep.py FILE <results>` on every system and exits with its code, building and running nothing. `--keep` alone (Windows): off GitHub Actions a missing `--machine` is exit 2; after a run that exited 0 it calls `keep.py` with `$OUT/scenes.json`; after a failed run it keeps nothing and exits with the runner's code. The off-Windows refusal stays in front of every use without `--from`.
3. The script's header comment and its `-h` text describe both options.

- [ ] **Step 4: Run test to verify it passes**

Run: C0 `TOOLS test_scenes`
Expected: PASS (every test of the module).

- [ ] **Step 5: Commit**

`git commit -m "feat(tools): keep a scenes report as a baseline"` (A15; register row 2).

### Task 14: The documentation rule for Diagnostics

**Files:**
- Modify: `src/Darkraise.Win32UI/Darkraise.Win32UI.csproj` (the `NoWarn` line)
- Modify: `.editorconfig` (a new section at its end)
- Create: `src/Darkraise.Win32UI/Diagnostics/.editorconfig`
- Modify: `src/Darkraise.Win32UI/Diagnostics/CrashDump.cs` (comments only)
- Test: `tests/Darkraise.Win32UI.Tests/Diagnostics/DiagnosticsDocumentationTests.cs`

**Interfaces:**
- Consumes: C1.
- Produces: nothing a later task consumes.

**Items:** 1, 5

**Depends on:** Task 1

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 2 = 6

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Win32UI.Tests/Diagnostics/DiagnosticsDocumentationTests.cs::DiagnosticsFolder_MakesCS1591AnError` (unit): given the repository's files, asserts `src/Darkraise.Win32UI/Diagnostics/.editorconfig` has the line `[*.cs]` followed later by `dotnet_diagnostic.CS1591.severity = error`; that no `NoWarn` element of `src/Darkraise.Win32UI/Darkraise.Win32UI.csproj` contains `CS1591` (a project-wide suppression would make the folder rule dead); and that the root `.editorconfig` has the section `[src/Darkraise.Win32UI/**.cs]` with `dotnet_diagnostic.CS1591.severity = none`; fails today because the folder has no `.editorconfig` and the project suppresses CS1591.
- `tests/Darkraise.Win32UI.Tests/Diagnostics/DiagnosticsDocumentationTests.cs::EveryPublicDeclarationOfTheFolder_IsDocumented` (unit): given the exported types of `typeof(Window).Assembly` whose namespace is `Darkraise.Win32UI.Diagnostics` and the documentation file, asserts the set of types contains `CrashDump`, `DumpKind` and `FrameTimings`, and that a member with a non-empty `summary` exists for each type (`T:`), each public field (`F:`, the enum members included), each public property that is not compiler-generated (`P:`), and, for each public method name of a type, as many `M:<type>.<name>` members (the name followed by `(` or the end of the id) as the type declares public overloads of that name, compiler-generated record members left out; fails today because `F:Darkraise.Win32UI.Diagnostics.DumpKind.Normal` and `…WithDataSegs` have no member and `TryWriteSelf` has `param` elements but no `summary`.

- [ ] **Step 2: Run test to verify it fails**

Run: C0 `BUILD`, then C0 `RUN` with `Darkraise.Win32UI.Tests.Diagnostics.DiagnosticsDocumentationTests`
Expected: the two new tests FAIL as stated; the theory rows of Tasks 1, 2 and 4 pass.

- [ ] **Step 3: Implement**

1. In the project file, the line `<NoWarn>$(NoWarn);CS1591</NoWarn>` is deleted (it names nothing else).
2. At the end of the root `.editorconfig`, after the `[src/Darkraise/**.cs]` section:

   ```
   [src/Darkraise.Win32UI/**.cs]
   # Win32UI is documented per folder: a folder's own .editorconfig makes CS1591 an error.
   dotnet_diagnostic.CS1591.severity = none
   ```
3. `src/Darkraise.Win32UI/Diagnostics/.editorconfig`, two lines: `[*.cs]` and `dotnet_diagnostic.CS1591.severity = error`.
4. `CrashDump.cs`: a `<summary>` on `DumpKind.Normal` and on `DumpKind.WithDataSegs` saying what each dump holds, and a `<summary>` above `TryWriteSelf`'s existing `<param>` elements. No code changes.

- [ ] **Step 4: Run test to verify it passes**

Run: C0 `BUILD`, then C0 `RUN` with `Darkraise.Win32UI.Tests.Diagnostics.DiagnosticsDocumentationTests`; then `tools/warnings.sh win32ui` if it runs on this host (it may be Windows only; say which in the ledger line)
Expected: the build ends with 0 warnings and 0 errors (CS1591 is now an error in `Diagnostics/` and off everywhere else in the project); the class PASSES (2 tests and 3 theory rows).

- [ ] **Step 5: Commit**

`git commit -m "chore(win32ui): make CS1591 an error in Diagnostics"` (A20, A25; register rows 1 and 5).

### Task 15: Documents

**Files:**
- Modify: `src/Darkraise.Win32UI/README.md` (a new `## Frame timings` section before `## Requirements`)
- Modify: `CHANGELOG.md` (`## [Unreleased]`, `### Added`)
- Modify: `CLAUDE.md`
- Test: `tests/Darkraise.Win32UI.Tests/Diagnostics/FrameTimingsReadmeTests.cs`

**Interfaces:**
- Consumes: C1, C3, C5, C11, C13.
- Produces: nothing a later task consumes.

**Items:** 1

**Depends on:** Task 13

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 0 = 4

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Win32UI.Tests/Diagnostics/FrameTimingsReadmeTests.cs::ReadmeSample_IsTheRunnableMethod` (unit): given `src/Darkraise.Win32UI/README.md` and this test file read from the repository root, asserts the lines of the first fenced block after the line `## Frame timings`, each trimmed, equal the lines of this file between `// README:frame-timings` and `// README:end`, each trimmed (the mechanism of `tests/Darkraise.Tests/Imaging/Architecture/CodecDocumentationTests.cs::ReadmeSample_IsTheRunnableMethod`); fails today because the README has no such section.
- `tests/Darkraise.Win32UI.Tests/Diagnostics/FrameTimingsReadmeTests.cs::ReadmeFrameTimingsSample` (unit): the method that holds the marked lines; it carries `[Collection("ThemeManager")]` through its class, makes `var window = new Window();`, runs the marked sample (which declares `var frames = new List<FrameTimings>();`, subscribes `window.FrameTimed += frames.Add;` and shows reading `frames[^1].Layout`, `.Paint` and `.Present` inside a guarded block), then, outside the markers, calls `window.TimeFrameForTest(false)` and asserts `frames` holds one value with `FrameNumber` 1, and unsubscribes; fails today only through the first test (the sample has no README section to equal).

- [ ] **Step 2: Run test to verify it fails**

Run: C0 `BUILD`, then C0 `RUN` with `Darkraise.Win32UI.Tests.Diagnostics.FrameTimingsReadmeTests`
Expected: `ReadmeSample_IsTheRunnableMethod` FAILS with "the README has no '## Frame timings' section".

- [ ] **Step 3: Implement**

1. README section `## Frame timings`: the sample as its first fenced block, then prose stating what each of the four counters measures and that `Record` is zero until the scene pipeline records; what `Layout` does not count (an override of `PerformLayout` called directly outside the counted entry points; work that is not a layout pass, such as a scroll's repositioning); that `Present` includes Direct2D's command flush; that all are CPU wall time on the UI thread; that the counter is on exactly while the event has a subscriber and costs one check otherwise; that the event is raised after the paint has ended, that a handler's own time is in no counter and that a handler which invalidates or lays out the window causes the next frame; that popup windows report nothing; and one sentence on `MotionSettings.Override`. A last paragraph names `tools/scenes.sh` and the `scenes` dispatch as the way to measure the five fixed scenes.
2. `CHANGELOG.md`, one bullet under `### Added` in the file's style: `Win32UI frame timings: `FrameTimings` and `Window.FrameTimed` report layout, record, paint and present time per painted frame while the event has a subscriber; `MotionSettings.Override` replaces the system's animation setting for the process.`
3. `CLAUDE.md`: among the build commands, `tools/scenes.sh [scene ids] [--frames N] [--jit] [--out DIR] [--machine NAME] [--keep] [--from FILE]` with a one-line comment (Windows only except `--keep --from`; publishes `win32ui-scenes` with NativeAOT, runs the five scenes, writes `scenes.json`); in the CI section, one sentence on the `ci.yml` dispatch inputs `scenes=true` and `scenes_args` (job on `windows-latest`, runs alone, step `Fixed scenes`, artifact `scenes-report`, kept baselines in `tests/Darkraise.Win32UI.Scenes/results.jsonl`); in the Win32UI architecture list, `Diagnostics/` gains `FrameTimings` and `Window.FrameTimed`, and `Theming/` mentions `MotionSettings.Override`; under Tests & Samples, an entry for `Darkraise.Win32UI.Scenes` (the runner, its five scenes, not packed).

- [ ] **Step 4: Run test to verify it passes**

Run: C0 `BUILD`, then C0 `RUN` with `Darkraise.Win32UI.Tests.Diagnostics.FrameTimingsReadmeTests`
Expected: PASS (2 tests).

- [ ] **Step 5: Commit**

`git commit -m "docs(win32ui): document the frame timings"` (A21; register row 1).

### Task 16: End-of-epic runs and the kept baseline

**Files:**
- Create: `tests/Darkraise.Win32UI.Scenes/results.jsonl` (written by `tools/scenes.sh --keep --from`)
- Modify: `CLAUDE.md` (the Win32UI test count)

**Interfaces:**
- Consumes: C11, C12, C13, C14, C15.
- Produces: nothing.

**Items:** 1, 2, 3

**Depends on:** Task 14, Task 15

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: No new test, because this task adds no code: it runs the checks the earlier tasks wrote on the systems that can run them, and its three acceptance statements (A6, A17, A18) are demonstrations read from a dispatch's artifact and from `git`**

- [ ] **Step 2: Local checks**

Run each and expect:
- C0 `BUILD`: 0 warnings, 0 errors.
- C0 `RUN` for each test class this plan added (`FrameTimerTests`, `WindowFrameTimedTests`, `LayoutTimingTests`, `DiagnosticsDocumentationTests`, `FrameTimingsReadmeTests`, `MotionSettingsOverrideTests`, and the eight classes of namespace `Darkraise.Win32UI.Tests.Scenes`): every test passes or is one the ledger already names as Windows only.
- `timeout 1500 python3 -m unittest discover -s tools/tests -v`: no failing test that is not in the list of failures the same command gives on the commit before Task 1 (run it there first only if no earlier ledger line of this plan holds that list).
- The Integration check: its `FAIL` lines, sorted, equal `.dforge/sdd/2026-12-09-frame-counters-fixed-scenes/baseline-failures.txt` or are fewer.
- `csharpier check` on every C# file this plan changed: no file would change.
- `git status --short`: only `.dforge/` and `.superpowers/` untracked.

- [ ] **Step 3: The Windows suite**

C14 push, then the C14 Windows dispatch (background). When it ends, read the `Win32UI tests` step. Every test of this plan's classes must pass on Windows, the Windows-only ones included. A failure is debugged, fixed with its own commit, pushed and dispatched again, at most three rounds; after the third, `scripts/auto-run decision add --id windows-suite-red --question "<tests> still fail on Windows after three fixes: <evidence>" --options "defer the failing tests with a register row | stop" --task 16`. Failures outside this plan's classes are reported and not fixed. From the green step's log take the Win32UI suite's total and write it into `CLAUDE.md` where the suite sizes are listed (the Win32UI figure and the sum).

- [ ] **Step 4: The final scenes run (A6, A17)**

Commit the `CLAUDE.md` count (`docs(claude): update the Win32UI test count`), C14 push, then the C14 scenes dispatch with no `scenes_args`. It must exit 0. Download the artifact and check, quoting each in the ledger line: `scenes.txt` says `build: nativeaot` and `machine: hosted`; each of `cards-50`, `list-scroll`, `animation`, `code-edit-10mb` and `grid-sort-100k` has a row with a median and its 10th and 90th percentile for layout, record, paint, present, frame and action, and no `FAILED` line; `scenes.json`'s `cards-50` has `layoutShare` of at least 0.9 (A6); its `commit` is `git rev-parse HEAD`. A red run is handled as Task 10 Step 6 says, and an open `a6-layout-share` or `heavy-scene-over-limit` ruling is carried out before this step.

- [ ] **Step 5: Keep the baseline (A18)**

Run `tools/scenes.sh --keep --from <the downloaded scenes.json>` (exit 0, one line appended to `tests/Darkraise.Win32UI.Scenes/results.jsonl`). Verify: the file's last line parses, its `commit` equals the output of `git log -1 --format=%H -- . ':(exclude)tests/Darkraise.Win32UI.Scenes/results.jsonl' ':(exclude)docs/dforge'` (the ruling `a18-bookkeeping-commits` in Assumptions), and it holds the five scenes.

- [ ] **Step 6: Commit**

`git add tests/Darkraise.Win32UI.Scenes/results.jsonl`, then `git commit -m "test(scenes): keep the hosted baseline"`. No push follows: a later push would not change A18, and the branch is kept (`Finish: keep`). A commit made after this one that changes only files under `docs/dforge/` (the register's states, a plan or spec amendment) does not move A18's commit. A commit that changes any other path, alone or together with `docs/dforge/` (a fix the final review asks for, in code, tools, workflows, `CLAUDE.md` or a README), does: Steps 4 to 6 are then run again at the new `HEAD`, so the kept line's `commit` is again the output of Step 5's command. No task of this plan makes the scenes build or the `scenes` job read a file under `docs/dforge/`. The owner's own baseline (register row 4) is his step: `tools/scenes.sh --keep --machine <name>` on his Windows machine.
