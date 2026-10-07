# Imaging step 4 — the rest of darkfoto's framework-worthy parts

**Written 2026-10-08**, from a read of darkraise-framework at `8ec793a4` (`master`), darkfoto at `0a982e4f` (`main`)
and darkraise-modder at `f1b6b8a1` (`master`). Designed in conversation with the owner, who approved every section
before this draft was written.

**Revised the same day, after an adversarial review** (Fable) that checked every claim against the three
repositories. It found one critical, six majors, nine minors and seven nits; §9 records what changed.

**Why.** Steps 1 to 3 of the imaging programme (register `docs/superpowers/registers/2026-10-05-imaging-programme.md`)
moved darkfoto's engine and editor into `Darkraise.Imaging` and `Darkraise.Imaging.Editor` and gave them the seams a
second host needs. The owner asked to close the remaining framework-related parts of darkfoto. A survey of
`src/Darkfoto.App` (about 9,900 lines), `tests/Darkfoto.Verification.Core` (3,800) and `tests/Darkfoto.GuiVerify`
(30,700) found four candidates; the owner chose all four (register
`docs/superpowers/registers/2026-10-08-imaging-step4.md`, rows 1 to 4).

**What stays in darkfoto, settled.** The shell glue (save and open coordinators, the drop controller, the recovery
prompt, menus, Welcome, Preferences, the status bar, the document tab strip), because the modder's spec makes each
of those its own choice; the GuiVerify harness, whose core references darkfoto's shell and whose modder counterpart
is the modder's own capture system; `Darkfoto.Engine.Native` (third-party natives, CLAUDE.md principle 1a); Library
mode and `ModeHost` (editor spec §4); the editor's generic controls (D-ED7). `RotatingLog` does not move: the
framework's `SimpleFileSink` already rotates, so switching darkfoto to it is a darkfoto change.

**Words.** *The registry* is darkfoto's `DocumentRegistry`, the host's `IEditorDocuments`. *The guard* is
`DocumentAdoptionGuard`. *A row* is a `BenchRow`, one measured benchmark with an id and a target. *The primary* is
the running copy of an application that holds its single-instance slot; *a second launch* is any later start.

## 1. What is there

### 1.1 The registry and the guard

- `src/Darkfoto.App/Shell/DocumentRegistry.cs` (136 lines) implements `IEditorDocuments`
  (`src/Darkraise.Imaging.Editor/IEditorDocuments.cs`: `Workspaces`, `Active`, `ActiveChanged`) and adds
  `NextUntitledTitle()`, `Add`, `SetActive`, `BeforeClose`, `BeforeCloseAllAsync` and `CloseAsync`. It has no
  darkfoto-specific dependency: its usings are `System.Collections.ObjectModel`, `Darkraise.Imaging.Editor` and
  `Darkraise.Imaging.Editor.Canvas`. Its comments carry ordering invariants (activate before repointing `Active`,
  repoint before `RemoveAt`) that callers rely on, and name darkfoto callers.
- `src/Darkfoto.App/Shell/DocumentAdoptionGuard.cs` (54 lines) wraps "build the `EditorDocument` and register it"
  so a throw closes the already-adopted document out of the engine instead of stranding it. It has **four**
  callers: `OpenRouter.cs:175`, `NewFromClipboardCommand.cs:169`, `RecoveryAdapters.cs:40` and
  `DocumentCommandRegistrar.cs:123`. Its own comment (`:7`) and `DocumentRegistry.cs:12-13` say three.
- The framework ships only `tests/Darkraise.Imaging.Editor.Testing/Fakes/FakeEditorDocuments.cs` (32 lines). The
  modder spec (darkraise-modder, `docs/superpowers/specs/2026-10-07-imaging-modder-adoption-design.md`), item 3 of
  §9 (lines 126-133), has each tab hold its document "in a one-document `IEditorDocuments` owned by the tab".
- Tests: `tests/Darkfoto.App.Tests/Shell/DocumentRegistryTests.cs` tests the registry directly. All three facts of
  `GhostDocumentTests.cs` drive darkfoto callers (`OpenRouter.OpenAsync` :56-83,
  `NewFromClipboardCommand.ExecuteAsync` :88-119, `EngineRecoveryPort.RecoverAsync` :142-206), so **the guard has no
  direct test today**. Twenty other App test files and four GuiVerify files use the registry through the shell.

