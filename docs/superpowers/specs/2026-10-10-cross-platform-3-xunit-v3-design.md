# Cross-platform spec 3 — one test stack: xUnit v3 on Microsoft Testing Platform

**Execution strategy:** sequential — one chain of dependent changes: the shared version line first, then each suite,
then the runner that drives all four, then CI and docs; the runner cannot be verified until every suite has moved.

**Written 2026-10-10**, from a read of darkraise-framework at `f08d745b` (`master`, spec 2 merged). Designed in
conversation with the owner, who ruled on every open question below and approved each section before this draft.

**Why.** Spec 4 (`2026-10-09-cross-platform-4-portable-imaging-design.md`, ruling 4) merges the engine's tests into
`Darkraise.Tests` in plan 4c. The engine's suites run xUnit v3 on Microsoft Testing Platform (MTP); `Darkraise.Tests`
and `Darkraise.Win32UI.Tests` run xUnit 2 on VSTest. This spec puts all four suites on one stack and one runner first.

**Register.** `docs/superpowers/registers/2026-10-09-cross-platform.md`, row 25.

## 1. Owner rulings (2026-10-10)

1. **One script drives every suite.** `tools/test.sh` runs core, Win32UI, imaging and the editor suite;
   `tools/test-imaging.sh` is folded in and deleted.
2. **The positional filter keeps today's meaning**: "the fully qualified test name contains the text", through
   xUnit 4's VSTest-syntax `--filter "FullyQualifiedName~text"`.
3. **Upgrade all four suites now** to the newest releases: `xunit.v3` **4.0.2** (published 2026-10-09) and
   `Microsoft.Testing.Platform` / `Microsoft.Testing.Extensions.TrxReport` **2.5.1** (published 2026-10-07).
4. **Sequential execution** (the header line).

## 2. What is there

Read and measured 2026-10-10 on this machine (SDK 10.0.401, no `global.json`).

- `tests/Darkraise.Tests` (`net10.0`) and `tests/Darkraise.Win32UI.Tests` (`net10.0-windows`): `xunit` 2.9.3,
  `xunit.runner.visualstudio` 3.1.4, `Microsoft.NET.Test.Sdk` 17.14.1, `coverlet.collector` 6.0.4 (no workflow
  collects coverage). Neither is warnings-as-errors.
- `tests/Darkraise.Imaging.Tests` and `tests/Darkraise.Imaging.Editor.Tests`: `xunit.v3` 1.0.0,
  `Microsoft.Testing.Platform` and `Microsoft.Testing.Extensions.TrxReport` 1.9.1, `OutputType Exe`,
  `UseMicrosoftTestingPlatformRunner`, `TestingPlatformDotnetTestSupport`, `TreatWarningsAsErrors`,
  `AnalysisLevel=latest-recommended`. `ParallelismCap.cs:41` holds `[assembly: CollectionBehavior(MaxParallelThreads
  = 16)]`.
- **xUnit 2 surface in use:** `using Xunit.Abstractions;` in 6 files (1 core, 5 Win32UI); `Xunit.Sdk.XunitException`
  in 4 files; 8 `DisableParallelization` collections; 3 `[ModuleInitializer]`s in Win32UI; traits `Category=Timing`
  (Win32UI), `SystemFontDependent` and `Portable` (imaging). No `IAsyncLifetime`, fixtures, custom orderers,
  `xunit.runner.json` or `async void` tests.
- **Runners.** `tools/test.sh` runs `dotnet test` (VSTest) on core and Win32UI with `--filter
  "FullyQualifiedName~text"`, then kills `testhost` processes it spawned. `tools/test-imaging.sh` runs each
  imaging suite's executable one exact namespace per process (`--filter-namespace`), discovered from
  `--list-tests`, with a listed-versus-ran check, `--trx` and `--filter-not-trait`. `tools/lib.sh` holds the project
  paths, `kill_spawned_since` and the build-server shutdown. `tools/orphans.ps1` matches `testhost|dotnet|…`.
- **CI.** `ci.yml` and `publish.yml` run `dotnet test … --no-build -c Release --filter "Category!=Timing" --logger
  "trx"` for core and Win32UI and `tools/test-imaging.sh` for imaging and the editor suite; `portable-tests.yml` runs
  core through `dotnet test` on ubuntu and macos and the imaging dll directly with `--filter-trait
  "Category=Portable" --minimum-expected-tests 350`.
