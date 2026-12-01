# Testing framework platform tooling — design

**Written 2026-12-01.** The second epic of the testing framework (`docs/dforge/specs/2026-11-30-testing-framework-design.md`),
a standalone epic outside the portable media roadmap. darkraise-framework at `2c92ba388`. Register:
`docs/dforge/registers/2026-12-01-testing-platform-tooling.md`.

**Execution strategy:** sequential — inline execution

**Depth:** full — risk

## Decisions

Every clarifying question and approach choice, with the owner's answer (2026-12-01).

1. **Process.** "Full dforge flow (Recommended)".
2. **Scope.** Asked what the next epic delivers: the core suite minus Imaging, the whole portable core suite, tooling
   first, or packing for consumers. Answer: **"Tooling first, no migration"**. No test moves off xUnit in this epic.
3. **Tooling.** Asked which tooling, several allowed. Answer: all four: **"dotnet test + Test Explorer"**,
   **"Sharding (--shard I/N)"**, **"TRX and reports via platform"**, **"Code coverage"**.
4. **Placement.** Answer: **"Separate adapter project (Recommended)"**: a new `src/Darkraise.Testing.Platform`
   referencing Microsoft.Testing.Platform 2.5.1; `Darkraise.Testing` keeps zero dependencies; a test project opts in by
   referencing the adapter, and the generator then writes the platform's `Main` instead of its own.
5. **Adoption.** Answer: **"Core.Tests switches, CI follows (Recommended)"**: `Darkraise.Core.Tests` references the
   adapter; CI runs it with `dotnet test` (JIT) and as the NativeAOT binary under the platform's command line,
   keeping journal, TRX, JUnit and the minimum; `darkraise-aot` stays on its own host.
6. **Coverage.** Answer: **"Microsoft CodeCoverage (Recommended)"**: `Microsoft.Testing.Extensions.CodeCoverage`, on
   the JIT build only (a NativeAOT binary has no IL to instrument).
7. **Approach.** Answer: **"Live adapter (Recommended)"**: two small public seams in `Darkraise.Testing` (source
   identity on `TestCase`, a run observer); the adapter publishes discovered, in-progress and final states live, and
   Test Explorer navigates to source. Rejected: an end-of-run adapter (no progress, a crash publishes nothing to the
   IDE) and an adapter that owns execution (two engines to keep identical).

Inherited: testing-framework register row 9 (A11, sharding, deferred "to the epic that moves the editor suite") is
brought forward by decision 3; its statement becomes A9 below. Rows 6, 7, 8 and 17 stay deferred.

## 1. Scope

In: `src/Darkraise.Testing` (two seams, `TestResult.TimedOut` and `--shard`), `src/Darkraise.Testing.Generators`
(identity and the platform `Main`), the new `src/Darkraise.Testing.Platform`, `tests/Darkraise.Core.Tests` (adopts the
adapter), `.github/workflows/portable-tests.yml` and `ci.yml` (the framework run, agree and rebuild steps),
`tools/test.sh` (core's framework host), `tools/gates/src-projects.txt`, the root `Directory.Build.props` (the one
`TestingPlatformVersion` property, moved there from `tests/Directory.Build.props` so the adapter under `src/` and the
xUnit suites pin the same 2.5.1), the README.

Out: migrating any suite; `darkraise-aot` (keeps `TestRunner` without the generator); packing; the data runner;
Windows or macOS verification beyond what the paused hosted legs already run.

## 2. Design

**Seam 1 — source identity.** `TestCase` gains an optional `TestSource? Source` (namespace, class, method, parameter
type names, file path, line). The generator fills it from the attributed method's syntax; a hand-built case leaves it
null. A theory row shares its method's identity; its `Id` stays as today.