### 1.2 The crash dump

- `src/Darkfoto.App/Diagnostics/CrashDump.cs` (251 lines): `DumpKind`, `HelperSwitch = "--write-dump"`,
  `WriteSelf`/`TryWriteSelf` (dump this process by launching a helper copy of the executable, because dbghelp
  wedged 6 of 20 in-process runs), `WriteFor`/`TryWriteFor` (dump another process). P/Invokes `kernel32.dll` and
  `dbghelp.dll` through `LibraryImport`.
- **`TryWriteSelf`, `TryWriteFor`, `LastHelperDiagnostic`, `RetryOnPartialCopy` and `PartialCopyAttempts` are
  `internal`** (`:35`, `:48`, `:138`, `:204`, `:214`), reached today through `InternalsVisibleTo("Darkfoto.App.Tests")`.
  darkfoto's two handlers call `TryWriteSelf(path, kind, out lastError, helperExePath)`
  (`DiagnosticsBootstrap.cs:44`, `DiagnosticsService.cs:64`).
- `src/Darkfoto.App/Program.cs` answers the helper switch first in `SmokeRunner.Run` and parses
  `--write-dump <pid> <path> [kind]` in `WriteDump` (exit codes 2 usage, 3 write failure, 0 success).
  `SmokeRunner.Run`'s injectable `interactive` is a `Func<int>` (`:22`).
- Tests: `tests/Darkfoto.App.Tests/Diagnostics/CrashDumpRetryTests.cs` (four facts); `DiagnosticsTests.cs`, whose
  real self-dump facts (`:265`, `:286`) and bootstrap handler fact (`:415`) launch `Darkfoto.App.exe` from the test
  output (`:14-15`) as the helper, and whose `--write-dump` parsing facts are `:333-384`; `SmokeArgsTests.cs`.
- Core `Darkraise` is `net10.0`, `IsAotCompatible`, `AllowUnsafeBlocks`, BCL only, grants internals only to
  `Darkraise.Tests`, and already contains Windows-only code (`Automation/`). It has no `Diagnostics/` folder.

### 1.3 Single instance

- Win32UI: `Application/SingleInstanceGuard.cs` (a named semaphore, `Local\Darkraise:{ApplicationName}`) and
  `ApplicationConfiguration.SingleInstance`. In `DarkraiseApplication.RunCore`, `MessageLoop.Initialize()` (`:59`)
  creates the dispatcher window and installs the Win32UI synchronization context (`MessageLoop.cs:77`, `:91-104`)
  before the guard runs (`:79-89`); a taken guard exits there, leaving the service container undisposed.
  `MessageLoop.BeginInvoke` posts from any thread from `Initialize` onward, and the queue drains once the pump runs;
  nested and modal pumps drain it too (`MessageLoop.cs:229-231`). `Run()` and `RunAot()` take no arguments.
  `Window.Activate()` (`Controls/Window.cs:578-585`) restores a minimised window, calls `SetForegroundWindow` and sets
  `Visible = true`. `NativeMethods.User32` has `SetForegroundWindow` and `IsIconic` but no
  `AllowSetForegroundWindow`. Tests: `tests/Darkraise.Tests/Win32UI/SingleInstanceGuardTests.cs`. No application in
  any of the three repositories sets `SingleInstance` today.
- darkfoto: `Startup/SingleInstanceGate.cs` (75 lines, a named mutex with abandoned-mutex recovery),
  `Startup/InstanceChannel.cs` (92 lines, a named pipe carrying a JSON list of paths; every await uses
  `ConfigureAwait(false)`) and `Startup/StartupJsonContext.cs` (used only by the channel). **None of them is wired:**
  `Program.Main` threads no arguments into `DarkfotoApplication.RunInteractive`, and `docs/d1-wiring-backlog.md`
  entry 7 (`:189-192`) records the gap.