- **Docs.** CLAUDE.md's Build Commands, raw equivalents, principle 1a and Testing gotchas name both scripts and
  `dotnet test`; `.claude/skills/{resume,pause,next-phase}` name `tools/test.sh`.

### 2.1 Trial migrations (throwaway worktrees, deleted)

- **xunit.v3 1.0.0:** both suites compiled once the six `Xunit.Abstractions` usings were removed. Core: 2,155 total,
  2,138 passed, 17 skipped (identical to xUnit 2). Win32UI (Release): 11,964 total, 11,961 passed, 1 failed, 2
  skipped. The failure, `MessageLoopTests.Lifecycle_InitializeInstallsContext_StopRejectsMarshaling_ReinitializeRecovers`,
  asserts the static `MessageLoop` starts uninitialised while a sibling fact in the same class initialises it; xUnit
  2's order happened to run it first. The second skip is the Debug-only trace-listener fact under Release.
- **xunit.v3 4.0.2 + MTP 2.5.1 (core only, with the `global.json` of §3.1):** builds; xunit.analyzers 2.2.0 adds 188
  warnings, mostly `xUnit1051` (pass `TestContext.Current.CancellationToken`) and some `xUnit2031` (`Assert.Single`
  after `Where`). Probes against the core dll:
  - `--filter "FullyQualifiedName~Html"` → 655; `~StructuredTextReaderTests` → 1; a filter matching nothing → total
    0, exit code 8.
  - `--filter` combined with `--filter-namespace` or `--filter-not-trait` aborts: `Cannot add simple filter or query
    filter; VSTest filter already exists`.
  - The VSTest syntax has no `Namespace` or `ClassName` property (both select 0).
  - `(FullyQualifiedName~Darkraise.Tests.Text.Html.XPathTests.|FullyQualifiedName~Darkraise.Tests.Text.Html.XPathTests+)&Category!=Timing`
    → 170, exactly the listed `XPathTests` tests (nested classes use `+`); adding `&FullyQualifiedName~Null` → 9.
  - `--list-tests` honours `--filter` and prints `Test discovery summary: found N test(s)`.
  - `Category!=Timing` parses, but core has no `Timing` test, so its exclusion is unproven (§6 item 3).

### 2.2 What xUnit 4 and MTP 2 change (release notes)

