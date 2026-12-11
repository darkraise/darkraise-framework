# Testing Framework Platform Tooling Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: dforge:executing-plans. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A Microsoft Testing Platform 2.5.1 adapter (`src/Darkraise.Testing.Platform`) lets `dotnet test` and Test Explorer run `Darkraise.Testing` projects live, with sharding, platform TRX, JUnit, journal and JIT-only coverage, and `Darkraise.Core.Tests`, CI and `tools/test.sh` switch to it.

**Architecture:** `Darkraise.Testing` gains two additive seams (source identity on `TestCase`, a run observer) plus three result facts and a public shard function; it keeps zero dependencies. The adapter is a separate library whose `ITestFramework` maps cases to `TestNode`s, runs `TestRunner` with an observer that feeds an ordered publish queue, and reports session failures as exit 10. The generator writes a platform `Main` when the adapter is referenced; `Darkraise.Core.Tests` opts in through its project file; CI runs it under `dotnet test` (JIT) and as the NativeAOT binary.

**Tech Stack:** C# / .NET 10 (`net10.0`, NativeAOT), Microsoft.Testing.Platform 2.5.1 (+ `.MSBuild`, `Extensions.TrxReport`, `Extensions.TrxReport.Abstractions`), Microsoft.Testing.Extensions.CodeCoverage 18.12.0, Roslyn incremental generator (`netstandard2.0`, 4.8.0), xUnit v3 4.0.2 for the framework's own tests, Python 3 `unittest`, Bash, GitHub Actions on the ghr pool.

**Spec:** docs/dforge/specs/2026-12-01-testing-platform-tooling-design.md

