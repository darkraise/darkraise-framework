# Data module: NativeAOT data test app — design

**Written 2026-11-29.** Data programme epic 7 (`docs/dforge/specs/2026-11-28-data-module-design.md`, R3), after the
CI services epic (`docs/dforge/specs/2026-11-29-data-ci-services-design.md`). darkraise-framework at `f1eb6226`.

**Execution strategy:** sequential — inline execution; one plan on `feat/data-aot-test-app` (§3.8).

**Depth:** full — new-subsystem

---

## Decisions

Inherited, not asked again:

1. **Process.** The full dforge flow (owner, 2026-11-29: every remaining data epic; no fast mode is offered).
2. **Platforms and triggers** (architecture spec §3.11): the app is published with NativeAOT for linux-x64 on the
   pool on every push, and for win-x64 on the hosted runner by dispatch.
3. **The suite is not xUnit** (CI services spec §3.4): the behaviour tests live in `tests/Darkraise.Data.Testing`,
   listed by hand in `BehaviourSuite.All`, so that this app runs the same tests as the core suite's xUnit host.
4. **Builds, tests and CI** (programme constraint 5): builds and filtered tests on the dev host under the memory
   cap; the branch is pushed for one pool run at the epic's end.

Asked in this epic's brainstorm (2026-11-29), with the owner's answers quoted:

5. **Windows half.** Asked what the epic delivers for win-x64 while GitHub refuses hosted runners for billing and
   the Windows job cannot reach database servers (CI services register row 4). Answer: **"Dispatch job now
   (Recommended)"** — the win-x64 dispatch steps are added now to the existing `windows` job; they publish the app
   with NativeAOT and run it with no server announced. Its first green run, and the run against servers, are
   deferred register rows. Asked at the spec review (2026-11-29) whether the steps live in that job or in a job
   of their own. Answer: **"Steps in windows job (Recommended)"**.
6. **R1's one-provider proof.** Asked when to build the proof that the app built with one provider is smaller than
   with four and holds no type of an unselected driver. Answer: **"With the first driver (Recommended)"** — this
   epic builds only the app and its CI run; the PostgreSQL driver epic (10) adds the per-provider build switch and
   the size and symbol-map check, when a driver namespace exists that can be absent.
