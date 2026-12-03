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

8. **Finish and isolation** (from standing instructions, not asked): CLAUDE.md "End of a plan or phase: commit
   locally, keep the branch, no merge and no push unless told", and the owner's rule of 2026-11-30 that testing work
   stays in `../darkraise-framework-testing`.

9. **A13** (asked at the spec review). Answer: **"Linux VS Code only (Recommended)"**.

Finish: keep

Worktree: in-place

Early CI: none (owner rule 2026-11-29: CI runs once per epic, pushed at its end; A14 runs then)

Inherited: testing-framework register row 9 (A11, sharding, deferred "to the epic that moves the editor suite") is
brought forward by decision 3; its statement becomes A9 below. Rows 6, 7, 8 and 17 stay deferred.

## 1. Scope

In: `src/Darkraise.Testing` (two seams with their data members, the public shard method and `--shard`),
`src/Darkraise.Testing.Generators` (identity, the platform `Main`, `DRTEST014`), the new `src/Darkraise.Testing.Platform`,
`tests/Darkraise.Core.Tests` (adopts the adapter), `tests/Darkraise.Testing.Platform.Fixture` (new, not packed: the
sources of `tests/Darkraise.Testing.Fixture` compiled a second time, `<Compile Include="../Darkraise.Testing.Fixture/*.cs" />`,
against the adapter, so A5 runs the same cases on both hosts), the adapter's tests in
`tests/Darkraise.Tests/Testing/Platform` (they start the platform fixture as a child process; the adapter grants
`Darkraise.Tests` its internals for the node-mapping tests), `.github/workflows/portable-tests.yml` and `ci.yml` (the
framework run, agree, coverage and rebuild steps), `tools/test.sh` (core's framework host), `tools/gates/src-projects.txt`,
the root `Directory.Build.props` (`TestingPlatformVersion` 2.5.1, moved there from `tests/Directory.Build.props` so the
adapter under `src/` and the xUnit suites pin the same version, and `TestingCodeCoverageVersion` 18.12.0 beside it),
`Darkraise Framework.slnx` (the two new projects), `CLAUDE.md` (the host's command line, the CI paragraph, the
architecture and test-project lists) and the README.

Also in, because they pin exactly what this epic changes and run on every push: `tools/tests/test_workflows.py`,
`test_testing_framework_acceptance.py` and `test_testing_framework_qa_acceptance.py` (they assert today's step command
lines, the `cmp` of the two `.list` files and the script's framework-host path), `test_aot_matrix_acceptance.py` where
it reads the same steps; `tests/Darkraise.Tests/testing-framework.acceptance.cs` (its A10 starts
`darkraise-core-tests.dll --list`: it moves to the platform fixture, and the Core.Tests listing check becomes A2); and
`tests/Darkraise.Tests/Aot/AotProjectTests.cs` (its warning-switch guard gains the adapter project and sources, which
are linked into the NativeAOT binary).

Out: migrating any suite; `darkraise-aot` (keeps `TestRunner` without the generator); packing; the data runner;
`tools/testing/compare.py` (it keeps measuring the framework's own host: it writes its own project without the
adapter); `--maximum-failed-tests` (no decision asked for it); Windows or macOS verification beyond what the paused
hosted legs already run.

## 2. Design

**Seam 1 — source identity.** `TestCase` gains an optional `TestSource? Source`: namespace, type name in metadata
format (nested types with `+`), method name, parameter type full names and return type full name in metadata format
(`System.String`, `System.Void`), file path, and the 1-based line of the method's name. The generator fills it from the
attributed method's symbol; a hand-built case leaves it null. A theory row shares its method's identity; its `Id` stays
as today. For a test inherited from a base class the type is the concrete class, as in the `Id`, and the file and line
are the method's declaration.

**Seam 2 — run observer.** `TestRunOptions` gains `ITestRunObserver? Observer` with `OnStarted(TestCase)` and
`OnEnded(TestResult)`, called under the same lock and in the same order as the journal's events, never for a case the
selection left out. Both are synchronous and must not block: the adapter's observer only enqueues (below). An observer
that throws fails the run as a writer that throws does today (`Fail`). Three init properties carry what the adapter
would otherwise parse from text (init properties, not positional parameters, so the public records' constructors and
deconstruction stay):
- `TestResult.TimedOut`, set by the runner at both places a timed-out test is recorded: when its body returns after
  the limit (`TestRunner.Outcome`) and when the run concludes with the body still running (`TestRunner.Conclude`). The
  outcome stays `Failed`.
- `TestRunSummary.EndReason` (`string?`): the reason the run ended early.
- `TestRunSummary.WriteFailure` (`string?`): the first `cannot write <path>: <message>`.

All of this is additive: existing callers and `darkraise-aot` compile and behave unchanged.

**Sharding.** `--shard I/N` (1 ≤ I ≤ N ≤ 64) in the framework's own command line and as a platform option. A case's
shard key is its first resource when it has one (a `[Collection]` is a resource, so a collection, which spans classes
and may share files or process state, stays in one process), otherwise its `Group` (the class's full name for a
generated case), otherwise its whole `Id`. The shard is 32-bit FNV-1a (offset 2166136261, prime 16777619) over the
key's UTF-8, unsigned, modulo N, plus one. It is one public static method in `Darkraise.Testing.Running`, used by
`TestHost` and by the adapter; the id and trait filters are a few lines and are reimplemented in the adapter. Applied
after the other selection options. A `RunsAlone` test runs alone within its shard only: shards are separate processes.

**Adapter (`Darkraise.Testing.Platform`).** A `net10.0` library with `IsAotCompatible=true`, `IsPackable=false` and
`IsTestingPlatformApplication=false` (the platform package's own targets default that property to `true` and would
offer the library to Test Explorer and to a solution-wide `dotnet test`). References `Darkraise.Testing`,
Microsoft.Testing.Platform and Microsoft.Testing.Extensions.TrxReport.Abstractions, both at `TestingPlatformVersion`,
and registers no extension of its own: TRX, coverage and the MSBuild hook come from the test project's self-registered
extensions (below). Public surface: one static
`DarkraisePlatform.RunAsync(string[] args, IReadOnlyList<TestCase> cases, Action<ITestApplicationBuilder, string[]>? addExtensions = null)`.
Its `ITestFramework`:
- Discovery publishes one `TestNode` per selected case: `Uid` = `Id`, `DisplayName`, `TestMethodIdentifierProperty`
  and `TestFileLocationProperty` from `Source`, traits as `TestMetadataProperty`, state `Discovered`.
- Run selects by `TestNodeUidListFilter` (Test Explorer, `--filter-uid`), `TreeNodeFilter` (`--treenode-filter`) or no
  filter, then the adapter's own options. The adapter calls `AddTreeNodeFilterService` and suppresses the platform's
  experimental-API diagnostic for it and for `TreeNodeFilter`, in the adapter project only; the exact pin on 2.5.1 is
  what makes that safe. A case's path is `/<assembly name>/<namespace>/<class>/<method>` from `Source`, and
  `/<assembly name>/<Id>` for a case without one; its traits are the filterable properties. A request filter of any
  other type ends the session as a failure and runs nothing.
- It then runs `TestRunner.RunAsync` with an observer that enqueues into an adapter-owned ordered queue: `InProgress`
  on start; on end `Passed`, `Skipped`, `Timeout` (a `Failed` result with `TimedOut`), `Failed`, or, for `NotRun`,
  `Skipped` with the result's message (the reason the run ended) as its explanation, with duration (`TimingProperty`)
  and the case's output. The framework declares `ITrxReportCapability`; when it is enabled each final node also carries
  `TrxFullyQualifiedTypeNameProperty`, `TrxExceptionProperty` (message and stack) for a failed or timed-out test, and
  `TrxMessagesProperty` for its output. One pump task publishes the queue to the message bus in order, and the request
  awaits the pump before it completes, so every final state reaches the bus before the session closes. A publish that
  throws stops the pump, and the request ends as a session failure naming the exception.
- The runner's output writer is `TextWriter.Null`: the platform's reporter prints failures, skips and the summary from
  the published nodes (`--output detailed` shows passed tests). The error writer's `start <id>` lines go to the
  platform's logger, which is written only under `--diagnostic`. When `--journal` is not given, a run request writes
  its journal under the results directory as `darkraise-<yyMMddHHmmssfff>-<pid>.journal`, the platform's own naming for
  its diagnostic log, so concurrent shards and an IDE run beside a terminal run never share one; a discovery request
  writes none. A crash under `dotnet test` or `tools/test.sh` therefore still names the test that was running.
- The run's token is the request's (`ExecuteRequestContext.CancellationToken`): Ctrl+C, the platform's `--timeout` and
  an IDE cancel end the run early. A run that ended because that token was cancelled is not a session failure; the
  platform reports it (exit 3).
- Options (`ICommandLineOptionsProvider`): `--filter`, `--trait`, `--not-trait`, `--workers`, `--test-timeout`,
  `--shard`, `--journal`, `--junit`. The framework's `--timeout SECONDS` (the limit of a test that declares none) is
  `--test-timeout` here, because the platform reserves `--timeout` for its whole-session limit (an extension option of
  a reserved name fails the platform's start). The platform's own `--list-tests`, `--minimum-expected-tests`,
  `--results-directory`, `--report-trx`, `--report-trx-filename` and `--coverage` replace the framework's `--list`,
  minimum and `--results`; `--output detailed` replaces `--verbose`.
- `--report-from JOURNAL [--results FILE] [--junit FILE]` is handled by `DarkraisePlatform.RunAsync` before the
  platform starts, through the public `TestHost.RunAsync(args, [], Console.Out, Console.Error, TimeProvider.System, default)`,
  with today's syntax and codes. The CI rebuild steps, which also rebuild `darkraise-aot`'s journal through
  `darkraise-core-tests.dll`, therefore do not change at all.
- Session failures close the session unsuccessfully (`CloseTestSessionResult.IsSuccess = false` with a message), which
  the platform reports as exit 10 ("the test adapter reported a test-session failure"): a journal that cannot be opened
  (named in the message; never reported as zero tests), a write failure during the run (`WriteFailure`), a runner
  exception (after the adapter publishes an error state for every selected case that has no final state), and a run
  that ended early for any reason other than the request's cancellation (`EndReason`, naming the test that did not
  stop). After the platform returns, `DarkraisePlatform.RunAsync` calls `Environment.Exit` with the platform's code
  whenever the run ended early (cancellation included, as code 4 does today) or the runner threw, because a test's
  body can still be running.

**Wiring.** `Darkraise.Core.Tests` references the adapter as a `ProjectReference` and the platform packages it needs as
`PackageReference`s with `PrivateAssets="all"` (so `tests/Darkraise.Tests`, which references the project to build it,
does not restore the coverage extension or gain its builder hook; the plan checks `tests/Darkraise.Tests/obj/project.assets.json`):
Microsoft.Testing.Platform.MSBuild and Microsoft.Testing.Extensions.TrxReport, and
Microsoft.Testing.Extensions.CodeCoverage only when `'$(RuntimeIdentifier)' == '' and '$(_IsPublishing)' != 'true'`
(the JIT build; a `dotnet publish` without `-r` infers the runtime identifier after the project body is evaluated, so
the first condition alone would compile coverage into a NativeAOT publish). It keeps `IsTestingPlatformApplication=true`
(the platform package's default, which arrives transitively; set explicitly for clarity, since `dotnet test` and the
Test Explorer capability read it), sets `GenerateTestingPlatformEntryPoint=false` and keeps
`GenerateSelfRegisteredExtensions=true`: these properties evaluate in the test project, not through the reference, so
they are set there. Opting in is therefore the adapter reference plus `GenerateTestingPlatformEntryPoint=false` and the
package references above; the README's model project shows all of them.

**Generator.** When the compilation references `Darkraise.Testing.Platform`, the generated `Main` calls
`DarkraisePlatform.RunAsync(args, Build(), <extensions>)`, where `<extensions>` is the fully qualified
`AddSelfRegisteredExtensions(ITestApplicationBuilder, string[])` method of the compilation's `SelfRegisteredExtensions`
type (written by an MSBuild task in the project's `RootNamespace`), found by symbol, or `null` when the compilation has
none. TRX, coverage (when referenced) and the MSBuild hook thus register themselves once; the generator does not detect
coverage itself. When the compilation references the adapter and already has the platform's own entry point
(`MicrosoftTestingPlatformEntryPoint`), the generator reports `DRTEST014` (error: set
`GenerateTestingPlatformEntryPoint=false`) instead of silently writing no `Main`. Otherwise the generated `Main` is
today's.

**Exit codes** become the platform's (https://aka.ms/testingplatform/exitcodes): 0 passed, 2 a test failed, 3 session
aborted (a cancelled run), 5 bad arguments, 8 no test ran, 9 fewer tests ran than `--minimum-expected-tests`, 10 a
session failure (above). `--report-from` keeps the framework's own codes (0, 1, 2, 5: README, "The journal"), since it
never starts the platform.

**CI.** "Build the framework tests" keeps `dotnet build -c Release -m:2`. "Framework tests (JIT)" runs
`dotnet test --project tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj -c Release --no-build` followed by the
app options `--minimum-expected-tests 959 --results-directory "$GITHUB_WORKSPACE/test-results/core-tests" --report-trx --report-trx-filename core-tests.trx --journal "$RUNNER_TEMP/core-tests.journal"`
(no MSBuild switch after `dotnet test`'s own options: the app exits 5 on one). The NativeAOT step runs the published
binary with the same options and the `-aot` names (`core-tests-aot.trx`, `core-tests-aot.journal`), exactly today's
paths, so the rebuild steps and `tools/ci-summary.py` read the same files. "Framework runs agree" compares the two TRX
counts and the `uid` arrays of `--list-tests json`, run directly on the JIT dll (`dotnet <dll>`) and on the native
binary, never through `dotnet test`, whose listing is reformatted. A separate step after it, `Framework coverage`, on
the Linux leg only, runs the same `dotnet test` line with
`--results-directory "$GITHUB_WORKSPACE/test-results/core-tests-coverage" --coverage --coverage-output-format cobertura --coverage-output core-tests.cobertura.xml`
and no TRX, then fails unless the file names a source under `src/Darkraise/`; coverage stays out of the gate the two
runs compare, and nothing uploads the file. `ci.yml`'s `aot=true` legs change the same way, and the macOS leg uses the
same `dotnet test` line.

`tools/test.sh` deletes `run_native` and runs the framework host through `run_process`, which already parses the
platform's summary and exit 8; the filter text becomes `--filter` arguments, and `run_core`'s "no match" rule compares
exit 8 with exit 8. `run_process` takes the JUnit style as a parameter: for the framework host it passes
`--junit "$JUNIT_DIR/core-native.xml"` instead of xUnit's `--report-xunit-junit`, and the TRX name stays
`core-native.trx`. The script passes `--journal` with a path in its run directory and, on a non-zero exit, prints that
file's last `start` line. `tools/ci-summary.py` reads the platform's TRX (it already reads the xUnit suites' platform
TRX).

## 3. Error handling

A bad option or an out-of-range `--shard` exits 5 with the platform's message. A selection (filter, traits, shard)
that leaves no test exits 8, the platform's "zero tests ran". The session failures listed under the adapter exit 10
with a message naming the cause; a cancelled run exits 3. A crash leaves the journal; `--report-from` rebuilds the
reports.

## Acceptance

A1. [test, high] `dotnet test --project tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj` runs every one of its tests and exits 0 on a green tree (the CI line of §2: `-c Release --no-build`; every one means the TRX total is 959 and equals the `--list-tests json` count).
A2. [test, high] The `uid` array of `--list-tests json` is exactly the ids of the registry in registry order (a test over the platform fixture), and for `Darkraise.Core.Tests` it equals the `--list` output captured at `2c92ba388`, compared once in the plan's first task.
A3. [test, high] Each discovered node of a generated test carries its file path, the 1-based line of the method's name, and its namespace, type and method name (`--list-tests json`: `location`, `type`).
A4. [test, high] A run filtered by `--filter-uid <id>` (Test Explorer's filter) runs only that test; `--treenode-filter /*/Ns/Class/*` runs only that class.
A5. [test, high] For one run of the platform fixture, its TRX report and the adapter's `--junit` and `--journal` files hold the same per-test outcomes and the same counts as each other, and as the TRX and JUnit files the framework's own `TestHost` writes for the same cases and outcomes, under the mapping: platform Passed = Passed; Failed and Timeout = Failed; Skipped = Skipped or NotRun (TRX NotExecuted in both).
A6. [test, neg, high] `--minimum-expected-tests N` with fewer than N tests run exits 9, even when every test that ran passed (the platform counts tests that ran; the framework's own host counts tests selected, `TestHost.cs:104`).
A7. [test, high] The published NativeAOT binary of `Darkraise.Core.Tests` publishes with no trim or AOT warning and runs the suite with the same counts as the JIT run.
A8. [test, neg, high] A test that throws, times out or is skipped reaches the platform as Failed, Timeout or Skipped, never as Passed, checked on the state property of the node the adapter publishes.
A9. [test, high] For any N from 1 to 8, `--shard 1/N` … `--shard N/N` are disjoint, their union is every selected test, all tests of one class are in one shard, all tests of one collection are in one shard, and the framework's own `--shard` and the platform option select the same tests for the same `I/N` (register row 9's A11).
A10. [test, high] The `Framework coverage` step's Cobertura file names at least one source file under `src/Darkraise/`.
A11. [test, neg, high] `Darkraise.Testing` references no package, and `darkraise-aot`'s project still has no package reference and only its two project references (`AotProjectTests.The_app_is_a_plain_native_aot_host`), with the same 67 checks.
A12. [test, high] A run killed mid-test, started without `--crashdump`, leaves a journal from which the CI rebuild step's exact command line (`darkraise-core-tests.dll --report-from <journal> --results <file>`) writes a TRX naming the killed test Failed and the unstarted ones NotExecuted; the test first asserts that no TRX exists at the report path after the kill.
A13. [demo, confirmed] On Linux, VS Code (C# Dev Kit) Test Explorer lists `Darkraise.Core.Tests` by namespace and class, runs one test, and "Go to test" opens its source line (owner 2026-12-01: "Linux VS Code only"; Visual Studio on Windows is not shown).
A14. [test, high] CI's "Framework runs agree" step passes on the pushed branch with both hosts on the platform.
A15. [test, neg, high] A test that ignores its timeout makes the process exit 10 within 30 seconds of the limit, with a message naming that test, and that test is published as Timeout.
A16. [test, neg, high] A `--journal` path that cannot be opened exits 10 with a message naming the path, never 8; when the runner throws (an in-process test with an injected fault), the adapter publishes an error state for every selected case that has no final state and closes the session unsuccessfully.

## Riskiest assumption

That Microsoft.Testing.Platform 2.5.1 with a custom `ITestFramework` and the TRX extension publishes with NativeAOT
without warnings and runs under `dotnet test`. Verified 2026-12-01 with a scratch app (`PublishAot`,
`TreatWarningsAsErrors`): `dotnet publish -c Release -r linux-x64` succeeded with no warning; the 14.8 MB binary ran
with `--report-trx --minimum-expected-tests 1` (exit 0, TRX written) and `--list-tests`; `dotnet test` with
`global.json` runner `Microsoft.Testing.Platform` passed (a forwarded `-m:2` makes the app exit 5: CI must not pass
MSBuild switches after `dotnet test`'s own options). The spike's TRX was written without `ITrxReportCapability`, so
the file existing proved nothing about its content.

Unverified, so the plan's first task verifies each before any other task depends on it:
- The wiring through a `ProjectReference` (the spike referenced the packages directly from one app; critic finding 1):
  build and run `Darkraise.Core.Tests` through the real adapter reference under `dotnet test`, and publish it with
  NativeAOT.
- That a NativeAOT publish compiles without `Microsoft.Testing.Extensions.CodeCoverage` 18.12.0 under the §2 Wiring
  condition (the spike ran out of `/tmp` space before trying coverage), and the coverage option names (`--help`).
- (a) A failed session with a failed node exits 10, and with no node exits 10, not 2 or 8. If the platform reports 2
  or 8 first, A15 and A16 assert a non-zero exit plus the session message, and `tools/test.sh`'s no-match rule also
  requires that the output holds no session-failure message.
- (b) The platform's TRX writes a `Timeout` node as a failed outcome and a `Skipped` node as `NotExecuted`.
- (c) A process killed under `--report-trx` without `--crashdump` leaves no TRX at the fixed path; the 2.5.1 TRX
  extension has a crash-recovery sidecar, and the rebuild step's `[ ! -f "$report" ]` guard skips the rebuild if it
  does.

## Critic findings

Architecture critic (dforge:judge-opus), 2026-12-01: 0 Blocker, 2 High, 9 Medium, 2 Nit; every High and Medium fixed in
the spec.

- [High, fixed] MSBuild wiring set on the adapter and duplicating self-registered extensions: §2 Wiring sets the
  properties in `Darkraise.Core.Tests`; the generated `Main` passes `AddSelfRegisteredExtensions`; the adapter
  registers no extension and the generator no longer detects coverage; the riskiest assumption names the
  `ProjectReference` path as the plan's first task.
- [High, fixed] A run that ends early had no exit code and no forced exit: session failure, exit 10, and
  `Environment.Exit` in `DarkraisePlatform.RunAsync` (§2 Adapter); A15. Fable rulings 17, 20 and 21 complete it:
  cancellation is exit 3, the message comes from `EndReason`, and the forced exit also covers a runner exception.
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
- [Medium, fixed] No destination for the `start` and FAIL lines: the output writer is `TextWriter.Null` (the platform
  reporter prints from the nodes), `start` lines go to the platform logger, and a default journal with a per-process
  name is written under the results directory; `tools/test.sh` prints the last started test on failure (§2 Adapter,
  CI; corrected by Fable rulings 22-23).
- [Medium, fixed] `dotnet test` rebuilding in Debug: `-c Release --no-build`, `-m:2` on the build step only (§2 CI).
- [Nit, fixed] Undefined "Id prefix": the key is resource, `Group`, else the whole `Id`.
- [Nit] A13's open question and the version file: the version moves to the root `Directory.Build.props` (§1 Scope);
  A13's question is asked at the spec review.

## Review rulings

Fable (dforge:judge-fable), spec review round 1, 2026-12-01: 52 rulings, 1 undecided (A13), open 0 Blocker, 0 High; no
second round. Each ruling is applied in the spec above.

1. Decisions 1-7 — stand; graceful stop removed (18), and the seams' extra data members are stated (20, 32).
2. Decision 4 — §2 Wiring states that opting in is the adapter reference, `GenerateTestingPlatformEntryPoint=false` and the package references.
3. Critic High 1 — answered; gaps closed by 14, 15, 16.
4. Critic High 2 — answered with 17, 20, 21, 25.
5. Critic Timeout — `TimedOut` is set in both `TestRunner.Outcome` and `TestRunner.Conclude`.
6. Critic observer — stands; a publish that throws stops the pump and fails the session.
7. Critic failure paths — answered with 20 and 51.
8. Critic `--list-tests` — stands (`--list-tests json` prints `uid` and no banner).
9. Critic `--report-from` — rebuild steps do not change at all; `--report-from` goes through the public `TestHost.RunAsync`.
10. Critic sharding — stands; refined by 32.
11. Critic `tools/test.sh` — corrected by 34.
12. Critic start/FAIL lines — corrected by 22, 23.
13. Critic Debug rebuild — stands; the project is written as its `.csproj` path.
14. Adapter project — `net10.0`, `IsAotCompatible`, `IsPackable=false`, `IsTestingPlatformApplication=false`; the test project's `true` is the transitive default, kept explicit.
15. Generator — fully qualified `SelfRegisteredExtensions.AddSelfRegisteredExtensions` found by symbol, else `null`; `DRTEST014` when the platform's own entry point exists.
16. Wiring — `PrivateAssets="all"`; coverage condition adds `'$(_IsPublishing)' != 'true'`; `TestingCodeCoverageVersion` 18.12.0 in the root props.
17. Cancellation — the request's token; a cancelled run is exit 3, not a session failure.
18. Graceful stop capability — removed; `--maximum-failed-tests` out of scope.
19. Exit codes — `--report-from` keeps the framework's codes.
20. Seam 2 — `TestRunSummary.EndReason` and `WriteFailure` init properties supply the session-failure messages.
21. Forced exit — whenever the run ended early (cancellation included) or the runner threw.
22. Writers — output writer `TextWriter.Null`; `start` lines to the platform logger; `--verbose` replaced by `--output detailed`.
23. Default journal — `darkraise-<yyMMddHHmmssfff>-<pid>.journal` per run request; none for discovery.
24. TRX — adapter references TrxReport.Abstractions, declares `ITrxReportCapability`, sets the TRX type, exception and message properties.
25. Riskiest assumption — the first task verifies exit 10 precedence, TRX mapping of Timeout and Skipped, and the crash sidecar, with fallbacks.
26. `NotRun` — published as `Skipped` with the end reason, not `Cancelled`.
27. Tree-node filter — `AddTreeNodeFilterService`, experimental diagnostic suppressed in the adapter only, the node path defined, other filter types fail the session.
28. Seam 1 — metadata-format type and return type added; inherited tests use the concrete class and the declaration's location.
29. Scope — `tests/Darkraise.Testing.Platform.Fixture` and the adapter tests in `tests/Darkraise.Tests/Testing/Platform`.
30. Scope — the Python tool tests, `testing-framework.acceptance.cs`, `AotProjectTests.cs`, the solution file and `CLAUDE.md`.
31. Out of scope — `tools/testing/compare.py`.
32. Sharding — one public shard method; FNV-1a constants; `RunsAlone` is per shard.
33. CI paths — written out; macOS leg uses the same `dotnet test` line.
34. `tools/test.sh` — no `--test-timeout`; JUnit style parameter for `run_process`; an explicit `--journal` path.
35. Coverage — its own `Framework coverage` step on Linux, Cobertura, outside the compared runs.
36. A1 — names the CI line and the 959 total.
37. A2 — compares with the registry over the fixture, and with the `--list` captured at `2c92ba388`.
38. A3 — method-name line, namespace, type and method (`location`, `type`).
39. A4 — stands.
40. A5 — runs on the platform fixture; NotRun maps to Skipped (TRX NotExecuted).
41. A6 — the parenthesis states the counted-ran versus counted-selected difference.
42. A7 — stands.
43. A8 — checked on the node's state property.
44. A9 — both command lines select the same tests.
45. A10 — the `Framework coverage` step's Cobertura file.
46. A11 — `darkraise-aot`'s references and its 67 checks, not output identity.
47. A12 — no `--crashdump`; asserts no TRX at the path after the kill.
48. A14 — stands, given 30.
49. A15 — exit within 30 seconds of the limit.
50. A16 first half — stands, subject to 25a.
51. A16 second half — an injected runner fault, "selected case" instead of "discovered node".
52. A13 rating — stays `medium`; its question goes to the spec review (Fable recommends Linux VS Code only).
