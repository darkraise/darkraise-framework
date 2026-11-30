# Testing framework module — design

**Written 2026-11-30.** A standalone epic: it is not a row of the portable media roadmap (`docs/dforge/roadmap.md`).
darkraise-framework at `f1de573c7`. Register: `docs/dforge/registers/2026-11-30-testing-framework.md`.

**Execution strategy:** sequential — inline execution

**Depth:** full — new-subsystem

## Decisions

Every clarifying question and approach choice, with the owner's answer (2026-11-30).

1. **Process.** "Full dforge flow (Recommended)".
2. **Scope.** Asked what the epic delivers beyond the framework: prove it on real tests, migrate this whole
   repository, the framework only, or the repository and the consumers. Answer: **"Framework + prove it on real tests
   (Recommended)"**: build the framework, then move one real slice onto it and run that slice under the JIT and as a
   native binary in CI. The remaining suites and the consumers migrate in later epics.
3. **Placement.** Asked: a separate project, a folder inside the `Darkraise` assembly, or contracts in core with the
   engine separate. Answer: **"Separate project src/Darkraise.Testing (Recommended)"**: a new assembly with no
   third-party dependency, held to core's rules, that production apps never carry. This is the owner's ruling gate 2
   asks for: `src/Darkraise.Testing` and `src/Darkraise.Testing.Generators` are new lines of
   `tools/gates/src-projects.txt`. The generator project follows from decision 7: a Roslyn generator must be its own
   `netstandard2.0` assembly; its only package references are build-time and private, as in
   `src/Darkraise.Win32UI.Generators`.
4. **Runner.** Asked: own runner only, own runner plus an optional Microsoft Testing Platform adapter, or built on
   Microsoft Testing Platform. Answer: **"Own runner only (Recommended)"**: a test project is a console executable with
   a generated `Main` and the framework's own command line; no IDE Test Explorer and no `dotnet test` until a later
   epic adds an adapter.
5. **Guarantees.** Asked which of four become acceptance requirements. Answer: all four: **"Fast start and low
   overhead"**, **"Controlled parallelism"**, **"Hangs and crashes contained"**, **"Strict, deterministic outcomes"**.
   The third was offered and chosen with this meaning, quoted from the question: "A per-test timeout that fails the
   test and ends the run cleanly; the test's name written before it starts so a crash names it; a results file that
   is valid after every test, so a crashed or killed run still reports what passed." Contained therefore means
   recorded, with every other result kept; a run that continues past a crash or a blocked test needs a supervising
   process and is out of scope (§1).
6. **Data runner.** Asked how to treat `tests/Darkraise.Data.Testing` and `tests/Darkraise.Data.AotTests`, which fall
   under the single data worktree rule. Answer: **"Defer it to a data epic (Recommended)"**: this epic does not touch
   them; the move is a deferred register row for a `feat/data-*` epic.
7. **Approach.** Asked: (A) an xUnit-shaped authoring surface with a source generator over a plain runner, (B) stay on
   xUnit and use its `.aot` packages, (C) explicit registration only, (D) a new authoring API. A `dforge:judge-opus`
   advisor ruled A sound for this repository (`.dforge/approaches-testing-framework-advisor-report.md`) with nine
   findings: eight answered in §3 and the slice finding by decision 8. Answer: **"A: xUnit-shaped + generator (Recommended)"**.
   **Approach:** advisor - load-bearing (the public authoring interface every test project consumes)
8. **Proof slice contents.** Not asked: the advisor found `Imaging/Codecs` cannot be published natively
   (`CodecArchitectureAcceptanceTests.cs` scans IL and reads repository files), so the slice is the `IO` and `Text`
   namespaces of the core suite and the `Darkraise.AotTests` host. The owner saw this in the approach question.
   Moving that host changes one statement of the finished aot-matrix epic: its A3 clause that the results file is
   rewritten after every check is replaced by A36 of this spec (a journal line after every check, the TRX once at
   the end), and the two tests that hold the old clause are rewritten to the new one.
9. **Verification and CI.** Not asked: the owner's rule of 2026-11-29 (`CLAUDE.md`, CI) applies. Tasks are verified on
   the dev host under the memory cap; the branch is pushed for CI once, at the end of the epic.

10. **Default timeout (A6).** Asked whether a test with no declared timeout is failed after a default limit of
    600 s, removable with `--timeout 0`. Answer: **"Right"**.
11. **Hosted steps (A23).** Asked whether the epic writes the hosted workflow steps although nothing can run them
    until hosted billing is restored, leaving A23 owed at its end. Answer: **"Right"**.
12. **Performance targets (A25).** Asked whether the three ratios against xUnit's JIT host (0.25, 0.5 and 0.1) are the
    targets. Answer: **"Right"**.
