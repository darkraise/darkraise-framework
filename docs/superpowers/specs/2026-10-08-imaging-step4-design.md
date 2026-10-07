# Imaging step 4 — the rest of darkfoto's framework-worthy parts

**Written 2026-10-08**, from a read of darkraise-framework at `8ec793a4` (`master`), darkfoto at `0a982e4f` (`main`)
and darkraise-modder at `f1b6b8a1` (`master`). Designed in conversation with the owner, who approved every section
before this draft was written.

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
`DocumentAdoptionGuard`. *A row* is a `BenchRow`, one measured benchmark with an id and a target.

## 1. What is there

### 1.1 The registry and the guard

- `src/Darkfoto.App/Shell/DocumentRegistry.cs` (136 lines) implements `IEditorDocuments`
  (`src/Darkraise.Imaging.Editor/IEditorDocuments.cs`: `Workspaces`, `Active`, `ActiveChanged`) and adds
  `NextUntitledTitle()`, `Add`, `SetActive`, `BeforeClose`, `BeforeCloseAllAsync` and `CloseAsync`. It has no
  darkfoto-specific dependency: its usings are `System.Collections.ObjectModel`, `Darkraise.Imaging.Editor` and
  `Darkraise.Imaging.Editor.Canvas`. Its comments carry ordering invariants (activate before repointing `Active`,
  repoint before `RemoveAt`) that callers rely on.
- `src/Darkfoto.App/Shell/DocumentAdoptionGuard.cs` (54 lines) wraps "build the `EditorDocument` and register it"
  so a throw closes the already-adopted document out of the engine instead of stranding it. Its three callers are
  `OpenRouter`, `NewFromClipboardCommand` and `RecoveryAdapters`.
- The framework ships only `tests/Darkraise.Imaging.Editor.Testing/Fakes/FakeEditorDocuments.cs` (32 lines).
  Modder spec §9.3 (darkraise-modder, `docs/superpowers/specs/2026-10-07-imaging-modder-adoption-design.md`) has
  each modder tab build "a one-document `IEditorDocuments`" of its own.
- Tests: `tests/Darkfoto.App.Tests/Shell/DocumentRegistryTests.cs` and `GhostDocumentTests.cs` exercise the two
  types; about twenty other App test files and four GuiVerify files use the registry through the shell.

### 1.2 The crash dump

- `src/Darkfoto.App/Diagnostics/CrashDump.cs` (251 lines): `DumpKind`, `HelperSwitch = "--write-dump"`,
  `WriteSelf`/`TryWriteSelf` (dump this process by launching a helper copy of the executable, because dbghelp
  wedged 6 of 20 in-process runs), `WriteFor`/`TryWriteFor` (dump another process). P/Invokes `kernel32.dll` and
  `dbghelp.dll` through `LibraryImport`.
- `src/Darkfoto.App/Program.cs` answers the helper switch first in `SmokeRunner.Run` and parses
  `--write-dump <pid> <path> [kind]` in `WriteDump`.
- `Diagnostics/DiagnosticsBootstrap.cs` and `Services/DiagnosticsService.cs` hold darkfoto's two crash handlers;
  they stay darkfoto's.
- Tests: `tests/Darkfoto.App.Tests/Diagnostics/CrashDumpRetryTests.cs`, parts of `DiagnosticsTests.cs` and
  `SmokeArgsTests.cs`.
- Core `Darkraise` is `net10.0`, `IsAotCompatible`, `AllowUnsafeBlocks`, BCL only, and already contains Windows-only
  code (`Automation/`). It has no `Diagnostics/` folder.

### 1.3 Single instance

- Win32UI: `Application/SingleInstanceGuard.cs` (a named semaphore, `Local\Darkraise:{ApplicationName}`) and
  `ApplicationConfiguration.SingleInstance`; when the guard is taken, `RunCore` exits before any window
  (`DarkraiseApplication.cs:79-89`). `Run()` and `RunAot()` take no arguments. Tests:
  `tests/Darkraise.Tests/Win32UI/SingleInstanceGuardTests.cs`. No application in either repository sets
  `SingleInstance` today.
