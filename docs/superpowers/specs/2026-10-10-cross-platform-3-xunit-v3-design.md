# Cross-platform spec 3 — one test stack: xUnit v3 on Microsoft Testing Platform

**Execution strategy:** sequential — one chain of dependent changes: the four suites move together onto the shared
version line, then the runner that drives them, then CI and docs; the runner cannot be verified until every suite has
moved.

**Written 2026-10-10**, from a read of darkraise-framework at `f08d745b` (`master`, spec 2 merged). Designed in
conversation with the owner, who ruled on every open question below and approved each section before this draft.

**Reviewed the same day** by Fable against the repository, darkfoto and the xUnit and MTP documentation
(`docs/superpowers/notes/2026-10-10-cross-platform-3-fable-review.md`): two majors, ten minors, seven nits, all folded
in (§9).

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
5. **`tools/test.sh` is a Windows tool** (after the Fable review, M2). It serves local runs and the Windows CI jobs;
   the ubuntu and macos jobs call the test dll directly, as `portable-tests.yml`'s imaging job already does.

## 2. What is there

Read and measured 2026-10-10 on this machine (SDK 10.0.401, no `global.json`).

- **Root `Directory.Build.props`** (`VersionPrefix` 2.0.0, `IsPackable` false, `ContinuousIntegrationBuild`, package
  metadata, icon and README pack items) applies to every project, including all eight under `tests/`;
  `publish.yml:66` reads it.
- `tests/Darkraise.Tests` (`net10.0`) and `tests/Darkraise.Win32UI.Tests` (`net10.0-windows`): `xunit` 2.9.3,
  `xunit.runner.visualstudio` 3.1.4, `Microsoft.NET.Test.Sdk` 17.14.1, `coverlet.collector` 6.0.4 (no workflow
  collects coverage). Neither is warnings-as-errors.
- `tests/Darkraise.Imaging.Tests` and `tests/Darkraise.Imaging.Editor.Tests`: `xunit.v3` 1.0.0,
  `Microsoft.Testing.Platform` and `Microsoft.Testing.Extensions.TrxReport` 1.9.1, `OutputType Exe`,
  `UseMicrosoftTestingPlatformRunner`, `TestingPlatformDotnetTestSupport`, `TreatWarningsAsErrors`,
  `AnalysisLevel=latest-recommended`. `ParallelismCap.cs:41` holds `[assembly: CollectionBehavior(MaxParallelThreads
  = 16)]`.
- **xUnit surface in use.**
  - Core and Win32UI (xUnit 2): `using Xunit.Abstractions;` in 6 files (1 core, 5 Win32UI); `Xunit.Sdk.XunitException`
    in 6 files (4 qualified, 2 through `using Xunit.Sdk;`); 8 `DisableParallelization` collections; traits
    `Category=Timing` (5 Win32UI sites). No `IAsyncLifetime`, fixtures, custom orderers, `xunit.runner.json`, generic
    test classes or `async void` tests.
  - Imaging and editor (xunit.v3 1.0.0, which spec 3 moves three majors): `IClassFixture<EngineFixture>`
    (`Formats/EngineFixtureTests.cs:6`); `Assert.SkipUnless`/`SkipWhen` (`Formats/AtomicFileTests.cs`,
    `Formats/IoErrorsTests.cs`, `Diagnostics/TempHygieneTests.cs`, `Formats/ExportGoldenTests.cs`);
    `TestContext.Current.AddWarning` (`Verification/ToleranceGateTests.cs:27`); two `ITraitAttribute`
    implementations under `using Xunit.v3;` (`PortableAttribute.cs`, `Text/SystemFontDependentAttribute.cs`);
    `using Xunit.Sdk;` in `Documents/RevisionReadConcurrencyTests.cs`; 2 more `DisableParallelization` collections
    (`Runtime/ConfigureTests.cs:7`, `Benchmarks/BenchmarkRowsCollection.cs:8`).
  - **Module initialisers (6):** Win32UI `HwndGuardTests.cs:13`, `MotionSettingsScope.cs:15`, `TestInputState.cs:22`;
    imaging `TestRecoveryRootInitializer.cs:16`; editor `ThemeInitializer.cs:8`, `TestRecoveryRootInitializer.cs:18`.
    Under MTP the test assembly is the entry assembly, so Win32UI's three run when the test executable starts, before
    xUnit's generated `Main`, instead of when `testhost` loads the dll.