- `DarkfotoApplication.OnStarted` fires the recovery prompt and discards the task
  (`_ = ShowRecoveryPromptAsync(...)`, `:175`). `tests/Darkfoto.App.Tests/Shell/StartupTests.cs:129-133` names the
  unverified case "a forwarded argument opens while the prompt is up".
- darkfoto opens a list of files through `OpenRouter.OpenManyAsync`. `DropController` reports a batch through
  `DropRouteOutcome` and `DropStatusMessage.For`, whose texts say "dropped files" (`DropController.cs:138`, `:168`),
  wired to the status model inside `ShellWindowBuilder.Build` (`ShellWindowBuilder.cs:730`).
- GuiVerify hosts the editor in its own `App : DarkraiseApplication` with its own `ApplicationName`
  (`tests/Darkfoto.GuiVerify/App.cs:31`), so darkfoto's configuration does not reach it. darkfoto's AOT gate starts the
  published app with no arguments and fails if it exits before showing a window (`build/verify-aot.ps1:57-83`).

### 1.4 The engine benchmarks

- `tests/Darkfoto.Verification.Core` references only `Darkraise.Imaging` and `Darkraise.Imaging.Testing`; darkfoto's
  `Directory.Build.props` already applies `TreatWarningsAsErrors`, `latest-recommended` analysis and
  `IsAotCompatible` to it, the framework's own settings.
- Benchmark set: `BenchmarkHarness.cs` (`BenchSample`, `BenchRow`, `BenchRowResult`, `HarnessOptions`,
  `BenchmarkReport`, `BenchmarkHarness`), `BenchmarkTargets.cs`, `HardwareFingerprint.cs`,
  `Rows/EngineBuildGuard.cs`, `Kernels/TileBlend.cs`, `SimdSpike.cs`, and the rows under `Rows/`. None of them
  depends on a darkfoto type, variable or path.
- **Nineteen rows are engine-only**, from fourteen row classes: `blend.tile`, `open.jpeg24`, `history.jump50`,
  `export.estimate`, `panzoom.frame` and `panzoom.frame.quickmask`, `transform.preview` with `.actual` and
  `.perspective`, `inpaint.fill`, `inpaint.spotheal`, `move.drag`, `recomposite.full`, `thumbnail.storm`,
  `stroke.preview` and `clone.preview`, `heal.commit` and `heal.commit.worst`, `quickmask.stroke`. **No engine row
  reads a corpus file**: the rows that open a picture write a synthetic one to temp. **`TabSwitchBenchRow` launches
  the darkfoto executable** (and sets `DARKFOTO_MARKS`) and stays.
- darkfoto-specific: `DarkfotoProcess.cs`, `CrashInjectionRunner.cs` (spawns `dfverify crashhost` found through
  `darkfoto.sln`), `SessionPlayer.cs`, `JobObject.cs`, `AssemblyRefInspector.cs`.
- `VerificationJsonContext.cs` (camel-case naming, comments skipped, `:13-16`) serializes `TargetsFile`,
  `BenchmarkReport` and `SimdSpikeReport` (benchmark set) and `SessionScript` and the session argument records
  (darkfoto-specific).
- `tests/Darkfoto.Benchmarks/DfverifyProgram.cs` is the `dfverify` command line, published NativeAOT by darkfoto's
  AOT gate. `BenchRows()` lists the thirty rows `bench` measures (the two `spike.*` rows are measured by
  `dfverify spike`). `bench` loads `assets/verification/targets/benchmarks.json` (schema 1: a reference-hardware
  fingerprint and 32 rows with `target`, `unit`, `gated`), which darkfoto's `assets/verification/register.json`
  lists. `SpikeApplication.cs:246-247` and `SpikeRowTests.cs:66,82` load the same file for the spike rows.
- Tests of the set (`tests/Darkfoto.Verification.Tests/`): `BenchmarkHarnessTests.cs`, `BenchmarkHarnessRowsTests.cs`,
  `BenchmarkTargetsTests.cs`, `TileBlendBenchRowTests.cs`, `SimdSpikeTests.cs`, `Kernels/TileBlendTests.cs`. They read
  the targets through `VerificationAssets.Locate().Root` (e.g. `BenchmarkHarnessRowsTests.cs:94`).
  `BenchmarkHarnessRowsTests` also holds `TabSwitch_SpawnsTheApp_AndPairsRealSwitchMarks` (`:175-187`) and a
  `PinnedGating` table of all rows (`:60-90`, checked by `:112-121`).
