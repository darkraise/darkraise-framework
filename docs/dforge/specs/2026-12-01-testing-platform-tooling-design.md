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

In: `src/Darkraise.Testing` (two seams and `--shard`), `src/Darkraise.Testing.Generators` (identity and the platform
`Main`), the new `src/Darkraise.Testing.Platform`, `tests/Darkraise.Core.Tests` (adopts the adapter),
`.github/workflows/portable-tests.yml` and `ci.yml` (framework steps), `tools/test.sh` (core's framework host),
`tools/gates/src-projects.txt`, `Directory.Packages.props` or the test props (versions), the README.

Out: migrating any suite; `darkraise-aot` (keeps `TestRunner` without the generator); packing; the data runner;
Windows or macOS verification beyond what the paused hosted legs already run.

## 2. Design

**Seam 1 — source identity.** `TestCase` gains an optional `TestSource? Source` (namespace, class, method, parameter
type names, file path, line). The generator fills it from the attributed method's syntax; a hand-built case leaves it
null. A theory row shares its method's identity; its `Id` stays as today.

**Seam 2 — run observer.** `TestRunOptions` gains `ITestRunObserver? Observer` with `OnStarted(TestCase)` and
`OnEnded(TestResult)`, called under the same lock and in the same order as the journal's events, never for a case the
selection left out. An observer that throws fails the run as a writer that throws does today (`Fail`). Both seams are
additive: existing callers and `darkraise-aot` compile and behave unchanged.

**Sharding.** `--shard I/N` (1 ≤ I ≤ N ≤ 64) in the framework's own command line and as a platform option. A case's
shard is a stable hash (FNV-1a over UTF-8) of its class identity (`Source` namespace and class; the `Group` or `Id`
prefix for a case without `Source`) modulo N, plus one. Applied after the other selection options, before
`--minimum-expected-tests` counts.

**Adapter (`Darkraise.Testing.Platform`).** References `Darkraise.Testing`, Microsoft.Testing.Platform,
Microsoft.Testing.Platform.MSBuild (for `dotnet test` and the Test Explorer project capability, with
`GenerateTestingPlatformEntryPoint=false`) and Microsoft.Testing.Extensions.TrxReport, all 2.5.1. Public surface: one
static `DarkraisePlatform.RunAsync(string[] args, IReadOnlyList<TestCase> cases, Action<ITestApplicationBuilder>? configure = null)`.
Its `ITestFramework`:
- Discovery publishes one `TestNode` per selected case: `Uid` = `Id`, `DisplayName`, `TestMethodIdentifierProperty`
  and `TestFileLocationProperty` from `Source`, traits as `TestMetadataProperty`, state `Discovered`.
- Run selects by `TestNodeUidListFilter` (Test Explorer), `TreeNodeFilter` (`--treenode-filter`) or no filter, then
  the adapter's own options, then runs `TestRunner.RunAsync` with an observer that publishes `InProgress` on start and
  `Passed`/`Failed`/`Skipped`/`Timeout`/`Cancelled` on end, with duration (`TimingProperty`) and the case's output.
- Graceful stop (`IGracefulStopTestExecutionCapability`) cancels the run's token.
- Options (`ICommandLineOptionsProvider`): `--filter`, `--trait`, `--not-trait`, `--workers`, `--test-timeout`,
  `--shard`, `--journal`, `--junit`, `--verbose`. The framework's `--timeout SECONDS` (the limit of a test that declares
  none) is `--test-timeout` here, because the platform reserves `--timeout` for its whole-session limit (an
  extension option of a reserved name fails the platform's start). The platform's own `--list-tests`, `--minimum-expected-tests`,
  `--results-directory`, `--report-trx` and `--coverage` replace the framework's `--list`, minimum and `--results`.
- `--report-from JOURNAL` is handled by `DarkraisePlatform.RunAsync` before the platform starts: it writes the TRX
  (to `--report-trx-filename` under `--results-directory`) and JUnit reports from the journal and exits, as today.

**Generator.** When the compilation references `Darkraise.Testing.Platform`, the generated `Main` calls
`DarkraisePlatform.RunAsync`; when it also references `Microsoft.Testing.Extensions.CodeCoverage`, the generated
`configure` callback registers coverage. Otherwise the generated `Main` is today's.

**Core.Tests.** References the adapter, and the coverage package only when `RuntimeIdentifier` is empty (the JIT
build); the NativeAOT publish therefore compiles without coverage. Exit codes become the platform's
(https://aka.ms/testingplatform/exitcodes): 0 passed, 2 a test failed, 3 run aborted, 5 bad arguments, 8 no test ran,
9 fewer tests ran than `--minimum-expected-tests`.

**CI.** `portable-tests.yml` "Framework tests (JIT)" runs `dotnet test --project tests/Darkraise.Core.Tests`
with `--minimum-expected-tests 959 --report-trx --journal ... --coverage`; the NativeAOT step runs the published
binary with the same options minus coverage; "Framework runs agree" compares the two TRX counts and the two
`--list-tests` outputs. `ci.yml`'s `aot=true` legs change the same way. `tools/test.sh`'s framework-host runner (`run_native`) reads the
counts from the platform's TRX instead of the framework's `result:` line, passes `--test-timeout` where it passed
`--timeout`, and treats exit 8 as it treats the framework's code 3 today: no test matched the filter text, which is
not a failure when the xUnit host ran tests. `tools/ci-summary.py`
reads the platform's TRX (it already reads the xUnit suites' platform TRX).

## 3. Error handling

A bad option or an out-of-range `--shard` exits 5 with the platform's message. A selection (filter, traits, shard)
that leaves no test exits 8, the platform's "zero tests ran". A journal that cannot be written fails the session
(an unsuccessful `CloseTestSessionResult`, a non-zero exit) after publishing what ran; the exact code is pinned by a
test in the plan, since the platform, not the adapter, maps a session failure to its code. A crash leaves the journal; `--report-from` rebuilds the reports.

## Acceptance

A1. [test, high] `dotnet test --project tests/Darkraise.Core.Tests` runs every one of its tests and exits 0 on a green tree.
A2. [test, high] Under the platform, the `Uid`s of the nodes discovery publishes are exactly the ids the framework's own `--list` printed before the switch, in the same order.
A3. [test, high] Each discovered node of a generated test carries its file path and 1-based line of the test method and its namespace, class and method name.
A4. [test, high] A run filtered by `--filter-uid <id>` (Test Explorer's filter) runs only that test; `--treenode-filter /*/Ns/Class/*` runs only that class.
A5. [test, high] For one run under the platform, its TRX report and the adapter's `--junit` and `--journal` files hold the same per-test outcomes and the same counts as each other, and as the TRX and JUnit files the framework's own `TestHost` writes for the same cases and outcomes.
A6. [test, neg, high] `--minimum-expected-tests N` with fewer than N tests run exits 9, even when every test that ran passed (the platform counts after the run, as the framework does today).
A7. [test, high] The published NativeAOT binary of `Darkraise.Core.Tests` publishes with no trim or AOT warning and runs the suite with the same counts as the JIT run.
A8. [test, neg, high] A test that throws, times out or is skipped reaches the platform as Failed, Timeout or Skipped, never as Passed.
A9. [test, high] For any N from 1 to 8, `--shard 1/N` … `--shard N/N` are disjoint, their union is every selected test, and all tests of one class are in one shard (register row 9's A11).
A10. [test, high] `dotnet test ... --coverage` on the JIT build writes a coverage file naming `Darkraise` source files.
A11. [test, neg, high] `Darkraise.Testing` references no package and `darkraise-aot` builds and runs unchanged (its check count and output identical).
A12. [test, high] A run killed mid-test leaves a journal from which `--report-from` writes a TRX naming the killed test Failed and the unstarted ones NotExecuted.
A13. [demo, medium] VS Code (C# Dev Kit) Test Explorer lists `Darkraise.Core.Tests` by namespace and class, runs one test, and "Go to test" opens its source line. Q: is a Linux VS Code demo enough, or must Visual Studio on Windows be shown too?
A14. [test, high] CI's "Framework runs agree" step passes on the pushed branch with both hosts on the platform.

## Riskiest assumption

That Microsoft.Testing.Platform 2.5.1 with a custom `ITestFramework` and the TRX extension publishes with NativeAOT
without warnings and runs under `dotnet test`. Verified 2026-12-01 with a scratch app (`PublishAot`,
`TreatWarningsAsErrors`): `dotnet publish -c Release -r linux-x64` succeeded with no warning; the 14.8 MB binary ran
with `--report-trx --minimum-expected-tests 1` (exit 0, TRX written) and `--list-tests`; `dotnet test` with
`global.json` runner `Microsoft.Testing.Platform` passed (a forwarded `-m:2` makes the app exit 5: CI must not pass
MSBuild switches after `dotnet test`'s own options). Unverified: whether a NativeAOT publish that references
`Microsoft.Testing.Extensions.CodeCoverage` 18.12.0 succeeds (the spike ran out of `/tmp` space); the design avoids
it by referencing coverage only in the JIT build, and the plan's first task confirms the AOT publish of
`Darkraise.Core.Tests` with the adapter.