- darkfoto: `Startup/SingleInstanceGate.cs` (75 lines, a named mutex with abandoned-mutex recovery),
  `Startup/InstanceChannel.cs` (92 lines, a named pipe carrying a JSON list of paths to the primary) and
  `Startup/StartupJsonContext.cs` (used only by the channel). **None of them is wired:** `Program.Main` threads no
  arguments into `DarkfotoApplication.RunInteractive`, and `docs/d1-wiring-backlog.md` entry 7 records the gap. The
  comment above `DarkfotoApplication.ShowRecoveryPromptAsync` already reserves the order a wiring needs: the gate
  resolves the process as primary, the recovery prompt runs, then file arguments open.
- darkfoto opens a list of files through `OpenRouter.OpenManyAsync`, which `DropController` and
  `NewFromClipboardCommand` already use with their own outcome reporting.
- GuiVerify hosts the editor in its own `App : DarkraiseApplication`, not `DarkfotoApplication`, so darkfoto's
  configuration does not reach it.

### 1.4 The engine benchmarks

- `tests/Darkfoto.Verification.Core` references only `Darkraise.Imaging` and `Darkraise.Imaging.Testing`.
- Benchmark set: `BenchmarkHarness.cs` (`BenchSample`, `BenchRow`, `BenchRowResult`, `HarnessOptions`,
  `BenchmarkReport`, `BenchmarkHarness`), `BenchmarkTargets.cs`, `HardwareFingerprint.cs`,
  `Rows/EngineBuildGuard.cs`, `Kernels/TileBlend.cs`, `SimdSpike.cs`, and the rows under `Rows/`.
- **Nineteen rows are engine-only**, from fourteen row classes: `blend.tile`, `open.jpeg24`, `history.jump50`,
  `export.estimate`, `panzoom.frame` and `panzoom.frame.quickmask`, `transform.preview` with `.actual` and
  `.perspective`, `inpaint.fill`, `inpaint.spotheal`, `move.drag`, `recomposite.full`, `thumbnail.storm`,
  `stroke.preview` and `clone.preview`, `heal.commit` and `heal.commit.worst`, `quickmask.stroke`. **`TabSwitchBenchRow`
  launches the darkfoto executable** and stays.
- darkfoto-specific: `DarkfotoProcess.cs`, `CrashInjectionRunner.cs` (spawns `dfverify crashhost` found through
  `darkfoto.sln`), `SessionPlayer.cs`, `JobObject.cs`, `AssemblyRefInspector.cs`.
- `VerificationJsonContext.cs` serializes `TargetsFile`, `BenchmarkReport` and `SimdSpikeReport` (benchmark set)
  and `SessionScript` and the session argument records (darkfoto-specific).
- `tests/Darkfoto.Benchmarks/DfverifyProgram.cs` is the `dfverify` command line; `BenchRows()` lists every row it
  measures, engine rows and darkfoto's develop rows (`DevelopScrubBench`, `DevelopRawProfileScrubBench`,
  `DevelopCommitBench`, which need `Darkfoto.Engine.Native`). `bench` loads
  `assets/verification/targets/benchmarks.json` (schema 1: a reference-hardware fingerprint and 32 rows with
  `target`, `unit`, `gated`).
- Tests of the set: `tests/Darkfoto.Verification.Tests/` `BenchmarkHarnessTests.cs`, `BenchmarkHarnessRowsTests.cs`,
  `BenchmarkTargetsTests.cs`, `TileBlendBenchRowTests.cs`, `SimdSpikeTests.cs`, `Kernels/TileBlendTests.cs`.
- CI runs no benchmark; `CrashInjection` runs in darkfoto's nightly desktop job.

## 2. Decisions taken