- The framework's `VerificationAssets.Locate()` walks up from the executable's directory to the first
  `assets/verification/register.json`; for the imaging tests that is `tests/Darkraise.Imaging.Tests/assets/verification`,
  which has no `targets/`.
- CI runs no benchmark; `CrashInjection` runs in darkfoto's nightly desktop job.

## 2. Decisions taken

- **D-S4-1 — All four candidates move (owner's choice).** Rejected: moving only the registry, which has the one
  second consumer (the modder).
- **D-S4-2 — The registry and the guard keep their names and behaviour** and become public types of
  `Darkraise.Imaging.Editor`, namespace `Darkraise.Imaging.Editor`. Rejected: a rename to `EditorDocumentRegistry`,
  which is churn across darkfoto's tests for no reader's gain; a one-document variant for the modder, which a
  registry holding one document already is.
- **D-S4-3 — The crash dump goes to core `Darkraise`**, `Darkraise.Diagnostics`, as a primitive the host wires, and
  its try-methods become public. Rejected: wiring dumps into Win32UI's `DarkraiseApplication` through configuration,
  which no second application has asked for. The try-pattern (`bool` plus `out int lastError`) stays: it is already
  a result shape, and every caller uses it.
- **D-S4-4 — Single instance is built and wired (owner's choice).** Win32UI gains argument forwarding and darkfoto
  turns it on and opens its command-line files. Rejected: framework only (a new API with no live user); dropping
  the item.
- **D-S4-5 — Win32UI keeps its semaphore guard.** darkfoto's mutex is deleted. A semaphore's count is not released
  when its owner dies; the slot frees because the kernel object is destroyed when its last handle closes, and that
  holds only because `TryAcquire` disposes a second launch's handle at once (`SingleInstanceGuard.cs:27`). Nothing may
  keep that handle open.
- **D-S4-6 — Forwarded arguments are length-prefixed UTF-8, not JSON,** so Win32UI needs no serializer context for
  NativeAOT.
- **D-S4-7 — The benchmarks become a framework library, a small runner and a tool script (owner's choice of a
  project plus script; the review's correction of one project into two).** `tests/Darkraise.Imaging.Benchmarks`
  (library) and `tests/Darkraise.Imaging.Benchmarks.Runner` (executable), run by `tools/bench-imaging.sh`, gated only
  on reference hardware as today, not in CI. A library keeps darkfoto's NativeAOT-published `dfverify` from
  referencing an executable through `Darkfoto.Verification.Core`. Rejected: putting the set inside
  `Darkraise.Imaging.Testing`, which every imaging test references; a report-only CI step; one executable project
  referenced by darkfoto.
- **D-S4-8 — Targets split by owner, and the framework's ship with its library.** The framework's nineteen rows live
  in `tests/Darkraise.Imaging.Benchmarks/targets/imaging-benchmarks.json`, copied to the output of the library and
  of every project that references it; darkfoto's file keeps its own thirteen. The loader takes several files and
  refuses a row id defined twice. Values are copied unchanged. Rejected: placing the framework file under
  `Darkraise.Imaging.Tests/assets/verification`, which the runner's directory walk would never reach.
- **D-S4-9 — Forwarded arguments are held until the host is ready.** Win32UI holds every payload until `OnStarted`
  has returned; darkfoto holds its forwarded lists until its recovery prompt has finished. Rejected: dispatching on
  arrival, which opens files under a modal prompt.

## 3. Design

### 3.1 The registry and the guard (`Darkraise.Imaging.Editor`, register row 1)

- `src/Darkraise.Imaging.Editor/DocumentRegistry.cs` and `DocumentAdoptionGuard.cs`: darkfoto's files moved, public,
  namespace `Darkraise.Imaging.Editor`. Members and invariant comments are unchanged; sentences naming darkfoto
  callers (`ShellViewModel`, `OpenRouter`, `ShellViewModel.Tabs.cs`, "the only callers", "three call sites") are
  rewritten to describe "the host" and its contract, since the count was already wrong (§1.1).
- darkfoto deletes `Shell/DocumentRegistry.cs` and `Shell/DocumentAdoptionGuard.cs`; its source, App tests and
  GuiVerify gain `using Darkraise.Imaging.Editor;` where they need it.
- Tests in `tests/Darkraise.Imaging.Editor.Tests`: `DocumentRegistryTests` moved from darkfoto, and a new
  `DocumentAdoptionGuardTests` over `FakeDocumentSurface` (which has `CloseThrows` and `CloseCount`): success passes
  the document through without closing; a throw from the callback closes the surface once and rethrows the original
  exception; a throw from that close is swallowed and the original still propagates. `GhostDocumentTests` stays in
  darkfoto whole.
- The editor README documents both types and says a host with one document per tab uses a registry holding one
  document.
- The modder spec's item 3 of §9 changes "in a one-document `IEditorDocuments` owned by the tab" to "in a
  `DocumentRegistry` owned by the tab, holding its one document", on a docs branch in the modder repository merged on
  the owner's "merge it". D-MA9 there already says "a one-document registry per tab" and stays.

### 3.2 The crash dump (core `Darkraise`, register row 4)

- `src/Darkraise/Diagnostics/CrashDump.cs`: darkfoto's file moved, namespace `Darkraise.Diagnostics`, `DumpKind`
  with it, behaviour unchanged (the helper-process self-dump and its 30-second timeout included).
- Visibility: `TryWriteSelf(string path, DumpKind kind, out int lastError, string? helperExePath = null)` and
  `TryWriteFor(int processId, string path, DumpKind kind, out int lastError)` become public;
  `LastHelperDiagnostic` becomes a public read-only property over the same volatile field. `RetryOnPartialCopy` and
  `PartialCopyAttempts` stay internal, for `Darkraise.Tests`.
- New: `public static bool TryRunHelper(string[] args, TextWriter output, out int exitCode)`. When `args[0]` is
  `HelperSwitch` it parses `<pid> <path> [kind]`, writes the dump and returns true with darkfoto's exit codes (2
  usage, 3 write failure, 0 success); otherwise it returns false and touches nothing. darkfoto's `Program.WriteDump`
  is replaced by a call to it, still first in `SmokeRunner.Run`.
- darkfoto's `DiagnosticsBootstrap` and `DiagnosticsService` call the framework type; nothing else of theirs moves.
- Tests move to `tests/Darkraise.Tests/Diagnostics/`, ported from xUnit v3 to xUnit 2.9: `CrashDumpRetryTests`
  (four facts); from `DiagnosticsTests`, `WriteFor` against another live process and against an exited one,
  `WriteSelf` with an absent helper and with a helper that exits non-zero (`whoami.exe`); and the `--write-dump`
  parsing facts (`:333-384`), rewritten against `TryRunHelper`. **They stay in darkfoto:** the two real self-dump
  facts and the bootstrap handler fact, because only darkfoto has an executable that answers the helper switch.
- Core's README lists `Diagnostics/`; CLAUDE.md's core architecture list gains it.

### 3.3 Single instance with forwarding (`Darkraise.Win32UI` and darkfoto, register row 3)

**Framework.**
- `DarkraiseApplication.Run(string[] args)` and `RunAot(string[] args)`; `Run()` and `RunAot()` pass an empty
  array. `public IReadOnlyList<string> Arguments { get; }`, set when `RunCore` starts.
- `ApplicationConfiguration.ForwardArguments` (bool, default false), read only when `SingleInstance` is true.
- **A second launch** (guard taken): with `ForwardArguments`, it calls `AllowSetForegroundWindow(ASFW_ANY)` (added to
  `NativeMethods.User32`), connects to the primary's pipe with the synchronous `Connect(2000)`, writes its arguments
  (an empty list when it has none, which only raises the primary), disposes the container and exits. A failed
  connect exits without retrying. Without the flag it exits as today. The existing exit path also disposes the
  service container it now leaks.
- **The primary** starts the listener immediately after `TryAcquire` succeeds (`:89`), before Direct2D and theme
  setup, so a second launch during startup is not refused. Every await in the listener uses
  `ConfigureAwait(false)`; its only hop to the UI thread is one `MessageLoop.BeginInvoke` per payload. On the UI
  thread the application holds payloads until `OnStarted` has returned, then dispatches them in arrival order;
  later payloads dispatch as they arrive.
- **Dispatch** (`internal void DispatchForwardedArguments(IReadOnlyList<string> args)`, the test seam): when a root
  window exists and its show mode is not `WindowShowMode.Hidden`, it calls `Window.Activate()`; then, when `args`
  is not empty, it calls `protected virtual void OnArgumentsForwarded(IReadOnlyList<string> args)`. With no root
  window (a test), it skips activation.
- **Shutdown** cancels the listener in `RunCore`'s `finally`, before `instanceGuard?.Dispose()`, so a new primary
  never finds a pipe still owned by a dying one.
- Pipe: name `Darkraise.{ApplicationName}.{sessionId}.args`, the session id from
  `Process.GetCurrentProcess().SessionId`; created with `PipeOptions.CurrentUserOnly | PipeOptions.Asynchronous`. An
  elevated and a non-elevated copy of one user share a session and a name; that gap is today's guard's too, and is
  not addressed.
- Payload: an `int32` count, then per argument an `int32` byte length and the UTF-8 bytes; little-endian. A payload
  that is truncated, has a negative length or exceeds 1 MiB in total is discarded and listening continues.
- New internal type `Application/ArgumentChannel.cs` holds the send, the listen loop and the payload codec;
  `DarkraiseApplication` uses it. Win32UI already grants `InternalsVisibleTo` to `Darkraise.Tests`.
- Tests (`tests/Darkraise.Tests/Win32UI/`, no window, per CLAUDE.md): `ArgumentChannelTests` over a real pipe in one
  process (a round trip of paths with spaces and non-ASCII characters, an empty list, a send with nothing listening
  failing within the bound, malformed and oversized payloads skipped with the next good one arriving, cancellation
  stopping the listener); `DispatchForwardedArgumentsTests` on an application with no root window (a non-empty list
  reaches `OnArgumentsForwarded`, an empty one does not, payloads before the started point are held and flushed in
  order).

**darkfoto.**
- `Program.Main(string[] args)` passes `args` through `SmokeRunner.Run`, whose `interactive` becomes
  `Func<string[], int>`, to `DarkfotoApplication.RunInteractive(args)` and `RunAot(args)`, after the helper switch and
  the headless switches as today. `SmokeArgsTests` is updated to the new signature.
- `DarkfotoApplication` sets `SingleInstance = true` and `ForwardArguments = true`. Its startup continuation awaits
  the recovery prompt instead of discarding it (`:175`); until it completes, `OnArgumentsForwarded` queues each list.
  Then it opens, in order, its own `Arguments` and every queued list; later forwards open on arrival. Arguments that
  begin with `--` are switches, never paths, and are dropped before opening.
- Opening routes through `OpenRouter.OpenManyAsync`. Reporting: a source-neutral `BatchOpenStatusMessage.For(opened,
  attempted, noun)` is extracted from `DropStatusMessage.For`, which calls it with "dropped files"; the new path calls
  it with "files". `ShellWindow` exposes the status write the drop wiring uses today so `DarkfotoApplication` can
  report. The drop texts are unchanged.
- Headless facts: a forwarded list before the recovery prompt finishes is queued and opens after it, after the
  command-line arguments; one after it opens at once; `--` switches never reach the router.
- Deleted: `Startup/SingleInstanceGate.cs`, `Startup/InstanceChannel.cs`, `Startup/StartupJsonContext.cs`,
  `tests/Darkfoto.App.Tests/Startup/SingleInstanceGateTests.cs`. `StartupTests.cs:129-133`'s comment is updated and
  `docs/d1-wiring-backlog.md` entry 7 is closed.
- darkfoto's CHANGELOG `Unreleased` gains: "Opening a picture while darkfoto is already running opens it in the
  running window instead of starting a second copy."

### 3.4 The engine benchmarks (register row 2)

- `tests/Darkraise.Imaging.Benchmarks/Darkraise.Imaging.Benchmarks.csproj`: a `net10.0` class library referencing
  `Darkraise.Imaging` and `Darkraise.Imaging.Testing`, with the framework's analyzer and AOT settings. Namespaces
  `Darkraise.Imaging.Benchmarks`, `.Rows`, `.Kernels`. It holds the benchmark set of §1.4 and the nineteen engine
  rows, public as today so darkfoto's rows keep deriving from `BenchRow`, and a `BenchmarkJsonContext` for
  `TargetsFile`, `BenchmarkReport` and `SimdSpikeReport` with `VerificationJsonContext`'s options (camel case,
  comments skipped).
- `targets/imaging-benchmarks.json` in that project: schema 1, the reference fingerprint, and the nineteen engine rows'
  entries copied from darkfoto's file; `CopyToOutputDirectory` so it reaches every referencing project's output.
  `ImagingBenchmarks.TargetsPath` returns its path under `AppContext.BaseDirectory`, and `ImagingBenchmarks.Rows()`
  returns the nineteen rows.
- `BenchmarkTargets.Load(params string[] paths)`: rows from every file; the reference fingerprint must be equal in
  every file that has one, else it throws; a row id in two files throws.
- `tests/Darkraise.Imaging.Benchmarks.Runner`: an executable whose `Main` answers `bench [row ids...]
  [--force-gate]`, runs `ImagingBenchmarks.Rows()` against `TargetsPath` and prints the report; it exits non-zero
  only for a gated miss on reference hardware, as darkfoto's harness decides today.
- `tools/bench-imaging.sh [row ids...]`: a Release build of the runner, then `bench`, with a timeout and the
  build-server shutdown the other scripts do. Not in CI. `EngineBuildGuard`'s message names this script instead of
  "Build dfverify with -c Release".
- Both projects join the solution. `Darkraise.Imaging.Tests` gains `Benchmarks/` with the moved tests, referencing
  the library and reading `ImagingBenchmarks.TargetsPath`; they run under `tools/test-imaging.sh`. The
  `PinnedGating` table and its check split: the nineteen engine rows' pins move, the thirteen stay in darkfoto with
  the tab-switch fact. A stale comment in `RecompositeFullBenchRow.cs:96-98` naming a deleted `ImageCompare.cs` is
  corrected.
- darkfoto: `Darkfoto.Verification.Core` keeps `DarkfotoProcess`, `CrashInjectionRunner`, `SessionPlayer`,
  `JobObject`, `AssemblyRefInspector`, `TabSwitchBenchRow` and a `VerificationJsonContext` reduced to the session
  types, and references the library. `assets/verification/targets/benchmarks.json` keeps thirteen rows.
  `dfverify bench` measures `ImagingBenchmarks.Rows()` plus its own and loads both files; the spike call sites keep
  loading darkfoto's file alone, since the spike rows are darkfoto's. `DfverifyCommandTests`' "every row is wired in"
  check covers both files.

## 4. Out of scope, deliberately

- The shell glue, GuiVerify, `Darkfoto.Engine.Native`, Library mode, the generic controls and `RotatingLog` (see
  "What stays in darkfoto").
- Wiring crash dumps or a log sink into Win32UI's `DarkraiseApplication` (D-S4-3).
- Benchmarks in CI (D-S4-7), and moving `CrashInjectionRunner` or `SessionPlayer`.
- Any change to engine or editor behaviour, and any change to a benchmark target's value.
- Elevation-aware single instance (§3.3).
- The modder's adoption itself (its own register), beyond the one sentence of §3.1.

## 5. Verification

Each plan's checkpoint shows, against a baseline taken before its first task:
- `Darkraise.Tests` (`tools/test.sh`), the imaging suite and the editor suite (`tools/test-imaging.sh`,
  `--project editor`) green;
- darkfoto's `Darkfoto.App.Tests` (one namespace per process), `Darkfoto.Verification.Tests`, GuiVerify, its format
  gate and its AOT gate (`build/verify-aot.ps1`, which also publishes `dfverify`) green; csharpier clean at 130;
- the moved facts counted before and after: every fact of a moved test file is either in its new home or named as
  staying;
- the modder built against the branch (`scripts/build.ps1 -Repo modder` in `../darkraise-modder`, build only, no
  change to that repository), since Win32UI and core change;
- for 4-2: the live check by hand, captured: darkfoto running, a second launch with a file path, the file opens in
  the first window, the window comes forward and the second process exits; and a second launch with no argument
  brings the window forward;
- for 4-3: `dfverify bench` on this machine before and after, with the same row ids and every result within the
  row's existing tolerance, and `tools/bench-imaging.sh` producing the nineteen engine rows.

## 6. Risks

- **Moved tests losing coverage.** The count of §5 guards it.
- **The forwarding pipe as an input channel.** `CurrentUserOnly` limits it to the user's own processes, which can
  already open files as that user; the size cap and the parser's bounds keep a hostile payload from exhausting
  memory.
- **A forward lost in the gap between `TryAcquire` and the listener starting.** A second launch in that gap fails its
  connect and exits; the gap is a few statements long. Accepted.
- **Single instance in a developer's workflow and the AOT gate.** A darkfoto already running receives a second
  launch's files, so a debug launch with a file argument goes to the running copy, and the AOT gate's windowed smoke
  fails while a darkfoto is open (the published app forwards and exits before showing a window). The gate is run
  with no darkfoto open; the checkpoint says so. GuiVerify and the headless switches are unaffected (§1.3).
- **Benchmarks on two roots.** A target edited in one file and not the other cannot happen: each row has exactly one
  file, and the loader refuses duplicates.

## 7. Definition of done

Every test of §3 passes; §5 holds in each checkpoint; READMEs (editor, core, Win32UI) and the framework CHANGELOG
record the new types and members; CLAUDE.md lists `Diagnostics/` in core and the benchmarks projects with
`tools/bench-imaging.sh`; darkfoto's CHANGELOG has the single-instance line; register rows 1 to 4 are done; the
modder spec's sentence is updated; one commit per logical change in each repository, local only.

## 8. Plan shape

Three plans, each its own branch in both repositories, in place (darkfoto builds against the framework's working
tree through `DarkraisePath`), merged framework first on the owner's "merge it":
1. **4-1, the moves** (§3.1, §3.2): `feat/imaging-4-1-moves`.
2. **4-2, single instance** (§3.3): `feat/imaging-4-2-single-instance`.
3. **4-3, the benchmarks** (§3.4): `feat/imaging-4-3-benchmarks`.

The plans are independent; this order runs the smallest first. Each is executed subagent-driven and reviewed to
convergence before execution.

## 9. What the review corrected, and why it is recorded

The Fable review read the three repositories at the commits above. Recorded so a plan writer does not reintroduce
what it removed.

- **Critical.** `CrashDump`'s try-methods are internal, so moving the file unchanged would have broken darkfoto's two
  handlers; they become public (§3.2). Three dump facts need an executable answering the helper switch and stay in
  darkfoto.
- **Majors.** A forward could have opened files under the recovery prompt, because modal pumps drain posted work;
  both layers now hold payloads until ready (D-S4-9). The listener started late enough to refuse a second launch
  during startup; it now starts right after the guard. Awaits on the captured Win32UI context would hang a second
  launch, which never pumps; the channel never resumes on it, and the second launch connects synchronously. The
  guard's facts all drive darkfoto callers, so it gets direct tests instead. The drop reporting says "dropped
  files"; a source-neutral message is extracted. The targets file could not be found where the moved tests and the
  runner look; it ships with the library (D-S4-8), and the gating table and the tab-switch fact split.
- **Minors.** Four guard callers, not three. The dispatch seam, `Window.Activate()` and the missing
  `AllowSetForegroundWindow` were named. A second launch without arguments raises the primary. `SmokeRunner`'s
  injectable signature and `--` switches were addressed. The JSON options were carried. The executable reference
  under `dfverify`'s NativeAOT publish was avoided with a library plus runner (D-S4-7). No engine row reads a corpus
  file. The AOT gate's interaction with single instance was recorded. The listener's cancellation point was named.
- **Nits.** Line references and the modder spec's section corrected; D-S4-5's reasoning restated; the elevation gap
  stated; the stale `ImageCompare.cs` comment, the analyzer settings and the secondary's undisposed container
  handled.