**Seam 2 — run observer.** `TestRunOptions` gains `ITestRunObserver? Observer` with `OnStarted(TestCase)` and
`OnEnded(TestResult)`, called under the same lock and in the same order as the journal's events, never for a case the
selection left out. Both are synchronous and must not block: the adapter's observer only enqueues (below). An observer
that throws fails the run as a writer that throws does today (`Fail`). `TestResult` gains `bool TimedOut { get; init; }`
(an init property, not a positional parameter, so the public record's constructor and deconstruction stay), set by the
runner when a test failed by running past its limit; the outcome stays `Failed`. All of this is additive: existing
callers and `darkraise-aot` compile and behave unchanged.

**Sharding.** `--shard I/N` (1 ≤ I ≤ N ≤ 64) in the framework's own command line and as a platform option. A case's
shard key is its first resource when it has one (a `[Collection]` is a resource, so a collection, which spans classes
and may share files or process state, stays in one process), otherwise its `Group` (the class's full name for a
generated case), otherwise its whole `Id`. The shard is a stable hash (FNV-1a over the key's UTF-8) modulo N, plus one.
Applied after the other selection options.

**Adapter (`Darkraise.Testing.Platform`).** References `Darkraise.Testing` and Microsoft.Testing.Platform 2.5.1, and
registers no extension of its own: TRX, coverage and the MSBuild hook come from the test project's self-registered
extensions (below). Public surface: one static
`DarkraisePlatform.RunAsync(string[] args, IReadOnlyList<TestCase> cases, Action<ITestApplicationBuilder, string[]>? addExtensions = null)`.
Its `ITestFramework`:
- Discovery publishes one `TestNode` per selected case: `Uid` = `Id`, `DisplayName`, `TestMethodIdentifierProperty`
  and `TestFileLocationProperty` from `Source`, traits as `TestMetadataProperty`, state `Discovered`.
- Run selects by `TestNodeUidListFilter` (Test Explorer), `TreeNodeFilter` (`--treenode-filter`) or no filter, then
  the adapter's own options, then runs `TestRunner.RunAsync` with an observer that enqueues into an adapter-owned
  ordered queue: `InProgress` on start; on end `Passed`, `Skipped`, `Timeout` (a `Failed` result with `TimedOut`),
  `Failed` or, for `NotRun`, `Cancelled`, with duration (`TimingProperty`) and the case's output. One pump task
  publishes the queue to the message bus in order, and the request awaits the pump before it completes, so every
  final state reaches the bus before the session closes.
- The runner's writers: the output writer goes to the platform's output device (FAIL and skip lines, `--verbose`
  passes), and the error writer's `start <id>` lines go to the platform's diagnostic log; a journal is written under
  `--results-directory` as `darkraise-journal.jsonl` when `--journal` is not given, so a crash under `dotnet test` or
  `tools/test.sh` still names the test that was running.
- Graceful stop (`IGracefulStopTestExecutionCapability`) cancels the run's token.
- Options (`ICommandLineOptionsProvider`): `--filter`, `--trait`, `--not-trait`, `--workers`, `--test-timeout`,
  `--shard`, `--journal`, `--junit`, `--verbose`. The framework's `--timeout SECONDS` (the limit of a test that declares
  none) is `--test-timeout` here, because the platform reserves `--timeout` for its whole-session limit (an
  extension option of a reserved name fails the platform's start). The platform's own `--list-tests`,
  `--minimum-expected-tests`, `--results-directory`, `--report-trx`, `--report-trx-filename` and `--coverage` replace
  the framework's `--list`, minimum and `--results`.
- `--report-from JOURNAL [--results FILE] [--junit FILE]` is handled by `DarkraisePlatform.RunAsync` before the
  platform starts, with today's syntax and today's code (`TestHost`'s report-from path), and exits as today. The CI
  rebuild steps, which also rebuild `darkraise-aot`'s journal through `darkraise-core-tests.dll`, therefore keep their
  command lines; only the TRX paths they check change (below).
- Session failures close the session unsuccessfully (`CloseTestSessionResult.IsSuccess = false` with a message), which
  the platform reports as exit 10 ("the test adapter reported a test-session failure"): a journal that cannot be opened
  (named in the message; never reported as zero tests), a write failure during the run, a runner exception (after the
  adapter publishes an error state for every discovered node that has no final state), and a run that ended early
  (`TestRunSummary.EndedEarly`, the message naming the test that did not stop). After the platform returns,
  `DarkraisePlatform.RunAsync` calls `Environment.Exit` with the platform's code when the run ended early, as the
  generated `Main` does with code 4 today, because a test's foreground thread can still be running.

**Wiring.** `Darkraise.Core.Tests` references the adapter as a `ProjectReference` and the platform packages it needs as
`PackageReference`s: Microsoft.Testing.Platform.MSBuild and Microsoft.Testing.Extensions.TrxReport, and
Microsoft.Testing.Extensions.CodeCoverage only when `RuntimeIdentifier` is empty (the JIT build; the NativeAOT publish
compiles without it). It sets `IsTestingPlatformApplication=true` (what `dotnet test` and the Test Explorer capability
read) and `GenerateTestingPlatformEntryPoint=false`, and keeps `GenerateSelfRegisteredExtensions=true`: these
properties evaluate in the test project, not through the reference, so they are set there.

**Generator.** When the compilation references `Darkraise.Testing.Platform`, the generated `Main` calls
`DarkraisePlatform.RunAsync(args, Build(), SelfRegisteredExtensions.AddSelfRegisteredExtensions)`, so TRX, coverage
(when referenced) and the MSBuild hook register themselves once; the generator does not detect coverage itself.
Otherwise the generated `Main` is today's.

**Exit codes** become the platform's (https://aka.ms/testingplatform/exitcodes): 0 passed, 2 a test failed, 3 session
aborted (a cancelled run), 5 bad arguments, 8 no test ran, 9 fewer tests ran than `--minimum-expected-tests`, 10 a
session failure (above).

**CI.** "Build the framework tests" keeps `dotnet build -c Release -m:2`. "Framework tests (JIT)" runs
`dotnet test --project tests/Darkraise.Core.Tests -c Release --no-build` followed by the app options
`--minimum-expected-tests 959 --results-directory <dir> --report-trx --report-trx-filename core-tests.trx --journal <dir>/core-tests.journal --coverage`
(no MSBuild switch after `dotnet test`'s own options: the app exits 5 on one). The NativeAOT step runs the published
binary with the same options minus coverage and with `--report-trx-filename core-tests-aot.trx`. The fixed file names
keep the paths the rebuild steps and `tools/ci-summary.py` check. "Framework runs agree" compares the two TRX counts and
the `uid` arrays of `--list-tests json`, run directly on the JIT dll (`dotnet <dll>`) and on the native binary, never
through `dotnet test`, whose listing is reformatted. `ci.yml`'s `aot=true` legs change the same way.
`tools/test.sh` deletes `run_native` and runs the framework host through `run_process`, which already parses the
platform's summary and exit 8; the filter text becomes `--filter` arguments, `--test-timeout` replaces `--timeout`, and
`run_core`'s "no match" rule compares exit 8 with exit 8. On a non-zero exit it prints the last `start` line of the
host's journal. `tools/ci-summary.py` reads the platform's TRX (it already reads the xUnit suites' platform TRX).

## 3. Error handling

A bad option or an out-of-range `--shard` exits 5 with the platform's message. A selection (filter, traits, shard)
that leaves no test exits 8, the platform's "zero tests ran". The session failures listed under the adapter exit 10
with a message naming the cause. A crash leaves the journal; `--report-from` rebuilds the reports.

## Acceptance

A1. [test, high] `dotnet test --project tests/Darkraise.Core.Tests` runs every one of its tests and exits 0 on a green tree.
A2. [test, high] Under the platform, the `Uid`s of the nodes discovery publishes are exactly the ids the framework's own `--list` printed before the switch, in the same order.
A3. [test, high] Each discovered node of a generated test carries its file path and 1-based line of the test method and its namespace, class and method name.
A4. [test, high] A run filtered by `--filter-uid <id>` (Test Explorer's filter) runs only that test; `--treenode-filter /*/Ns/Class/*` runs only that class.
A5. [test, high] For one run under the platform, its TRX report and the adapter's `--junit` and `--journal` files hold the same per-test outcomes and the same counts as each other, and as the TRX and JUnit files the framework's own `TestHost` writes for the same cases and outcomes, under the mapping: platform Passed = Passed; Failed and Timeout = Failed; Skipped = Skipped; Cancelled = NotRun (TRX NotExecuted).
A6. [test, neg, high] `--minimum-expected-tests N` with fewer than N tests run exits 9, even when every test that ran passed (the platform counts after the run, as the framework does today).
A7. [test, high] The published NativeAOT binary of `Darkraise.Core.Tests` publishes with no trim or AOT warning and runs the suite with the same counts as the JIT run.
A8. [test, neg, high] A test that throws, times out or is skipped reaches the platform as Failed, Timeout or Skipped, never as Passed.
A9. [test, high] For any N from 1 to 8, `--shard 1/N` … `--shard N/N` are disjoint, their union is every selected test, all tests of one class are in one shard, and all tests of one collection are in one shard (register row 9's A11).
A10. [test, high] `dotnet test ... --coverage` on the JIT build writes a coverage file naming `Darkraise` source files.
A11. [test, neg, high] `Darkraise.Testing` references no package and `darkraise-aot` builds and runs unchanged (its check count and output identical).
A12. [test, high] A run killed mid-test leaves a journal from which the CI rebuild step's exact command line (`darkraise-core-tests.dll --report-from <journal> --results <file>`) writes a TRX naming the killed test Failed and the unstarted ones NotExecuted.
A13. [demo, medium] VS Code (C# Dev Kit) Test Explorer lists `Darkraise.Core.Tests` by namespace and class, runs one test, and "Go to test" opens its source line. Q: is a Linux VS Code demo enough, or must Visual Studio on Windows be shown too?
A14. [test, high] CI's "Framework runs agree" step passes on the pushed branch with both hosts on the platform.
A15. [test, neg, high] A test that ignores its timeout makes the process exit 10 within the grace period after the limit, with a message naming that test, and that test is published as Timeout.
A16. [test, neg, high] A `--journal` path that cannot be opened exits 10 with a message naming the path, never 8; an observer that throws exits 10 and every discovered node reaches a final or error state before the session closes.

## Riskiest assumption

That Microsoft.Testing.Platform 2.5.1 with a custom `ITestFramework` and the TRX extension publishes with NativeAOT
without warnings and runs under `dotnet test`. Verified 2026-12-01 with a scratch app (`PublishAot`,
`TreatWarningsAsErrors`): `dotnet publish -c Release -r linux-x64` succeeded with no warning; the 14.8 MB binary ran
with `--report-trx --minimum-expected-tests 1` (exit 0, TRX written) and `--list-tests`; `dotnet test` with
`global.json` runner `Microsoft.Testing.Platform` passed (a forwarded `-m:2` makes the app exit 5: CI must not pass
MSBuild switches after `dotnet test`'s own options). Unverified: whether a NativeAOT publish that references
`Microsoft.Testing.Extensions.CodeCoverage` 18.12.0 succeeds (the spike ran out of `/tmp` space); the design avoids
it by referencing coverage only in the JIT build. The spike referenced the packages directly from one app and never
exercised the wiring through a `ProjectReference` (critic finding 1): the plan's first task builds and runs
`Darkraise.Core.Tests` through the real adapter reference under `dotnet test`, and publishes it with NativeAOT, before
any other task depends on that wiring.

## Critic findings

Architecture critic (dforge:judge-opus), 2026-12-01: 0 Blocker, 2 High, 9 Medium, 2 Nit; every High and Medium fixed in
the spec.

- [High, fixed] MSBuild wiring set on the adapter and duplicating self-registered extensions: §2 Wiring sets the
  properties in `Darkraise.Core.Tests`; the generated `Main` passes `AddSelfRegisteredExtensions`; the adapter
  registers no extension and the generator no longer detects coverage; the riskiest assumption names the
  `ProjectReference` path as the plan's first task.
- [High, fixed] A run that ends early had no exit code and no forced exit: session failure, exit 10, and
  `Environment.Exit` in `DarkraisePlatform.RunAsync` (§2 Adapter); A15.
- [Medium, fixed] No source for the Timeout state, and A5 contradicted A8: `TestResult.TimedOut` (Seam 2); A5 states the
  outcome mapping.
- [Medium, fixed] Observer synchronous under the lock against an asynchronous bus: an ordered queue and one pump the
  request awaits (§2 Adapter).
- [Medium, fixed] Failure paths left to the plan: exit 10 for each, a journal that cannot be opened is never zero
  tests, error states for unfinished nodes (§2 Adapter, §3); A16.
- [Medium, fixed] `--list-tests` banner and `dotnet test` reformatting in "Framework runs agree": `--list-tests json`
  `uid` arrays, run directly on both binaries (§2 CI).
- [Medium, fixed] `--report-from` arguments and the CI rebuild steps: `--report-from` keeps today's syntax, so the
  rebuild steps, `darkraise-aot`'s included, keep their command lines; `--report-trx-filename` fixes the TRX names
  (§2 Adapter, CI; §1 Scope); A12 runs the step's command line.
- [Medium, fixed] Class sharding split collections: the shard key is the first resource, then `Group`, then `Id`; A9.
- [Medium, fixed] `tools/test.sh` reading a TRX it does not always write: `run_native` is deleted and the host runs
  through `run_process` (§2 CI).
- [Medium, fixed] No destination for the `start` and FAIL lines: output device, diagnostic log, and a default journal
  under `--results-directory`; `tools/test.sh` prints the last started test on failure (§2 Adapter, CI).
- [Medium, fixed] `dotnet test` rebuilding in Debug: `-c Release --no-build`, `-m:2` on the build step only (§2 CI).
- [Nit, fixed] Undefined "Id prefix": the key is resource, `Group`, else the whole `Id`.
- [Nit] A13's open question and the version file: the version moves to the root `Directory.Build.props` (§1 Scope);
  A13's question is asked at the spec review.