**Execution:** inline — `claude --model opus --effort high` — the highest task total is 8 (Tasks 3 and 7: the observer under the runner's lock and the ordered publish queue, risk 3 for concurrency), which the floor table puts on Opus at high effort

**Parallelism:** sequential — inline execution

**Task check:** `python3 -m unittest discover -s tools/tests && systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- bash -c 'set -o pipefail; dotnet build tests/Darkraise.Tests/Darkraise.Tests.csproj -c Release -m:2 && timeout 1500 dotnet tests/Darkraise.Tests/bin/Release/net10.0/Darkraise.Tests.dll --no-ansi --filter "FullyQualifiedName~Darkraise.Tests.Testing.|FullyQualifiedName~Darkraise.Tests.Aot." && timeout 600 dotnet tests/Darkraise.Core.Tests/bin/Release/net10.0/darkraise-core-tests.dll'; rc=$?; dotnet build-server shutdown; exit $rc` — rule 3: the tool tests, a namespace filter on the xUnit suite's own dll and the framework's own host, on the dev host under the memory cap (no `suites.tsv` row and no `Tier: task` gate)

**Integration check:** `ALLOW_PUSH=1 git push origin HEAD:feat/testing-platform-tooling && tools/ci-wait.sh --event push`

**CI:** `.github/workflows/ci.yml .github/workflows/portable-tests.yml .github/workflows/publish.yml` — platforms: Windows Git Bash, macOS — local: `python3 -m unittest discover -s tools/tests -v`; `dotnet build tests/Darkraise.Tests/Darkraise.Tests.csproj -c Release -m:2` — uncovered: Windows Git Bash, macOS

**Worktree setup:** none — the plan runs in place in `/root/repositories/darkraise-framework-testing` on `feat/testing-platform-tooling`; the first Task check restores and builds, and `clang` and `zlib1g-dev` are already on the dev host

**Plan review:** 2026-12-01 — dforge:judge-opus — executability 11 / coherence 16 / coverage 15 / assumptions 12 (round 1)

## Global Constraints

- Workspace: `/root/repositories/darkraise-framework-testing`, branch `feat/testing-platform-tooling`, in place (spec `Worktree: in-place`). Never switch the primary checkout off `master`; never touch another `../darkraise-framework-*` worktree, nor the data or imaging programmes' plans, tests or registers.
- No suite moves off xUnit (spec decision 2). `darkraise-aot` keeps `TestRunner` without the generator and its project is not edited (A11).
- `src/Darkraise.Testing` keeps no `PackageReference` and no `ProjectReference` and uses no reflection. The seams are additive: every existing public member keeps its signature, and new record members are `init` properties, never positional parameters (spec §2 Seam 2).
- Package versions: Microsoft.Testing.Platform, `.MSBuild`, `Extensions.TrxReport` and `Extensions.TrxReport.Abstractions` at `$(TestingPlatformVersion)` = 2.5.1; Microsoft.Testing.Extensions.CodeCoverage at `$(TestingCodeCoverageVersion)` = 18.12.0; both properties live in the root `Directory.Build.props` and nowhere else.
- The adapter's per-test timeout option is `--test-timeout`; the platform reserves `--timeout` (spec §2 Adapter).
- No MSBuild switch (`-m:2`, `-p:`) follows `dotnet test`'s own options on a line that runs the platform app: the app exits 5 on one.
- Coverage is referenced only under `'$(RuntimeIdentifier)' == '' and '$(_IsPublishing)' != 'true'`; nothing NativeAOT-published references it.
- Every public type and member of `src/Darkraise.Testing` and `src/Darkraise.Testing.Platform` has an XML doc comment (CS1591 is an error); the adapter's public surface is exactly `DarkraisePlatform` (Contracts C5), everything else `internal`.
- No `IL2xxx`/`IL3xxx` code in a `NoWarn` or `WarningsNotAsErrors`, and no assembly-wide `UnconditionalSuppressMessage`, in `src/Darkraise.Testing`, `src/Darkraise.Testing.Platform` or `tests/Darkraise.Core.Tests`. The only suppression the adapter adds is the platform's experimental-API diagnostic for `AddTreeNodeFilterService` and `TreeNodeFilter`, in the adapter project only.
- The framework's own tests stay xUnit tests in `tests/Darkraise.Tests/Testing` (namespaces `Darkraise.Tests.Testing.<Folder>`); no file there writes `using Darkraise.Testing;` (root-namespace types through an alias or full name). The adapter's tests live in `tests/Darkraise.Tests/Testing/Platform`.
- Tests never assert a string Contracts does not give; a task that needs a new string states it in its own text.
- Builds, tests and publishes on the dev host run only under `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800%` with `-m:2` and an explicit `timeout`, followed by `dotnet build-server shutdown`; `set -o pipefail` before any pipe. Check `ps` for another `Darkraise.Tests` run first (two at once get one killed by earlyoom, exit 143). `/tmp` is a full 8 GB tmpfs: build scratch work under `$HOME/.cache/darkraise-platform-probe` and delete it, and every NativeAOT publish directory, as soon as it has been checked.
- `tools/test.sh` is a Windows tool and cannot run on the dev host; check it with `bash -n` and the tool tests.
- The branch is pushed once, by the Integration check after the last task (owner rule 2026-11-29, spec `Early CI: none`); `master` and tags are never pushed; a push needs `ALLOW_PUSH=1`. The finish keeps the branch: local commits, no merge, no pull request (spec `Finish: keep`).
- File-scoped namespaces, one type per file. `csharpier format <files>` (printWidth 130) on every C# file touched, never `dotnet csharpier`. `rg --files`, not `fd`.
- Comments only where the reason is not obvious; never one naming this plan, a task or an acceptance statement.
- Commits: `<type>(<scope>): <subject>`, subject at most 50 characters, imperative, no attribution line. `docs/dforge` is git-ignored: `git add -f` with an explicit pathspec.
- `<plugin-root>` is the dforge plugin directory printed at session start as `Plugin root:`; `<register>` is `docs/dforge/registers/2026-12-01-testing-platform-tooling.md`.
- Windows Git Bash: a native program given a path built from `$PWD`, `$(pwd)` or `$TMPDIR` gets a POSIX form it cannot open; convert with `cygpath -m` first.
- Windows Git Bash: the same directory is `/c/Users/x` in the shell and `C:/Users/x` from a native tool; normalise both sides with `cygpath -m`, or compare with `-ef`.
- Windows Git Bash: files a Windows tool wrote, and native program output, end lines with `\r`; pipe through `tr -d '\r'` before comparing or parsing.
- Windows Git Bash: `awk -v name=value` processes backslash escapes in the value; pass it in the environment and read `ENVIRON["NAME"]`.
- Windows Git Bash: Node's `import()` of an absolute `D:/x/y.mjs` fails; import with `import(pathToFileURL(path).href)`.
- macOS: BSD `sed -i` requires a suffix argument; write a temporary file and `mv` it over the original.
- macOS: BSD `date` has no `date -d`; use `date -r <epoch>` or compute the value in awk.
- macOS: BSD `readlink` lacks `readlink -f` before 12.3; resolve with `cd "$(dirname "$p")" && pwd -P`.

## Contracts

**C0. Commands.** `XUNIT(<filter>)` is `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- bash -c 'set -o pipefail; dotnet build tests/Darkraise.Tests/Darkraise.Tests.csproj -c Release -m:2 && timeout 900 dotnet tests/Darkraise.Tests/bin/Release/net10.0/Darkraise.Tests.dll --no-ansi --filter "<filter>"'; rc=$?; dotnet build-server shutdown; exit $rc`, `<filter>` being `FullyQualifiedName~<text>` terms joined by `|`. `TOOLS(<file>)` is `timeout 600 python3 -m unittest discover -s tools/tests -p '<file>' -v`.

**C1. Source identity** (`src/Darkraise.Testing/Running/TestSource.cs`, public):
`public sealed record TestSource(string Namespace, string TypeName, string MethodName, IReadOnlyList<string> ParameterTypes, string ReturnType, string FilePath, int Line);`
`Namespace` is `""` for the global namespace; `TypeName` is the metadata name below the namespace, nested types joined with `+` (`Outer+Inner`); `ParameterTypes` and `ReturnType` are full names in `System.Type.ToString()` form (`System.String`, `System.Int32[]`, `System.Void`, `System.Threading.Tasks.Task`, `System.Collections.Generic.List`1[System.Int32]`, nested `Ns.Outer+Inner`); `ParameterTypes` is compared as a sequence (the record's own equality compares the list by reference, so tests compare members); `Line` is the 1-based line of the method's name token. For an inherited test, `TypeName` is the concrete class and `FilePath`/`Line` the method's declaration. `TestCase` gains `public TestSource? Source { get; init; }`; every generated case (facts, theory rows, failure cases) carries it; a theory row shares its method's.

**C2. Observer** (public, `Darkraise.Testing.Running`): `public interface ITestRunObserver { void OnStarted(TestCase testCase); void OnEnded(TestResult result); }`; `TestRunOptions` gains `public ITestRunObserver? Observer { get; init; }`. `OnStarted` is called right after `RunWriter.Start`, `OnEnded` right after `RunWriter.End`, inside the same lock, for every case that reaches those calls (a skipped case gets `OnEnded` only; a case the journal-open failure leaves `NotRun` gets neither). An observer exception goes through `TestRunner.Fail`, as a writer exception does.

**C3. Run facts** (public init properties): `TestResult.TimedOut` (`bool`), true exactly when the result's message is the runner's timeout message (`Outcome` and `Conclude` sites); `TestRunSummary.EndReason` (`string?`), the runner's `endReason` when the run ended early, else null; `TestRunSummary.WriteFailure` (`string?`), the first text `cannot write <path>: <message>` that `RunWriter.ReportWriteFailure` reported (no program-name prefix), else null.

**C4. Shards** (`src/Darkraise.Testing/Running/TestShard.cs`, public static class `TestShard`): `public static int Of(TestCase testCase, int count)` returns 1..count: key = `Resources[0]` when `Resources.Count > 0`, else `Group` when not null, else `Id`; hash = 32-bit FNV-1a (offset 2166136261, prime 16777619, unchecked `uint`) over the key's UTF-8; result `(int)(hash % (uint)count) + 1`. `public static bool TryParse(string text, out int index, out int count)` accepts `I/N` with `1 <= I <= N <= 64` (invariant digits only). Framework command line: `--shard I/N`; a bad value is the parse problem `--shard needs I/N with 1 <= I <= N <= 64, not <text>` (exit 2, as every framework parse error). `TestHost` applies the shard after `--filter`/`--trait`/`--not-trait`.

**C5. Adapter public surface** (`src/Darkraise.Testing.Platform/DarkraisePlatform.cs`, namespace `Darkraise.Testing.Platform`):
`public static Task<int> RunAsync(string[] args, IReadOnlyList<TestCase> cases, Action<ITestApplicationBuilder, string[]>? addExtensions = null)`.
Project: `src/Darkraise.Testing.Platform/Darkraise.Testing.Platform.csproj`, `net10.0`, `IsAotCompatible`, `IsPackable=false`, `IsTestingPlatformApplication=false`, `TreatWarningsAsErrors`, `AnalysisLevel=latest-recommended`, `GenerateDocumentationFile`, `InternalsVisibleTo Darkraise.Tests`; references `../Darkraise.Testing`, `Microsoft.Testing.Platform` and `Microsoft.Testing.Extensions.TrxReport.Abstractions`.

**C6. Node mapping** (internal `NodeMapping`, adapter): `TestNode Discovered(TestCase testCase, string assemblyName)`; `TestNode Final(TestResult result, bool trx)`; `string TreePath(TestCase testCase, string assemblyName)`. `Uid` = `Id`; `DisplayName` = `DisplayName ?? Id`; with `Source`: `TestMethodIdentifierProperty(assemblyFullName: assemblyName, Namespace, TypeName, MethodName, arity 0, ParameterTypes, ReturnType)` and `TestFileLocationProperty(FilePath, line span Line..Line)`; each trait one `TestMetadataProperty(name, value)`. States: `Passed`→`PassedTestNodeStateProperty`; `Failed` with `TimedOut`→`TimeoutTestNodeStateProperty(message)`; `Failed`→`FailedTestNodeStateProperty(message)`; `Skipped`→`SkippedTestNodeStateProperty(message)`; `NotRun`→`SkippedTestNodeStateProperty(message)`. Every final node carries `TimingProperty` (duration) and, when `Output` is not empty, `StandardOutputProperty(Output)`; with `trx` true also `TrxFullyQualifiedTypeNameProperty` (`Namespace.TypeName`, or `Group ?? Id` without `Source`), `TrxExceptionProperty(message, null)` on failed and timed-out results, `TrxMessagesProperty` with the output. Tree path: `/<assemblyName>/<Namespace>/<TypeName>/<MethodName>` with `Source`, `/<assemblyName>/<Id>` without; each path segment escaped by the rule C11 (i) records; when 2.5.1 has no public escaping API the rule is `Uri.EscapeDataString` per segment, so an id `A.B/c[0]` without `Source` is `/asm/A.B%2Fc%5B0%5D`.

**C7. Ordered publication** (internal `NodePublisher`, adapter): `NodePublisher(Func<TestNode, Task> publish)`; `void Enqueue(TestNode node)` never blocks and never throws; `Task CompleteAsync()` returns after every node enqueued before the call has been published, in enqueue order; the first exception `publish` throws stops publication and is rethrown by `CompleteAsync`; nodes enqueued after a failure are dropped.

**C8. Adapter options and messages.** Options: `--filter TEXT` (repeatable, `Id` contains), `--trait NAME=VALUE`, `--not-trait NAME=VALUE`, `--workers N` (1 or more), `--test-timeout SECONDS` (0..4294967), `--shard I/N` (C4), `--journal FILE`, `--junit FILE`. Session-failure messages (`CloseTestSessionResult.ErrorMessage`): `cannot open the journal <path>: <message>`; `the run ended early: <EndReason>`; `<WriteFailure>`; `the runner failed: <exception message>`; `cannot publish a result: <exception message>`; `unsupported test filter <filter type full name>`. Default journal (a run request with no `--journal`): `<results directory>/darkraise-<yyMMddHHmmssfff>-<pid>.journal`; a discovery request writes none. Runner writers: output `TextWriter.Null`; error lines go to the platform logger (`ILoggerFactory` category `Darkraise.Testing`) at Information.

**C9. Exit codes.** Under the platform: 0 passed, 2 a test failed, 3 session aborted (cancelled), 5 bad arguments, 8 zero tests ran, 9 below `--minimum-expected-tests`, 10 session failure (C8), each subject to the probe note's answer (a) (C11). `--report-from JOURNAL [--results FILE] [--junit FILE]`, handled before the platform starts through `TestHost.RunAsync(args, [], Console.Out, Console.Error, TimeProvider.System, default)`, keeps the framework's codes 0/1/2/5. `DarkraisePlatform.RunAsync` calls `Environment.Exit(code)` after the platform returns whenever the run ended early (any reason) or the runner threw.

**C10. Platform fixture.** `tests/Darkraise.Testing.Platform.Fixture/Darkraise.Testing.Platform.Fixture.csproj`: Exe, `net10.0`, `AssemblyName darkraise-testing-platform-fixture`, `RootNamespace Darkraise.Testing.PlatformFixture`, `IsPackable=false`, `TreatWarningsAsErrors`, `Using Darkraise.Testing`, `<Compile Include="../Darkraise.Testing.Fixture/*.cs" />`, references the adapter, the framework and the generator (as analyzer), `Microsoft.Testing.Platform.MSBuild` and `Microsoft.Testing.Extensions.TrxReport` with `PrivateAssets="all"`, `IsTestingPlatformApplication=false` and `IsTestProject=false` (so a solution-wide `dotnet test` and Test Explorer never run its failing, blocking and fail-fast tests), `GenerateTestingPlatformEntryPoint=false`, `GenerateSelfRegisteredExtensions=true` (set explicitly: it defaults from `IsTestingPlatformApplication`). `tests/Darkraise.Tests/Darkraise.Tests.csproj` references it with `ReferenceOutputAssembly="false"` (built, never referenced, as Core.Tests is) and references the adapter. `tests/Darkraise.Tests/Testing/Platform/PlatformFixture.cs`: `internal static class PlatformFixture { public static string Executable { get; } public static FixtureResult Run(string[] args, TimeSpan timeout); public static FixtureResult Run(string[] args, TimeSpan timeout, Action<Process>? started); }`; `Executable` is `tests/Darkraise.Testing.Platform.Fixture/bin/<configuration>/net10.0/darkraise-testing-platform-fixture[.exe]`, `<configuration>` taken from the tests' own bin path as `testing-framework.acceptance.cs`'s A10 does; `started` runs on the caller's thread right after the process starts. Kinds are selected with `--trait Kind=<kind>` (`pass`, `fail`, `skip`, `cancel`, `block`, `block-foreground`, `failfast`, `slow`, `readme`, `after`).

**C15. Run session** (internal `RunSession`, adapter): `RunSession(Func<IReadOnlyList<TestCase>, TestRunOptions, TextWriter, TextWriter, TimeProvider, CancellationToken, Task<TestRunSummary>> run)`, default `TestRunner.RunAsync`; `Task<SessionOutcome> RunAsync(IReadOnlyList<TestCase> selected, TestRunOptions options, NodePublisher publisher, TextWriter error, CancellationToken cancellationToken)`; `internal sealed record SessionOutcome(bool IsSuccess, string? ErrorMessage, bool ForceExit)`. It owns the observer, the error states after a runner exception, the C8 messages and the decision C9's forced exit reads; `DarkraiseTestFramework.ExecuteRequestAsync` only builds options, calls it and closes the session from its outcome. Tests drive `RunSession` with a fake `run` and a `NodePublisher` over a recording delegate, never platform context types.

**C11. Probe note.** `docs/dforge/notes/2026-12-01-platform-probe.md`, one line per question, each `- (<key>) <answer> — <evidence>`: `(a)` exit code for a failed session with one failed node and with no node (`10`, or the code seen); `(b)` TRX outcome of a `Timeout` node and of a `Skipped` node; `(c)` whether a killed `--report-trx` run leaves a file at the TRX path (`no file` or the file's name); `(d)` the coverage option names `--help` lists for output format and output file; `(e)` whether NativeAOT publish succeeds with the §2 Wiring coverage condition and a `-r linux-x64` publish; `(f)` the `--list-tests json` field names for the id, location and type; `(g)` the platform `ILoggerFactory`/logger API used for C8's writer; `(h)` the exit code of a run whose request token is cancelled by SIGINT (`kill -INT <pid>`) while a test is in progress; `(i)` whether 2.5.1 exposes a public tree-node path escaping API (its name) or not (`none`, so C6's `Uri.EscapeDataString` rule applies). Later tasks read these answers; where (a) is not `10`, A15/A16 assert a non-zero exit plus the C8 message instead of 10, and `tools/test.sh`'s no-match rule also requires the output to hold none of the C8 messages.

**C12. Core.Tests wiring** (`tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj`): adds `IsTestingPlatformApplication=true`, `GenerateTestingPlatformEntryPoint=false`, `GenerateSelfRegisteredExtensions=true`; `ProjectReference` to the adapter; `PackageReference`s `Microsoft.Testing.Platform.MSBuild` and `Microsoft.Testing.Extensions.TrxReport` (`PrivateAssets="all"`), and `Microsoft.Testing.Extensions.CodeCoverage` (`PrivateAssets="all"`) under the coverage condition. Opting in = this whole set (spec decision 4 as ruled).

**C13. Generated platform Main.** When the compilation references the assembly `Darkraise.Testing.Platform`: `internal static class DarkraiseTestProgram { private static global::System.Threading.Tasks.Task<int> Main(string[] args) => global::Darkraise.Testing.Platform.DarkraisePlatform.RunAsync(args, global::DarkraiseTestRegistry.Build(), <extensions>); }`, `<extensions>` = `global::<ns>.SelfRegisteredExtensions.AddSelfRegisteredExtensions` found by symbol (any namespace), or `null`. `DRTEST014`, Error, category `Darkraise.Testing`, title `Platform entry point present`, message `Set GenerateTestingPlatformEntryPoint to false: the platform's own entry point leaves no Main for the test registry`, reported when the adapter is referenced and the compilation has a type named `MicrosoftTestingPlatformEntryPoint`.

**C14. CI command lines.** JIT: `dotnet test --project tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj -c Release --no-build --minimum-expected-tests 959 --results-directory "$GITHUB_WORKSPACE/test-results/core-tests" --report-trx --report-trx-filename core-tests.trx --journal "$RUNNER_TEMP/core-tests.journal"`. Native: `"$RUNNER_TEMP/core-tests-aot/darkraise-core-tests" --minimum-expected-tests 959 --results-directory "$GITHUB_WORKSPACE/test-results/core-tests-aot" --report-trx --report-trx-filename core-tests-aot.trx --journal "$RUNNER_TEMP/core-tests-aot.journal"` (the `aot=true` legs: their exe, `.../core-tests-aot/${{ matrix.rid }}` and `core-tests-aot-${{ matrix.rid }}.journal`). Lists: `dotnet tests/Darkraise.Core.Tests/bin/Release/net10.0/darkraise-core-tests.dll --list-tests json > "$RUNNER_TEMP/core-tests.list.json"` and the native binary's `> "$RUNNER_TEMP/core-tests-aot.list.json"`; "Framework runs agree" keeps `--same-counts` and replaces `cmp` with `python3 tools/ci-list-uids.py "$RUNNER_TEMP/core-tests.list.json" "$RUNNER_TEMP/core-tests-aot.list.json"` (exit 1 and the first differing index when the `uid` arrays differ). New step `Framework coverage` (Linux job, after "Framework runs agree"): the JIT line with `--results-directory "$GITHUB_WORKSPACE/test-results/core-tests-coverage" --coverage --coverage-output-format cobertura --coverage-output core-tests.cobertura.xml` (option names per C11 (d)) and no TRX, then `grep -q 'src/Darkraise/' "$GITHUB_WORKSPACE/test-results/core-tests-coverage/core-tests.cobertura.xml"`. Rebuild steps unchanged.

## Assumptions (evidence)

- MTP 2.5.1 reserves `--timeout`, `--filter-uid`, `--treenode-filter`, `--list-tests`, `--minimum-expected-tests`, `--results-directory`, `--maximum-failed-tests` — `strings` of `~/.nuget/packages/microsoft.testing.platform/2.5.1/lib/netstandard2.0/Microsoft.Testing.Platform.dll`, 2026-12-01.
- Exit code 10 is "the test adapter reported a test-session failure" — `ExitCode` doc in `Microsoft.Testing.Platform.xml`, 2026-12-01; precedence against 2 and 8 is unverified — Task 1 verifies it (C11 (a)).
- The platform TRX's handling of `Timeout` and `Skipped` nodes, the crash sidecar, the coverage option names and a NativeAOT publish under the coverage condition are unverified — Task 1 verifies them (C11 (b)-(e)).
- MSBuild's `GenerateTestingPlatformEntryPoint` and `GenerateSelfRegisteredExtensions` default from `IsTestingPlatformApplication` in the consuming project — `microsoft.testing.platform.msbuild/2.5.1/buildMultiTargeting/Microsoft.Testing.Platform.MSBuild.targets:169-170, :304` (Fable ruling 3); the wiring through a `ProjectReference` is unverified — Task 8 (fixture) and Task 11 (Core.Tests) exercise it end to end.
- The generator already reads each test method's `IMethodSymbol` and its source location — `src/Darkraise.Testing.Generators/Model/ModelBuilder.cs:118-130, :539-543`.
- The runner's two timeout sites and early-end reason are `TestRunner.Outcome` (`TestRunner.cs:227-228`), `TestRunner.Conclude` (`:328-334`) and the `endReason` field (`:62`); write failures are reported only through `RunWriter.ReportWriteFailure` (`RunWriter.cs:102-107`).
- `tests/Darkraise.Tests` copies a referenced fixture's apphost beside itself and starts it as a child — `tests/Darkraise.Tests/Testing/Containment/FixtureProcess.cs:14-23`.
- `Darkraise.Core.Tests` has no failing, skipped or timed-out tests, so the failure-path acceptance rows run on the platform fixture (Fable ruling 29).
- The A13 demo needs a desktop VS Code session, which the dev host does not run: Task 14 writes its steps; register row 1 ends at `verify` until the owner runs it (owner answer 2026-12-01: Linux VS Code only).
- `tools/tests/test_aot_matrix_acceptance.py::test_a14_a_failed_publish_skips_only_the_run_step` reads only the rebuild step's `if:` condition (`steps.core-tests.outcome == 'success'`), which Task 12 does not change, so the file is not edited — round 1 review evidence `test_aot_matrix_acceptance.py:270-281`.
- The fixture's `--report-trx` with `IsTestingPlatformApplication=false` relies on `GenerateSelfRegisteredExtensions=true` set explicitly (C10); Task 8's TRX tests exercise it.
- Two Python guards (`test_testing_framework_acceptance.py::test_a2_no_other_src_project_references_the_framework`, `test_testing_framework_qa_acceptance.py::test_a2_no_other_src_project_references_the_framework`) reject any other `src` project naming the framework; Task 6 admits the adapter by name.

- Plan review round 1 scored executability 11 and assumptions 12 (borderline): every Important finding is fixed in place (RunSession seam C15, fixture discovery opt-out, probe questions (h) and (i), exact test inputs); the remaining platform unknowns are Task 1's probe by design, so no further round runs.

## Task index

1. Probe the platform behaviours
2. Source identity on generated cases
3. Run observer
4. Timeout, end reason and write failure facts
5. Shards in the framework host
6. Adapter project and node mapping
7. Ordered publication queue
8. Platform framework and fixture host
9. Session failures, cancellation and report-from
10. Generated platform Main and DRTEST014
11. Core.Tests adopts the adapter
12. CI runs the framework host on the platform
13. tools/test.sh runs the framework host through run_process
14. Documentation

---

### Task 1: Probe the platform behaviours

**Files:**
- Create: `docs/dforge/notes/2026-12-01-platform-probe.md`
- Scratch (deleted at the end, never committed): `$HOME/.cache/darkraise-platform-probe/`

**Interfaces:**
- Consumes: none
- Produces: C11 (the probe note)

**Items:** 3, 4

**Depends on:** none

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 0 = 5

- [ ] **Step 1: No new test, because the task is a throwaway probe whose only output is the note later tasks read; the code it builds is deleted**

- [ ] **Step 2: Build the probe app**

In `$HOME/.cache/darkraise-platform-probe`, create a console app (`net10.0`, `PublishAot`, `TreatWarningsAsErrors`) referencing `Microsoft.Testing.Platform`, `.MSBuild`, `Extensions.TrxReport` 2.5.1 and `Extensions.CodeCoverage` 18.12.0 under the C12 coverage condition, with `GenerateTestingPlatformEntryPoint=false` and a hand-written `Main` registering a minimal `ITestFramework` (declaring `ITrxReportCapability`) whose behaviour an environment variable `PROBE` selects: `fail` publishes one `FailedTestNodeStateProperty` node and closes the session unsuccessfully; `none` publishes no node and closes unsuccessfully; `states` publishes one `TimeoutTestNodeStateProperty` and one `SkippedTestNodeStateProperty` node and succeeds; `hang` publishes `InProgress` and blocks for ever. Build it with the C0 memory-cap prefix.

- [ ] **Step 3: Answer each C11 question**

(a) run `PROBE=fail` and `PROBE=none`, record each exit code; (b) run `PROBE=states --report-trx`, record each `UnitTestResult@outcome`; (c) start `PROBE=hang --report-trx --results-directory <dir>`, kill it with SIGKILL after 3 s, list `<dir>`; (d) record the coverage option names from `--help`; (e) `dotnet publish -c Release -r linux-x64` and a `dotnet publish -c Release` without `-r` (with `-p:RuntimeIdentifier` unset), record success and whether `Microsoft.CodeCoverage` appears in `obj/project.assets.json` for the RID target; (f) `--list-tests json` with one node carrying `TestFileLocationProperty` and `TestMethodIdentifierProperty`, record the field names; (g) the logger API (`ILoggerFactory.CreateLogger`, the level method) from the package XML; (h) start `PROBE=hang`, wait for the `InProgress` publish, send `kill -INT <pid>` and record the exit code, with the framework completing its request when the token cancels; (i) search the package XML and `TreeNodeFilter`'s public members for an escaping method. Write the note per C11.

- [ ] **Step 4: Verify the note and clean up**

Run: `rg -c '^- \([a-i]\) ' docs/dforge/notes/2026-12-01-platform-probe.md`
Expected: `9`. Then `rm -rf "$HOME/.cache/darkraise-platform-probe"` and `dotnet build-server shutdown`.

- [ ] **Step 5: Commit**

```bash
git add -f docs/dforge/notes/2026-12-01-platform-probe.md
git commit -m "docs(notes): probe the testing platform" -- docs/dforge/notes/2026-12-01-platform-probe.md
```

### Task 2: Source identity on generated cases

**Files:**
- Create: `src/Darkraise.Testing/Running/TestSource.cs`
- Modify: `src/Darkraise.Testing/Running/TestCase.cs` (add `Source`), `src/Darkraise.Testing.Generators/Model/TestMethodModel.cs`, `src/Darkraise.Testing.Generators/Model/ModelBuilder.cs` (the `methods.Add(new TestMethodModel(` site), `src/Darkraise.Testing.Generators/Emit/ClassEmitter.cs` (`AppendHelpers`' `Case(...)` helper and its callers)
- Test: `tests/Darkraise.Tests/Testing/Generators/RegistryTests.cs`

**Interfaces:**
- Consumes: none
- Produces: C1

**Items:** 1

**Depends on:** none

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing tests**

- `RegistryTests.cs::A_case_carries_its_source` (unit): given a generated fact `Ns.Outer.Inner.Method(string a, int[] b)` returning `Task`, declared on line 7 of file `T.cs`, and a third parameter `List<int> c`, asserts member by member: `Namespace "Ns"`, `TypeName "Outer+Inner"`, `MethodName "Method"`, `ParameterTypes` equal as a sequence to `["System.String", "System.Int32[]", "System.Collections.Generic.List`1[System.Int32]"]`, `ReturnType "System.Threading.Tasks.Task"`, `FilePath "T.cs"`, `Line 7`; fails today because `TestCase` has no `Source`.
- `RegistryTests.cs::A_theory_row_shares_its_method_source` (unit): given a theory with two `InlineData` rows, asserts both rows' `Source` members are equal (`ParameterTypes` as sequences) and their `Id`s are `<id>[0]` and `<id>[1]` as today; fails today for the same reason.
- `RegistryTests.cs::An_inherited_test_names_the_concrete_class` (unit): given `Base.Check()` declared in `B.cs` line 4 and `Derived : Base` in the global namespace, asserts the case for `Derived` has `Namespace ""`, `TypeName "Derived"`, `FilePath "B.cs"`, `Line 4`; fails today for the same reason.

- [ ] **Step 2: Run tests to verify they fail**

Run: `XUNIT(FullyQualifiedName~Darkraise.Tests.Testing.Generators.RegistryTests)`
Expected: build FAIL (no `Source` member).

- [ ] **Step 3: Implement**

1. `TestSource` and `TestCase.Source` per C1, with doc comments.
2. `TestMethodModel` gains equatable fields for namespace, metadata type name, return type, parameter type metadata names, path and 1-based line, filled in `ModelBuilder` from the `IMethodSymbol` and the concrete class symbol (`ContainingNamespace.IsGlobalNamespace` gives `""`; nested names joined with `+`; `GetLineSpan().StartLinePosition.Line + 1` of the method's identifier location; type names in C1's `System.Type.ToString()` form, built from the symbol: namespace-qualified metadata name, `+` for nesting, `` `n[args] `` for generics, `[]` for arrays, never C# keywords).
3. `ClassEmitter`'s `Case` helper gains a `TestSource? source` parameter written into the initializer; every call (facts, rows, failure cases) passes `new global::Darkraise.Testing.Running.TestSource(...)` literal values. `Id`, `Group` and `DisplayName` are unchanged.

- [ ] **Step 4: Run tests to verify they pass**

Run: `XUNIT(FullyQualifiedName~Darkraise.Tests.Testing.)`
Expected: PASS, every existing generator test included.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise.Testing/Running/TestSource.cs src/Darkraise.Testing/Running/TestCase.cs src/Darkraise.Testing.Generators tests/Darkraise.Tests/Testing/Generators/RegistryTests.cs
git commit -m "feat(testing): carry source identity on cases"
```

### Task 3: Run observer

**Files:**
- Create: `src/Darkraise.Testing/Running/ITestRunObserver.cs`
- Modify: `src/Darkraise.Testing/Running/TestRunOptions.cs`, `src/Darkraise.Testing/Running/TestRunner.cs` (`Execute`, `Record`, `Conclude`)
- Test: `tests/Darkraise.Tests/Testing/Running/ObserverTests.cs`

**Interfaces:**
- Consumes: none
- Produces: C2

**Items:** 1, 3

**Depends on:** none

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 3 = 8
**Lenses:** silent-failures, test-quality

- [ ] **Step 1: Write the failing tests**

- `ObserverTests.cs::The_observer_sees_the_journal_events_in_order` (integration): given 20 cases on 4 workers (pass, fail, skip, a 50 ms timeout) and a journal, asserts the observer's call sequence (`start <id>` / `end <id> <outcome>`) equals the journal's `start`/`end` lines in order; fails today because `TestRunOptions` has no `Observer`.
- `ObserverTests.cs::A_skipped_case_is_ended_but_not_started` (unit): asserts one `OnEnded(Skipped)` and no `OnStarted` for a skipped case; fails today for the same reason.
- `ObserverTests.cs::An_observer_that_throws_fails_the_run_like_a_writer` (unit): an observer throwing `InvalidOperationException("boom")` in `OnEnded` makes `TestRunner.RunAsync` throw that exception, as `OutcomeTests`' throwing-writer case does today; fails today for the same reason.
- `ObserverTests.cs::An_unopenable_journal_observes_nothing` (unit): a journal path under a missing read-only directory gives `WriteFailed` true and zero observer calls; fails today for the same reason.

- [ ] **Step 2: Run tests to verify they fail**

Run: `XUNIT(FullyQualifiedName~Darkraise.Tests.Testing.Running.ObserverTests)`
Expected: build FAIL.

- [ ] **Step 3: Implement**

1. `ITestRunObserver` and `TestRunOptions.Observer` per C2, documented: synchronous, called under the runner's lock, must not block.
2. In `TestRunner.Run`, call `Observer?.OnStarted` right after `writer.Start(testCase)` in `Execute`, and `Observer?.OnEnded` right after `writer.End(result)` in `Record` and `Conclude`, inside the existing `gate` lock; route a throw to `Fail` exactly as a writer throw is routed (the call sits inside the same guarded region).
3. No other behaviour changes: console lines, journal and exit codes stay byte-identical (`ConsoleLineTests`, `JournalTests` unchanged).

- [ ] **Step 4: Run tests to verify they pass**

Run: `XUNIT(FullyQualifiedName~Darkraise.Tests.Testing.)`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise.Testing/Running tests/Darkraise.Tests/Testing/Running/ObserverTests.cs
git commit -m "feat(testing): add a run observer"
```

### Task 4: Timeout, end reason and write failure facts

**Files:**
- Modify: `src/Darkraise.Testing/Running/TestResult.cs`, `src/Darkraise.Testing/Running/TestRunSummary.cs`, `src/Darkraise.Testing/Running/TestRunner.cs` (`Outcome`, `Conclude`, the `new TestRunSummary(` return), `src/Darkraise.Testing/Running/RunWriter.cs` (`ReportWriteFailure`)
- Test: `tests/Darkraise.Tests/Testing/Running/TimeoutTests.cs`, `tests/Darkraise.Tests/Testing/Running/OutcomeTests.cs`

**Interfaces:**
- Consumes: none
- Produces: C3

**Items:** 3

**Depends on:** none

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing tests**

- `TimeoutTests.cs::A_late_return_is_marked_timed_out` (unit): a cooperative body that returns after its 50 ms limit gives `Failed`, `TimedOut` true, message `timed out after 0.05 s`; a body that throws gives `TimedOut` false; fails today because `TimedOut` does not exist.
- `TimeoutTests.cs::A_body_that_never_stops_is_marked_timed_out_and_names_the_end` (unit): a blocking body with a 50 ms limit and a 50 ms grace (internal `GracePeriod`) gives its result `TimedOut` true, the summary `EndedEarly` true and `EndReason` `the run ended: <id> did not stop after its timeout`; fails today because neither member exists.
- `OutcomeTests.cs::A_cancelled_run_names_its_reason` (unit): a token cancelled mid-run gives `EndReason` `the run was cancelled`; a run that completes gives `EndReason` null; fails today for the same reason.
- `OutcomeTests.cs::A_write_failure_is_named` (unit): a `--results` path that is a directory gives `WriteFailure` starting `cannot write <path>: ` and no `darkraise-testing:` prefix; a clean run gives null; fails today for the same reason.

- [ ] **Step 2: Run tests to verify they fail**

Run: `XUNIT(FullyQualifiedName~Darkraise.Tests.Testing.Running.TimeoutTests|FullyQualifiedName~Darkraise.Tests.Testing.Running.OutcomeTests)`
Expected: build FAIL.

- [ ] **Step 3: Implement**

1. `TestResult.TimedOut`, `TestRunSummary.EndReason`, `TestRunSummary.WriteFailure` per C3 as documented `init` properties; positional parameters unchanged.
2. `Outcome` and `Conclude` set `TimedOut = true` where they build the timeout-message result; nowhere else.
3. `RunWriter` keeps the first failure text (`cannot write <path>: <message>`) beside `WriteFailed`; `RunAsync`'s summary sets both new members.

- [ ] **Step 4: Run tests to verify they pass**

Run: `XUNIT(FullyQualifiedName~Darkraise.Tests.Testing.)`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise.Testing/Running tests/Darkraise.Tests/Testing/Running
git commit -m "feat(testing): report timeouts and end reasons"
```

### Task 5: Shards in the framework host

**Files:**
- Create: `src/Darkraise.Testing/Running/TestShard.cs`
- Modify: `src/Darkraise.Testing/Running/CommandLine.cs` (`TryParse`, `Usage`, `CommandLineOptions.Shard`), `src/Darkraise.Testing/Running/TestHost.cs` (selection), `src/Darkraise.Testing/README.md` (`## Command line`)
- Test: `tests/Darkraise.Tests/Testing/Running/ShardTests.cs`, `tests/Darkraise.Tests/Testing/Running/CommandLineTests.cs`

**Interfaces:**
- Consumes: none
- Produces: C4

**Items:** 2

**Depends on:** none

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing tests**

- `ShardTests.cs::Shards_partition_the_cases_and_keep_classes_and_collections_together` (unit, theory N = 1..8): over 300 cases in 40 groups, every case of 3 of those groups carrying the resource `col` (generated classes never mix resources), asserts the shards `1..N` are disjoint, their union is all cases, each `Group` lies in one shard and every case with resource `col` lies in one shard; fails today because `TestShard` does not exist.
- `ShardTests.cs::The_shard_is_the_fnv_hash_of_the_key` (unit): asserts `TestShard.Of` for keys `""` → `2166136261 % N + 1` and `"a"` → `3826002220 % N + 1` (N = 7), and that a case without `Group` uses its `Id`; fails today for the same reason.
- `CommandLineTests.cs::Shard_values_are_checked` (unit, theory): `1/1`, `3/8`, `64/64` parse; `0/2`, `3/2`, `1/65`, `a/b`, `1` give the C4 problem text; fails today because `--shard` is an unknown option.
- `ShardTests.cs::The_host_selects_one_shard_after_the_filters` (unit): `TestHost` `--list --filter x --shard 2/3` prints exactly the filtered cases whose `TestShard.Of(case, 3) == 2`, in registry order; fails today for the same reason.

- [ ] **Step 2: Run tests to verify they fail**

Run: `XUNIT(FullyQualifiedName~Darkraise.Tests.Testing.Running.ShardTests|FullyQualifiedName~Darkraise.Tests.Testing.Running.CommandLineTests)`
Expected: build FAIL.

- [ ] **Step 3: Implement**

1. `TestShard` per C4 (documented, invariant parsing, no allocation per call beyond the UTF-8 encode).
2. `--shard I/N` in `CommandLine.TryParse` and `Usage` (`  --shard I/N                   run only shard I of N (classes and collections stay together)`), stored as `(int Index, int Count)?`.
3. `TestHost` filters `selected` by the shard after `IsSelected`.
4. Add `--shard I/N` to the README's `## Command line` (`ReadmeTests.The_readme_states_the_command_line` checks every option is there).

- [ ] **Step 4: Run tests to verify they pass**

Run: `XUNIT(FullyQualifiedName~Darkraise.Tests.Testing.)`
Expected: PASS, `ReadmeTests` included.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise.Testing tests/Darkraise.Tests/Testing/Running
git commit -m "feat(testing): add --shard to the framework host"
```

### Task 6: Adapter project and node mapping

**Files:**
- Create: `src/Darkraise.Testing.Platform/Darkraise.Testing.Platform.csproj`, `src/Darkraise.Testing.Platform/NodeMapping.cs`
- Modify: `Directory.Build.props` (add `TestingPlatformVersion` 2.5.1 and `TestingCodeCoverageVersion` 18.12.0), `tests/Directory.Build.props` (remove `TestingPlatformVersion`), `Darkraise Framework.slnx` (`/src/` folder), `tools/gates/src-projects.txt` (sorted), `tests/Darkraise.Tests/Darkraise.Tests.csproj` (reference the adapter), `tools/tests/test_testing_framework_acceptance.py` and `tools/tests/test_testing_framework_qa_acceptance.py` (the two `test_a2_no_other_src_project_references_the_framework` tests admit `src/Darkraise.Testing.Platform` by name; the `test_a1` slnx and `src-projects.txt` checks also expect the adapter)
- Test: `tests/Darkraise.Tests/Testing/Platform/NodeMappingTests.cs`

**Interfaces:**
- Consumes: C1, C3
- Produces: C5 (project), C6

**Items:** 1, 5

**Depends on:** Task 2, Task 4

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing tests**

- `NodeMappingTests.cs::A_discovered_node_carries_identity_location_and_traits` (unit): a case with C1 source (`Ns`, `Outer+Inner`, `M`, `[System.String]`, `System.Void`, `/x/T.cs`, 12) and traits `Kind=a`, `Kind=b` gives `Uid` = id, `DisplayName`, a `TestMethodIdentifierProperty` with those values and assembly `asm`, a `TestFileLocationProperty("/x/T.cs", line 12)`, two `TestMetadataProperty`, and a `DiscoveredTestNodeStateProperty`; a case without `Source` carries neither identity property; fails today because the adapter does not exist.
- `NodeMappingTests.cs::Each_outcome_maps_to_its_state` (unit, theory): `Passed`→`PassedTestNodeStateProperty`; `Failed`+`TimedOut`→`TimeoutTestNodeStateProperty`; `Failed`→`FailedTestNodeStateProperty`; `Skipped`→`SkippedTestNodeStateProperty`; `NotRun`→`SkippedTestNodeStateProperty` with the result's message as explanation; never `Passed` for the last four (A8); fails today for the same reason.
- `NodeMappingTests.cs::A_final_node_carries_timing_output_and_trx_fields` (unit): with `trx` true a failed result carries `TimingProperty` of its duration, `StandardOutputProperty`, `TrxFullyQualifiedTypeNameProperty("Ns.Outer+Inner")`, `TrxExceptionProperty` with the message, `TrxMessagesProperty`; with `trx` false none of the three TRX properties; fails today for the same reason.
- `NodeMappingTests.cs::The_tree_path_is_assembly_namespace_type_method` (unit): `/asm/Ns/Outer+Inner/M` with `Source`, `/asm/<escaped id>` without; fails today for the same reason.

- [ ] **Step 2: Run tests to verify they fail**

Run: `XUNIT(FullyQualifiedName~Darkraise.Tests.Testing.Platform.NodeMappingTests)`
Expected: build FAIL.

- [ ] **Step 3: Implement**

1. The adapter project per C5 with the version properties moved per the Files list; slnx, `src-projects.txt` (keeps gate 2's sorted diff green) and the two Python guards updated.
2. `NodeMapping` per C6 (internal static).

- [ ] **Step 4: Run tests to verify they pass**

Run: `XUNIT(FullyQualifiedName~Darkraise.Tests.Testing.) && TOOLS(test_testing_framework*.py) && git ls-files 'src/*.csproj' | LC_ALL=C sort | diff - tools/gates/src-projects.txt` (after `git add` of the new csproj)
Expected: PASS, and no diff output.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise.Testing.Platform Directory.Build.props tests/Directory.Build.props "Darkraise Framework.slnx" tools/gates/src-projects.txt tests/Darkraise.Tests tools/tests
git commit -m "feat(testing): add the platform adapter project"
```

### Task 7: Ordered publication queue

**Files:**
- Create: `src/Darkraise.Testing.Platform/NodePublisher.cs`
- Test: `tests/Darkraise.Tests/Testing/Platform/NodePublisherTests.cs`

**Interfaces:**
- Consumes: C5 (project)
- Produces: C7

**Items:** 1

**Depends on:** Task 6

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 3 = 8
**Lenses:** silent-failures, test-quality

- [ ] **Step 1: Write the failing tests**

- `NodePublisherTests.cs::Nodes_are_published_in_enqueue_order` (unit): 8 threads each enqueue 500 nodes while `publish` awaits `Task.Yield()`; after `CompleteAsync` the published sequence equals the sequence `Enqueue` returned in (the test holds one lock across each `Enqueue` call and its recording) and has 4000 entries; fails today because `NodePublisher` does not exist.
- `NodePublisherTests.cs::Enqueue_never_waits_for_a_slow_publish` (unit): with `publish` blocked on a `TaskCompletionSource`, 1000 `Enqueue` calls return within 1 s; after release, `CompleteAsync` publishes all 1000; fails today for the same reason.
- `NodePublisherTests.cs::A_publish_that_throws_stops_and_surfaces` (unit): `publish` throws on the 3rd node; `CompleteAsync` throws that exception, exactly 2 nodes were published successfully, and `Enqueue` after the failure neither throws nor publishes; fails today for the same reason.

- [ ] **Step 2: Run tests to verify they fail**

Run: `XUNIT(FullyQualifiedName~Darkraise.Tests.Testing.Platform.NodePublisherTests)`
Expected: build FAIL.

- [ ] **Step 3: Implement**

`NodePublisher` per C7: an unbounded single-reader ordered queue (`System.Threading.Channels`, `SingleReader = true`) with one pump task started on construction; `Enqueue` is `TryWrite`; `CompleteAsync` completes the writer and awaits the pump; the pump records the first exception and drains without publishing.

- [ ] **Step 4: Run tests to verify they pass**

Run: `XUNIT(FullyQualifiedName~Darkraise.Tests.Testing.Platform.)`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise.Testing.Platform/NodePublisher.cs tests/Darkraise.Tests/Testing/Platform/NodePublisherTests.cs
git commit -m "feat(testing): publish platform nodes in order"
```

### Task 8: Platform framework and fixture host

**Files:**
- Create: `src/Darkraise.Testing.Platform/DarkraisePlatform.cs`, `src/Darkraise.Testing.Platform/DarkraiseTestFramework.cs`, `src/Darkraise.Testing.Platform/AdapterOptions.cs` (the `ICommandLineOptionsProvider`), `tests/Darkraise.Testing.Platform.Fixture/Darkraise.Testing.Platform.Fixture.csproj`, `tests/Darkraise.Testing.Platform.Fixture/Program.cs` (temporary hand-written entry, removed by Task 10: `return await DarkraisePlatform.RunAsync(args, DarkraiseTestRegistry.Build(), <ns>.SelfRegisteredExtensions.AddSelfRegisteredExtensions);`), `tests/Darkraise.Tests/Testing/Platform/PlatformFixture.cs`
- Modify: `tests/Darkraise.Tests/Darkraise.Tests.csproj` (reference the platform fixture), `Darkraise Framework.slnx` (`/tests/` folder)
- Test: `tests/Darkraise.Tests/Testing/Platform/PlatformHostTests.cs`

**Interfaces:**
- Consumes: C2, C4, C6, C7, C11 (f)
- Produces: C5 (`RunAsync`), C8 (options, run path), C10

**Items:** 1, 2, 3

**Depends on:** Task 1, Task 3, Task 5, Task 7

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Write the failing tests**

All start `PlatformFixture.Run` (C10) with a 120 s timeout.
- `PlatformHostTests.cs::The_listing_is_the_registry_in_order` (integration, A2): `--list-tests json` `uid`s equal the old fixture's `--list` output (`FixtureProcess.Run(["--list"])`) line for line; fails today because the platform fixture does not exist.
- `PlatformHostTests.cs::Listed_nodes_carry_location_and_type` (integration, A3): the `Kind01Pass.First` entry's location names `FixtureTests.cs` and the line of `First`'s name, and its type `Darkraise.Testing.Fixture.Kind01Pass`; fails today for the same reason.
- `PlatformHostTests.cs::A_uid_filter_runs_one_test_and_a_tree_filter_one_class` (integration, A4): `--filter-uid <Kind01Pass.Second id> --report-trx` gives exit 0 and a TRX with exactly that test; `--treenode-filter /*/Darkraise.Testing.Fixture/Kind10After/*` runs exactly the three `Kind10After` tests; fails today for the same reason.
- `PlatformHostTests.cs::The_reports_agree_with_the_framework_host` (integration, A5): `--trait Kind=pass --trait Kind=fail --trait Kind=skip --report-trx --junit <f> --journal <j>` gives exit 2; the platform TRX, the JUnit file and the journal hold the same per-test outcomes, and equal (under A5's mapping) the TRX and JUnit the old fixture writes for the same traits with `--results`/`--junit`; fails today for the same reason.
- `PlatformHostTests.cs::Too_few_tests_exit_9` (integration, A6, neg): `--trait Kind=pass --minimum-expected-tests 4` gives exit 9 although the three tests passed; fails today for the same reason.
- `PlatformHostTests.cs::Both_hosts_select_the_same_shard` (integration, A9): for `I/N` in `1/3`, `2/3`, `3/3`, `--list-tests json --shard I/N` uids equal the old fixture's `--list --shard I/N`; `--shard 0/3` exits 5; fails today for the same reason.
- `PlatformHostTests.cs::An_empty_selection_exits_8` (integration, neg): `--filter no-such-test` exits 8; fails today for the same reason.
- `PlatformHostTests.cs::The_test_timeout_and_worker_options_reach_the_runner` (integration): `--trait Kind=cancel --test-timeout 1 --workers 1 --report-trx --report-trx-filename t.trx` (the kind declares `Timeout = 1000`, so this checks the option parses and the declared limit wins) exits 2 and its TRX names `AwaitsItsToken` Failed with `timed out after 1 s`; `--test-timeout 0` and `--workers 0` exit 5 and `--workers 1` with `--trait Kind=after` runs the three tests in registry order (journal `start` lines in order); fails today for the same reason.

- [ ] **Step 2: Run tests to verify they fail**

Run: `XUNIT(FullyQualifiedName~Darkraise.Tests.Testing.Platform.PlatformHostTests)`
Expected: build FAIL.

- [ ] **Step 3: Implement**

1. `DarkraisePlatform.RunAsync` per C5: builds the platform (`TestApplication.CreateBuilderAsync(args)`), registers the framework, the options provider, `AddTreeNodeFilterService` (experimental diagnostic suppressed locally), calls `addExtensions`, runs and returns the platform's code. (`--report-from` and the forced exit are Task 9.)
2. `DarkraiseTestFramework` (`ITestFramework`, `IDataProducer` of `TestNodeUpdateMessage`, declaring `ITrxReportCapability`): selection = request filter (`TestNodeUidListFilter`, `TreeNodeFilter` on C6 paths and traits, or none) then C8 options (`--filter`, `--trait`, `--not-trait` reimplemented as `TestHost.IsSelected` does, `--shard` through `TestShard.Of`); discovery publishes `NodeMapping.Discovered`; run builds `TestRunOptions` (`Workers`, `DefaultTimeout` from `--test-timeout`, `JournalPath`, `JUnitPath`, `Observer`), output `TextWriter.Null`, error to the C8 logger, and an observer that enqueues `InProgress` and `NodeMapping.Final` nodes into a `NodePublisher`; awaits `CompleteAsync` before completing the request.
3. `AdapterOptions` per C8 with validation messages; a bad value exits 5 through the platform.
4. The platform fixture project per C10 and `PlatformFixture` per C10.

- [ ] **Step 4: Run tests to verify they pass**

Run: `XUNIT(FullyQualifiedName~Darkraise.Tests.Testing.)`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise.Testing.Platform tests/Darkraise.Testing.Platform.Fixture tests/Darkraise.Tests "Darkraise Framework.slnx"
git commit -m "feat(testing): run Darkraise.Testing on the platform"
```

### Task 9: Session failures, cancellation and report-from

**Files:**
- Create: `src/Darkraise.Testing.Platform/RunSession.cs`, `src/Darkraise.Testing.Platform/SessionOutcome.cs`
- Modify: `src/Darkraise.Testing.Platform/DarkraisePlatform.cs` (`--report-from`, forced exit), `src/Darkraise.Testing.Platform/DarkraiseTestFramework.cs` (session close, default journal, cancellation, runner exception, unsupported filter)
- Test: `tests/Darkraise.Tests/Testing/Platform/SessionFailureTests.cs`

**Interfaces:**
- Consumes: C3, C7, C8, C10, C11 (a)-(c), (h)
- Produces: C8 (failure paths), C9, C15

**Items:** 3

**Depends on:** Task 8

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 3 = 7
**Lenses:** silent-failures, test-quality

- [ ] **Step 1: Write the failing tests**

- `SessionFailureTests.cs::A_test_that_ignores_its_timeout_ends_the_process` (integration, A15, neg): `--trait Kind=block-foreground --report-trx` exits 10 (or per C11 (a)) within 30 s of the 1 s limit, the output holds `the run ended early: ` and the test's id, and its TRX entry is the Timeout mapping C11 (b) recorded; fails today because the adapter waits on the foreground thread.
- `SessionFailureTests.cs::An_unopenable_journal_is_a_session_failure` (integration, A16, neg): `--journal /proc/darkraise.journal` exits 10 (per C11 (a)), never 8, with `cannot open the journal /proc/darkraise.journal: `; fails today because zero tests run and the platform reports 8.
- `SessionFailureTests.cs::A_runner_fault_gives_every_open_case_an_error_state` (unit, A16): `RunSession` (C15) with a fake `run` that observes one start for three selected cases and then throws `InvalidOperationException("boom")`; asserts the recording publisher received an `ErrorTestNodeStateProperty` node for each of the three cases (none has a final state), and the outcome is `IsSuccess` false, `ErrorMessage` `the runner failed: boom`, `ForceExit` true; fails today because `RunSession` does not exist.
- `SessionFailureTests.cs::An_unwritable_junit_is_a_session_failure` (integration, neg): `--trait Kind=pass --junit <an existing directory>` exits 10 (per C11 (a)) with `cannot write <that path>: ` although every test passed; fails today because the write failure is not reported to the platform.
- `SessionFailureTests.cs::Cancelling_the_request_exits_3` (integration, skipped on Windows with `Assert.Skip`): `PlatformFixture.Run(["--trait","Kind=slow","--journal",<j>], 120 s, started)` where `started` polls `<j>` until a line starting `start\t` appears, then runs `kill -INT <pid>`; asserts the exit code C11 (h) recorded (3 expected) and never 10; fails today because the run does not use the request's token.
- `SessionFailureTests.cs::A_killed_run_rebuilds_its_report` (integration, A12): `--trait Kind=failfast --trait Kind=after --workers 1 --report-trx --report-trx-filename x.trx --results-directory <d> --journal <j>` (no `--crashdump`) dies at `Kind07FailFast` before the three `Kind10After` tests start; no `*.trx` exists in `<d>` (per C11 (c)); then `darkraise-testing-platform-fixture --report-from <j> --results <d>/x.trx` exits 1 and the TRX names the killed test `Failed` and the unstarted ones `NotExecuted`; fails today because `--report-from` is rejected as an unknown option.
- `SessionFailureTests.cs::A_run_without_a_journal_writes_one_per_process` (integration): `--trait Kind=pass --results-directory <d>` leaves exactly one file matching `darkraise-\d{15}-\d+\.journal`; `--list-tests` leaves none; fails today because no default journal exists.

- [ ] **Step 2: Run tests to verify they fail**

Run: `XUNIT(FullyQualifiedName~Darkraise.Tests.Testing.Platform.SessionFailureTests)`
Expected: FAIL on each.

- [ ] **Step 3: Implement**

1. `DarkraisePlatform.RunAsync`: when `args` contains `--report-from`, return `TestHost.RunAsync(args, [], Console.Out, Console.Error, TimeProvider.System, default)` without starting the platform; after the platform returns, `Environment.Exit(code)` when the framework recorded an early end or a runner exception (C9).
2. Move the run path of Task 8's framework into `RunSession` (C15), which the runner-fault test drives. The framework runs on `ExecuteRequestContext.CancellationToken`; close the session unsuccessfully with the C8 messages for a journal open failure (`WriteFailed` with no case observed), `WriteFailure`, `EndReason` when the token was not cancelled, a runner exception (after publishing `ErrorTestNodeStateProperty` for every selected case without a final node) and an unsupported filter type (nothing run); the default journal per C8; a cancelled run closes successfully so the platform reports 3.

- [ ] **Step 4: Run tests to verify they pass**

Run: `XUNIT(FullyQualifiedName~Darkraise.Tests.Testing.)`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise.Testing.Platform tests/Darkraise.Tests/Testing/Platform/SessionFailureTests.cs
git commit -m "feat(testing): report platform session failures"
```

### Task 10: Generated platform Main and DRTEST014

**Files:**
- Modify: `src/Darkraise.Testing.Generators/TestRegistryGenerator.cs` (the `needsMain` provider and `Emit`), `src/Darkraise.Testing.Generators/Emit/RegistryEmitter.cs` (`EmitProgram`), `src/Darkraise.Testing.Generators/Diagnostics.cs` (`DRTEST014`, `All`), `src/Darkraise.Testing.Generators/AnalyzerReleases.Unshipped.md`, `src/Darkraise.Testing/README.md` (`## Diagnostics` row)
- Delete: `tests/Darkraise.Testing.Platform.Fixture/Program.cs`
- Test: `tests/Darkraise.Tests/Testing/Generators/RegistryTests.cs`, `tests/Darkraise.Tests/Testing/Generators/DiagnosticTests.cs`

**Interfaces:**
- Consumes: C5
- Produces: C13

**Items:** 1, 5

**Depends on:** Task 9

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing tests**

- `RegistryTests.cs::A_platform_project_gets_the_platform_main` (unit): a console compilation referencing the adapter assembly and declaring `namespace App { static class SelfRegisteredExtensions { public static void AddSelfRegisteredExtensions(this Microsoft.Testing.Platform.Builder.ITestApplicationBuilder b, string[] a) {} } }` gets a `Main` whose body is `global::Darkraise.Testing.Platform.DarkraisePlatform.RunAsync(args, global::DarkraiseTestRegistry.Build(), global::App.SelfRegisteredExtensions.AddSelfRegisteredExtensions)`; without that type the third argument is `null`; fails today because the generator writes the `TestHost` `Main`.
- `RegistryTests.cs::The_generated_main_passes_code_4_to_exit` keeps passing unchanged for a compilation without the adapter (today's `Main`).
- `DiagnosticTests.cs::Each_unsupported_shape_is_its_error` gains the row `DRTEST014`: the adapter referenced and a type `MicrosoftTestingPlatformEntryPoint` declared gives exactly `DRTEST014` with the C13 message and no generated `Main`; fails today because the descriptor does not exist.

- [ ] **Step 2: Run tests to verify they fail**

Run: `XUNIT(FullyQualifiedName~Darkraise.Tests.Testing.Generators.)`
Expected: FAIL on the new tests.

- [ ] **Step 3: Implement**

1. The compilation provider also yields whether `Darkraise.Testing.Platform` is referenced, the fully qualified `SelfRegisteredExtensions` type found by `GetTypesByMetadataName`-free symbol search over the compilation's own types, and whether `MicrosoftTestingPlatformEntryPoint` exists; all as equatable values.
2. `RegistryEmitter.EmitProgram` takes those values and writes C13's `Main`, or today's.
3. `DRTEST014` per C13, added to `All`, `AnalyzerReleases.Unshipped.md` and the README table (`ReadmeTests.The_readme_lists_every_diagnostic`).
4. Delete the platform fixture's `Program.cs`; the generator now writes it.

- [ ] **Step 4: Run tests to verify they pass**

Run: `XUNIT(FullyQualifiedName~Darkraise.Tests.Testing.)`
Expected: PASS, `PlatformHostTests` and `SessionFailureTests` included (the fixture now runs on the generated `Main`).

- [ ] **Step 5: Commit**

```bash
git add -A src/Darkraise.Testing.Generators src/Darkraise.Testing/README.md tests/Darkraise.Testing.Platform.Fixture tests/Darkraise.Tests/Testing/Generators
git commit -m "feat(testing): generate the platform Main"
```

### Task 11: Core.Tests adopts the adapter

**Files:**
- Modify: `tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj` (C12), `tests/Darkraise.Tests/Aot/AotProjectTests.cs` (`Neither_assembly_switches_trim_or_aot_warnings_off`: add `src/Darkraise.Testing.Platform/Darkraise.Testing.Platform.csproj` to the projects and `src/Darkraise.Testing.Platform` to the source directories), `tests/Darkraise.Tests/testing-framework.acceptance.cs` (`A10_list_prints_the_same_ids_in_the_same_order_each_time`: its second half runs the platform fixture's `--list-tests json` twice through `PlatformFixture.Run` and compares the `uid` arrays, instead of `darkraise-core-tests.dll --list`, as the spec moves it)
- Test: `tests/Darkraise.Tests/Testing/Platform/CoreTestsAdoptionTests.cs`

**Interfaces:**
- Consumes: C5, C12, C13
- Produces: C12 (in place)

**Items:** 1, 4, 6

**Depends on:** Task 10

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Write the failing tests**

- `CoreTestsAdoptionTests.cs::Core_tests_list_through_the_platform` (integration, A2): `dotnet <Core.Tests dll> --list-tests json` exits 0 and lists 959 `uid`s, distinct, equal to the ids `git show 2c92ba388`-era `--list` printed (captured once into the test's own data file `tests/Darkraise.Tests/Testing/Platform/core-tests-2c92ba388.list` with `mkdir -p $HOME/.cache/darkraise-platform-probe/base && git archive 2c92ba388 | tar -x -C $HOME/.cache/darkraise-platform-probe/base`, building its `tests/Darkraise.Core.Tests` under the memory cap and running `--list`; the directory is deleted afterwards; the test reads the file from the repository root found as `QaFramework.Root()` finds it); fails today because `--list-tests` is an unknown option to the framework host.
- `CoreTestsAdoptionTests.cs::The_xunit_suite_does_not_restore_coverage` (unit, a guard that passes from the start and fails if C12's `PrivateAssets` is dropped): `tests/Darkraise.Tests/obj/project.assets.json` names no `Microsoft.Testing.Extensions.CodeCoverage`; fails today only if `PrivateAssets` is missing (guards C12).
- `AotProjectTests.cs::Neither_assembly_switches_trim_or_aot_warnings_off` extended (A11): the adapter project and sources are guarded; `The_app_is_a_plain_native_aot_host` unchanged (A11).

- [ ] **Step 2: Run tests to verify they fail**

Run: `XUNIT(FullyQualifiedName~Darkraise.Tests.Testing.Platform.CoreTestsAdoptionTests)`
Expected: FAIL (`--list-tests` unknown).

- [ ] **Step 3: Implement**

1. C12 in the Core.Tests project file.
2. The `AotProjectTests` and `testing-framework.acceptance.cs` changes per the Files list.
3. NativeAOT check (A7): `export AOT_OUT=$HOME/.cache/darkraise-platform-probe/core-aot; systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- bash -c 'timeout 900 dotnet publish tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj -c Release -r linux-x64 -o "$AOT_OUT" -m:2 2>&1 | tee "$AOT_OUT.log"'`; then `rg -c 'warning (IL|CS)' "$AOT_OUT.log"` prints nothing, and `"$AOT_OUT/darkraise-core-tests" --minimum-expected-tests 959 --report-trx --results-directory "$AOT_OUT/r"` exits 0; delete `$AOT_OUT`.

- [ ] **Step 4: Run tests to verify they pass**

Run: `XUNIT(FullyQualifiedName~Darkraise.Tests.Testing.|FullyQualifiedName~Darkraise.Tests.Aot.)`, then `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- bash -c 'timeout 900 dotnet test --project tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj -c Release --no-build --minimum-expected-tests 959'; dotnet build-server shutdown` (A1)
Expected: PASS; `dotnet test` exits 0 with 959 tests.

- [ ] **Step 5: Commit**

```bash
git add tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj tests/Darkraise.Tests
git commit -m "feat(testing): run the core tests on the platform"
```

### Task 12: CI runs the framework host on the platform

**Files:**
- Create: `tools/ci-list-uids.py`, `tools/tests/test_ci_list_uids.py`
- Modify: `.github/workflows/portable-tests.yml` (linux: "Framework tests (JIT)", "Framework tests (linux-x64)", "Framework runs agree", new "Framework coverage"; macOS: "Framework tests (JIT)"), `.github/workflows/ci.yml` (`aot` job: "Framework tests (${{ matrix.rid }})"), `tools/tests/test_workflows.py` (`FrameworkTestsStepsTests`), `tools/tests/test_testing_framework_acceptance.py` (`test_a20_the_minimum_is_the_recorded_slice_count`), `tools/tests/test_testing_framework_qa_acceptance.py` (`test_a20_…`, `test_a22_…`, `test_a23_…`, `test_a34_…`)
- Test: `tools/tests/test_ci_list_uids.py`

**Interfaces:**
- Consumes: C9, C11 (d), C14
- Produces: C14 (in the workflows)

**Items:** 3, 4, 6

**Depends on:** Task 11

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 2 = 6

- [ ] **Step 1: Write the failing tests**

- `test_workflows.py::test_pool_builds_runs_publishes_and_compares_the_framework_tests` (unit): asserts the C14 JIT and native lines, the two `--list-tests json` lines, the `ci-list-uids.py` agree line and no `cmp`, and no `-m:` after `dotnet test`; fails today on the old lines.
- `test_workflows.py::test_the_pool_measures_coverage_outside_the_compared_runs` (unit): a `Framework coverage` step after "Framework runs agree" in the linux job only, with the C14 options and the `grep -q 'src/Darkraise/'` check, and no `--coverage` in any other step; fails today because the step does not exist.
- `test_workflows.py::test_macos_runs_the_framework_tests_under_the_jit` and `test_aot_dispatch_legs_publish_and_run_the_framework_tests` (unit): the C14 lines for those legs; the rebuild steps' assertions unchanged; fail today on the old lines.
- `test_ci_list_uids.py::test_equal_and_different_uid_lists` (unit): two equal `--list-tests json` files exit 0; one differing at index 3 exits 1 and prints `uid 3 differs`; a missing file exits 1; fails today because the script does not exist.

- [ ] **Step 2: Run tests to verify they fail**

Run: `TOOLS(test_workflows.py) ; TOOLS(test_ci_list_uids.py)`
Expected: FAIL.

- [ ] **Step 3: Implement**

1. `tools/ci-list-uids.py`: reads both files (the JSON structure C11 (f) recorded), compares the `uid` arrays, prints `uid <i> differs: <a> != <b>` or `uid counts differ: <n> != <m>`, exits 0/1.
2. The workflow lines per C14; "Build the framework tests", "Publish the framework tests" and "Rebuild reports from journals" unchanged; the `--minimum-expected-tests 959` value appears in every block the `test_a20` guards read.
3. Update the acceptance-pin tests listed in Files to the new lines (their intent, the step order and the minimum, stays).

- [ ] **Step 4: Run tests to verify they pass**

Run: `timeout 600 python3 -m unittest discover -s tools/tests -v`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add .github/workflows tools/ci-list-uids.py tools/tests
git commit -m "ci(testing): run the framework tests on the platform"
```

### Task 13: tools/test.sh runs the framework host through run_process

**Files:**
- Modify: `tools/test.sh` (`run_process`, delete `run_native`, `run_core`, the `NATIVE_ARGS` block, header comment), `tools/tests/test_testing_framework_acceptance.py` (`test_a41_test_sh_runs_the_second_core_host`), `tools/tests/test_testing_framework_qa_acceptance.py` (`test_a41_test_sh_carries_the_second_executable_and_the_tool_test_pins_it`)
- Test: the two `test_a41` tests

**Interfaces:**
- Consumes: C8, C9, C11 (a)
- Produces: none

**Items:** 6

**Depends on:** Task 11

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Extend the test `tools/tests/test_testing_framework_acceptance.py::test_a41_test_sh_runs_the_second_core_host`**

The same assertions also go into `tools/tests/test_testing_framework_qa_acceptance.py::test_a41_test_sh_carries_the_second_executable_and_the_tool_test_pins_it`. Each asserts: no `run_native` function; `run_core` calls `run_process` for the framework host with `core-native.trx`; `run_process` takes a JUnit-style parameter and passes `--junit "$JUNIT_DIR/core-native.xml"` for the framework host and `--report-xunit-junit` for xUnit; the framework host's arguments carry `--journal` under `$RUN_DIR`; the no-match rule compares `-eq 8` for both hosts (and, where C11 (a) is not 10, also checks the output for the C8 messages); no `-eq 3` return remains; `bash -n tools/test.sh` passes. Fail today on the old script.

- [ ] **Step 2: Run tests to verify they fail**

Run: `TOOLS(test_testing_framework*.py)`
Expected: FAIL on both `test_a41` tests.

- [ ] **Step 3: Implement**

1. `run_process <label> <trx> <exe> <junit-style> [args...]` with `<junit-style>` `xunit` or `darkraise`; the framework host gets `NATIVE_ARGS` (`--filter`, `--not-trait`) plus `--journal "$RUN_DIR/core-native.journal"`; on a non-zero exit other than 8 the script prints `  last started: <id>` from that journal's last `start` line (tab-separated, C-escaped per `Journal`).
2. Delete `run_native`; `run_core` compares 8 with 8.

- [ ] **Step 4: Run tests to verify they pass**

Run: `bash -n tools/test.sh && timeout 600 python3 -m unittest discover -s tools/tests -v`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add tools/test.sh tools/tests
git commit -m "chore(tools): run the framework host on the platform"
```

### Task 14: Documentation

**Files:**
- Modify: `src/Darkraise.Testing/README.md` (a `## Platform` section: opting in per C12, the options and exit codes C8/C9, `--report-from`, sharding, coverage, the A13 demo steps), `CLAUDE.md` (the `darkraise-core-tests` command line, the CI paragraph's framework steps and `Framework coverage`, the architecture entry for `Darkraise.Testing.Platform` and the test-project entries for the platform fixture)

**Interfaces:**
- Consumes: C5, C8, C9, C12, C14
- Produces: none

**Items:** 1

**Depends on:** Task 12, Task 13

**Evaluation:** files 1 - spec 1 - coupling 0 - risk 0 = 2

- [ ] **Step 1: No new test, because the README sections the scripts read (`## Command line`, `## Diagnostics`) were updated with their tests in Tasks 5 and 10, and the rest is prose no script reads**

- [ ] **Step 2: Write the sections**

README `## Platform`: the C12 project snippet; the C8 option table; the C9 exit codes; that `--report-from` keeps the framework's codes; the A13 demo (open the repository in VS Code with C# Dev Kit on Linux, Test Explorer lists `Darkraise.Core.Tests` by namespace and class, run one test, "Go to test" opens its line). CLAUDE.md: replace the `darkraise-core-tests` command-line entry with the platform's options, update the CI paragraph's framework steps per C14, add the adapter and the platform fixture to the project lists.

- [ ] **Step 3: Check**

Run: `XUNIT(FullyQualifiedName~Darkraise.Tests.Testing.ReadmeTests)`
Expected: PASS.

- [ ] **Step 4: Commit**

```bash
git add src/Darkraise.Testing/README.md CLAUDE.md
git commit -m "docs(testing): document the platform adapter"
```