7. **CI shape.** Asked where the Linux run lives. Answer: **"Steps in that job (Recommended)"** — steps in the
   portable Linux job: publish before the servers start, run after the data tests against the same servers, and a
   `data-aot` row in the summary table. This replaces the wording of architecture decision 5 ("the data test app
   gets its own CI job"), which was written before the servers' cost per start was known.

Recorded from standing owner rules, not asked:

Finish: merge

(owner, 2026-11-29: a green data branch is merged into local `master` by the session; `master` is never pushed.)

Worktree: worktree

(`CLAUDE.md`: one worktree per body of work; the primary checkout stays on `master`.)

Early CI: none

(owner at the spec review, 2026-11-29: **"No early run (Recommended)"**; uncovered platforms: Windows and macOS.)

## 1. Goal

R3: a NativeAOT-published test app runs the provider behaviour suite against each supported provider and passes in
CI. After this epic every push to `feat/**` publishes that app for linux-x64 with zero warnings and runs it against
PostgreSQL 18, MySQL 8.4 and SQL Server 2022 beside the xUnit run of the same suite, so a behaviour that works
under the JIT and breaks under NativeAOT turns the push run red in the epic that introduced it.

## 2. Scope

In: the app project and its host logic (§3.1 to §3.4); two small changes to the behaviour library (§3.5); the Linux
steps and the Windows dispatch steps, with the check that both runs of the suite agree (§3.6); the `CLAUDE.md`
entries, a dated note in the architecture spec and the register rows (§3.7).

Out:

- Any driver, ORM or SQL code. `src/Darkraise/Data` stays empty of types, and the app does not reference
  `Darkraise` yet: the behaviour library does not either (CI services spec §3.4).
- The per-provider build switch and the size and symbol-map check of R1 (decision 6): a deferred register row for
  epic 10.
- Database servers in the Windows job (CI services register row 4), and therefore the suite against servers on
  win-x64: a deferred register row.
- The Windows half of R10 (programme spec §12): it needs typed accessors in the app, which arrive with epic 11; a
  deferred register row.
- The suppressed anonymous-type projection case of architecture decision 3: it arrives with the query epic (13); a
  deferred register row.
- A way to run one behaviour test: epic 10 adds the filter to the row source both hosts share (CI services spec
  §3.4); a deferred register row.
- Isolation between the two runs of the suite in one job (§3.6): today's one test keeps no state; a deferred
  register row binds epic 10's tests.
- linux-arm64 and osx-arm64, and gating `publish.yml` on the data tests: the media programme's NativeAOT matrix
  (its R58) and data epic 8.

## 3. Design

### 3.1 The project

`tests/Darkraise.Data.AotTests` (namespace `Darkraise.Data.AotTests`, `net10.0`, assembly name
`darkraise-data-tests`, not packed), added to `Darkraise Framework.slnx`. A console application with `PublishAot`,
`IsAotCompatible`, `InvariantGlobalization`, `TreatWarningsAsErrors` and `AnalysisLevel` `latest-recommended`. It
has no `PackageReference`, and its only project reference is `Darkraise.Data.Testing`; epic 10 adds `Darkraise`.
It grants internals to `Darkraise.Tests`, and `tests/Darkraise.Tests/Darkraise.Tests.csproj` gains a project
reference to it, as it has to `Darkraise.Benchmarks`, so the core suite tests the host logic without publishing
anything. That reference also puts the app into the Linux job's `Build` step, which builds only that project.

It does not set `IlcInstructionSet`: the pool hosts expose no AVX2 (benchmark register row 17), and the app
measures nothing.

**Zero warnings is the publish itself.** With `TreatWarningsAsErrors`, a trim or AOT warning that only the native
compiler reports is an error and no binary is produced (Riskiest assumption, item 2). The CI steps therefore need
no warning scan. What could silently undo that is a project setting, so the project guard (§3.8) refuses, in the
app's project, in the library's and in the two `Directory.Build.props` files they import, a `NoWarn` or
`WarningsNotAsErrors` that names an `IL2xxx` or `IL3xxx` code
and any of `SuppressTrimAnalysisWarnings`, `EnableTrimAnalyzer`, `EnableAotAnalyzer`, `IlcTreatWarningsAsErrors`
and `ILLinkTreatWarningsAsErrors`. It also refuses an `UnconditionalSuppressMessage` on the assembly or the module
of either. A suppression on one method, with its justification, stays the only route
(architecture decision 3 needs one in epic 13).

| Unit | What it does | Depends on |
|---|---|---|
| `Program` | passes the arguments, `DatabaseServers.FromEnvironment()`, `BehaviourSuite.All`, the limit of §3.5, the console writers and the clock to `SuiteHost`, and returns its exit code | everything below |
| `SuiteArguments` | parses the command line into the results path and the minimum, or a usage error | nothing |
| `SuiteHost` | runs the rows in order, prints the lines of §3.3, and decides the exit code | `Darkraise.Data.Testing`, `SuiteArguments`, `TrxReport` |
| `TrxReport` | writes the results file of §3.4 from the finished rows | nothing |

`SuiteHost` takes the announcement, the test list, the limit, the writers and the clock as arguments, so its tests
pass an announcement object, fake behaviour tests and a short limit, and need no server, no environment variable
and no real time.

### 3.2 The command line

```
darkraise-data-tests [--results FILE] [--minimum-expected-tests N]
```

- `--results FILE` writes the results file (§3.4), creating its directory before the first result.
- `--minimum-expected-tests N` fails the run when fewer than N results ran. A skipped result does not count. It is
  the same guard, under the same name, that the xUnit step passes to Microsoft Testing Platform: a run that found
  nothing to do must not pass.

An unknown option, an option without its value, or an N that is not a non-negative integer prints one usage line
on standard error and exits 2; nothing runs and no results file is written. An option given twice is a usage
error.

Exit codes: 0 when every result passed or was skipped; 1 when a result failed, when fewer than the minimum ran, or
when the results file cannot be written (the line names the path and the reason, and no test runs: the first
write comes before the first result); 2 for a usage error. The line for a results file that cannot be written
goes to standard error, before the run's first line. A later rewrite that fails prints that line once, the run
goes on, and the exit code is 1.

### 3.3 What a run does

The app reads the announcement exactly as the xUnit host does (CI services spec §3.3), through
`DatabaseServers.FromEnvironment()`, and takes its rows from `BehaviourRows.For`, the row source both hosts share.
It produces the same results as the xUnit host's `Category=Database` tests, so the two summary rows can be
compared number for number: one result named `Announcement_is_usable`, then one per row.

| Announcement | `Announcement_is_usable` | Rows |
|---|---|---|
| nothing announced (neither variable set) | skipped, with `DatabaseServers.NotAnnounced` | one skipped result, `Behaviour_suite`, with the same reason; no test runs |
| announced, with problems (file missing or invalid, a required id not listed) | failed; its message is every problem, one per line | every test still runs against every usable server; with no usable server, one failed result `Behaviour_suite` carrying the row source's message |
| announced and usable | passed | one result per server and behaviour test that applies to it, named `<test>(<server id>)` |

Rows run one after another, in the row source's order: servers in the file's order, tests in the suite's order.
Each runs through `BehaviourRunner.RunAsync` under the limit of §3.5. A row fails when the test throws anything:
its message is the exception's message for `BehaviourFailedException`, and `<exception type>: <message>` for any
other. A failed row does not stop the run. The problems of `Announcement_is_usable` are joined with a line feed.

Standard output, one line per result, each failure's message lines directly after its line, and nothing else:

```
darkraise-data-tests: tests 1, servers 3
pass Announcement_is_usable 0.00 s
pass Server_answers_its_opening_exchange(postgres-18) 0.01 s
FAIL Server_answers_its_opening_exchange(mysql-8.4) 5.00 s
  mysql-8.4: no answer within 5000 ms
skip Behaviour_suite no database server announced (DARKRAISE_DATA_SERVERS)
result: 2 passed, 1 failed, 0 skipped
```

(The example shows every line form; one run prints either `skip` lines, for both results, or the others.) The
first line counts the suite's tests and the usable servers. A failure's message
follows its line, each of its lines indented two spaces. Seconds are printed with two decimals in the invariant
culture. When fewer than the minimum ran, the line `ran <n> tests, expected at least <N>` follows the `result:`
line on standard output.

The app handles no signal. Every test is bounded by the limit, which §3.5 makes true for a test that blocks before
its first `await`, and the CI step has a timeout of its own.

### 3.4 The results file

The file holds the subset of TRX that `tools/ci-summary.py` reads, so the summary needs no second format: a
`TestRun` root in the TRX namespace; `Times` with the run's `start` and `finish` in UTC; and under `Results` one
`UnitTestResult` per result with `testName`, `outcome` (`Passed`, `Failed` or `NotExecuted`), `duration`
(`hh:mm:ss.fffffff`) and, for a failed or skipped result, its message in `Output/ErrorInfo/Message`. It has no
`TestDefinitions`: the summary then takes each name from `testName`.

It is written with `XmlWriter`, which needs no reflection: once before the first result, with no result in it, and
again, whole, after every result, each time into a temporary file beside it that then replaces it, so a killed run
never leaves half a file. A run that hangs or is killed therefore leaves the finished results on disk, and
a run that dies before its first result leaves a file that reads as zero results.

One committed file ties the two sides together: `tools/tests/fixtures/trx/data-aot.trx`. The core suite's test builds
the same results (one passed, one failed with a two-line message, one skipped, fixed times), finds that file from
the repository root as the library's project guard finds its project file, and compares what `TrxReport` writes
with it as XML documents, element for element and attribute for attribute; a byte comparison would fail on a
Windows checkout that converts line endings. `tools/tests/test_ci_summary.py` reads the same file and checks the
totals, the failure's first message line and the duration. A change to either side that the other would not
understand fails one of the two tests.

### 3.5 Changes to the behaviour library

Two:

- **One limit.** `BehaviourRunner.DefaultLimit`, 60 s, replaces the private constant of the xUnit host
  (`BehaviourSuiteTests.Limit`), and both hosts pass it to `RunAsync`, so they cannot drift.
- **The limit bounds every test.** `RunAsync` calls the test inline and waits only on the task it returns
  (`BehaviourRunner.cs:17`), so a test that blocks before its first `await`, as a synchronous connect would, is
  never bounded. `RunAsync` starts the test on the thread pool instead; a blocked test then fails at the limit like
  any other, and the run goes on. The blocked thread is a background thread and ends with the process.

The row source's message for an announcement with no usable server, "no usable database server: see
Announcement_is_usable", stays as it is: the app reports a result of that name too (§3.3), so the wording is true
in both hosts.

### 3.6 CI

**Linux** (`portable-tests.yml`, job `linux`), three steps under the `database` input:

1. `Publish the data test app`, id `data-aot`, after `Corpus tests` and before `Start database servers`, under the
   Start step's own condition, `${{ !cancelled() && inputs.database && steps.build.outcome == 'success' }}`. It
   checks the two link tools of the bench job's list (`tools/ci-tool-check.sh clang pkg:zlib=zlib1g-dev`) and runs
   `dotnet publish tests/Darkraise.Data.AotTests/Darkraise.Data.AotTests.csproj -c Release -r linux-x64 -o
   "$RUNNER_TEMP/data-aot" -m:2`. It comes before the servers so the native compiler never holds memory beside
   them; on the dev host the publish of this app takes about 5 s.
2. `Data tests (NativeAOT)`, after `Data tests` and before `Stop database servers`, under `${{ !cancelled() &&
   steps.data-servers.outcome == 'success' && steps.data-aot.outcome == 'success' }}`, with `timeout-minutes: 10`.
   It sets the two variables to the values the `Data tests` step sets and runs
   `"$RUNNER_TEMP/data-aot/darkraise-data-tests" --results
   "$GITHUB_WORKSPACE/test-results/data-aot/data-aot.trx" --minimum-expected-tests 4`.

3. `Data runs agree`, after step 2, under step 2's condition: `python3 tools/ci-summary.py --same-counts
   data=test-results/data data-aot=test-results/data-aot`. The new mode of the summary script prints each suite's
   total and skipped counts and exits 1 unless both suites have results and the two pairs are equal. This is what
   keeps "the same suite on both hosts" true on every push once the suite grows: the fixed minimum of 4 cannot.
   The mode takes exactly two `NAME=DIR` values, cannot be combined with `--suite`, prints one line per suite
   (`<name>: <total> total, <skipped> skipped`) and one verdict line to standard output, and writes nothing to
   `$GITHUB_STEP_SUMMARY`.

The comparison holds only while every `Category=Database` test belongs to the behaviour host. A guard in the core
suite fails when a test outside `BehaviourSuiteTests` carries that trait; an epic that needs a server test outside
the behaviour library gives it another trait and its own step in its spec.

A failed publish makes the job red and skips only steps 2 and 3: the servers still start and the xUnit data tests
still run. The `Summary` step adds `--suite data-aot=test-results/data-aot` whenever the publish step succeeded,
not when the directory exists, so a run step that died without a file shows `data-aot | no results` instead of
vanishing from the table.

**The second run meets what the first left.** The NativeAOT run always follows the xUnit run on the same servers.
Today's one test keeps no state. From epic 10 on, a behaviour test must pass when the suite has already run once
against the server in the same job: it leaves the server as it found it, or names what it creates so that a second
run cannot collide. Otherwise leftover rows would fail the second host and look like a NativeAOT fault, which is
the one signal this epic exists to give; a dev-host check shows it only when both hosts run against the same
servers in the job's order, which is how §3.8 runs them. Epic 10 designs its tests that way (a deferred register
row and a note on the programme register's row 10); the per-test isolation of epic 12 then replaces the rule.

The required ids are written out in both steps, as the CI services spec decided for the first (its §3.6, step 3;
the workflow's comment gives the reason: "a server missing from the file the script wrote fails the run"); a
workflow test holds the two lists equal to each other and to the compose file's services.

**This amends one clause of the CI services spec's A10**, "is the only step that sets the two variables": the two
variables are set by the `Data tests` step and the `Data tests (NativeAOT)` step, with equal values, and by no
other step of any workflow. The two existing tests that pin the old clause
(`tools/tests/test_data_ci_services_acceptance.py`, `tools/tests/test_workflows.py`) are changed to the new one.

`publish.yml` calls the workflow without `database`, so none of the three runs there. The macOS job gains nothing.

**Windows** (`ci.yml`, job `windows`, dispatch only), two steps after `Imaging editor tests` and before `Summary`:

1. `Publish the data test app`, id `data-aot`, under `${{ !cancelled() && steps.build.outcome == 'success' }}`:
   the same `dotnet publish` with `-r win-x64` into `${{ runner.temp }}/data-aot`.
2. `Data test app (no server)`, under `${{ !cancelled() && steps.data-aot.outcome == 'success' }}`, with
   `timeout-minutes: 10` (the job has no timeout of its own): runs the published `darkraise-data-tests.exe` with
   `--results` naming `test-results/data-aot/data-aot.trx` in the workspace, and sets neither variable.

With nothing announced the app exits 0 with two skipped results (§3.3). What that run proves is limited and is
stated as such: the app publishes for win-x64 with zero warnings, and the native binary starts, builds the suite's
list and reads the environment. It runs no behaviour test. The Windows `Summary` step adds the `data-aot` suite.
None of this can run until hosted runners are restored (decision 5).

### 3.7 Documentation and registers

`CLAUDE.md`: the two commands under Build Commands (the publish, and the run with `DARKRAISE_DATA_SERVERS`); in
the CI section, that the Linux job publishes the app before the servers start and runs it against them as the
suite `data-aot`, and that the Windows dispatch publishes it and runs it with no server; a `Darkraise.Data.AotTests`
entry under Tests & Samples.

The architecture spec gains dated notes in three places: at its §3.10 ("proved by the test app of epic 7") and at
the epic 7 row of §3.15, that R1's one-provider proof moved to epic 10 (decision 6 of this spec); and at the epic 7
bullet of §3.11, that the Linux run is steps of the portable job (decision 7). The CI services spec gains a dated
note at step 3 of its §3.6 and at its A10: the two variables are set by the `Data tests` and `Data tests
(NativeAOT)` steps. The programme spec's §12 gains a dated note that R10's Windows half closes with a win-x64 run of
the app at or after epic 11.

Registers: this epic's register (`docs/dforge/registers/2026-11-29-data-aot-test-app.md`) holds seven deferred
rows: A15 (the first green Windows dispatch run) and the six deferred items of §2. The programme register's row 10
(PostgreSQL driver) gains a note naming this register's rows 7, 8 and 10: R1's proof (decision 6), the second-run
rule of §3.6, and the one-test filter; its row 5 (the spike) a note that the Windows half of R10 closes with a
win-x64 run of this app at or after epic 11; its row 13 a note naming this register's row 9, and its row 11 a note
naming row 6. The programme register's row 7 note is corrected: R3 on win-x64 and R10's Windows half are this
register's rows 4 to 6.

### 3.8 Delivery and testing

One plan on `feat/data-aot-test-app` in the worktree `../darkraise-framework-data-aot-test-app`, cut from `master`.

Task order, so that the real project repeats the probe before anything is built on it:

1. The project, its entry in the solution, the `Darkraise.Tests` reference and the project guard, with a `Program`
   that only prints the suite's test names; published for linux-x64 on the dev host
   and run. This repeats items 1 and 2 of the Riskiest assumption in the real project.
2. `SuiteArguments`, `SuiteHost` and their tests; the library's two changes (§3.5).
3. `TrxReport`, the committed results file and the two tests that read it.
4. The summary script's `--same-counts` mode and its tests; the Linux and Windows steps and the workflow tests, the
   two amended ones included.
5. `CLAUDE.md` and the registers.

Each task is verified on the dev host under the memory cap: the Python tool tests, a run of the core suite's dll
filtered to the `Darkraise.Tests.Data` namespace, and, from task 2 on, the xUnit `Category=Database` run and then
the published app against the same three local servers (`servers.py up`, the two runs, `ci-summary.py
--same-counts` over their results once task 4 has added it, `servers.py down`), stopped as soon as the check ends.

Tests, and the fault each catches:

- `SuiteHost` over fake tests and announcement objects (core suite): a wrong exit code, a failed row that stops the
  run, a problem that hides usable servers, a skipped result counted towards the minimum, a line that departs from the
  forms of §3.3, a results file that holds nothing until the run ends.
- `BehaviourRunner` (core suite): a test that blocks before its first `await` and is never failed.
- `SuiteArguments` (core suite): an option silently ignored.
- `TrxReport` against the committed file, and the summary script against the same file: a results file the summary
  cannot read, which would show `data-aot | no results` on a green run.
- A project guard (core suite), beside the library's: a `PackageReference`, a missing `PublishAot`,
  `IsAotCompatible` or `TreatWarningsAsErrors`, a project reference other than `Darkraise.Data.Testing` or
  `Darkraise`, a reference to an xUnit assembly, or one of the settings of §3.1 that switch trim and AOT warnings
  off, in either project or in the two `Directory.Build.props` files they import, or an assembly-level or
  module-level `UnconditionalSuppressMessage` in either.
- A trait guard (core suite): a `Category=Database` test outside `BehaviourSuiteTests`, which would make the two
  runs' counts differ for a reason that is not a fault.
- The summary script's `--same-counts` mode (tool tests): two runs of different size passing as the same suite.
- Workflow tests (tool tests): a step moved to where the native compiler runs beside the servers, a wrong
  condition, the two variables set anywhere else or with different values, a summary suite that depends on the
  results directory existing, a missing agreement step, the Windows steps setting a variable or running unbounded.

The branch is pushed for the pool run once, at the epic's end. The gates of `docs/dforge/gates.md` run before the
final review; the change adds no project under `src/` (gate 2) and touches no fuzz target's source path (gate 4);
gate 6 applies because the change edits `.github/workflows/`, so one `corpus=true` dispatch of the pushed branch
follows the push run. That is a second pool run, not a second push.

### 3.9 Approaches considered

- **Steps in the portable Linux job** (chosen, decision 7). One server start per push and the same servers for
  both hosts of the suite; the cost is a publish on every push.
- **A separate pool job.** Isolated from the main job's failures, but each push would start the servers twice and
  take a second runner slot on a pool of two hosts.
- **Steps with no results file** (the do-less option). Less code; a red run would be found only in the step log,
  and the summary could not show the two hosts of the suite side by side. The owner chose the summary row.
- **A command of `darkraise-bench` instead of a new project.** No new project, but that binary is built for
  x86-64-v3, which the pool hosts do not expose, and it runs by dispatch only; R3 needs every push.
- **A second summary format instead of the TRX subset.** `tools/ci-summary.py` would need a second reader for one
  suite; the subset is some forty lines of `XmlWriter` calls.

## Acceptance

A1. [test, high] Given an announcement of three usable servers and one behaviour test, the host runs the test against each server in the file's order, prints the first line `darkraise-data-tests: tests 1, servers 3`, one `pass` line for `Announcement_is_usable`, one `pass <test>(<server id>) <seconds> s` line per server and `result: 4 passed, 0 failed, 0 skipped`, and returns 0; a test that applies to one provider runs only against servers of that provider.
A2. [test, neg, high] A behaviour test that throws `BehaviourFailedException`, throws any other exception, or does not finish within the limit prints a `FAIL` line with its name and server followed by the indented message (the exception's type before the message for any exception other than `BehaviourFailedException`), the rows after it still run, and the host returns 1.
A3. [test, neg, high] An announcement with problems prints `FAIL Announcement_is_usable` with every problem on its own indented line and returns 1; behaviour tests still run against every usable server; with no usable server the single result `Behaviour_suite` fails with the row source's message.
A4. [test, high] With nothing announced the host prints `skip` lines for `Announcement_is_usable` and `Behaviour_suite` carrying "no database server announced (DARKRAISE_DATA_SERVERS)", runs no test, and returns 0.
A5. [test, neg, high] With `--minimum-expected-tests N`, a run in which fewer than N results passed or failed returns 1 and ends with `ran <n> tests, expected at least <N>`; skipped results do not count, and a run of exactly N passes.
A6. [test, neg, high] An unknown option, `--results` or `--minimum-expected-tests` without a value, and a minimum that is not a non-negative integer each print one usage line on standard error, return 2, run no test and write no results file.
A7. [test, high] `--results FILE` creates the file's directory and writes a file from which `tools/ci-summary.py` reports the run's total, passed, failed and skipped counts, the first line of each failure's message and the run's duration; the writer's output for the fixed results equals `tools/tests/fixtures/trx/data-aot.trx` as an XML document, and the summary script's test reads that same file; the file exists with no result before the first result and holds every finished result after each one; a path that cannot be written returns 1 with a line naming the path and runs no test.
A8. [test, neg, high] `tests/Darkraise.Data.AotTests` has no `PackageReference`; sets `PublishAot`, `IsAotCompatible` and `TreatWarningsAsErrors` to true; references no project other than `Darkraise.Data.Testing` and `Darkraise`; and its assembly references no xUnit assembly. Neither it, nor `tests/Darkraise.Data.Testing`, nor `tests/Directory.Build.props`, nor the root `Directory.Build.props` names an `IL2xxx` or `IL3xxx` code in `NoWarn` or `WarningsNotAsErrors` or sets `SuppressTrimAnalysisWarnings`, `EnableTrimAnalyzer`, `EnableAotAnalyzer`, `IlcTreatWarningsAsErrors` or `ILLinkTreatWarningsAsErrors`; neither assembly carries an assembly-level or module-level `UnconditionalSuppressMessage`; the project is in `Darkraise Framework.slnx`.
A9. [test, high] In `portable-tests.yml` the Linux job publishes the app for linux-x64 in a step with an id, after `Corpus tests` and before `Start database servers`, under `${{ !cancelled() && inputs.database && steps.build.outcome == 'success' }}`; runs it in a step after `Data tests` and before `Stop database servers` under `${{ !cancelled() && steps.<start step id>.outcome == 'success' && steps.<publish step id>.outcome == 'success' }}` with a step timeout, `--results` into a directory no other step writes and `--minimum-expected-tests 4`; the two variables are set by exactly the `Data tests` step and that step, with equal values whose ids are the compose file's services; a step after it, under the same condition, runs `tools/ci-summary.py --same-counts` over the `data` and `data-aot` results; the Summary step adds the `data-aot` suite under the publish step's success and not under the directory's existence; the macOS job has none of these steps, and `publish.yml` does not pass `database`; the publish step runs `tools/ci-tool-check.sh clang pkg:zlib=zlib1g-dev` before the publish; and no step of `ci.yml` or `publish.yml` sets either variable.
A10. [test, high] In `ci.yml` the `windows` job publishes the app for win-x64 after the three suites' steps under `${{ !cancelled() && steps.build.outcome == 'success' }}`, runs it under the publish step's success with a step timeout, with `--results` and with neither variable set in any step of that job, and its Summary step adds the `data-aot` suite.
A11. [test, high] On the pool's push run of the branch's last commit the publish step is green and the `Data tests (NativeAOT)` step runs the behaviour suite against PostgreSQL 18, MySQL 8.4 and SQL Server 2022 and passes; the Summary step's table has a `data-aot` row with 4 total, 4 passed, 0 failed and 0 skipped, equal to the `data` row's counts, and the `Data runs agree` step is green.
A12. [demo, neg, high] On the dev host, publishing the app for linux-x64 with one lambda added to `Program` that projects an anonymous type through an expression tree fails with IL2026 reported as an error and produces no binary; without the lambda the publish prints no warning.
A13. [demo, high] On the dev host, against the three servers `servers.py up` started, the xUnit `Category=Database` run and then the app published for linux-x64 each report 4 passed, and `tools/ci-summary.py --same-counts` over their two results directories exits 0; run with neither variable set the app prints the two `skip` lines and exits 0; `servers.py down` leaves no container of that project.
A14. [demo, high] `CLAUDE.md` names the project, the publish command, the run command, the Linux steps and the Windows dispatch steps as §3.7 gives them; the architecture spec carries its dated notes in three places, and the CI services spec and the programme spec carry theirs; the epic's register holds the seven deferred rows of §3.7, and the programme register's rows 5, 7, 10, 11 and 13 carry their notes.
A15. deferred — register row 4
A16. [test, neg, high] `tools/ci-summary.py --same-counts A=<dir> B=<dir>` prints each suite's total and skipped counts and exits 0 when both suites have results and the counts are equal; it exits 1 when a total or a skipped count differs, and when either suite has no results or an unreadable file.
A17. [test, neg, high] A behaviour test that blocks its calling thread without awaiting fails at the limit with the same message as one that awaits past it, and the caller of `BehaviourRunner.RunAsync` gets control back at the limit; `BehaviourRunner.DefaultLimit` is 60 s and the xUnit host declares no limit of its own.
A18. [test, neg, high] A test of the core suite that carries `Category=Database` outside `BehaviourSuiteTests` is reported by a guard.

## Riskiest assumption

That the behaviour library, written for both hosts but so far run only under the JIT, publishes with NativeAOT
without warnings and runs unchanged: `BehaviourSuite.Test` reads each test's name from `Delegate.Method.Name`,
which needs reflection metadata the native compiler may not keep; the announcement is parsed from JSON; the probes
open sockets.

Evidence, from a throwaway console app over the real library (scratch directory, never committed), on the dev host
on 2026-11-29 with .NET SDK 10.0.404 and ILCompiler 10.0.15, under `systemd-run --scope -p MemoryMax=6G -p
CPUQuota=800%`:

1. `dotnet publish Probe.csproj -c Release -r linux-x64` succeeded with no warning in about 5 s; the binary is
   3.3 MB. Run with neither variable set it printed "1 behaviour tests (Server_answers_its_opening_exchange), 0
   servers" and the not-announced reason, and exited 0: the method name survives.
2. The same publish with a lambda projecting an anonymous type (`Expression<Func<int, object>> p = x => new { Value
   = x };`) failed: "Trim analysis error IL2026 ... Expression.New(ConstructorInfo, IEnumerable<Expression>,
   MemberInfo[])", MSB3077, no binary. `TreatWarningsAsErrors` covers the warnings only the native compiler
   reports.
3. After `python3 tools/data/servers.py up --project aot-probe`, the native binary with both variables set passed
   the opening exchange against postgres-18, mysql-8.4 and sqlserver-2022 and exited 0. With a required id the
   file does not list it printed the problem, still ran the listed server and exited 1; with a servers file that
   does not exist it printed the problem and exited 1.
4. `python3 tools/ci-summary.py --suite data-aot=<dir>` over the file the probe wrote with `XmlWriter` printed
   `| data-aot | 3 | 3 | 0 | 0 | 0 s |`.

Not shown:

- **The pool.** That both pool hosts link a NativeAOT binary inside the push job. The spike's `spike-linux` job
  did so on two different pool hosts (runs 46171852043 and 46172100010, programme spec §12), and the bench job's
  tool list names the same link tools; the plan's one push shows one host.
- **Windows.** Nothing is verified on win-x64 until hosted runners are restored (decision 5, A15).

Task 1 of the plan repeats items 1 and 2 in the real project before the host logic is built on it.

## Critic findings

One round, `dforge:judge-opus`, 2026-11-29: 0 Blocker, 1 High, 4 Medium, 3 Nit. Every finding was taken.

- [High] The NativeAOT run always meets the server state the xUnit run left, and nothing required behaviour tests
  to tolerate that — fixed: the rule is stated in §3.6, and a deferred register row and the programme register's
  row 10 hand it to epic 10.
- [Medium] Results were written only after the last row and the summary added the suite only when the directory
  existed, so a hung or crashed run vanished from the table; the limit did not bound a test that blocks before its
  first `await` — fixed: the file is rewritten after every result (§3.4), the summary adds the suite under the
  publish step's success (§3.6), and `RunAsync` starts the test on the thread pool (§3.5, A17).
- [Medium] Nothing checked on each push that the two runs have the same counts — fixed: the `Data runs agree` step
  and the summary script's `--same-counts` mode (§3.6, A9, A16).
- [Medium] The project guard did not cover the settings that undo `TreatWarningsAsErrors` — fixed (§3.1, A8).
- [Medium] The suppressed anonymous-type case and the one-test filter were deferred with no register row — fixed:
  two deferred rows (§2, §3.7).
- [Nit] The `Darkraise.Tests` project reference was implied — stated in §3.1.
- [Nit] The Windows run step had no timeout — `timeout-minutes: 10` (§3.6, A10).
- [Nit] The architecture spec still gave epic 7 the R1 proof — a dated note in both places (§3.7, A14).

## Review rulings

Fable's spec review, round 1, 2026-11-29 (`.dforge/spec-review-2026-11-29-data-aot-test-app-design-1-report.md`):
53 rulings, 1 undecided (where the win-x64 steps live; the owner chose the steps in the `windows` job at the spec
review, decision 5), no Blocker or High open, so no second round ran. Every ruling below is applied.

- Decision 1 — sound as written; the spec takes no fast-mode shortcut.
- Decision 2 — sound as written; `ci.yml` passes `database` for every push and dispatch of the portable job, and
  `publish.yml` passes none.
- Decision 3 — sound as written; the app makes the same two calls as the xUnit host, and A8 refuses xUnit.
- Decision 4 — carried out; §3.8 now names gates 2, 4 and 6, and gate 6's `corpus=true` dispatch after the push run.
- Decision 5 — carried out in substance; whether "job" means steps in the `windows` job was the undecided item,
  answered by the owner: steps in the `windows` job.
- Decision 6 — sound as written.
- Decision 7 — sound as written; `Data runs agree` stays inside it.
- `Finish: merge` — sound as written.
- `Worktree: worktree` — sound as written.
- Critic High (second run meets the first run's state) — closed; programme row 10's note names rows 7, 8 and 10
  (§3.7), the dev-host check runs both hosts against the same servers (§3.6, §3.8), and register row 8 says so.
- Critic Medium (results at the end, vanished row, unbounded blocking test) — closed; each rewrite goes through a
  temporary file that replaces the results file (§3.4).
- Critic Medium (counts not compared per push) — closed.
- Critic Medium (guard missed the settings that undo warnings as errors) — closed as asked; see Fable's Medium.
- Critic Medium (two deferrals without a row) — closed; programme rows 13 and 11 gain notes naming register rows 9
  and 6 (§3.7, A14).
- Critic Nit (`Darkraise.Tests` reference implied) — closed.
- Critic Nit (Windows run step without a timeout) — closed.
- Critic Nit (architecture spec still gave epic 7 the R1 proof) — closed.
- Repository facts (runner, limit, row source's message, step ids, conditions and order, bench build, compose
  services, the two pinning tests, the spike's pool hosts) — confirmed by opening the files.
- §3.4's account of `tools/ci-summary.py` — confirmed.
- §3.6 step 1 — reworded: the step checks the two link tools of the bench job's list.
- §3.6, reason for writing the ids out — attributed to the CI services spec's §3.6 step 3 and the workflow's comment.
- §3.3, example output — the probe's message is in milliseconds; the sentence above it allows a failure's message
  lines.
- §3.4 and A7 — the fixture is `tools/tests/fixtures/trx/data-aot.trx`.
- §3.8, fuzz paths — confirmed for the campaign ledgers; `fuzz_floor.py` settles it on the branch.
- Riskiest assumption, evidence 1 to 4 — not verifiable (the probe was never committed); taken as reported, and
  task 1, A7, A12 and A13 repeat it.
- A1 to A4 and A6 — verifiable as tagged.
- A5 — verifiable; the minimum's line follows the `result:` line (§3.3).
- A7 — verifiable as tagged.
- A8 — verifiable; gains the guard clauses and the solution clause.
- A9 and A10 — verifiable; the workflow test must not match `test-results/data` as a prefix of
  `test-results/data-aot`.
- A11 — sound.
- A12 — sound.
- A13 — replaced: both hosts against the same servers, and `--same-counts` exits 0.
- A14 — sound; note lists updated.
- A15 — matches register row 4; the row's dispatch names a ref on `origin` that contains the epic.
- A16 — verifiable; §3.6 step 3 states the mode's arguments and output.
- A17 — verifiable as tagged.
- Promises without a statement — A8 gains the solution entry, A9 the tool check and "no step of `ci.yml` or
  `publish.yml` sets either variable", A17 the shared limit.
- Register — sound; every deferred item of §2 has a row.
- §3.6, step count — three steps.
- §3.8, task list — task 1 names the solution entry, the reference and the guard; task 2 the library's two
  changes; task 4 the `--same-counts` mode.
- §3.8, "CI log reader" — no such reader exists; reworded.
- Amended specs — §3.7 and A14 give the dated notes in the architecture spec (three places), the CI services spec
  and the programme spec.
- R10's Windows half at or after epic 11 — sound; programme row 7's note is corrected (§3.7).
- R3's wording — no reword needed; decision 5 is the consent.
- §3.2 and §3.3 — a repeated option is a usage error; the unwritable-file line goes to standard error; a failed
  later rewrite prints once and exits 1; announcement problems are joined with a line feed.
- §3.6, Summary when the servers fail to start — sound as written.
- Remaining sections against the inherited specs — no contradiction beyond the amendments above.
- [Medium] `Data runs agree` compares every `Category=Database` result — a guard keeps the trait inside
  `BehaviourSuiteTests` (§3.6, §3.8, A18, register row 1).
- [Medium] Guard read only the two project files — it also reads the two `Directory.Build.props` files and refuses
  an assembly-level or module-level `UnconditionalSuppressMessage` (§3.1, A8).
- Riskiest assumption — the right one; no early push is needed.
- §3.9 — sound.
- Blockers and Highs of Fable's own — none.