- xUnit 4.0 (https://xunit.net/releases/v3/4.0.0): MTP v1 support removed; tests order collection → class → method →
  case; `[assembly: CollectionBehavior]`'s `MaxParallelThreads` is obsolete in favour of `[assembly:
  Parallelization(MaxThreads = …)]`; new `--filter` (VSTest syntax).
- MTP 2 (https://learn.microsoft.com/en-us/dotnet/core/testing/microsoft-testing-platform-migration-from-v1-to-v2):
  on the .NET 10 SDK, `dotnet test` drives MTP projects only after a `global.json` selects the MTP runner;
  `TestingPlatformDotnetTestSupport` now fails with "Testing with VSTest target is no longer supported by MTP on .NET
  10 SDK and later".

## 3. The stack

### 3.1 Declared once

- **`global.json`** (new, repository root) holds only `{ "test": { "runner": "Microsoft.Testing.Platform" } }`. It pins
  no SDK.
- **`tests/Directory.Build.props`** (new) defines `XunitV3Version` = `4.0.2` and `TestingPlatformVersion` = `2.5.1`, and
  adds `xUnit1051` to `NoWarn` (ruling below). No `Directory.Build.props` exists above `tests/` today; this one applies
  to every project under `tests/`, which is harmless for the non-test projects (they reference neither property and
  have no xUnit analyzers).

### 3.2 The four suites

`Darkraise.Tests`, `Darkraise.Win32UI.Tests`, `Darkraise.Imaging.Tests`, `Darkraise.Imaging.Editor.Tests` share one
property set: `IsTestProject`, `OutputType Exe`, `UseMicrosoftTestingPlatformRunner`. Each references `xunit.v3`
`$(XunitV3Version)` and `Microsoft.Testing.Extensions.TrxReport` `$(TestingPlatformVersion)`.

- Core and Win32UI drop `xunit`, `xunit.runner.visualstudio`, `Microsoft.NET.Test.Sdk` and `coverlet.collector`.
- The imaging suites drop `TestingPlatformDotnetTestSupport` and their explicit `Microsoft.Testing.Platform`
  reference (`xunit.v3` 4.0.2 brings `Microsoft.Testing.Platform` 2.5.1 through `xunit.v3.core.mtp-v2`).
- Everything else in the project files is unchanged: warning levels, `NoWarn` lists, references, resources.

### 3.3 Source changes the move forces

- The six `using Xunit.Abstractions;` lines are deleted (`ITestOutputHelper` lives in `Xunit`).
- `ParallelismCap.cs`: `[assembly: CollectionBehavior(MaxParallelThreads = 16)]` becomes `[assembly:
  Parallelization(MaxThreads = 16)]`, with its comment updated; the obsolete form would fail the strict build.
- `MessageLoopTests`' lifecycle fact stops assuming the static loop starts uninitialised. `MessageLoop` has no way
  back to that state (`IsInitialized` is `_uiThreadId != 0`, and nothing clears it), so `src/Darkraise.Win32UI/Core/
  MessageLoop.cs` gains `internal static void ResetForTest()`, clearing `_uiThreadId` and `_stopped` (the repository's
  `*ForTest` seam idiom; `Darkraise.Win32UI.Tests` already sees internals). The fact calls it first and keeps
  asserting every transition it asserts today, ending re-initialised as it does now. The window in which the loop is
  uninitialised is no wider than the one the fact's existing `NotifyStopped()` step already opens.
- **Rule for further breakage.** Any compile error or ordering failure the move surfaces (xUnit 4's new ordering, the
  imaging suites' jump from 1.0.0) is fixed in the test so it holds in any order; never with a test-order attribute
  or orderer.

### 3.4 Analyzers

- `xUnit1051` is suppressed for all four suites in `tests/Directory.Build.props`. The tests finish in milliseconds and
  threading a token through hundreds of calls changes no behaviour. Removing the suppression is a deferred register
  row.
- Every other new xunit.analyzers 2.2.0 finding in the two warnings-as-errors imaging projects is fixed in code. In
  core and Win32UI they stay warnings, as today.
- The plan measures the imaging findings before fixing them; if a rule other than `xUnit1051` needs more than a
  mechanical edit at many sites, it goes to the owner.

## 4. The runner: `tools/test.sh`

```text
tools/test.sh [--project <suite>[,<suite>…]|all] [text] [--shard <namespace>]... [--exclude-trait Name=Value]...
              [-c Debug|Release] [--no-build] [--timeout <seconds>] [--trx <dir>] [--raw]