- **Runners.** `tools/test.sh` runs `dotnet test` (VSTest) on core and Win32UI with `--filter
  "FullyQualifiedName~text"`, then kills `testhost` processes it spawned. `tools/test-imaging.sh` runs each imaging
  suite's apphost (`bin/Release/<tfm>/<Suite>.exe`) one exact namespace per process (`--filter-namespace`, discovered
  from `--list-tests`), with a listed-versus-ran check, `--trx` and `--filter-not-trait`. `tools/lib.sh` holds the
  project paths, `kill_spawned_since` (matches the process image name through `pwsh`/`Get-CimInstance`) and the
  build-server shutdown; it reads `$LOCALAPPDATA` under `set -u`, so it is Windows-only. `tools/orphans.ps1` matches
  `testhost|dotnet|…`.
- **CI.** `ci.yml` and `publish.yml` run `dotnet test … --no-build -c Release --filter "Category!=Timing" --logger
  "trx"` for core and Win32UI and `tools/test-imaging.sh` for imaging (`--filter-not-trait
  "Category=SystemFontDependent"`) and the editor suite; `portable-tests.yml` runs core through `dotnet test` on ubuntu
  and macos and the imaging dll directly with `--filter-trait "Category=Portable" --minimum-expected-tests 350`.
- **Docs.** CLAUDE.md's Build Commands, raw equivalents, principle 1a and Testing gotchas; `README.md:133-134` and
  `docs/win32ui/extending-controls.md:374` (`dotnet test tests/...csproj`); `.claude/skills/{resume,pause,next-phase}`
  name `tools/test.sh`.

### 2.1 Trial migrations (throwaway worktrees, deleted)

- **xunit.v3 1.0.0 (core and Win32UI):** both suites compiled once the six `Xunit.Abstractions` usings were removed.
  Core: 2,155 total, 2,138 passed, 17 skipped (identical to xUnit 2). Win32UI (Release): 11,964 total, 11,961 passed,
  1 failed, 2 skipped. The failure,
  `MessageLoopTests.Lifecycle_InitializeInstallsContext_StopRejectsMarshaling_ReinitializeRecovers`, asserts the static
  `MessageLoop` starts uninitialised while a sibling fact in the same class initialises it; xUnit 2's order happened to
  run it first. The second skip is the Debug-only trace-listener fact under Release.
- **xunit.v3 4.0.2 + MTP 2.5.1 (core only, with the `global.json` of §3.1):** builds; xunit.analyzers 2.2.0 adds 188
  warnings, mostly `xUnit1051` (pass `TestContext.Current.CancellationToken`) and some `xUnit2031` (`Assert.Single`
  after `Where`). Win32UI, imaging and the editor suite were **not** trialled on 4.0.2; the plan measures each first
  (§3.5). Probes against the core dll:
  - `--filter "FullyQualifiedName~Html"` → 655; `~StructuredTextReaderTests` → 1; a filter matching nothing → total
    0, exit code 8.
  - `--filter` combined with `--filter-namespace` or `--filter-not-trait` aborts: `Cannot add simple filter or query
    filter; VSTest filter already exists`. `--filter-namespace` alone → 650.
  - The VSTest syntax has no `Namespace` or `ClassName` property (both select 0).
  - `(FullyQualifiedName~Darkraise.Tests.Text.Html.XPathTests.|FullyQualifiedName~Darkraise.Tests.Text.Html.XPathTests+)&Category!=Timing`
    → 170, exactly the listed `XPathTests` tests (nested classes use `+`); adding `&FullyQualifiedName~Null` → 9.
  - `--list-tests` honours `--filter` and prints `Test discovery summary: found N test(s)`.
  - `Category!=Timing` parses, but core has no `Timing` test, so its exclusion is unproven (§6 item 3).