- **D-S4-1 — All four candidates move (owner's choice).** Rejected: moving only the registry, which has the one
  second consumer (the modder).
- **D-S4-2 — The registry and the guard keep their names and behaviour** and become public types of
  `Darkraise.Imaging.Editor`, namespace `Darkraise.Imaging.Editor`. Rejected: a rename to `EditorDocumentRegistry`,
  which is churn across darkfoto's tests for no reader's gain; a one-document variant for the modder, which a
  registry holding one document already is.
- **D-S4-3 — The crash dump goes to core `Darkraise`**, `Darkraise.Diagnostics`, as a primitive the host wires.
  Rejected: wiring dumps into Win32UI's `DarkraiseApplication` through configuration, which no second application
  has asked for.
- **D-S4-4 — Single instance is built and wired (owner's choice).** Win32UI gains argument forwarding and darkfoto
  turns it on and opens its command-line files. Rejected: framework only (a new API with no live user); dropping
  the item.
- **D-S4-5 — Win32UI keeps its semaphore guard.** darkfoto's mutex is deleted. A named semaphore's handle closes when
  its process dies, so a crashed primary frees the slot without the abandoned-mutex path.
- **D-S4-6 — Forwarded arguments are length-prefixed UTF-8, not JSON,** so Win32UI needs no serializer context for
  NativeAOT.
- **D-S4-7 — The benchmarks become a framework project with a tool script (owner's choice).**
  `tests/Darkraise.Imaging.Benchmarks`, run by `tools/bench-imaging.sh`, gated only on reference hardware as today,
  not in CI. Rejected: putting the set inside `Darkraise.Imaging.Testing`, which every imaging test references; a
  report-only CI step.
- **D-S4-8 — Targets split by owner.** The framework project carries the engine rows' targets; darkfoto's file keeps
  its own rows; the loader takes several files and refuses a row id defined twice. Values are copied unchanged.

## 3. Design

### 3.1 The registry and the guard (`Darkraise.Imaging.Editor`, register row 1)

- `src/Darkraise.Imaging.Editor/DocumentRegistry.cs` and `DocumentAdoptionGuard.cs`: darkfoto's files moved, with
  public visibility, namespace `Darkraise.Imaging.Editor`, members and comments unchanged except references to
  darkfoto types (`ShellViewModel`, `OpenRouter`, `ShellViewModel.Tabs.cs`) reworded as "the host" where they
  describe a caller rather than a constraint.
- darkfoto deletes `Shell/DocumentRegistry.cs` and `Shell/DocumentAdoptionGuard.cs`; its source, App tests and
  GuiVerify gain `using Darkraise.Imaging.Editor;` where they need it.
- `DocumentRegistryTests` move to `tests/Darkraise.Imaging.Editor.Tests`. The guard's own facts in
  `GhostDocumentTests` move beside them; facts that drive `OpenRouter`, `NewFromClipboardCommand` or
  `RecoveryAdapters` stay in darkfoto.
- The editor README documents both types and says a host with one document per tab uses a registry holding one
  document.
- The modder spec's §9.3 sentence becomes "in a `DocumentRegistry` holding the tab's one document", on a docs
  branch in the modder repository merged on the owner's "merge it".

### 3.2 The crash dump (core `Darkraise`, register row 4)

- `src/Darkraise/Diagnostics/CrashDump.cs`: darkfoto's file moved, namespace `Darkraise.Diagnostics`, `DumpKind`
  with it. Behaviour unchanged, including the helper-process self-dump and its 30-second timeout.
- New: `public static bool TryRunHelper(string[] args, TextWriter output, out int exitCode)`. When `args[0]` is
  `HelperSwitch` it parses `<pid> <path> [kind]`, writes the dump and returns true with darkfoto's exit codes today
  (2 usage, 3 write failure, 0 success); otherwise it returns false and touches nothing. darkfoto's
  `Program.WriteDump` is replaced by a call to it, still first in `SmokeRunner.Run`.
- darkfoto's `DiagnosticsBootstrap` and `DiagnosticsService` call the framework type; nothing else of theirs moves.
- `CrashDumpRetryTests` and the dump-only facts of `DiagnosticsTests` and `SmokeArgsTests` move to
  `tests/Darkraise.Tests/Diagnostics/`, ported from xUnit v3 (darkfoto's App suite) to xUnit 2.9 (`Darkraise.Tests`);
  facts about darkfoto's handlers stay.
- Core's README lists `Diagnostics/`; CLAUDE.md's core architecture list gains it.

### 3.3 Single instance with forwarding (`Darkraise.Win32UI` and darkfoto, register row 3)

**Framework.**
- `DarkraiseApplication.Run(string[] args)` and `RunAot(string[] args)`; `Run()` and `RunAot()` pass an empty
  array. `public IReadOnlyList<string> Arguments { get; }`, set before `OnStarted`.
- `ApplicationConfiguration.ForwardArguments` (bool, default false), read only when `SingleInstance` is true.
- Second launch, guard taken: with `ForwardArguments` and at least one argument, it calls
  `AllowSetForegroundWindow(ASFW_ANY)`, connects to the primary's pipe (2-second bounded connect), writes the
  arguments and exits; with no arguments, or without the flag, it exits as today. A failed connect (a primary
  still starting, or a stale guard) exits without retrying.
- Primary: from just before `OnStarted` until shutdown it listens on the pipe. For each complete payload it posts
  to the UI thread (`MessageLoop.BeginInvoke`), restores the root window if minimised, activates it, then calls
  `protected virtual void OnArgumentsForwarded(IReadOnlyList<string> args)`. Shutdown cancels the listener.
- Pipe: name `Darkraise.{ApplicationName}.{sessionId}.args` (the logon session id from
  `Process.GetCurrentProcess().SessionId`), created with `PipeOptions.CurrentUserOnly | PipeOptions.Asynchronous`.
- Payload: an `int32` count, then per argument an `int32` byte length and the UTF-8 bytes; little-endian. A payload
  that is truncated, has a negative length or exceeds 1 MiB in total is discarded and listening continues.
- New type `Application/ArgumentChannel.cs` (internal) holds the send, the listen loop and the payload codec;
  `DarkraiseApplication` uses it. Win32UI already grants `InternalsVisibleTo` to `Darkraise.Tests`.
- Tests (`tests/Darkraise.Tests/Win32UI/ArgumentChannelTests.cs`, a real pipe in one process, no window): a round
  trip of paths with spaces and non-ASCII characters; send with nothing listening fails within the bound; a
  malformed and an oversized payload are skipped and the next good one arrives; cancelling stops the listener.
  `OnArgumentsForwarded` is reached through a test seam that hands the listener's callback a payload, never a live
  second process.

**darkfoto.**
- `Program.Main(string[] args)` passes `args` to `SmokeRunner.Run`, which passes them on to
  `DarkfotoApplication.RunInteractive(args)` and `RunAot(args)` after the headless switches.
- `DarkfotoApplication` sets `SingleInstance = true` and `ForwardArguments = true`. After the recovery prompt has
  run (the slot `ShowRecoveryPromptAsync`'s comment reserves), it opens `Arguments` when there are any;
  `OnArgumentsForwarded` opens the forwarded list. Both call one method that routes through
  `OpenRouter.OpenManyAsync` and reports outcomes as a drop does (`DropController`'s reporting, reused, not copied).
- Deleted: `Startup/SingleInstanceGate.cs`, `Startup/InstanceChannel.cs`, `Startup/StartupJsonContext.cs`,
  `tests/Darkfoto.App.Tests/Startup/SingleInstanceGateTests.cs`; `StartupTests.cs:131`'s comment is updated;
  `docs/d1-wiring-backlog.md` entry 7 is closed with the commit.
- darkfoto's CHANGELOG `Unreleased` gains: "Opening a picture while darkfoto is already running opens it in the
  running window instead of starting a second copy."

### 3.4 The engine benchmarks (`tests/Darkraise.Imaging.Benchmarks`, register row 2)

- New project `tests/Darkraise.Imaging.Benchmarks/Darkraise.Imaging.Benchmarks.csproj`, `net10.0`, `OutputType`
  `Exe`, referencing `Darkraise.Imaging` and `Darkraise.Imaging.Testing`, added to the solution. Namespaces
  `Darkraise.Imaging.Benchmarks`, `.Rows`, `.Kernels`.
- Moved into it: the benchmark set of §1.4 (`BenchmarkHarness.cs`, `BenchmarkTargets.cs`, `HardwareFingerprint.cs`,
  `EngineBuildGuard.cs`, `Kernels/TileBlend.cs`, `SimdSpike.cs`) and the nineteen engine rows, with a
  `BenchmarkJsonContext` for `TargetsFile`, `BenchmarkReport` and `SimdSpikeReport`. Public as today, so darkfoto's
  develop rows keep deriving from `BenchRow`.
- `BenchmarkTargets.Load(params string[] paths)`: rows from every file; the reference fingerprint must be equal in
  every file that has one, else it throws; a row id in two files throws.
- `tests/Darkraise.Imaging.Benchmarks/targets.json`: schema 1, the reference fingerprint, and the nineteen rows'
  entries copied from darkfoto's `benchmarks.json`. darkfoto's file keeps its own thirteen (`tab.switch`, ten
  `develop.*` rows and two `spike.*` rows).
- `Program.Main`: `bench [row ids...] [--force-gate]` runs the engine rows against the framework file and prints the
  report; exit code non-zero only for a gated miss on reference hardware, as darkfoto's harness decides today.
  Rows that read a picture use the framework's `VerificationAssets`.
- `tools/bench-imaging.sh [row ids...]`: Release build of the project, then `bench`, with a timeout and the
  build-server shutdown the other scripts do. Not in CI.
- `Darkraise.Imaging.Tests` gains `Benchmarks/` with the moved tests (§1.4's six files), referencing the new
  project; they run under `tools/test-imaging.sh`.
- darkfoto: `Darkfoto.Verification.Core` keeps `DarkfotoProcess`, `CrashInjectionRunner`, `SessionPlayer`,
  `JobObject`, `AssemblyRefInspector`, `TabSwitchBenchRow` and a `VerificationJsonContext` reduced to the session
  types, and references the framework project. `dfverify bench` lists the framework's rows and its own and loads
  both target files. `DfverifyCommandTests`' "every row is wired in" check covers both files.

## 4. Out of scope, deliberately

- The shell glue, GuiVerify, `Darkfoto.Engine.Native`, Library mode, the generic controls and `RotatingLog` (see
  "What stays in darkfoto").
- Wiring crash dumps or a log sink into Win32UI's `DarkraiseApplication` (D-S4-3).
- Benchmarks in CI (D-S4-7), and moving `CrashInjectionRunner` or `SessionPlayer`.
- Any change to engine or editor behaviour, and any change to a benchmark target's value.
- The modder's adoption itself (its own register), beyond the one §9.3 sentence.

## 5. Verification

Each plan's checkpoint shows, against a baseline taken before its first task:
- `Darkraise.Tests` (`tools/test.sh`), the imaging suite and the editor suite (`tools/test-imaging.sh`,
  `--project editor`) green;
- darkfoto's `Darkfoto.App.Tests` (one namespace per process), `Darkfoto.Verification.Tests`, GuiVerify and its
  format and AOT gates green; csharpier clean at 130;
- the modder built against the branch (`scripts/build.ps1 -Repo modder` in `../darkraise-modder`, build only, no
  change to that repository), since Win32UI and core change;
- for 4-2: the live check by hand, captured: darkfoto running, a second launch with a file path, the file opens in
  the first window, the window comes forward and the second process exits;
- for 4-3: `dfverify bench` on this machine before and after, with the same row ids and every result within the
  row's existing tolerance, and `tools/bench-imaging.sh` producing the nineteen engine rows.

## 6. Risks

- **Moved tests losing coverage.** Each plan counts the moved facts before and after; a fact neither moved nor
  kept is a finding.
- **The forwarding pipe as an input channel.** `CurrentUserOnly` limits it to the user's own processes, which can
  already open files as that user; the size cap and the parser's bounds keep a hostile payload from exhausting
  memory.
- **A forward lost while the primary starts.** A second launch during the primary's startup, before it listens,
  fails its connect and exits; the file does not open. Accepted: the window is the primary's startup, and the user
  can open it again.
- **Single instance in a developer's workflow.** A darkfoto already running receives a second launch's files, so a
  debug launch with a file argument goes to the running copy. GuiVerify and the headless switches are unaffected
  (§1.3).
- **Benchmarks on two roots.** A target edited in one file and not the other cannot happen: each row has exactly
  one file, and the loader refuses duplicates.

## 7. Definition of done

Every test of §3 passes; §5 holds in each checkpoint; READMEs (editor, core, Win32UI) and the framework CHANGELOG
record the new types and members; CLAUDE.md lists `Diagnostics/` in core and the benchmarks project; darkfoto's
CHANGELOG has the single-instance line; register rows 1 to 4 are done; the modder spec's §9.3 sentence is updated;
one commit per logical change in each repository, local only.

## 8. Plan shape

Three plans, each its own branch in both repositories, in place (darkfoto builds against the framework's working
tree through `DarkraisePath`), merged framework first on the owner's "merge it":
1. **4-1, the moves** (§3.1, §3.2): `feat/imaging-4-1-moves`.
2. **4-2, single instance** (§3.3): `feat/imaging-4-2-single-instance`.
3. **4-3, the benchmarks** (§3.4): `feat/imaging-4-3-benchmarks`.

The plans are independent; this order runs the smallest first. Each is executed subagent-driven and reviewed to
convergence before execution.