```

- **Suites** are `core`, `win32ui`, `imaging`, `editor`. Without `--project` it runs `core,win32ui` (today's default);
  `all` runs the four.
- **A suite table in `tools/lib.sh`** gives each suite its project, test-dll path pattern, default configuration and
  mode. Core and Win32UI: Debug (so Debug-only facts keep running), `whole` mode (one process). Imaging and editor:
  Release, `sharded` mode. `-c` overrides the configuration for every selected suite.
- **Build**, unless `--no-build`: `dotnet build <project> -c <configuration>` per suite, bounded by a timeout, errors
  printed once.
- **Run**: `dotnet <suite dll> --no-ansi [--filter <expression>] [--report-trx …]`, bounded by `--timeout` (default
  1800 s) per process. `dotnet <dll>` runs the same way on Windows, Ubuntu and macOS.
- **One filter expression.** xUnit 4 refuses to combine `--filter` with any other filter option (§2.1), so the runner
  composes everything into one VSTest-syntax expression, its parts joined with `&`:
  - the positional text → `FullyQualifiedName~text`;
  - each `--exclude-trait Name=Value` → `Name!=Value`;
  - a shard → an OR group of the classes declared directly in that namespace, read from `--list-tests`:
    `(FullyQualifiedName~Ns.Class.|FullyQualifiedName~Ns.Class+|…)`, so a shard is its exact namespace and child
    namespaces stay separate shards, as today.
  - No part → no `--filter` argument.
- **Sharded mode.** The runner lists the suite's tests (with the text and trait parts applied, when given), derives the
  namespaces and their classes, and runs one process per namespace. `--shard` limits the run to the named namespaces
  (replacing `test-imaging.sh`'s positional argument). A shard total below its listed count fails the run, as
  today's listed-versus-ran check does.
- **Reporting**, per suite: build errors once, failed tests once, then the `total`, `failed`, `succeeded`, `skipped`
  lines (per shard, then a suite line, in sharded mode).
- **Zero tests.** MTP exit code 8 ("zero tests ran") in a suite is reported as "the filter matched nothing in this
  suite" and does not fail the run when a text filter was given; without one it fails.
- **`--trx <dir>`** writes one TRX file per process into `<dir>`, named after the suite (and shard), through the
  TrxReport extension's `--report-trx --report-trx-filename <name> --results-directory <dir>`, the flags
  `test-imaging.sh` passes today on 1.9.1; the plan verifies them on 2.5.1 before relying on them.
- **Exit code**: 0 when every selected suite passed, 1 otherwise, 2 for bad arguments.
- **Cleanup**: `kill_spawned_since` matches processes whose command line names the suite's dll (there is no
  `testhost` under MTP), then the build server is shut down. `tools/orphans.ps1` adds the four suite names to its
  pattern.
- `tools/test-imaging.sh` is deleted.

## 5. CI and docs

- **`ci.yml` and `publish.yml`**: the core and Win32UI steps become `tools/test.sh --project <suite> --no-build -c
  Release --exclude-trait Category=Timing --trx "$GITHUB_WORKSPACE/test-results/<suite>"`; the imaging steps become
  `tools/test.sh --project imaging --no-build -c Release --exclude-trait Category=SystemFontDependent --trx …` and
  `tools/test.sh --project editor --no-build -c Release --trx …`. The upload paths become `test-results`. The comments
  that explain `Timing` and `SystemFontDependent` stay.
- **`portable-tests.yml`**: the core job runs `tools/test.sh --project core -c Release --exclude-trait Category=Timing
  --trx …`; the imaging job keeps calling the dll directly with `--filter-trait "Category=Portable"
  --minimum-expected-tests 350` (legal, no VSTest filter), on the new stack.
- **CLAUDE.md**: the Build Commands line for `tools/test.sh` describes the new interface and the `tools/test-imaging.sh`
  line goes; the raw equivalents become `dotnet test --project <csproj>` under the root `global.json`; principle 1a's
  test sentence names `tools/test.sh --project imaging|editor`; the Testing gotchas mention that the four suites are
  MTP executables and that `--filter` is the only filter the runner passes.
- `.claude/skills/{resume,pause,next-phase}`: checked; their `tools/test.sh` lines stay valid and are changed only if a
  flag they name changed.
- No CHANGELOG entry: no shipped package changes.

## 6. Acceptance

Baseline first, on `master` before any change: every suite's total, failed and skipped counts; the Win32UI count for
`FullyQualifiedName~NodeGraph`; the Win32UI count of `Category=Timing` tests.

1. All four suites run on `xunit.v3` 4.0.2 and MTP 2.5.1 with the baseline totals, 0 failed, and the baseline skips.
2. `tools/test.sh --project win32ui NodeGraph` runs the baseline `NodeGraph` count.
3. `--exclude-trait Category=Timing` runs the Win32UI total minus the baseline `Timing` count.
4. `tools/test.sh --project imaging` runs every listed namespace as its own process and reports no missing namespace;
   `--shard <ns>` with a text filter runs only matching tests of that namespace.
5. A text filter that matches nothing in one selected suite is reported and exits 0; zero tests without a filter
   exits 1.
6. `dotnet test --project tests/Darkraise.Tests/Darkraise.Tests.csproj` runs the core suite under the root
   `global.json`.
7. `tools/test-imaging.sh` no longer exists, and `rg test-imaging` finds nothing in `.github/`, `tools/`, `CLAUDE.md`
   or `.claude/`.
8. Both imaging projects build with `TreatWarningsAsErrors`, with `xUnit1051` as the only xUnit suppression.
9. No test or build process started by a run outlives it.
10. CI is green on Windows, Ubuntu and macOS on a `feat/**` push (the owner pushes; this item closes as `verify`).

## 7. Register dispositions

- Row 25: assigned to this spec; done when §6 passes (item 10 as `verify`).
- New, deferred: remove the `xUnit1051` suppression by passing `TestContext.Current.CancellationToken` (owner ruling
  2026-10-10: suppressed, tests are short).

## 8. Out of scope

- Making core's and Win32UI's test projects warnings-as-errors.
- Code coverage (no workflow collects it; `coverlet.collector` goes).
- Moving the engine's tests into `Darkraise.Tests` (spec 4, plan 4c).