### 2.2 What xUnit 4 and MTP 2 change (release notes)

- xUnit 4.0 (https://xunit.net/releases/v3/4.0.0): MTP v1 support removed; "many breaking changes (mostly limited to
  extensibility APIs)"; tests order collection → class → method → case; `[assembly: CollectionBehavior]`'s
  `MaxParallelThreads` is obsolete in favour of `[assembly: Parallelization(MaxThreads = …)]`; new `--filter` (VSTest
  syntax) and `--report-xunit-trx`.
- xUnit 4.0.2 (https://xunit.net/releases/v3/4.0.2): fixes "the new parallelization system that was sometimes causing
  tests marked as non-parallel to run as [parallel]".
- MTP 2 (https://learn.microsoft.com/en-us/dotnet/core/testing/microsoft-testing-platform-migration-from-v1-to-v2):
  on the .NET 10 SDK, `dotnet test` drives MTP projects only after a `global.json` selects the MTP runner, and then
  "it is an error if any of the test projects use VSTest" (https://learn.microsoft.com/en-us/dotnet/core/tools/dotnet-test-mtp);
  `TestingPlatformDotnetTestSupport` fails with "Testing with VSTest target is no longer supported by MTP on .NET 10
  SDK and later". `dotnet test` takes `--project <csproj>`; test-application options follow a literal `--`.

## 3. The stack

### 3.1 Declared once

- **`global.json`** (new, repository root) holds only `{ "test": { "runner": "Microsoft.Testing.Platform" } }`. It pins
  no SDK. It lands in the commit that moves core and Win32UI (§3.2), the last two VSTest projects: with it in place
  `dotnet test` refuses any VSTest project, and nothing drives the imaging suites through `dotnet test` before their
  own move, which follows in the next commit (amended 2026-10-10 while planning; it read "the same commit as the four
  project moves").
- **`tests/Directory.Build.props`** (new) first imports the root file, `<Import
  Project="$([MSBuild]::GetPathOfFileAbove('Directory.Build.props', '$(MSBuildThisFileDirectory)../'))" />`, so every
  project under `tests/` keeps the root properties (darkfoto consumes `Darkraise.Imaging.Testing` and
  `Darkraise.Imaging.Editor.Testing` from this folder by relative path). It then defines `XunitV3Version` = `4.0.2`
  and `TestingPlatformVersion` = `2.5.1`, and adds `xUnit1051` to `NoWarn` (§3.4); both are inert for the non-test
  projects, which reference neither property and carry no xUnit analyzers.

### 3.2 The four suites

`Darkraise.Tests`, `Darkraise.Win32UI.Tests`, `Darkraise.Imaging.Tests`, `Darkraise.Imaging.Editor.Tests` share one
property set: `IsTestProject`, `OutputType Exe`, `UseMicrosoftTestingPlatformRunner`. Each references `xunit.v3`
`$(XunitV3Version)` and `Microsoft.Testing.Extensions.TrxReport` `$(TestingPlatformVersion)`. TRX stays on the
platform's TrxReport extension (`--report-trx`), the option CI and the runner use today; `xunit.v3` itself brings only
`TrxReport.Abstractions`.

- Core and Win32UI drop `xunit`, `xunit.runner.visualstudio`, `Microsoft.NET.Test.Sdk` and `coverlet.collector`.
- The imaging suites drop `TestingPlatformDotnetTestSupport` and their explicit `Microsoft.Testing.Platform`
  reference (`xunit.v3` 4.0.2 brings `Microsoft.Testing.Platform` 2.5.1 through `xunit.v3.core.mtp-v2`).
- Everything else in the project files is unchanged: warning levels, `NoWarn` lists, references, resources.

### 3.3 Source changes the move forces

- The six `using Xunit.Abstractions;` lines are deleted (`ITestOutputHelper` lives in `Xunit`).
- `ParallelismCap.cs`: `[assembly: CollectionBehavior(MaxParallelThreads = 16)]` becomes `[assembly:
  Parallelization(MaxThreads = 16)]`, with its comment updated; the obsolete form would fail the strict build. The
  attribute is `Xunit.v3.ParallelizationAttribute`, so the file's `using Xunit;` becomes `using Xunit.v3;` (found by
  the planning trial, 2026-10-10: under `using Xunit;` the new form does not compile).
- **The imaging suites' extensibility surface** (§2: `EngineFixture`, the two `ITraitAttribute` attributes,
  `Assert.SkipUnless`/`SkipWhen`, `TestContext.Current.AddWarning`) is the first thing the imaging move checks: it
  compiles unchanged, or each break is ported to its 4.0 equivalent with the test's behaviour unchanged.
- **`MessageLoopTests`' lifecycle fact** stops assuming the static loop starts uninitialised. `MessageLoop` has no way
  back to that state (`IsInitialized` is `_uiThreadId != 0`, and nothing clears it), so
  `src/Darkraise.Win32UI/Core/MessageLoop.cs` gains `internal static void ResetForTest()`, clearing `_uiThreadId` and
  `_stopped` (the repository's `*ForTest` seam idiom; `Darkraise.Win32UI.Tests` already sees internals). The fact calls
  it first, keeps asserting every transition it asserts today, and re-initialises in a `finally`. Exposure to parallel
  tests: only `MessageLoopTests` calls `Initialize()` (the sole production caller, `DarkraiseApplication.cs:84`, is not
  reached by any test), so every test outside that class already runs on a thread where `CheckAccess()` is false. What
  the reset adds is a brief window in which `IsInitialized` reads false for other threads (`Controls/AsyncContent.cs:162`
  reads it); that state is the one every test saw before `MessageLoopTests` first ran, so no test may depend on
  either value, and the `finally` bounds the window. `MessageLoopTests` and `ApplicationExceptionHandlingTests` share
  the `MessageLoop` collection, so they never run concurrently with each other.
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

### 3.5 The version floor

4.0.2 is the floor, not only the newest: 4.0.1 carries the bug 4.0.2 fixes, which ran non-parallel collections in
parallel, and this repository depends on collection-level serialisation (`AutomationWindows`, `ThemeManager`,
`LayoutTiming`, `MessageLoop` and the imaging collections). The branch is all-or-nothing: the only rollback is the
current stack. The plan therefore starts by building and running each suite on 4.0.2, records what it surfaces, and
checks that collections still run as units and test collections still run in parallel by default (the totals and
durations against the baseline, and the `AutomationWindows` and `LayoutTiming` facts passing).

## 4. The runner: `tools/test.sh`

```text
tools/test.sh [--project <suite>[,<suite>…]|all] [text] [--shard <namespace>]... [--exclude-trait Name=Value]...
              [-c Debug|Release] [--no-build] [--timeout <seconds>] [--trx <dir>] [--raw]
```

- **A Windows tool** (ruling 5). It runs from Git Bash on a developer machine and in the Windows CI jobs.
- **Suites** are `core`, `win32ui`, `imaging`, `editor`. Without `--project` it runs `core,win32ui` (today's default);
  `all` runs the four.
- **A suite table in `tools/lib.sh`** gives each suite its project, test-executable path pattern, default configuration
  and mode. Core and Win32UI: Debug (so Debug-only facts keep running), `whole` mode (one process). Imaging and editor:
  Release, `sharded` mode. `-c` overrides the configuration for every selected suite.
- **Build**, unless `--no-build`: `dotnet build <project> -c <configuration>` per suite, bounded by a timeout, errors
  printed once.
- **Run** the suite's apphost, `bin/<configuration>/<tfm>/<Suite>.exe --no-ansi …`, as `test-imaging.sh` does today,
  bounded by `--timeout` (default 1800 s) per process. The image name is then the suite's name, which is what cleanup
  matches.
- **Filters.** xUnit 4 refuses to combine its VSTest-syntax `--filter` with any other filter option (§2.1), so there
  are two cases:
  - **No positional text:** simple filters only. `--exclude-trait Name=Value` → `--filter-not-trait Name=Value`; a
    shard → `--filter-namespace <ns>` (exact; child namespaces are separate shards). This is today's
    `test-imaging.sh` mechanism.
  - **Positional text:** one VSTest expression, its parts joined with `&`: `FullyQualifiedName~<text>`; each
    `--exclude-trait Name=Value` → `Name!=Value`; and in sharded mode, for each shard, an OR group of only the classes
    that the filtered listing found directly in that namespace, `(FullyQualifiedName~Ns.Class.|FullyQualifiedName~Ns.Class+|…)`.
    The text is escaped for the filter syntax (`\` before each of `\ ( ) & | = ! ~`), and the plan verifies the
    escape. An expression longer than 30,000 characters stops the run with a message asking for a narrower filter.
- **Sharded mode.** The runner lists the suite's tests (with the filter of the case above applied), derives the
  namespaces, and runs one process per namespace that has listed tests. `--shard` limits the run to the named
  namespaces (replacing `test-imaging.sh`'s positional argument). Each shard's run total must be at least that
  namespace's listed count (a theory's rows may run as more tests than list), or the run fails.
- **Reporting**, per suite: build errors once, failed tests once, then the `total`, `failed`, `succeeded`, `skipped`
  lines (per shard, then a suite line, in sharded mode).
- **Zero tests.** MTP exit code 8 ("zero tests ran") in a suite is reported as "the filter matched nothing in this
  suite" and does not fail the run when positional text was given; without text it fails. No other exit code is
  treated as success.
- **`--trx <dir>`** writes one TRX file per process into `<dir>`, named after the suite (and shard), through
  `--report-trx --report-trx-filename <name> --results-directory <dir>`, the flags `test-imaging.sh` passes today on
  1.9.1; the plan verifies them on 2.5.1 before relying on them.
- **Exit code**: 0 when every selected suite passed, 1 otherwise, 2 for bad arguments.
- **Cleanup**: `kill_spawned_since` matches the four suite image names (there is no `testhost` under MTP), then the
  build server is shut down. `tools/orphans.ps1` adds the four suite names to its pattern.
- `tools/test-imaging.sh` is deleted.

## 5. CI and docs

- **`ci.yml` and `publish.yml`**: the core and Win32UI steps become `tools/test.sh --project <suite> --no-build -c
  Release --exclude-trait Category=Timing --trx "$GITHUB_WORKSPACE/test-results/<suite>"` (`shell: bash`); the imaging
  steps become `tools/test.sh --project imaging --no-build -c Release --exclude-trait Category=SystemFontDependent --trx
  …` and `tools/test.sh --project editor --no-build -c Release --trx …`. The upload paths become `test-results`. The
  comments that explain `Timing` and `SystemFontDependent` stay.
- **`portable-tests.yml`** (ruling 5): the core job builds core's tests in Release and runs `dotnet
  tests/Darkraise.Tests/bin/Release/net10.0/Darkraise.Tests.dll --no-ansi --filter-not-trait "Category=Timing"
  --report-trx --results-directory <dir>`; the imaging job keeps its direct call (`--filter-trait "Category=Portable"
  --minimum-expected-tests 350`) on the new stack.
- **CLAUDE.md**: the Build Commands line for `tools/test.sh` describes the new interface and the `tools/test-imaging.sh`
  line goes; the raw equivalents become `dotnet test --project <csproj>` (test options after `--`) under the root
  `global.json`; principle 1a's test sentence names `tools/test.sh --project imaging|editor`; the Testing gotchas say
  the four suites are MTP executables and that VSTest-syntax `--filter` cannot be combined with any other filter
  option.
- **`README.md`** ("Building the repository") and **`docs/win32ui/extending-controls.md`** ("Definition of done"):
  `dotnet test --project <csproj>`.
- `.claude/skills/{resume,pause,next-phase}`: checked; their `tools/test.sh` lines stay valid and are changed only if a
  flag they name changed.
- No CHANGELOG entry: no shipped package changes.

## 6. Acceptance

Baseline first, on `master` before any change: every suite's total, failed and skipped counts; the Win32UI count for
`FullyQualifiedName~NodeGraph`; the Win32UI count of `Category=Timing` tests; the imaging count of
`Category=SystemFontDependent` tests.

1. All four suites run on `xunit.v3` 4.0.2 and MTP 2.5.1 with the baseline totals, 0 failed, and the baseline skips.
2. `tools/test.sh --project win32ui NodeGraph` runs the baseline `NodeGraph` count.
3. `tools/test.sh --project win32ui --exclude-trait Category=Timing` runs the Win32UI total minus the baseline `Timing`
   count, and `tools/test.sh --project win32ui Layout --exclude-trait Category=Timing` runs no `Timing` test.
4. `tools/test.sh --project imaging --exclude-trait Category=SystemFontDependent` runs the imaging total minus the
   baseline `SystemFontDependent` count, every listed namespace as its own process, with no shard below its listed
   count; `--shard <ns>` with positional text runs only matching tests of that namespace.
5. Positional text that matches nothing in one selected suite is reported and exits 0; zero tests without text exits
   1.
6. `dotnet test --project tests/Darkraise.Tests/Darkraise.Tests.csproj` runs the core suite under the root
   `global.json`.
7. `tools/test-imaging.sh` no longer exists, and `rg "test-imaging|dotnet test tests/"` finds nothing in `.github/`,
   `tools/`, `CLAUDE.md`, `README.md`, `.claude/` or `docs/` outside `docs/superpowers/`.
8. Both imaging projects build with `TreatWarningsAsErrors`, with `xUnit1051` as the only xUnit suppression.
9. A `tests/` assembly still carries the root version: `Darkraise.Imaging.Testing.dll`'s file version is 2.0.0.0.
10. No test or build process started by a run outlives it.
11. CI is green on a `feat/**` push: the Windows jobs through `tools/test.sh`, and `portable-tests.yml`'s core and
    imaging jobs on ubuntu-latest and macos-latest (the owner pushes; this item closes as `verify`).

## 7. Register dispositions

- Row 25: assigned to this spec; done when §6 passes (item 11 as `verify`).
- New, deferred: remove the `xUnit1051` suppression by passing `TestContext.Current.CancellationToken` (owner ruling
  2026-10-10: suppressed, tests are short).

## 8. Out of scope

- Making core's and Win32UI's test projects warnings-as-errors.
- Code coverage (no workflow collects it; `coverlet.collector` goes).
- Moving the engine's tests into `Darkraise.Tests` (spec 4, plan 4c). Plan 4c adds what that move needs from the
  runner: a per-suite mode override (core becomes partly sharded once the corpus joins it), an include-trait option,
  and a `--minimum-expected-tests` passthrough. None has a consumer before 4c.
- A runner that works off Windows (ruling 5).

## 9. Review record

Fable reviewed the first draft (`8816c607`) on 2026-10-10. Every finding was folded in:

- **M1** §2 and §3.1: the root `Directory.Build.props` exists; `tests/Directory.Build.props` imports it; §6 item 9.
- **M2** ruling 5: the runner stays a Windows tool; §5's portable core job calls the dll; §6 item 11 names the
  ubuntu and macos jobs.
- **m1** §2 inventories the imaging suites' 1.0.0 extensibility surface; §3.3 checks it first. **m2** §2 lists all six
  module initialisers and the timing change. **m3** §4 runs the apphost, so cleanup by image name holds. **m4** §6
  item 4 covers the `SystemFontDependent` exclusion. **m5** §4 uses simple filters without text and ORs only matched
  classes with text, with a length guard and a per-shard count check. **m6** §3.3 states why the reset cannot disturb
  parallel tests and restores in `finally`. **m7** §2.1 says only core was trialled on 4.0.2; §3.5 makes 4.0.2 the
  floor and the plan measures each suite first. **m8** §5 adds `README.md` and `docs/win32ui/extending-controls.md`;
  §6 item 7 greps them. **m9** §3.1 lands `global.json` with the project moves. **m10** §8 leaves the 4c-only runner
  options to plan 4c.
- **Nits:** counts corrected (n1, n6); text escaping (n2); the TRX choice named (n3); `--` in raw equivalents (n4);
  exit codes other than 8 never count as success (n5); the all-or-nothing rollback (n7).