13. **Old folders.** Asked (Fable's undecided item 1) whether the guard that `tests/Darkraise.Tests/IO` and `Text`
    stay empty is lasting or holds at the move commit only. Answer: **"Lasting guard (Recommended)"**.
14. **Sharding.** Asked (Fable's undecided item 2) whether `--shard` and A11 stay. Answer: **"Remove it
    (Recommended)"**: out of scope here, added by the epic that moves the editor suite; A11 is a deferred register
    row.
15. **Approval.** The spec review of 2026-11-30. Answer: **"Approve and run unattended"**.

Early CI: none

Finish: keep

Worktree: worktree

`Early CI`, `Finish` and `Worktree` are the owner's standing rules, not answers of this brainstorm: CI runs once per
epic at its end; a plan ends with local commits and a kept branch; the primary checkout never carries a feature
branch. The worktree is `../darkraise-framework-testing`, branch `feat/testing-framework`, cut from `master`.

## 1. Goal and scope

A testing framework owned by this repository, in which a test project is one executable that runs the same way under
the JIT and published with NativeAOT, starts without reflection, schedules tests under explicit limits, survives
hangs and crashes with a usable record, and never reports success for a run that did not do what was asked.

In scope:

- `src/Darkraise.Testing`: the runner, the assertions, the authoring attributes, the reports and the command line.
- `src/Darkraise.Testing.Generators`: the source generator that turns attributed test methods into a registry.
- The proof slice: `tests/Darkraise.AotTests` hosted by the runner, and a new project `tests/Darkraise.Core.Tests`
  holding the core suite's `IO` and `Text` tests (24 files, 683 `[Fact]` and 19 `[Theory]` methods).
- CI steps, `tools/test.sh`, a measurement tool, documentation.

Not in scope, each a later epic or never:

- Moving any other namespace of `Darkraise.Tests`, the Win32UI suite or the editor suite. xUnit stays their framework.
- The consumer repositories, and packing the two projects for consumers that use packages (`publish.yml` lists
  packed projects by name; neither new project is added).
- The data runner (decision 6).
- A Microsoft Testing Platform adapter, IDE Test Explorer and `dotnet test` (decision 4).
- Fixtures (`IClassFixture`, `ICollectionFixture`, assembly fixtures: 2 uses in the suites), `[ClassData]` (3 uses),
  `Assert.Equivalent` (1 use, reflection by design), test orderers, and the editor suite's `Xunit.v3` extension
  points (`EditorTestAttributes.cs`). A project that needs one of these stays on xUnit until an epic adds it.
- A supervising parent process that restarts a run after a crash, and a process per test. The journal of §3.5 is what
  such a supervisor would read.
- Splitting a run into shards (`--shard`): no suite of this epic is sharded; the epic that moves the editor suite
  adds it (decision 14).
- Coverage, watch mode, and analyzers beyond the generator's own diagnostics.

## 2. What exists

- Three xUnit v3 4.0.2 suites on Microsoft Testing Platform (`tests/Directory.Build.props`): about 19,300 `[Fact]` and
  1,450 `[Theory]` methods, 5,750 `[InlineData]` rows, 208 `[MemberData]`, 890 `[Collection(`, 23
  `[CollectionDefinition` of which 22 set `DisableParallelization`, 71 `[Trait(`, 969
  `TestContext.Current.CancellationToken`, 28 `ITestOutputHelper`, 82 `Assert.Skip*`, 87 `Record.Exception`, three
  `FactAttribute` subclasses that compute `Skip` at run time, three trait attributes that implement `ITraitAttribute`.
- About 57,000 `Assert.*` calls over about 35 method names; `Equal` alone is 28,966.
- Two hand-written NativeAOT runners, each with its own registry, command line and TRX writer:
  `tests/Darkraise.AotTests` (`Check`, `CheckRegistry`, `CheckHost`, `CheckArguments`, `TrxReport`) and the data
  runner. Guards in `tests/Darkraise.Tests/Aot` pin the first one's host signature, output lines and file access.
- `tools/test.sh` and the workflows start each suite's executable directly; `tools/ci-summary.py` reads TRX
  (`UnitTestResult` with `testName`, `outcome`, `duration`, an optional `Output/ErrorInfo/Message`, and `Times`).
- xUnit 4.0 ships a NativeAOT package family with source-generated discovery
  (https://xunit.net/docs/getting-started/v3/native-aot). The owner declined it for the check app on 2026-11-29
  (aot-matrix spec, decision 6) and it is alternative B below.
- `src/Darkraise.Win32UI.Generators` is the pattern for a Roslyn project here: `netstandard2.0`,
  `Microsoft.CodeAnalysis.CSharp` 4.8.0, referenced with `OutputItemType="Analyzer"`.

## 3. Design

Three layers. Each lower layer is usable without the one above it: the `Darkraise.AotTests` host uses layer 1 alone.

| Layer | Where | Purpose | Depends on |
|---|---|---|---|
| 1 Runner | `Darkraise.Testing.Running`, `.Reporting` | run a list of test cases, schedule, time out, record, report, command line | .NET only |
| 2 Authoring | `Darkraise.Testing` | attributes, `Assert`, `Record`, `TheoryData`, `TestContext`, `ITestOutputHelper` | layer 1 types |
| 3 Generator | `Darkraise.Testing.Generators` | attributed methods to a registry of test cases and a `Main` | Roslyn |

### 3.1 The projects

- `src/Darkraise.Testing/Darkraise.Testing.csproj`: `net10.0`, no `PackageReference` and no `ProjectReference` (it
  does not reference `Darkraise`, so core's tests can use it without a cycle), `Nullable`, `ImplicitUsings`,
  `LangVersion latest`, `IsAotCompatible`, `TreatWarningsAsErrors`, `AnalysisLevel=latest-recommended`, no
  `AllowUnsafeBlocks`. Its folder's `.editorconfig` makes CS1591 an error (gate 8). `IsPackable` stays false.
- `src/Darkraise.Testing.Generators/Darkraise.Testing.Generators.csproj`: `netstandard2.0`, the two Roslyn package
  references of the Win32UI generator at the same versions, `EnforceExtendedAnalyzerRules`, `IsRoslynComponent`.
  Its folder's `.editorconfig` makes CS1591 an error too, and the generator class is its only public type.
- A test project references the first as a project and the second with `OutputItemType="Analyzer"` and
  `ReferenceOutputAssembly="false"`, sets `OutputType=Exe`, and has no xUnit reference. A project is on one framework.
  The one exception is `tests/Darkraise.Tests`, which references both assemblies as ordinary references to test them
  (§4) and never as an analyzer.
- Both projects join `Darkraise Framework.slnx` and `tools/gates/src-projects.txt`.

### 3.2 The runner (layer 1)

A test case is data:

| Member | Meaning |
|---|---|
| `Id` | unique, stable text; the generator writes `Namespace.Class.Method`, and `Namespace.Class.Method[<row>]` for a theory row, rows numbered from 0 in declaration order |
| `DisplayName` | what reports show; the id unless a test sets one; a theory row appends its formatted arguments |
| `Group` | cases with the same group never overlap and start in registry order; the generator writes the class's full name |
| `Resources` | names held exclusively while the case runs |
| `RunsAlone` | no other case is in progress while it runs |
| `Traits` | name and value pairs |
| `Timeout` | this case's limit; none means the run's default |
| `Skip` | a reason; the body is not called |
| `Body` | `Func<TestContext, ValueTask>` |

`TestRunner.RunAsync(cases, options, output, error, timeProvider, cancellationToken)` returns a summary (counts, the
results in registry order, whether the run ended early, whether a file could not be written). It takes its writers
and a `TimeProvider` so a host and its tests control them. Duplicate ids fail the run before any test starts.

**The runner never ends the process.** `RunAsync` always returns its summary, calls no `Environment.Exit` and
registers no signal handler, so a host or a test can call it in-process (`CheckHost.Run` is called that way by
`tests/Darkraise.Tests/Aot`). Its worker threads are background threads: a thread a test left blocked does not keep
the process alive once `Main` returns. Only `TestHost` (§3.6) turns a summary into an exit code, and only its
two-argument overload listens for signals.

**One writer at a time.** Every write to the output writer, the error writer and the journal goes through one lock,
one whole event at a time: a `start` line, a `FAIL` line with its message lines, a journal line. The caller's writers
need not be thread-safe.

**Scheduling.** `options.Workers` dedicated threads (default: the processor count), never more test bodies in
progress than that. A worker runs a case's body and waits for its `ValueTask` on its own thread; continuations of an
`await` run on the thread pool, and the runner installs no synchronization context. A central scheduler hands a
worker the first case in registry order whose group is idle and whose resources are all free; it takes all of a
case's resources at once, so no two cases can wait on each other. Cases with `RunsAlone` run after every other case,
one at a time, in registry order (answers the advisor's High finding). With one worker the start order is exactly the
registry order. Each case runs under its own copy of the execution context (`ExecutionContext.Run`):
`TestContext.Current` is an `AsyncLocal` set for the case, and an ambient value a test sets, the culture included,
does not reach the next case on that worker.

**Timeouts.** A case's limit is its `Timeout`, else `options.DefaultTimeout` (600 s; zero means none). At the limit
the runner cancels `TestContext.CancellationToken` and records the case as failed with `timed out after <n> s`. If
the body returns within the grace period (5 s) the run goes on. If it does not, the thread cannot be stopped in .NET,
so the run ends early: no further case starts, the tokens of the cases in progress are cancelled and they get one
grace period, a case still running after it is recorded failed with `the run ended while this test was running`,
every case that never started is recorded `NotRun` with the reason `the run ended: <id> did not stop after its
timeout`, the reports are written, and `RunAsync` returns with ended-early set, which `TestHost` turns into exit
code 4 (answers the advisor's timeout finding).

**Outcomes.** `Passed`, `Failed`, `Skipped` (a `Skip` reason, or the body threw `SkipException`), `NotRun`. A body
that throws anything else fails with the exception's type name, message and stack trace. Layer 1 defines
`TestFailedException`: a body that throws it fails with exactly its message, with no type name and no stack trace.
Output written through `ITestOutputHelper` is kept per case and attached to its result.

**Cancellation.** Cancelling the token passed to `RunAsync` ends the run early the same way: no further case
starts, cases in progress are cancelled and get the grace period, the rest are `NotRun` with the reason `the run was
cancelled`, the reports are written, and the summary has ended-early set. `TestHost` cancels that token on SIGINT
and SIGTERM (`PosixSignalRegistration`).

### 3.3 Assertions and the authoring surface (layer 2)

Namespace `Darkraise.Testing`, with xUnit's names so that moving a file is a `using` change:

| Kind | Names |
|---|---|
| Test attributes | `Fact` and `Theory` (`Skip`, `DisplayName`, `Timeout` in milliseconds), `InlineData`, `MemberData` (`MemberType`), `Trait`, `Collection`, `CollectionDefinition` (`DisableParallelization`); `FactAttribute` and `TheoryAttribute` are unsealed; `ITraitAttribute` with `GetTraits()` |
| Assertions | `Equal`, `NotEqual`, `True`, `False`, `Null`, `NotNull`, `Same`, `NotSame`, `Contains`, `DoesNotContain`, `Single`, `Empty`, `NotEmpty`, `All`, `Collection`, `Superset`, `InRange`, `NotInRange`, `StartsWith`, `EndsWith`, `Matches`, `DoesNotMatch`, `IsType`, `IsNotType`, `IsAssignableFrom`, `Throws`, `ThrowsAny`, `ThrowsAsync`, `ThrowsAnyAsync`, `Fail`, `Skip`, `SkipWhen`, `SkipUnless` |
| Helpers | `Record.Exception`, `Record.ExceptionAsync`, `TheoryData<T1..T8>`, `TestContext.Current` (`CancellationToken`, `TestOutputHelper`), `ITestOutputHelper` (`WriteLine`), `IAsyncLifetime` |
| Exceptions | `AssertionFailedException`, `SkipException` |

Rules:

- **Same outcome as xUnit 4.0.2.** For every overload this epic implements, the same inputs pass or fail as they do
  in xUnit: element-wise comparison of sequences, set and dictionary equality regardless of order, exact-type
  `Throws` against `ThrowsAny`, `Single` returning its element, ordinal string comparison where xUnit's is ordinal.
  Differential tests hold this (§4).
- **Which overloads.** The plan's first task takes a census: every `Xunit.Assert` and `Xunit.Record` overload the core
  suite binds, by semantic model, with its use count. The epic implements every overload in the census under the
  names above, each with the parameter list of the xUnit overload it replaces; the census table and each exclusion
  with its reason go into `src/Darkraise.Testing/README.md`. Only an overload the slice does not bind may be
  excluded. A slice call site the framework cannot support stops the epic for the owner's decision. The census uses
  the same Roslyn release as the binding test below.
- **Same binding.** A moved call must bind to the counterpart of the overload it bound under xUnit; a call that
  falls back to a generic overload could pass where xUnit fails (`Assert.NotEqual` over two lists with equal
  contents). A test in the xUnit core suite compiles the slice's sources twice with Roslyn, against xUnit and
  against `Darkraise.Testing`, and requires every `Assert` and `Record` call site to bind to an overload with the
  same parameter list in both. Both compilations use the language version `tests/Darkraise.Core.Tests` builds with,
  are named `darkraise-core-tests` so core's internals resolve, and must have no error diagnostic; the test fails if
  the Roslyn package's default language version is below the build's.
- **No reflection.** Comparison uses `EqualityComparer<T>.Default`, static overloads ranked with
  `[OverloadResolutionPriority]` for the collection shapes of the census, and non-generic `IEnumerable` enumeration as
  the fallback. Failure messages format values without reflection: strings quoted with the first differing index,
  numbers in the invariant culture, sequences up to their first difference, anything else through `ToString()`.
- **Culture.** The runner never sets the culture, as xUnit does not: a test sees the culture its process started
  with. `tests/Darkraise.Tests/TestCulture.cs` and tests like it keep working when they move.

### 3.4 The generator (layer 3)

An incremental generator that matches attributes by symbol (`Darkraise.Testing.FactAttribute` and types derived from
it, never by simple name), so it emits nothing for an xUnit project. For each test class it emits one file with a
`Register(List<TestCase>)` method, and one registry file, `DarkraiseTestRegistry.Build()`, that calls them with classes
in ordinal order of full name and methods in source order (a partial class's files in ordinal order of their path,
an inherited method before the class's own). It emits `Main`, calling
`TestHost.RunAsync(args, DarkraiseTestRegistry.Build())` and, when the code is 4, passing it to `Environment.Exit`,
so a foreground thread a test started cannot keep the process alive after a run that ended early. It emits no `Main`
when the compilation already has an entry point.

What a generated body does: create the class with `new` (static methods need no instance), passing an
`ITestOutputHelper` when the one allowed constructor parameter asks for it; call `IAsyncLifetime.InitializeAsync`;
call the method with typed arguments; then dispose (`DisposeAsync`, else `Dispose`) in a `finally`. A new instance
per case, as in xUnit. Methods return `void`, `Task` or `ValueTask`.

Mapping:

| Source | Test case |
|---|---|
| `[Fact]` | one case |
| `[Theory]` with `[InlineData]` | one case per row; arguments converted at compile time |
| `[Theory]` with `[MemberData]` | rows read when the registry is built, from a static member returning `TheoryData<…>` or `IEnumerable<object?[]>`; a member that throws becomes one failed case naming it |
| `[Trait]`, an `ITraitAttribute` on the method or class | traits; a custom attribute is created with `new` and asked at registry build |
| a `FactAttribute` or `TheoryAttribute` subclass | created with `new` at registry build; its `Skip`, `DisplayName` and `Timeout` are read then |
| `[Collection("X")]` | resource `X` |
| `[CollectionDefinition("X", DisableParallelization = true)]` | every case of collection `X` runs alone |
| no `[Collection]` | the class is its own group only (answers the advisor's class-serialisation finding) |
| a test method inherited from a base class | one case per concrete class that inherits it, under that class's name; an abstract class yields no case of its own |

**Nothing is dropped silently.** A method carrying a test attribute becomes a case or an error. Errors, each with a
`DRTEST` id listed in the README: a generic test method or an open generic class that is not abstract, a `params` parameter, `async void`, a private
method or class, a constructor parameter other than `ITestOutputHelper`, two test methods of one class with the same
name, a `[Theory]` with no data, an `[InlineData]` row whose count or types do not fit, a `[MemberData]` member that
is missing, not static or of an unsupported type, a `[CollectionDefinition]` property the generator does not know.

### 3.5 Records and reports

- **Before each test** the runner writes `start <id>` to the error writer and flushes it, so a crash names the test.
- **The journal** (`--journal FILE`): UTF-8 text, one tab-separated line per event, appended and flushed: a header
  with the ordered ids of the selected cases, `start` with the id, and `end` with the id, outcome, duration in ticks
  and the message escaped. It is complete after every test.
- **Console.** By default: each failure (`FAIL <display name> <seconds> s` and its message indented by two spaces),
  each skip (`skip <display name>: <reason>`), and `result: <p> passed, <f> failed[, <s> skipped][, <n> not run]`.
  `--verbose` adds `pass <display name> <seconds> s` for every pass. The `pass`, `FAIL` and `result:` lines are the
  ones `darkraise-aot` prints today.
- **TRX** (`--results FILE`): the subset `tools/ci-summary.py` reads, written with `XmlWriter` to a temporary file and
  renamed. `Skipped` and `NotRun` are `NotExecuted` with the reason as the message.
- **JUnit** (`--junit FILE`): one `testsuite` with a `testcase` per result, `failure` and `skipped` children.
- TRX and JUnit are written once, when the run ends, including a run that ended early.
- **After a crash** no report was written, so `--report-from JOURNAL` rebuilds them: a test with `start` and no `end`
  is `Failed` with `the process ended while this test was running`, a test never started is `NotRun`. It runs no
  test and exits 1 when the journal holds a failure, an unfinished test, or a selected case with no `end` line, else
  0. Any host of the framework can rebuild any journal of the runner, `darkraise-aot`'s included.
- **Journal details.** The header holds each selected case's id and display name, so a rebuilt report names tests as
  a finished run's does. A last line with no line end is ignored. The journal is created and its header written
  before the first `start`; if that fails no test runs and the code is 5 (`darkraise-aot`: 1, before any check, as
  today).

### 3.6 The command line

`TestHost.RunAsync(args, cases)` parses, runs and returns the exit code.
`TestHost.RunAsync(args, cases, output, error, timeProvider, cancellationToken)` does all the work, registers no
signal handler and never touches `Console`; the two-argument overload passes `Console.Out`, `Console.Error`,
`TimeProvider.System` and a token it cancels on SIGINT and SIGTERM. The in-process tests of §4 call the first.

| Option | Meaning |
|---|---|
| `--filter TEXT` | cases whose id contains the text (ordinal); repeatable, any match selects |
| `--trait NAME=VALUE`, `--not-trait NAME=VALUE` | include or exclude by trait; repeatable |
| `--list` | print the selected ids in registry order and run nothing |
| `--workers N`, `--timeout SECONDS` | the worker cap and the default per-test limit (`0` for none) |
| `--results FILE`, `--junit FILE`, `--journal FILE` | the reports and the journal |
| `--report-from JOURNAL` | §3.5 |
| `--minimum-expected-tests N` | fail the run when fewer cases were selected |
| `--verbose`, `--help` | |

| Exit code | When, first match wins |
|---|---|
| 2 | a usage error, an unknown option included: nothing runs and the usage text goes to the error writer |
| 4 | the run ended early (a test did not stop after its timeout, or the run was cancelled) |
| 1 | a test failed |
| 5 | a report or the journal could not be written |
| 3 | no case was selected, or fewer than `--minimum-expected-tests` |
| 0 | otherwise |

A case is selected when it matches at least one `--filter` (or none was given), carries at least one `--trait` (or
none was given) and carries no `--not-trait`. A filter that selects
nothing names itself in the message. Skipped tests do not fail a run.

### 3.7 The proof slice

**`tests/Darkraise.AotTests`.** `CheckHost.Run` keeps its signature and its command line (`--module`, `--expect`,
`--results`, `--minimum-expected-checks`), turns each selected `Check` into a test case (id and display name
`<Module> <Name>`, one worker, verbose, no default timeout), calls `TestRunner.RunAsync` and maps the summary to its
own exit codes: 2 for usage; 1 for a failure, a run that ended early, a check left not run, too few checks or a
file it could not write; else 0. `Modules/`, `Simd/`, `Check.cs`, `CheckRegistry.cs`, `Platform.cs` and the pinned
check count are not touched, so the in-flight epics that add checks do not conflict. `TrxReport.cs` is deleted, and
the app's only file access is the one it has today, in `CheckContext.CreateTempDirectory` and `CheckContext.Dispose`.
Its output lines stay as its README states. Because today's contract rewrites the TRX after each check, and the
runner writes it once at the end, the host sets the journal path to the results path plus `.journal` whenever
`--results` is given, and the README's sentence changes to say so. The host's case body catches what `RunOne`
catches today and throws `TestFailedException` with the text `RunOne` returns, so the lines under `FAIL` are the
ones the README shows (`CheckFailedException`: the message; any other exception: `<type name>: <message>`, no stack
trace). An internal overload of `CheckHost.Run` takes a `CancellationToken`; the six-parameter one passes
`default`. `darkraise-aot` registers no signal handler: a signal ends it with the platform's non-zero code and the
journal holds what finished.

Guards that change, each change listed in the plan with its reason (answers the advisor's host finding):
`aot-matrix.acceptance.cs`, `CheckHostTests.cs` and `CheckIsolationTests.cs` where they reach through the host's
internals; `AotProjectTests.cs`, which today requires the app's one `ProjectReference` to be `Darkraise.csproj` and
must allow `Darkraise.Testing.csproj` beside it; `tools/tests/test_workflows.py`, which pins the AOT steps' order,
conditions, commands and the `aot` job's timeout; `tools/tests/test_aot_matrix_acceptance.py`, in three places:
`test_a2_no_package_no_other_project_no_instruction_set` (the reference list becomes `Darkraise.csproj` and
`Darkraise.Testing.csproj`), `test_a14_a_failed_publish_skips_only_the_run_step` (the rebuild step either joins the
steps that read `steps.aot` or is conditioned on the run step's own id), and its two A2 sweeps, extended to
`src/Darkraise.Testing`. The fixture `tools/tests/fixtures/trx/aot.trx` is regenerated from the runner's TRX writer;
`CheckHostTests.cs`, `test_aot_matrix_acceptance.py` and `test_ci_summary.py` read it. The no-suppression sweep of
`AotProjectTests.cs` (no `IL2xxx` or `IL3xxx` code in `NoWarn`, no assembly-wide suppression) is extended to
`src/Darkraise.Testing` and `tests/Darkraise.Core.Tests`.

**`tests/Darkraise.Core.Tests`** (assembly `darkraise-core-tests`, root namespace `Darkraise.Tests`, `net10.0`,
`IsAotCompatible`, `PublishAot`, `TreatWarningsAsErrors`; `AnalysisLevel=latest-recommended`, `AllowUnsafeBlocks`
and `NoWarn` CA1707 and CA1861, as `tests/Darkraise.Tests` has, so the moved files meet the settings they were
written under; no `InvariantGlobalization`, so the tests keep the globalization mode they have in
`Darkraise.Tests`, under the JIT and natively). The folders
`tests/Darkraise.Tests/IO` and `tests/Darkraise.Tests/Text` move here with `git mv`, their namespaces unchanged, their
`using Xunit;` lines removed in favour of the project's `<Using Include="Darkraise.Testing" />`. `Darkraise.csproj`
grants it internals. No test is rewritten to fit the framework: a test that does not compile or pass unchanged is a
framework defect to fix (§3.3 says what happens when it cannot be). The move commit records two counts in the
register: the cases xUnit lists for the two namespaces, and for the whole core suite, at the commit before it.
The guard that the two old folders stay empty is a lasting test whose failure message names
`tests/Darkraise.Core.Tests`: a branch that adds a test under the old folders moves it when it merges `master`, and
a file that needs a feature §1 leaves out stops for the owner (decision 13).

**In the workflows.** In `portable-tests.yml` the Linux job builds it, runs it under the JIT with
`--minimum-expected-tests` set to the recorded count of the slice, publishes it with NativeAOT beside the AOT check
app, runs the native binary, and fails unless both runs have the same total and skipped counts
(`tools/ci-summary.py --same-counts`) and the two `--list` outputs are byte-identical. Every run passes `--journal`
beside `--results`. When a run of `darkraise-core-tests` or `darkraise-aot` fails and left no TRX, a following step
rebuilds it with `--report-from` (the JIT build of `darkraise-core-tests` on the pool job, the published binary on
the hosted legs), so the Summary step names what passed and which test was running. The macOS job runs the slice
under the JIT; the `aot=true` legs publish and run it natively on win-x64, linux-arm64 and osx-arm64.

**`tools/test.sh`** is a Windows tool (Git Bash and `ci.yml`'s Windows job); the Linux dev host cannot run it. Suite
`core` becomes two processes, as `editor` is many: the xUnit host, then
`tests/Darkraise.Core.Tests/bin/<config>/net10.0/darkraise-core-tests.exe`. For the second the script:

- builds `tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj` as well unless `--no-build`;
- passes each `|` alternative of the filter text as `--filter` (a leading `FullyQualifiedName~` removed) and each
  `--exclude-trait` as `--not-trait`;
- passes `--results <trx dir>/core-native.trx` and `--junit <junit dir>/core-native.xml` when those directories are
  given;
- reads the counts from the `result:` line and prints them in the totals line it prints for every process, and
  prints the `skip` lines;
- prints the `FAIL` lines with their message lines once, as it prints xUnit's `failed` lines;
- treats exit code 3 as "no test matched", as it treats xUnit's 8;
- adds `darkraise-core-tests` to the images its cleanup kills.

The suite ran a test when either process did, and prints `core: no match` only when neither matched. The change
lands with the move, so `tools/test.sh --project core` never loses the moved tests. A tool test pins it by the
script's text (A41); its behaviour is seen running only in `ci.yml`'s Windows job, the one place the script runs in
CI.

### 3.8 Measuring against xUnit

`tools/testing/compare.py` builds, in a temporary directory and under the dev host's memory cap, three hosts from the
same sources: the framework's under the JIT, the framework's published with NativeAOT, and an xUnit 4.0.2 host under
the JIT, made by copying the sources and swapping the global using (answers the advisor's comparison finding). Every
ratio's denominator is the xUnit JIT host's median for the same measurement; both JIT hosts run with their default
parallelism. It does this for the slice and for a synthetic suite it writes: 20,000
empty tests in 400 classes. It runs each host five times and prints the median wall time of the whole process for
three measurements: the synthetic suite in full, one test of the synthetic suite selected by a filter (the cost of
starting), and the slice in full. Only the first two are gated, because they measure the runner; the slice's time is
mostly its test bodies and is reported without a gate. The tool exits 1 when a ratio of §Acceptance is not met. It
is a dev-host tool, not a push step: wall-clock gates are not run on the pool.

### 3.9 Documentation and gates

- `src/Darkraise.Testing/README.md`: writing a test, the surface and census tables, the command line, exit codes,
  the journal format, the `DRTEST` diagnostics, how to move a file from xUnit. Its samples equal test bodies between
  `// README:<name>` and `// README:end`, checked by a test (gate 8).
- `CLAUDE.md`: the commands, the two projects, the new suite, the gotchas (one framework per project; culture).
- `tests/Darkraise.AotTests/README.md`: the results sentence of §3.7.
- Gate 2: the two lines in `tools/gates/src-projects.txt` (decision 3), the `Darkraise.Testing.Generators` line
  first: the gate compares after `LC_ALL=C sort`, and `.` sorts before `/`.
- The epic changes `tests/`, `tools/` and `.github/`, so gate 5 (the push run) applies and gate 4 is evaluated. Gate
  6 applies: `.github/workflows/` is a corpus path, so the epic ends with one `corpus=true` dispatch on the pushed
  branch, which runs on the pool. Gate 8 applies to the new public types.

## 4. Testing

The framework's own tests are written on xUnit, in `tests/Darkraise.Tests/Testing`, so a defect in the framework
cannot hide itself:

- **Runner:** scheduling limits (worker cap, group, resource, run-alone, registry order), observed with test bodies
  that record overlap; timeouts with a fake `TimeProvider` where no thread blocks; a body that blocks until the test
  releases it, to show `RunAsync` returns and the host process lives; outcomes; duplicate ids; a run with 8 workers
  whose every journal line and console block is parsed.
- **Binding:** the Roslyn test of §3.3 over the slice's sources.
- **Assertions:** differential tests. One table of inputs per overload of the census is given to `Xunit.Assert` and to
  `Darkraise.Testing.Assert` (through aliases), and the two must agree on pass or fail. Message tests for the
  framework's side.
- **Generator:** `CSharpGeneratorDriver` over source snippets: each row of §3.4's mapping, each `DRTEST` error, and a
  compilation that uses xUnit's attributes yielding no output. `Darkraise.Tests` takes the
  `Microsoft.CodeAnalysis.CSharp` release that carries the SDK's compiler (5.0.x for the .NET 10 SDK), not the
  generator project's 4.8.0, because the census and the binding test must resolve overloads exactly as the build
  does; these tests are portable, so they run on the pool.
- **Reports and command line:** TRX read back and fed to `tools/ci-summary.py`; JUnit parsed; every option; every
  exit code and their order; the journal and `--report-from`.
- **Containment, end to end:** a fixture app `tests/Darkraise.Testing.Fixture` (built with the generator; tests that
  pass, fail, skip, honour cancellation, block their thread, and call `Environment.FailFast`, selected by trait) is
  started as a child process, as `Darkraise.Tests.AskpassHost` is, and its exit code, `start` lines, journal and
  rebuilt report are checked. It runs under the JIT only; the native run of the same runner code is the slice's.
- **The slice** is its own test: 702 methods that passed under xUnit must pass unchanged, natively too.

## 5. Task order

1. The overload census, then `Assert`, `Record`, the authoring attributes and `TheoryData` as far as the slice's
   sources need to compile, the differential tests, and the binding test of §3.3 over the slice's sources where they
   are today (`tests/Darkraise.Tests/IO`, `tests/Darkraise.Tests/Text`). The riskiest assumption is tested first.
2. The runner: test case, scheduler, timeouts, outcomes, console lines.
3. The journal, TRX, JUnit, `--report-from`, the command line and exit codes.
4. The generator and its diagnostics.
5. The fixture app and the containment tests.
6. `tests/Darkraise.Core.Tests`: the move, repointing the binding test's path, `tools/test.sh`, the solution file.
7. The `Darkraise.AotTests` host.
8. The workflows, `tools/testing/compare.py`, the documentation, `src-projects.txt`.

## Acceptance

A1. [test, high] `src/Darkraise.Testing` targets `net10.0`, has no `PackageReference` and no `ProjectReference`, and sets `IsAotCompatible`, `TreatWarningsAsErrors` and `AnalysisLevel=latest-recommended`; `src/Darkraise.Testing.Generators` targets `netstandard2.0` and has no package reference the Win32UI generator lacks; both are in `Darkraise Framework.slnx` and `tools/gates/src-projects.txt`.
A2. [test, neg, high] No project under `src/` other than those two references `Darkraise.Testing`, and `Darkraise.Testing` references no assembly outside .NET.
A3. [test, high] With `--workers N`, never more than N test bodies are in progress; cases of one group never overlap and start in registry order; two cases naming the same resource never overlap; a run-alone case overlaps no other case.
A4. [test, high] A test whose body returns when its token is cancelled fails at its limit with `timed out after <n> s`, the remaining tests run, and the exit code is 1.
A5. [test, neg, high] In the fixture app, a test that blocks its thread past its limit and the grace period is recorded failed; no further test starts; every test that never started is `NotRun` with the reason naming the blocked test; the reports are written; the process exits with code 4 no later than 15 s after the limit (two grace periods of 5 s); the same holds when the blocked test started a foreground thread that never ends.
A6. [test, confirmed] A test that declares no timeout is failed after a default limit of 600 s, and `--timeout 0` removes the default.
A7. [test, high] `start <id>` is written and flushed to the error stream before a test's body runs, and the journal holds a complete line for a test as soon as it ends.
A8. [test, high] After the fixture app is ended by `Environment.FailFast` in the middle of a run, `--report-from` on its journal writes a TRX in which every test that had ended keeps its outcome, the test that was running is `Failed` with `the process ended while this test was running`, and every test never started is `NotExecuted`; it exits 1.
A9. [test, neg, high] An unknown option exits 2 and runs no test; a filter that selects no test exits 3 and names the filter; fewer selected tests than `--minimum-expected-tests` exits 3; when several conditions hold the exit code is the first match of §3.6's table.
A10. [test, high] `--list` prints the same ids in the same order on two runs, and the JIT build and the NativeAOT build of `darkraise-core-tests` print byte-identical lists on the pool.
A11. deferred — register row 9
A12. [test, high] The TRX of a run with passed, failed, skipped and not-run tests is read by `tools/ci-summary.py` with the same total, passed and failed counts and with skipped equal to the skipped plus the not-run results, and the JUnit file of the same run parses as XML with one `testcase` per result and matching `failure` and `skipped` children.
A13. [test, high] For every overload in the census table of `src/Darkraise.Testing/README.md`, a differential test gives the same inputs to xUnit's method and to the framework's and they agree on pass or fail, with at least one passing and one failing input each.
A14. [test, high] A failed `Assert.Equal` names the expected and the actual value, and for two strings or two sequences the index of the first difference.
A15. [test, high] `Skip = "…"`, `Assert.Skip`, `Assert.SkipWhen` and `Assert.SkipUnless` give a skipped result with the reason, and a run whose only non-passing results are skips exits 0.
A16. [test, high] The generator produces the test cases of §3.4's mapping table: one generator test per row, including a `FactAttribute` subclass whose `Skip` is computed at run time and a class-level `ITraitAttribute`.
A17. [test, neg, high] Each unsupported shape listed in §3.4 is a compile error with its `DRTEST` id, and in no generator test does a method that carries a test attribute produce neither a case nor an error.
A18. [test, neg, high] The generator emits nothing for a compilation whose tests use xUnit's attributes, and `tests/Darkraise.Tests` builds with xUnit's entry point alone.
A19. [test, high] A new instance of the test class is created for each case, and `IAsyncLifetime.InitializeAsync`, the method and the disposal run in that order, the disposal also after a failure.
A20. [test, high] `tests/Darkraise.Core.Tests` holds every file that was under `tests/Darkraise.Tests/IO` and `tests/Darkraise.Tests/Text`; none of its files names `Xunit`; `tests/Darkraise.Tests` no longer holds the two folders; the workflows' `--minimum-expected-tests` for the slice equals the slice count the register records.
A21. [demo, neg, high] At the move commit, the two listings recorded in the register show that `darkraise-core-tests --list` has as many cases as xUnit listed for the two namespaces at the commit before, and that the xUnit core suite's listed count plus the new host's equals the xUnit core suite's listed count before: no test is lost.
A22. [test, high] On the pool, a push builds `darkraise-core-tests`, runs it under the JIT, publishes it with NativeAOT with no trim or AOT warning and no suppression, runs the native binary, and the JIT and native runs report the same total and skipped counts with every test passed.
A23. [test, confirmed] On hosted runners: `ci.yml`'s `aot=true` legs publish and run `darkraise-core-tests` natively on win-x64, linux-arm64 and osx-arm64; the macOS job runs it under the JIT; and the Windows job's `tools/test.sh --project core` runs both core hosts and prints a totals line for each.
A24. [test, high] `git diff master -- tests/Darkraise.AotTests/Modules tests/Darkraise.AotTests/Simd tests/Darkraise.AotTests/Check.cs tests/Darkraise.AotTests/CheckRegistry.cs tests/Darkraise.AotTests/Platform.cs` is empty; `darkraise-aot` accepts the command line of its README and prints the same `pass`, `FAIL`, `start` and `result:` lines; `TrxReport.cs` is gone and no member of the app other than `CheckContext.CreateTempDirectory` and `CheckContext.Dispose` touches `System.IO.File` or `System.IO.Directory`; the workflows' `--minimum-expected-checks` value is unchanged.
A25. [test, confirmed] On the dev host `tools/testing/compare.py` exits 0: for the synthetic suite of 20,000 empty tests the framework's JIT host takes at most 0.25 times the xUnit host's median wall time, and for one test selected from that suite the framework's JIT host takes at most 0.5 times the xUnit JIT host's and the framework's native host at most 0.1 times the xUnit JIT host's; the slice's three times are printed without a gate; the tool's output is recorded in the register.
A26. [test, high] The synthetic suite of 20,000 tests builds under the dev host's 6 GB cap and publishes with NativeAOT under the same cap, and its `--list` prints 20,000 ids.
A27. [test, high] Each sample in `src/Darkraise.Testing/README.md` equals the test body between its `// README:<name>` and `// README:end` markers, and CS1591 is an error in `src/Darkraise.Testing` and in `src/Darkraise.Testing.Generators`.
A28. [demo, high] `CLAUDE.md` describes the two projects, the new suite and its commands.
A29. [test, neg, high] The runner never sets the current culture: a test sees the culture its process started with, and a culture a test sets does not reach the next test.
A30. [test, neg, high] `TestRunner.RunAsync` never ends the process and registers no signal handler: called in-process with a body that blocks past its limit and the grace period, it returns a summary with ended-early set, and the calling process keeps running.
A31. [test, neg, high] Through `CheckHost.Run`'s internal overload, a run whose token is cancelled by its second check returns 1, never 0, with the later checks not run; `darkraise-aot` registers no signal handler.
A32. [test, neg, high] Every `Assert` and `Record` call site in `tests/Darkraise.Core.Tests` binds, compiled against `Darkraise.Testing`, to an overload with the same parameter list as the overload it binds compiled against xUnit; no call site binds to a different one.
A33. [test, high] In a run with 8 workers, every journal line parses, and every `FAIL` line is followed by its own message lines with no other event's line between them.
A34. [test, high] In `portable-tests.yml`, a failed run of `darkraise-core-tests` or `darkraise-aot` that left no TRX is followed by a step that rebuilds the TRX from the journal, and the Summary step reads it; `tools/tests/test_workflows.py` pins those steps.
A35. [test, neg, high] Neither `src/Darkraise.Testing` nor `tests/Darkraise.Core.Tests` names an `IL2xxx` or `IL3xxx` code in `NoWarn` or `WarningsNotAsErrors`, or carries an assembly-wide `UnconditionalSuppressMessage`.
A36. [test, high] With `--results F`, `darkraise-aot` writes `F.journal` with a complete line after every check and writes `F` once when the run ends; from the journal of a run that ended in the middle of a check, `--report-from` of a framework host writes a TRX in which every finished check keeps its outcome. This replaces the "after every result" clause of aot-matrix A3; `a3_results_file_is_written_before_and_after_every_result` and `The_results_file_is_rewritten_after_every_check_and_a_later_failure_exits_1` are rewritten to it.
A37. [test, high] `--trait` and `--not-trait` select as §3.6 states, each repeatable, combined with `--filter`.
A38. [test, neg, high] Two cases with the same id fail the run before any test starts.
A39. [test, high] The fixture app, sent SIGTERM in the middle of a run, writes its reports with the unstarted tests `NotRun` (`the run was cancelled`) and exits 4.
A40. [test, high] A body that throws an exception other than `AssertionFailedException`, `SkipException` and `TestFailedException` fails with the type name and message, and the lines a test wrote through `ITestOutputHelper` are attached to its result in the TRX.
A41. [test, high] At the move commit `tools/test.sh` carries §3.7's change, and a tool test pins it by the script's text: the second executable's path, its build, `--filter`, `--not-trait`, `--results`, `--junit`, the exit code 3 branch and the image name; `tools/tests/test_workflows.py` pins the names, conditions and commands of every hosted step the epic writes.

## Riskiest assumption

That a reflection-free `Assert` can give the same pass or fail outcome as xUnit for the argument shapes the suites
pass, so that moving a test file is a `using` change. If it is wrong, approach A loses its reason: files need
rewriting, or tests pass that should fail.

Evidence so far: the slice binds 19 assertion methods (`rg -o "Assert\.\w+" tests/Darkraise.Tests/IO
tests/Darkraise.Tests/Text`, 2026-11-30: `Equal` 611, `Throws` 176, `Contains` 118, `Same` 111, the rest under 110)
and three typed `TheoryData` members; xUnit's own NativeAOT assertion package exists
(https://www.nuget.org/packages/xunit.v3.assert.aot), which shows the assertions can be written without reflection,
at the cost of `[OverloadResolutionPriority]` overloads. What is not known: how xUnit's `Assert.Equal` treats nested
collections, sets, dictionaries and `object`-typed sequences in each overload the suites bind, and whether its string
assertions are ordinal.

unverified — the plan's first task verifies it: the census names every bound overload of the core suite, and the
differential tests of A13 and the binding test of A32 must pass before any other layer is built.

## Alternatives considered

- **B, stay on xUnit with its `.aot` packages** (decision 7): nothing to write, but the third-party dependency and its
  limits stay (no generic theories, no `params`, serializable test cases, no complex-object printing), with no
  control over scheduling, containment or strictness. It is the baseline A25 measures against.
- **C, explicit registration only** (decision 7): the smallest own code, kept as layer 1; alone it would mean
  rewriting 20,700 attribute-declared tests and keeping lists by hand.
- **D, a new authoring API** (decision 7): 57,000 assertion calls and every consumer's tests rewritten for no stated
  requirement.
- **Built on Microsoft Testing Platform** (decision 4): less to write, but `Darkraise.Testing` would take a package
  dependency and the platform's command line and reports.
- **TRX rewritten after every test**, as `darkraise-aot` does today: quadratic in the number of tests at 20,000; the
  journal gives the same guarantee in constant work per test.
- **Keep running after a test that will not stop**: its group and resources would either stay held, stalling the run
  to the process limit, or be released while the test still runs, breaking the exclusion they exist for.

## Critic findings

One `dforge:judge-opus` round on 2026-11-30 (`.dforge/critic-2026-11-30-testing-framework-design-report.md`):
0 Blocker, 3 High, 8 Medium, 3 Nit.

- [High] The run-ended-early path (`Environment.Exit`, signals) sat in layer 1, which in-process hosts and tests
  call. Fixed: §3.2 "The runner never ends the process"; `TestHost` alone owns signals and exit codes; `CheckHost`
  maps an early end or a check not run to 1 (§3.7); A30 and A31.
- [High] Nothing checked that a moved call site binds to the counterpart of the xUnit overload it bound before.
  Fixed: §3.3 "Same binding", each overload keeps xUnit's parameter list, the Roslyn binding test of §4, A32.
- [High] The `tools/test.sh` change was unspecified and nothing this epic reaches runs it. Fixed: §3.7 specifies the
  change item by item and names the Windows job as its verification; A23 carries it with the hosted steps and asks
  the owner whether it may stay owed.
- [Medium] The list of guards that change was incomplete and the no-suppression sweep missed the new projects.
  Fixed: §3.7 "Guards that change", A35.
- [Medium] A24 was false as worded: `CheckContext` uses `System.IO.Directory`. Fixed: A24 and §3.7 keep that one
  exemption.
- [Medium] After a native crash in CI nothing turned the journal into a report. Fixed: the rebuild step of §3.7, A34.
- [Medium] Forcing the invariant culture went beyond the decisions. Fixed: the runner never sets the culture (§3.3,
  A29), and the slice keeps the globalization mode it has today.
- [Medium] "A census exclusion" gave a slice call site no defined outcome. Fixed: §3.3 allows an exclusion only for
  an overload the slice does not bind; an unsupportable slice call stops the epic for the owner.
- [Medium] Concurrent writes were unspecified. Fixed: §3.2 "One writer at a time", A33.
- [Medium] Decision 5's "contained" was narrowed without the owner saying so. Answered: the owner chose it with that
  meaning; decision 5 now quotes the option's text, and §1 keeps the supervisor out of scope.
- [Medium] A25 measured test bodies, not the runner. Fixed: §3.8 gates only the synthetic suite and the one-test
  start; the slice's times are reported.
- [Nit] The gate list named only gates 2 and 8. Fixed in §3.9, with the line order gate 2 needs.
- [Nit] A20 and A21 compared against a count with no stated source. Fixed: the move commit records both counts in
  the register, and `--minimum-expected-tests` takes the slice's.
- [Nit] Inherited test methods and abstract classes were not covered. Fixed: a row of §3.4's mapping table.

## Review rulings

One `dforge:judge-fable` round on 2026-11-30
(`.dforge/spec-review-2026-11-30-testing-framework-design-1-report.md`): 26 rulings, 2 undecided, 0 Blocker and
0 High open, so no second round ran. Every ruling is applied above.

- Decisions 1 to 9, Early CI, Finish, Worktree — the text stands; each is carried out and none is contradicted.
- Decision 3 — say that the generator project follows from decision 7 and has only private build-time packages.
- Decision 7 — the advisor had nine findings, eight answered in §3 and the slice finding by decision 8.
- Critic High 1 (process exit in layer 1) — closed as written; rulings on §3.6, §3.7 and §3.4 settle its edges.
- Critic High 2 (call-site binding) — the binding test and the census use the Roslyn release that carries the SDK's compiler, the build's language version and assembly name, with no error diagnostic.
- Critic High 3 (tools/test.sh) — closed; the script also builds the second project and prints its FAIL lines once.
- Riskiest assumption — the right one; the binding test moves into task 1 so the first task verifies both halves.
- §3.9 — gate 6 applies: the epic ends with one corpus=true dispatch on the pushed branch.
- §3.6 — TestHost gets a six-argument overload that registers no signal and never touches Console; tests call it.
- §3.7 and A31 — CheckHost.Run gets an internal overload with a token; darkraise-aot registers no signal handler.
- §3.4 and A5 — the generated Main passes exit code 4 to Environment.Exit, so a foreground thread cannot hold the process.
- §3.2 and §3.7 — layer 1 defines TestFailedException (message only), which keeps darkraise-aot's FAIL lines.
- §3.7 guards — tools/tests/test_aot_matrix_acceptance.py and the aot.trx fixture join the list of guards that change.
- A36 added — the journal after every check replaces the rewrite clause of aot-matrix A3; decision 8 says so.
- A23 split — the hosted runs keep the owner's question; the tools/test.sh change is required and pinned by A41.
- §3.8, A25, A26 — three hosts are built; every ratio's denominator is the xUnit JIT host; the synthetic suite publishes natively.
- A20, A21 — the count clauses hold at the move commit and move to A21 as a demo; A20 pins the workflows' minimum.
- A12 — tools/ci-summary.py folds not-run results into skipped; the statement says so.
- §3.5 — report-from exits 1 for a selected case with no end line; the journal header carries display names; a torn last line is ignored; a journal that cannot be opened runs no test.
- §3.2 — each case runs under its own execution context, so TestContext.Current and a culture a test sets stay per case.
- A37 to A40 added — trait selection, duplicate ids, cancellation by signal, thrown exceptions with attached output.
- §3.1 and A27 — CS1591 is an error in the generator project too; the generator class is its only public type.
- A24 — its git diff also names CheckRegistry.cs and Platform.cs.
- §3.4 — source order is defined for partial classes and inherited methods.
- §3.7 — the new test project takes the analysis level, unsafe blocks and NoWarn codes of Darkraise.Tests.
- A6 — stands as written; with no default, a hang in a test with no timeout is contained only by the CI step's timeout.

The two items it left to the owner are decisions 13 and 14.
