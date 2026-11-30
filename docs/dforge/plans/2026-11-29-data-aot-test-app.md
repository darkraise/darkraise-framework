# NativeAOT Data Test App Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: dforge:executing-plans. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A NativeAOT-published console app runs the provider behaviour suite against PostgreSQL 18, MySQL 8.4 and SQL Server 2022 on every push to `feat/**`, beside the xUnit run of the same suite, and a Windows dispatch publishes and starts it.

**Architecture:** `tests/Darkraise.Data.AotTests` is a console app over `Darkraise.Data.Testing` with four units: `Program`, `SuiteArguments`, `SuiteHost` and `TrxReport`. The core suite tests the host logic through internals, so nothing is published to test it. The Linux CI job publishes the app before the database servers start, runs it after the xUnit data tests against the same servers, and compares the two runs' counts with a new mode of `tools/ci-summary.py`.

**Tech Stack:** C# / .NET 10 (`net10.0`, NativeAOT, `System.Xml.XmlWriter`), xUnit v3 on Microsoft Testing Platform, Python 3 (standard library, `unittest`), GitHub Actions on the ghr pool, Docker Compose through `tools/data/servers.py`.

**Spec:** docs/dforge/specs/2026-11-29-data-aot-test-app-design.md

**Execution:** inline — `claude --model opus --effort high` — the highest task total is 6 (Tasks 1, 2, 3, 4 and 6), which the floor table puts on Opus at high effort

**Parallelism:** sequential — inline execution

**Task check:** `python3 -m unittest discover -s tools/tests && systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- bash -c 'set -o pipefail; dotnet build tests/Darkraise.Tests/Darkraise.Tests.csproj -c Release -m:2 && timeout 900 dotnet tests/Darkraise.Tests/bin/Release/net10.0/Darkraise.Tests.dll --no-ansi --filter "FullyQualifiedName~Darkraise.Tests.Data"'; rc=$?; dotnet build-server shutdown; exit $rc` — rule 3: the tool tests and a namespace filter on the suite's own dll, on the dev host under the memory cap (programme constraint 5)

**Integration check:** `ALLOW_PUSH=1 git push origin HEAD:feat/data-aot-test-app && tools/ci-wait.sh --event push`

**CI:** `.github/workflows/ci.yml .github/workflows/portable-tests.yml .github/workflows/publish.yml` — platforms: Windows Git Bash, macOS — local: `python3 -m unittest discover -s tools/tests -v`; `dotnet build tests/Darkraise.Tests/Darkraise.Tests.csproj -c Release -m:2` — uncovered: Windows Git Bash, macOS

**Worktree setup:** the plan, the spec and the register are committed on `master` in the primary checkout (`git add -f`, done by the planning session; no push); then `git worktree add ../darkraise-framework-data-aot-test-app -b feat/data-aot-test-app master` (spec `Worktree: worktree`). Nothing is installed; the first Task check restores and builds. Docker, Compose, `clang` and `zlib1g-dev` are already on the dev host.

**Plan review:** 2026-11-29 — dforge:judge-opus — executability 15 / coherence 16 / coverage 19 / assumptions 16 (round 1)

## Global Constraints

- No file under `src/` changes. `src/Darkraise/Data` stays free of types. The app has no `PackageReference` and its only project reference is `Darkraise.Data.Testing`.
- `tests/Darkraise.Data.AotTests` and `tests/Darkraise.Data.Testing` use no reflection beyond `Delegate.Method.Name` and `Exception.GetType().Name`, read JSON with `JsonDocument` only, and write XML with `XmlWriter` only. No trim or AOT warning is suppressed anywhere in this plan.
- Builds, tests and publishes on the dev host run only under `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800%` with an explicit `timeout`, followed by `dotnet build-server shutdown`. A failed build piped into another command looks green without `set -o pipefail`.
- Database servers on the dev host: start them only through the server check of C10, only while no build or publish of this session is running, and stop them as soon as the check ends. The check's own two runs are the only thing that runs beside them. Before a task is reported complete, `docker ps -a --filter label=com.docker.compose.project=data-aot-check` prints no container.
- The branch is pushed exactly once, by the Integration check, after Task 7 (spec `Early CI: none`). `master` and tags are never pushed. Gate 6 of `docs/dforge/gates.md` applies because the change edits `.github/workflows/`: one `tools/ci-dispatch.sh --expect-step "Corpus tests" corpus=true` follows the push run; that is a second pool run, not a second push.
- The Windows steps cannot be run: GitHub refuses hosted runners for billing (register row 4, A15). They are checked only by the workflow tests.
- xUnit's `--filter` cannot be combined with `--filter-trait`, `--filter-not-trait` or `--filter-namespace` in one run: use one kind per command.
- No test carries `[Trait("Category", "Database")]` except the two tests of `BehaviourSuiteTests` (A18).
- File-scoped namespaces, one namespace per file. `csharpier format <files>` (printWidth 130) on every C# file touched; never `dotnet csharpier`. `rg --files` instead of `fd`, which is not installed on the dev host.
- Comments only where the reason is not obvious from the code; never a comment that names this plan, a task or an acceptance statement.
- Commits: `<type>(<scope>): <subject>`, subject at most 50 characters, imperative, no attribution line. `docs/dforge` is git-ignored: files there need `git add -f`.
- `<plugin-root>` in a command is the dforge plugin directory that the session start prints as `Plugin root:`.
- Never touch another project's worktree (`../darkraise-framework-*`), and never switch the primary checkout off `master`.
- Windows Git Bash: a native program given a path built from `$PWD`, `$(pwd)` or `$TMPDIR` gets a POSIX form it cannot open; convert with `cygpath -m` first.
- Windows Git Bash: the same directory is `/c/Users/x` in the shell and `C:/Users/x` from a native tool; normalise both sides with `cygpath -m`, or compare with `-ef`.
- Windows Git Bash: files a Windows tool wrote, and native program output, end lines with `\r`; pipe through `tr -d '\r'` before comparing or parsing.
- Windows Git Bash: `awk -v name=value` processes backslash escapes in the value; pass it in the environment and read `ENVIRON["NAME"]`.
- Windows Git Bash: Node's `import()` of an absolute `D:/x/y.mjs` fails; import with `import(pathToFileURL(path).href)`.
- macOS: BSD `sed -i` requires a suffix argument; write a temporary file and `mv` it over the original.
- macOS: BSD `date` has no `date -d`; use `date -r <epoch>` or compute the value in awk.
- macOS: BSD `readlink` lacks `readlink -f` before 12.3; resolve with `cd "$(dirname "$p")" && pwd -P`.

## Contracts

**C1. The project.** `tests/Darkraise.Data.AotTests/Darkraise.Data.AotTests.csproj`, namespace `Darkraise.Data.AotTests`, in the `/tests/` folder of `Darkraise Framework.slnx`, referenced by `tests/Darkraise.Tests/Darkraise.Tests.csproj`. Its content, complete:

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
    <AssemblyName>darkraise-data-tests</AssemblyName>
    <RootNamespace>Darkraise.Data.AotTests</RootNamespace>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <LangVersion>latest</LangVersion>
    <IsPackable>false</IsPackable>
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
    <AnalysisLevel>latest-recommended</AnalysisLevel>
    <IsAotCompatible>true</IsAotCompatible>
    <PublishAot>true</PublishAot>
    <InvariantGlobalization>true</InvariantGlobalization>
  </PropertyGroup>
  <ItemGroup>
    <ProjectReference Include="../Darkraise.Data.Testing/Darkraise.Data.Testing.csproj" />
  </ItemGroup>
  <ItemGroup>
    <InternalsVisibleTo Include="Darkraise.Tests" />
  </ItemGroup>
</Project>
```

Every type of the app is `internal`. `Program` is `internal static class Program` in the namespace, with `static Task<int> Main(string[] args)`; `Main` is not `async`, since a body without `await` is CS1998 and an error here.

**C2. The publish.** `dotnet publish tests/Darkraise.Data.AotTests/Darkraise.Data.AotTests.csproj -c Release -r linux-x64 -o "$AOT_OUT" -m:2` produces `$AOT_OUT/darkraise-data-tests`. On the dev host: `AOT_OUT=$(mktemp -d)`, the command wrapped as `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- bash -c 'timeout 600 dotnet publish … 2>&1 | tee "$AOT_OUT/publish.log"; exit ${PIPESTATUS[0]}'`, then `dotnet build-server shutdown`. "No warning" means `rg -c "warning" "$AOT_OUT/publish.log"` prints nothing. `$AOT_OUT` is removed when the task's checks end.

**C3. `SuiteArguments`.** `internal sealed record SuiteArguments(string? ResultsPath, int MinimumExpectedTests)` with `public const string Usage = "usage: darkraise-data-tests [--results FILE] [--minimum-expected-tests N]"` and `public static SuiteArguments? Parse(IReadOnlyList<string> arguments)`. `Parse` returns `null` for a usage error: an argument that is neither option, an option without its value, an option given twice, or an N that `int.TryParse` with `NumberStyles.None` and the invariant culture rejects. With no argument it returns `(null, 0)`.

**C4. Results.** `internal enum SuiteOutcome { Passed, Failed, Skipped }` and `internal sealed record SuiteResult(string Name, SuiteOutcome Outcome, TimeSpan Duration, string? Message)`. Result names: `Announcement_is_usable`; `<test name>(<server id>)` for a row; `Behaviour_suite` for the row source's one row whose server is `-`.

**C5. `SuiteHost`.** `internal static class SuiteHost` with

```csharp
public static Task<int> RunAsync(
    IReadOnlyList<string> arguments,
    DatabaseAnnouncement announcement,
    IReadOnlyList<BehaviourTest> tests,
    TimeSpan limit,
    TextWriter output,
    TextWriter error,
    Func<DateTimeOffset> clock,
    CancellationToken cancellation = default)
```

Order of a run: parse the arguments (usage error: `SuiteArguments.Usage` on `error`, return 2, nothing else happens); read the clock once for the run's start; with a results path, write the results file with no result (failure: the C7 line on `error`, return 1, nothing on `output`, no test runs); print the first line; produce `Announcement_is_usable`, then one result per row of `BehaviourRows.For(announcement, tests)` in its order; print the `result:` line and, when fewer than the minimum ran, the `ran` line; return 1 when a result failed, when fewer than the minimum ran (passed plus failed; skipped never counts) or when a results write failed, else 0. The clock is read once before and once after each result; a result's duration is the difference. After each result the results file is rewritten whole, with the clock's last reading as its finish.

A row with `Skip` is a skipped result with that reason; a row with `Fail` is a failed result with that message; any other row runs `BehaviourRunner.RunAsync(test, server, limit, cancellation)`. A thrown `BehaviourFailedException` fails the row with its `Message`; any other exception with `<exception.GetType().Name>: <Message>`. `Announcement_is_usable` is skipped with `DatabaseServers.NotAnnounced` when not announced, failed with the problems joined by `"\n"` when there is any, else passed.

**C6. Standard output.** Exactly these line forms, each ending with `\n`, nothing else:

- first line: `darkraise-data-tests: tests <tests.Count>, servers <announcement.Servers.Count>`
- `pass <name> <seconds> s`
- `FAIL <name> <seconds> s`, then each line of the message (split on `\n`, a trailing `\r` removed) prefixed with two spaces
- `skip <name> <reason>`
- `result: <p> passed, <f> failed, <s> skipped`
- `ran <n> tests, expected at least <N>`, after the `result:` line, only when `n < N`

`<seconds>` is the duration's total seconds formatted `0.00` in the invariant culture.

**C7. Standard error.** `SuiteArguments.Usage` for a usage error. `darkraise-data-tests: cannot write <path>: <exception message>` when the results file cannot be written (`IOException`, `UnauthorizedAccessException`, `NotSupportedException` or `ArgumentException`); a failing rewrite after the first write prints that line once for the whole run, and the run goes on.

**C8. `TrxReport`.** `internal static class TrxReport` with `public static void Write(string path, DateTimeOffset start, DateTimeOffset finish, IReadOnlyList<SuiteResult> results)`. It creates the path's directory, writes the document to `<path>.tmp` and moves that over `path` (`File.Move` with `overwrite: true`); it lets exceptions through. The document: root `TestRun` in the namespace `http://microsoft.com/schemas/VisualStudio/TeamTest/2010` with no attribute of its own; `Times` with `start` and `finish` as UTC `yyyy-MM-ddTHH:mm:ss.fffffffZ`; `Results` holding one `UnitTestResult` per result with `testName`, `outcome` (`Passed`, `Failed`, `NotExecuted`) and `duration` (`hh:mm:ss.fffffff`), in that attribute order, and, when the result has a message, `Output/ErrorInfo/Message` with the message as text. The committed fixture `tools/tests/fixtures/trx/data-aot.trx`, complete:

```xml
<?xml version="1.0" encoding="utf-8"?>
<TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">
  <Times start="2026-11-29T12:00:00.0000000Z" finish="2026-11-29T12:00:07.0000000Z" />
  <Results>
    <UnitTestResult testName="Announcement_is_usable" outcome="Passed" duration="00:00:00.2500000" />
    <UnitTestResult testName="Server_answers_its_opening_exchange(mysql-8.4)" outcome="Failed" duration="00:00:05.0000000">
      <Output>
        <ErrorInfo>
          <Message>mysql-8.4: no answer within 5000 ms
second line</Message>
        </ErrorInfo>
      </Output>
    </UnitTestResult>
    <UnitTestResult testName="Behaviour_suite" outcome="NotExecuted" duration="00:00:00.0000000">
      <Output>
        <ErrorInfo>
          <Message>no database server announced (DARKRAISE_DATA_SERVERS)</Message>
        </ErrorInfo>
      </Output>
    </UnitTestResult>
  </Results>
</TestRun>
```

**C9. The library.** `BehaviourRunner.DefaultLimit` is `public static TimeSpan DefaultLimit { get; } = TimeSpan.FromSeconds(60)`. `BehaviourRunner.RunAsync` keeps its signature and messages and starts the test with `Task.Run(() => test.Run(server, limited.Token), CancellationToken.None)`.

**C10. The dev-host server check.** With `$AOT_OUT` holding the published app (C2) and a build of `Darkraise.Tests` from the task's passing Task check in place (so a task runs this check after its Step 4), in this order:

```bash
python3 tools/data/servers.py up --project data-aot-check --out "$AOT_OUT/servers.json"
export DARKRAISE_DATA_SERVERS="$AOT_OUT/servers.json" DARKRAISE_DATA_REQUIRE=postgres-18,mysql-8.4,sqlserver-2022
systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 600 dotnet tests/Darkraise.Tests/bin/Release/net10.0/Darkraise.Tests.dll --no-ansi --filter-trait "Category=Database" --minimum-expected-tests 4 --report-trx --results-directory "$AOT_OUT/results/data"
systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 600 "$AOT_OUT/darkraise-data-tests" --results "$AOT_OUT/results/data-aot/data-aot.trx" --minimum-expected-tests 4
python3 tools/ci-summary.py --same-counts data="$AOT_OUT/results/data" data-aot="$AOT_OUT/results/data-aot"
unset DARKRAISE_DATA_SERVERS DARKRAISE_DATA_REQUIRE
python3 tools/data/servers.py down --project data-aot-check --out "$AOT_OUT/servers.json"
docker ps -a --filter label=com.docker.compose.project=data-aot-check
```

The `--results` argument is left out before Task 4 has added the file, and the `--same-counts` line before Task 5 has added the mode. `servers.py down` runs even when an earlier line failed. Expected: the xUnit run reports 4 passed, the app prints `result: 4 passed, 0 failed, 0 skipped` and exits 0, `--same-counts` exits 0, and the last command prints only its header line.

**C11. `--same-counts`.** `python3 tools/ci-summary.py --same-counts <A>=<dirA> <B>=<dirB>`: exactly two `NAME=DIR` values; `--suite` and `--same-counts` together, neither of them, or a value without `=`, a name or a directory, exit 2 through `parser.error`. It prints to standard output one line per suite in the order given, `<name>: <total> total, <skipped> skipped`, or `<name>: no results` for a suite with no `.trx` file, or `<name>: unreadable` for a suite with any file that does not parse; then one verdict line, `same counts: <A> and <B>` (exit 0, only when both suites have results, neither is unreadable, and the totals and the skipped counts are equal) or `different counts: <A> and <B>` (exit 1). It writes nothing to `$GITHUB_STEP_SUMMARY`.

**C12. The Linux steps** of job `linux` in `.github/workflows/portable-tests.yml`, complete. Between `Corpus tests` and `Start database servers`:

```yaml
      # Before the servers start, so the native compiler never holds memory beside them.
      - name: Publish the data test app
        id: data-aot
        if: ${{ !cancelled() && inputs.database && steps.build.outcome == 'success' }}
        run: |
          tools/ci-tool-check.sh clang pkg:zlib=zlib1g-dev
          dotnet publish tests/Darkraise.Data.AotTests/Darkraise.Data.AotTests.csproj -c Release -r linux-x64 -o "$RUNNER_TEMP/data-aot" -m:2
```

Between `Data tests` and `Stop database servers`:

```yaml
      # The same servers file and the same required ids as the Data tests step, on purpose.
      - name: Data tests (NativeAOT)
        if: ${{ !cancelled() && steps.data-servers.outcome == 'success' && steps.data-aot.outcome == 'success' }}
        timeout-minutes: 10
        env:
          DARKRAISE_DATA_SERVERS: ${{ runner.temp }}/data-servers.json
          DARKRAISE_DATA_REQUIRE: postgres-18,mysql-8.4,sqlserver-2022
        run: >-
          "$RUNNER_TEMP/data-aot/darkraise-data-tests"
          --results "$GITHUB_WORKSPACE/test-results/data-aot/data-aot.trx" --minimum-expected-tests 4

      # Both hosts of the suite ran the same number of tests and skipped the same number.
      - name: Data runs agree
        if: ${{ !cancelled() && steps.data-servers.outcome == 'success' && steps.data-aot.outcome == 'success' }}
        run: python3 tools/ci-summary.py --same-counts data=test-results/data data-aot=test-results/data-aot
```

In the `Summary` step's script, after the `data` line:

```bash
          if [ "${{ steps.data-aot.outcome }}" = "success" ]; then suites+=(--suite data-aot=test-results/data-aot); fi
```

**C13. The Windows steps** of job `windows` in `.github/workflows/ci.yml`, complete, between `Imaging editor tests` and `Summary`:

```yaml
      - name: Publish the data test app
        id: data-aot
        if: ${{ !cancelled() && steps.build.outcome == 'success' }}
        run: dotnet publish tests/Darkraise.Data.AotTests/Darkraise.Data.AotTests.csproj -c Release -r win-x64 -o "${{ runner.temp }}/data-aot"

      # No database server is reachable from this job, so the app reports its two skipped results.
      - name: Data test app (no server)
        if: ${{ !cancelled() && steps.data-aot.outcome == 'success' }}
        timeout-minutes: 10
        run: '& "${{ runner.temp }}/data-aot/darkraise-data-tests.exe" --results "${{ github.workspace }}/test-results/data-aot/data-aot.trx"'
```

and the `Summary` step's command gains a last line `--suite data-aot="$GITHUB_WORKSPACE/test-results/data-aot"`.

## Assumptions (evidence)

- The behaviour library publishes with NativeAOT without warnings and runs unchanged — spec `## Riskiest assumption`, a scratch probe on 2026-11-29 that was never committed; unverified here — Task 1 verifies it in the real project.
- `TreatWarningsAsErrors` turns a warning only the native compiler reports into an error with no binary — same probe; unverified here — Task 1 verifies it (A12).
- A test project may reference an executable project that sets `PublishAot` and read its internals — `tests/Darkraise.Tests/Darkraise.Tests.csproj:29` references `Darkraise.Benchmarks`, which grants internals to `Darkraise.Tests` (`tests/Darkraise.Benchmarks/Darkraise.Benchmarks.csproj:23`).
- Awaiting the task `Task.Run` returns rethrows the test's own exception object — `tests/Darkraise.Tests/Data/Behaviour/BehaviourRowsTests.cs::A_test_past_its_limit_fails_and_does_not_hang` asserts `Assert.Same` and stays in the Task check.
- xUnit v3's `TraitAttribute` exposes `Name` and `Value` — unverified — Task 2 verifies it; if it does not, the guard reads `ITraitAttribute.GetTraits()` instead.
- `XDocument.Load` drops insignificant whitespace and normalises line ends, so `XNode.DeepEquals` holds across a CRLF checkout — .NET documentation of `LoadOptions.None`; unverified on Windows — Task 4's fixture test verifies it on Linux, and the Windows core suite when hosted runners return.
- `tools/ci-summary.py` reads a `UnitTestResult` with no `TestDefinitions` entry by its `testName` — `tools/ci-summary.py:48-50` and `:80`, read 2026-11-29.
- The Linux job's `Build` step builds the app because `Darkraise.Tests` references it — `.github/workflows/portable-tests.yml:66` builds only `tests/Darkraise.Tests/Darkraise.Tests.csproj`.
- Both pool hosts link a NativeAOT binary — the spike's runs 46171852043 and 46172100010 (programme spec §12); the Integration check shows one host.
- A PowerShell step fails when the native program it calls exits non-zero — GitHub's documented `pwsh` wrapper appends an exit with `$LASTEXITCODE`; unverified — it cannot be run until hosted runners return (register row 4).
- Task check, rule 3: `docs/dforge/gates.md` has no gate with `Tier: task`, and the full suite is a pool run.
- The exception's type is printed as `GetType().Name` (for example `InvalidOperationException: boom`), a choice the spec leaves to the plan: the short name reads best in a one-line log and needs no extra metadata under NativeAOT.

## Task index

1. The app project, its guard and the publish probe
2. One limit that bounds every test, and the trait guard
3. Command line and suite host
4. Results file
5. The summary script's same-counts mode
6. CI steps on Linux and Windows
7. Documentation and registers

---

### Task 1: The app project, its guard and the publish probe

**Files:**
- Create: `tests/Darkraise.Data.AotTests/Darkraise.Data.AotTests.csproj`
- Create: `tests/Darkraise.Data.AotTests/Program.cs`
- Modify: `Darkraise Framework.slnx`
- Modify: `tests/Darkraise.Tests/Darkraise.Tests.csproj`
- Create: `tests/Darkraise.Tests/Data/Aot/ProjectGuard.cs`
- Test: `tests/Darkraise.Tests/Data/Aot/DataAotProjectTests.cs`

**Interfaces:**
- Consumes: `BehaviourSuite.All` of the existing library.
- Produces: the project and the publish command (C1, C2) every later task builds on.

**Items:** 1
**Depends on:** none
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

`ProjectGuard` (test project, `internal static`, namespace `Darkraise.Tests.Data.Aot`) holds two pure functions the tests call: `IReadOnlyList<string> SettingProblems(string name, XDocument project)` and `IReadOnlyList<string> SourceProblems(string name, string source)`.

- `tests/Darkraise.Tests/Data/Aot/DataAotProjectTests.cs::The_app_is_a_plain_native_aot_host` (unit): given the app's project file, found from the repository root as `DataTestingProjectTests` finds the library's, asserts it has no `PackageReference`; exactly one each of `PublishAot`, `IsAotCompatible` and `TreatWarningsAsErrors`, each `true`; that the file names of its `ProjectReference` items are a subset of `Darkraise.Data.Testing.csproj` and `Darkraise.csproj` and include the first; that `typeof(Darkraise.Data.AotTests.Program).Assembly` references no assembly whose name starts with `xunit`; and that `Darkraise Framework.slnx` holds a `Project` whose `Path` is `tests/Darkraise.Data.AotTests/Darkraise.Data.AotTests.csproj`; fails today because the project and `Program` do not exist.
- `tests/Darkraise.Tests/Data/Aot/DataAotProjectTests.cs::A_setting_that_switches_trim_or_aot_warnings_off_is_reported` (unit): given `ProjectGuard.SettingProblems("x", project)` over in-memory projects, asserts exactly `x: NoWarn names IL2026` for `<NoWarn>$(NoWarn);IL2026</NoWarn>`; exactly `x: WarningsNotAsErrors names IL3050` for `<WarningsNotAsErrors>IL3050</WarningsNotAsErrors>`; exactly `x: sets <name>` for each of `SuppressTrimAnalysisWarnings`, `EnableTrimAnalyzer`, `EnableAotAnalyzer`, `IlcTreatWarningsAsErrors` and `ILLinkTreatWarningsAsErrors` present with any value; and no problem for `<NoWarn>$(NoWarn);CA1707;xUnit1051</NoWarn>`; fails today because `ProjectGuard` does not exist.
- `tests/Darkraise.Tests/Data/Aot/DataAotProjectTests.cs::An_assembly_wide_suppression_is_reported` (unit): given `ProjectGuard.SourceProblems("x.cs", source)`, asserts exactly `x.cs: suppresses a warning for the whole assembly or module` for `[assembly: UnconditionalSuppressMessage("Trimming", "IL2026")]`, for `[module: System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("AOT", "IL3050")]` and for `[assembly: CLSCompliant(false), UnconditionalSuppressMessage("Trimming", "IL2026")]`; and no problem for a method that carries `[UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "j")]` or for `[assembly: InternalsVisibleTo("Darkraise.Tests")]`; fails today because `ProjectGuard` does not exist.
- `tests/Darkraise.Tests/Data/Aot/DataAotProjectTests.cs::Neither_project_switches_trim_or_aot_warnings_off` (unit): given the app's project file, the library's project file, `tests/Directory.Build.props` and the root `Directory.Build.props`, asserts `SettingProblems` returns nothing for each; and given every `.cs` file under `tests/Darkraise.Data.AotTests` and `tests/Darkraise.Data.Testing` outside their `bin` and `obj` directories, asserts `SourceProblems` returns nothing for each, and that at least one file was read in each directory; fails today because the app's directory does not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: the Task check.
Expected: the build fails with CS0234 or CS0246 for `Darkraise.Data.AotTests` and CS0103 for `ProjectGuard`.

- [ ] **Step 3: Implement**

1. Write the project file exactly as C1 gives it. Add it to the `/tests/` folder of `Darkraise Framework.slnx` beside `Darkraise.Data.Testing`, and add `<ProjectReference Include="../Darkraise.Data.AotTests/Darkraise.Data.AotTests.csproj" />` to `tests/Darkraise.Tests/Darkraise.Tests.csproj` after the `Darkraise.Data.Testing` reference.
2. `Program.cs`: `Main` writes each name of `BehaviourSuite.All` on its own line to standard output and returns `Task.FromResult(0)`. Task 3 replaces this body.
3. `ProjectGuard.SettingProblems`: over every element of the document, by local name: a `NoWarn` or `WarningsNotAsErrors` whose value matches `\bIL[23]\d{3}\b` gives `<name>: <element> names <code>` for each code; an element named one of the five switches gives `<name>: sets <element>`. `ProjectGuard.SourceProblems`: a match of `\[\s*(assembly|module)\s*:[^\]]*UnconditionalSuppressMessage` gives the one problem text of the test.
4. Publish probe on the dev host, with no build running (C2). Record each result in the ledger:
   - The publish succeeds and its log holds no warning. `"$AOT_OUT/darkraise-data-tests"` prints `Server_answers_its_opening_exchange` and exits 0.
   - A12: add to `Main` the statement `System.Linq.Expressions.Expression<Func<int, object>> projection = x => new { Value = x };` (and `_ = projection;`), publish into a second `mktemp -d` directory: the publish fails, its log names IL2026 as an error, and the directory holds no `darkraise-data-tests`. `Program.cs` is not committed yet, so copy it to `$AOT_OUT/Program.cs.saved` before the edit, copy that back afterwards, and confirm with `cmp` that the two files are equal.
   - If the first publish fails or warns, stop and debug with dforge:systematic-debugging before any later task: the design rests on it (spec `## Riskiest assumption`).

- [ ] **Step 4: Run test to verify it passes**

Run: the Task check.
Expected: the four tests of `DataAotProjectTests` pass with the rest of `Darkraise.Tests.Data`.

- [ ] **Step 5: Commit**

```bash
csharpier format tests/Darkraise.Data.AotTests tests/Darkraise.Tests/Data/Aot
git add tests/Darkraise.Data.AotTests tests/Darkraise.Tests/Data/Aot tests/Darkraise.Tests/Darkraise.Tests.csproj "Darkraise Framework.slnx"
git commit -m "feat(data): add the native aot data test app"
```

### Task 2: One limit that bounds every test, and the trait guard

**Files:**
- Modify: `tests/Darkraise.Data.Testing/BehaviourRunner.cs`
- Modify: `tests/Darkraise.Tests/Data/Behaviour/BehaviourSuiteTests.cs`
- Create: `tests/Darkraise.Tests/Data/Behaviour/DatabaseTraitGuard.cs`
- Test: `tests/Darkraise.Tests/Data/Behaviour/BehaviourRowsTests.cs`
- Test: `tests/Darkraise.Tests/Data/Behaviour/DatabaseTraitGuardTests.cs`

**Interfaces:**
- Consumes: nothing from Task 1.
- Produces: `BehaviourRunner.DefaultLimit` and the thread-pool start (C9), which Task 3's `Program` and host rely on.

**Items:** 1
**Depends on:** none
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 2 = 6

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Data/Behaviour/BehaviourRowsTests.cs::A_test_that_blocks_its_thread_fails_at_the_limit` (unit): given `BehaviourRunner.RunAsync` with a limit of 200 ms and a test whose body blocks on a `ManualResetEventSlim` before returning `Task.CompletedTask` (the test sets the event in `finally`), asserts `BehaviourFailedException` with the message `Works on postgres-18 did not finish within 0.2 s`, the same text a test that awaits past the limit gets, thrown within 3 s of the call; fails today because `RunAsync` calls the test inline and never returns.
- `tests/Darkraise.Tests/Data/Behaviour/BehaviourRowsTests.cs::Both_hosts_share_one_limit` (unit): asserts `BehaviourRunner.DefaultLimit` equals `TimeSpan.FromSeconds(60)` and that `typeof(BehaviourSuiteTests)` declares no field or property of type `TimeSpan` (public or not, static or not); fails today because `DefaultLimit` does not exist.
- `tests/Darkraise.Tests/Data/Behaviour/DatabaseTraitGuardTests.cs::A_database_test_outside_the_behaviour_host_is_reported` (unit): given `DatabaseTraitGuard.Outside([typeof(BehaviourSuiteTests), typeof(Fixture)])`, where `Fixture` is a private nested class with one method `Carries_the_trait` marked `[Trait("Category", "Database")]`, one method marked `[Trait("Category", "Corpus")]` and one unmarked method, none of them a test, asserts exactly one entry, `<full name of Fixture>.Carries_the_trait`; and given a second fixture class that carries `[Trait("Category", "Database")]` on the class, asserts exactly its full name; fails today because `DatabaseTraitGuard` does not exist.
- `tests/Darkraise.Tests/Data/Behaviour/DatabaseTraitGuardTests.cs::Only_the_behaviour_host_carries_the_database_trait` (unit): given every type of the test assembly except the two fixture classes, asserts `DatabaseTraitGuard.Outside` returns nothing, and that the same call over `[typeof(BehaviourSuiteTests)]` alone returns nothing while `BehaviourSuiteTests` has two methods carrying the trait; fails today because `DatabaseTraitGuard` does not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: the Task check.
Expected: the build fails with CS0117 for `BehaviourRunner.DefaultLimit` and CS0103 for `DatabaseTraitGuard`. Do not run `A_test_that_blocks_its_thread_fails_at_the_limit` against the unchanged runner without the Task check's `timeout`: it hangs.

- [ ] **Step 3: Implement**

1. `BehaviourRunner`: add `DefaultLimit` and start the test as C9 says. Nothing else in the method changes: the linked token, `WaitAsync(limit, cancellation)`, `IsTheLimit` and the message stay, and the three existing tests of `BehaviourRowsTests` must pass unchanged. Update the summary comment of `RunAsync` to say the test runs on the thread pool, so a test that blocks before its first `await` is bounded too.
2. `BehaviourSuiteTests`: remove the `Limit` field and pass `BehaviourRunner.DefaultLimit`.
3. `DatabaseTraitGuard` (test project, `internal static`): `IReadOnlyList<string> Outside(IEnumerable<Type> types)` returns, for every type other than `BehaviourSuiteTests`, the type's full name when the type carries a `TraitAttribute` with the name `Category` and the value `Database`, and `<type full name>.<method name>` for each of its declared methods (public or not, static or not) that carries one. Read the attribute through `TraitAttribute.Name` and `TraitAttribute.Value`; if xUnit v3 does not expose them, read `ITraitAttribute.GetTraits()` and note it in the ledger.

- [ ] **Step 4: Run test to verify it passes**

Run: the Task check.
Expected: the four new tests and the three existing tests of `BehaviourRowsTests` pass; the two `Category=Database` tests are reported skipped.

- [ ] **Step 5: Commit**

```bash
csharpier format tests/Darkraise.Data.Testing/BehaviourRunner.cs tests/Darkraise.Tests/Data/Behaviour
git add tests/Darkraise.Data.Testing/BehaviourRunner.cs tests/Darkraise.Tests/Data/Behaviour
git commit -m "feat(data): bound a behaviour test that blocks"
```

### Task 3: Command line and suite host

**Files:**
- Create: `tests/Darkraise.Data.AotTests/SuiteArguments.cs`
- Create: `tests/Darkraise.Data.AotTests/SuiteResult.cs`
- Create: `tests/Darkraise.Data.AotTests/SuiteHost.cs`
- Modify: `tests/Darkraise.Data.AotTests/Program.cs`
- Test: `tests/Darkraise.Tests/Data/Aot/SuiteArgumentsTests.cs`
- Test: `tests/Darkraise.Tests/Data/Aot/SuiteHostTests.cs`

**Interfaces:**
- Consumes: the project (C1), `BehaviourRunner.DefaultLimit` (C9), `BehaviourRows.For`, `DatabaseServers`.
- Produces: `SuiteArguments` (C3), `SuiteOutcome` and `SuiteResult` (C4), `SuiteHost.RunAsync` with its output (C5, C6, C7's usage line). The results file is Task 4's: in this task `--results` is parsed and its value unused.

**Items:** 1
**Depends on:** Task 1, Task 2
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

Shared fixtures of `SuiteHostTests`: servers `P` (`postgres-18`, `postgres`), `M` (`mysql-8.4`, `mysql`) and `S` (`sqlserver-2022`, `sqlserver`); a clock variable starting at `2026-11-29T12:00:00Z` that only a fake test advances; `StringWriter`s for `output` and `error` with `NewLine` set to `"\n"`; a limit of 200 ms. `Works` is a `BehaviourTest` for every provider that records the server id it ran against and advances the clock by 1.5 s; `Only_mysql` is the same for the provider `mysql`. "Lines" below means the writer's text split on `\n` without the last empty entry.

- `tests/Darkraise.Tests/Data/Aot/SuiteArgumentsTests.cs::The_two_options_are_parsed_and_anything_else_is_refused` (unit): given `SuiteArguments.Parse`, asserts `(null, 0)` for no argument; `("r.trx", 4)` for `--results r.trx --minimum-expected-tests 4` and for the two options in the other order; `(null, 0)` for `--minimum-expected-tests 0`; and `null` for each of `--bogus`, `extra`, `--results` alone, `--minimum-expected-tests` alone, `--minimum-expected-tests -1`, `--minimum-expected-tests x`, `--minimum-expected-tests 1.5`, `--results a --results b` and `--minimum-expected-tests 1 --minimum-expected-tests 2`; fails today because `SuiteArguments` does not exist.
- `tests/Darkraise.Tests/Data/Aot/SuiteHostTests.cs::Usable_servers_run_every_test_in_file_order` (unit): given no argument, the announcement `(true, [P, M, S], [])` and `[Works]`, asserts the output lines are exactly `darkraise-data-tests: tests 1, servers 3`, `pass Announcement_is_usable 0.00 s`, `pass Works(postgres-18) 1.50 s`, `pass Works(mysql-8.4) 1.50 s`, `pass Works(sqlserver-2022) 1.50 s`, `result: 4 passed, 0 failed, 0 skipped`; `error` is empty; the return value is 0; and `Works` saw `postgres-18`, `mysql-8.4`, `sqlserver-2022` in that order. Given `[Works, Only_mysql]`, asserts the first line `darkraise-data-tests: tests 2, servers 3`, the result names in the order `Announcement_is_usable`, `Works(postgres-18)`, `Works(mysql-8.4)`, `Only_mysql(mysql-8.4)`, `Works(sqlserver-2022)`, and the last line `result: 5 passed, 0 failed, 0 skipped`; fails today because `SuiteHost` does not exist.
- `tests/Darkraise.Tests/Data/Aot/SuiteHostTests.cs::A_failed_row_prints_its_message_and_the_run_goes_on` (unit): given `(true, [P], [])` and four tests in this order: `Fails_check` throwing `BehaviourFailedException("expected 1\nbut was 2")`, `Throws_other` throwing `InvalidOperationException("boom")`, `Never_ends` awaiting a `TaskCompletionSource` nobody completes, and a `Works` that does not advance the clock; asserts the output lines are exactly `darkraise-data-tests: tests 4, servers 1`, `pass Announcement_is_usable 0.00 s`, `FAIL Fails_check(postgres-18) 0.00 s`, `  expected 1`, `  but was 2`, `FAIL Throws_other(postgres-18) 0.00 s`, `  InvalidOperationException: boom`, `FAIL Never_ends(postgres-18) 0.00 s`, `  Never_ends on postgres-18 did not finish within 0.2 s`, `pass Works(postgres-18) 0.00 s`, `result: 2 passed, 3 failed, 0 skipped`; and the return value is 1; fails today because `SuiteHost` does not exist.
- `tests/Darkraise.Tests/Data/Aot/SuiteHostTests.cs::Announcement_problems_fail_and_usable_servers_still_run` (unit): given `(true, [P], ["DARKRAISE_DATA_REQUIRE names mysql-8.4, which /x/servers.json does not list", "/x/servers.json: lists sqlserver-2022 twice"])` and a `Works` that does not advance the clock, asserts the output lines are exactly `darkraise-data-tests: tests 1, servers 1`, `FAIL Announcement_is_usable 0.00 s`, `  DARKRAISE_DATA_REQUIRE names mysql-8.4, which /x/servers.json does not list`, `  /x/servers.json: lists sqlserver-2022 twice`, `pass Works(postgres-18) 0.00 s`, `result: 1 passed, 1 failed, 0 skipped`, and the return value is 1. Given `(true, [], ["/x/servers.json: lists no server"])`, asserts exactly `darkraise-data-tests: tests 1, servers 0`, `FAIL Announcement_is_usable 0.00 s`, `  /x/servers.json: lists no server`, `FAIL Behaviour_suite 0.00 s`, `  no usable database server: see Announcement_is_usable`, `result: 0 passed, 2 failed, 0 skipped`, the return value 1, and that `Works` never ran; fails today because `SuiteHost` does not exist.
- `tests/Darkraise.Tests/Data/Aot/SuiteHostTests.cs::Nothing_announced_skips_both_results` (unit): given `(false, [], [])` and `[Works]`, asserts the output lines are exactly `darkraise-data-tests: tests 1, servers 0`, `skip Announcement_is_usable no database server announced (DARKRAISE_DATA_SERVERS)`, `skip Behaviour_suite no database server announced (DARKRAISE_DATA_SERVERS)`, `result: 0 passed, 0 failed, 2 skipped`; the return value is 0; and `Works` never ran; fails today because `SuiteHost` does not exist.
- `tests/Darkraise.Tests/Data/Aot/SuiteHostTests.cs::The_minimum_counts_the_results_that_ran` (unit): given `(true, [P, M, S], [])`, `[Works]` and `--minimum-expected-tests 5`, asserts the last two output lines are `result: 4 passed, 0 failed, 0 skipped` and `ran 4 tests, expected at least 5`, and the return value is 1; with `--minimum-expected-tests 4`, asserts the last line is the `result:` line and the return value is 0; given `(false, [], [])` and `--minimum-expected-tests 1`, asserts the last line `ran 0 tests, expected at least 1` and the return value 1; given `(true, [P], [])`, a test that throws `BehaviourFailedException("x")` and `--minimum-expected-tests 2`, asserts no `ran` line and the return value 1; fails today because `SuiteHost` does not exist.
- `tests/Darkraise.Tests/Data/Aot/SuiteHostTests.cs::A_usage_error_runs_nothing` (unit): given `(true, [P], [])`, `[Works]` and each argument list `SuiteArguments.Parse` refuses in the test above, asserts `output` is empty, the `error` lines are exactly `usage: darkraise-data-tests [--results FILE] [--minimum-expected-tests N]`, the return value is 2, and `Works` never ran; fails today because `SuiteHost` does not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: the Task check.
Expected: the build fails with CS0103 or CS0246 for `SuiteArguments` and `SuiteHost`.

- [ ] **Step 3: Implement**

1. `SuiteArguments`, `SuiteOutcome`, `SuiteResult` as C3 and C4 state them.
2. `SuiteHost.RunAsync` as C5 states it, printing through `output.Write` with an explicit `"\n"` so the text does not depend on the writer's `NewLine`. Keep the finished results in a list in run order; Task 4 writes them to the results file. Await with `ConfigureAwait(false)` throughout.
3. `Program.Main` returns one call's task: `SuiteHost.RunAsync(args, DatabaseServers.FromEnvironment(), BehaviourSuite.All, BehaviourRunner.DefaultLimit, Console.Out, Console.Error, () => DateTimeOffset.UtcNow)`.
4. Dev-host check, run after Step 4's Task check has passed and with no build running: publish (C2; the log holds no warning), then:
   - with neither variable set, `"$AOT_OUT/darkraise-data-tests"` prints the two `skip` lines and `result: 0 passed, 0 failed, 2 skipped` and exits 0; `"$AOT_OUT/darkraise-data-tests" --bogus` prints the usage line and exits 2;
   - the server check of C10 without `--results` and without the `--same-counts` line: the xUnit run reports 4 passed and the app prints `result: 4 passed, 0 failed, 0 skipped` and exits 0.
   A difference between the native run and the unit tests is debugged with dforge:systematic-debugging.

- [ ] **Step 4: Run test to verify it passes**

Run: the Task check.
Expected: the tests of `SuiteArgumentsTests` and `SuiteHostTests` pass with the rest of `Darkraise.Tests.Data`.

- [ ] **Step 5: Commit**

```bash
csharpier format tests/Darkraise.Data.AotTests tests/Darkraise.Tests/Data/Aot
git add tests/Darkraise.Data.AotTests tests/Darkraise.Tests/Data/Aot
git commit -m "feat(data): run the behaviour suite natively"
```

### Task 4: Results file

**Files:**
- Create: `tests/Darkraise.Data.AotTests/TrxReport.cs`
- Create: `tools/tests/fixtures/trx/data-aot.trx`
- Modify: `tests/Darkraise.Data.AotTests/SuiteHost.cs`
- Test: `tests/Darkraise.Tests/Data/Aot/TrxReportTests.cs`
- Test: `tests/Darkraise.Tests/Data/Aot/SuiteHostTests.cs`
- Test: `tools/tests/test_ci_summary.py`

**Interfaces:**
- Consumes: `SuiteResult`, `SuiteHost.RunAsync` and its result list (C4, C5), the cannot-write line (C7).
- Produces: `TrxReport.Write` and the fixture (C8); the file the Linux and Windows steps of Task 6 pass to the summary.

**Items:** 1
**Depends on:** Task 3
**Evaluation:** files 2 - spec 2 - coupling 1 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

Each C# test below works in a directory of its own under `Path.GetTempPath()` and deletes it in `finally`.

- `tests/Darkraise.Tests/Data/Aot/TrxReportTests.cs::The_fixed_results_equal_the_committed_file` (unit): given `TrxReport.Write(path, 2026-11-29T12:00:00Z, 2026-11-29T12:00:07Z, results)` with the three results `("Announcement_is_usable", Passed, 0.25 s, null)`, `("Server_answers_its_opening_exchange(mysql-8.4)", Failed, 5 s, "mysql-8.4: no answer within 5000 ms\nsecond line")` and `("Behaviour_suite", Skipped, 0 s, "no database server announced (DARKRAISE_DATA_SERVERS)")`, where `path` is in a directory that does not exist yet, asserts `XNode.DeepEquals(XDocument.Load(path), XDocument.Load(<repository root>/tools/tests/fixtures/trx/data-aot.trx))` and that `<path>.tmp` does not exist; the repository root is found as `DataTestingProjectTests` finds it; fails today because `TrxReport` does not exist.
- `tests/Darkraise.Tests/Data/Aot/SuiteHostTests.cs::The_results_file_holds_every_finished_result_as_the_run_goes` (integration): given `--results <dir>/nested/run.trx`, `(true, [P], [])` and two tests `First` and `Second` that each record the `testName` attributes the results file holds when they run, and a clock that records how many `UnitTestResult` elements the file holds on each reading once the file exists, asserts the first recorded count is 0; `First` saw exactly `Announcement_is_usable`; `Second` saw exactly `Announcement_is_usable`, `First(postgres-18)`; after the run the file holds three results in run order, each `Passed`; and the return value is 0; fails today because the host writes no file.
- `tests/Darkraise.Tests/Data/Aot/SuiteHostTests.cs::A_results_path_that_cannot_be_written_runs_nothing` (integration): given `--results <an existing file>/sub/run.trx`, `(true, [P], [])` and `[Works]`, asserts the return value is 1, `output` is empty, the `error` lines are exactly one line that starts with `darkraise-data-tests: cannot write <that path>: `, and `Works` never ran; fails today because the host ignores `--results`.
- `tests/Darkraise.Tests/Data/Aot/SuiteHostTests.cs::A_later_write_that_fails_is_reported_once_and_the_run_goes_on` (integration): given `--results <dir>/run.trx`, `(true, [P], [])` and two tests, `First`, which deletes the results file and creates a directory at its path, and `Second`, asserts both ran, the `error` lines are exactly one line that starts with `darkraise-data-tests: cannot write `, the last output line is `result: 3 passed, 0 failed, 0 skipped`, and the return value is 1; fails today because the host ignores `--results`.
- `tests/Darkraise.Tests/Data/Aot/SuiteHostTests.cs::A_usage_error_writes_no_results_file` (integration): given `--results <dir>/run.trx --bogus`, asserts the return value is 2 and neither `<dir>/run.trx` nor `<dir>/run.trx.tmp` exists; fails today only if the host writes before it parses, so it pins the order C5 gives.
- `tools/tests/test_ci_summary.py::CiSummaryTests::test_the_native_data_results_file_is_read` (integration): given `--suite data-aot=<a directory holding the fixture data-aot.trx>`, asserts exit 0, the line `| data-aot | 3 | 1 | 1 | 1 | 7 s |`, the line ``- `Server_answers_its_opening_exchange(mysql-8.4)`: mysql-8.4: no answer within 5000 ms``, the line ``- `Server_answers_its_opening_exchange(mysql-8.4)` 5.00 s``, and that `second line` is not in the text; fails today because the fixture does not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: `python3 -m unittest tools.tests.test_ci_summary -v` from the repository root, then the Task check's `systemd-run … ; dotnet build-server shutdown` half on its own (the Task check stops at the failing tool test).
Expected: `test_the_native_data_results_file_is_read` fails on the missing fixture; the build fails with CS0103 for `TrxReport`.

- [ ] **Step 3: Implement**

1. Commit the fixture exactly as C8 gives it, with LF line ends.
2. `TrxReport.Write` as C8 states it, with `XmlWriter` (`XmlWriterSettings` with `Indent = true` and a UTF-8 encoding without a byte order mark). Times are converted with `ToUniversalTime()` and formatted with the invariant culture; the duration is formatted with the custom format `hh\:mm\:ss\.fffffff`.
3. `SuiteHost`: when the arguments carry a results path, call `TrxReport.Write` once before the first line is printed, with no result and the start as the finish, and again after every result, catching the exceptions C7 names. The first write's failure ends the run as C5 says; a later failure prints the C7 line once, sets the exit code to 1, and the run goes on writing nothing more.
4. Dev-host check, run after Step 4's Task check has passed and with no build running: publish (C2; no warning), then the server check of C10 with `--results` and without the `--same-counts` line. Then `python3 tools/ci-summary.py --suite data="$AOT_OUT/results/data" --suite data-aot="$AOT_OUT/results/data-aot"` prints a `data` row and a `data-aot` row whose total, passed, failed and skipped cells are both `4 | 4 | 0 | 0`.

- [ ] **Step 4: Run test to verify it passes**

Run: the Task check.
Expected: the new tests pass; `test_the_native_data_results_file_is_read` passes in the tool tests.

- [ ] **Step 5: Commit**

```bash
csharpier format tests/Darkraise.Data.AotTests tests/Darkraise.Tests/Data/Aot
git add tests/Darkraise.Data.AotTests tests/Darkraise.Tests/Data/Aot tools/tests/fixtures/trx/data-aot.trx tools/tests/test_ci_summary.py
git commit -m "feat(data): write the native run's results file"
```

### Task 5: The summary script's same-counts mode

**Files:**
- Modify: `tools/ci-summary.py`
- Test: `tools/tests/test_ci_summary.py`

**Interfaces:**
- Consumes: the fixture of Task 4 (C8) as one of the test inputs.
- Produces: the `--same-counts` mode (C11) the Linux step of Task 6 and the server check (C10) run.

**Items:** 1
**Depends on:** Task 4
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

The fixtures' counts: `passing.trx` 4 total, 1 skipped; `failing.trx` 3 total, 0 skipped; `outcomes.trx` 3 total, 1 skipped; `data-aot.trx` 3 total, 1 skipped. Each test runs the script as the class's `run_script` does, so `GITHUB_STEP_SUMMARY` names a file.

- `tools/tests/test_ci_summary.py::CiSummaryTests::test_same_counts_passes_for_equal_totals_and_skips` (integration): given `--same-counts data=<dir with outcomes.trx> data-aot=<dir with data-aot.trx>`, asserts exit 0, the standard output lines are exactly `data: 3 total, 1 skipped`, `data-aot: 3 total, 1 skipped`, `same counts: data and data-aot`, and the summary file was not created; fails today because the option does not exist (exit 2).
- `tools/tests/test_ci_summary.py::CiSummaryTests::test_same_counts_fails_when_a_total_or_a_skipped_count_differs` (integration): given `data=<passing.trx>` and `data-aot=<failing.trx>`, asserts exit 1 and the lines `data: 4 total, 1 skipped`, `data-aot: 3 total, 0 skipped`, `different counts: data and data-aot`; given `data=<failing.trx>` and `data-aot=<outcomes.trx>` (equal totals, different skipped counts), asserts exit 1 and the last line `different counts: data and data-aot`; fails today because the option does not exist.
- `tools/tests/test_ci_summary.py::CiSummaryTests::test_same_counts_fails_without_results_or_with_an_unreadable_file` (integration): given `data=<passing.trx>` and `data-aot=<an empty directory>`, asserts exit 1 and the lines `data: 4 total, 1 skipped`, `data-aot: no results`, `different counts: data and data-aot`; given two directories that each hold `passing.trx`, the second also holding a file `cut.trx` with the text `<TestRun><Results>`, asserts exit 1 and the line `data-aot: unreadable`; fails today because the option does not exist.
- `tools/tests/test_ci_summary.py::CiSummaryTests::test_same_counts_usage_errors_exit_two` (integration): asserts exit 2 for `--same-counts data=x` (one value), for `--same-counts data x=y` (a value without `=`), for `--same-counts a=x b=y --suite c=z`, and for no argument at all, each with `--same-counts` in standard error; fails today because in three of the four cases standard error names only `--suite` (the missing required option).

- [ ] **Step 2: Run test to verify it fails**

Run: `python3 -m unittest tools.tests.test_ci_summary -v` from the repository root, or the Task check.
Expected: the four new tests fail, three of them on exit code 2.

- [ ] **Step 3: Implement**

1. In `main`, `--suite` is no longer `required`; add `--same-counts` with `nargs=2` and the metavar `NAME=DIR`. Exactly one of the two must be given, else `parser.error` (its message names both options). Split each value with the existing `NAME=DIR` check.
2. For `--same-counts`: read each suite with `read_suite`, print its line and the verdict as C11 states them, and return 0 or 1. Do not call `render` or `queue_line`, and do not open `GITHUB_STEP_SUMMARY`.
3. Update the module's docstring usage line to name both forms. The `--suite` path and every existing test stay unchanged.

- [ ] **Step 4: Run test to verify it passes**

Run: the Task check. Then, with no build running, publish (C2) and run the whole server check of C10, the `--same-counts` line included: it prints `data: 4 total, 0 skipped`, `data-aot: 4 total, 0 skipped`, `same counts: data and data-aot` and exits 0 (A13). Then, with neither variable set, `"$AOT_OUT/darkraise-data-tests"` prints the two `skip` lines and exits 0.
Expected: all tool tests pass; the server check ends with no container of the project `data-aot-check`.

- [ ] **Step 5: Commit**

```bash
git add tools/ci-summary.py tools/tests/test_ci_summary.py
git commit -m "feat(ci): compare two suites' result counts"
```

### Task 6: CI steps on Linux and Windows

**Files:**
- Modify: `.github/workflows/portable-tests.yml`
- Modify: `.github/workflows/ci.yml`
- Test: `tools/tests/test_workflows.py`
- Test: `tools/tests/test_data_ci_services_acceptance.py`

**Interfaces:**
- Consumes: the publish command (C2), the app's command line (C3), the results file (C8), the `--same-counts` mode (C11).
- Produces: the Linux and Windows steps (C12, C13) the Integration check runs.

**Items:** 1, 2, 3
**Depends on:** Task 4, Task 5
**Evaluation:** files 1 - spec 1 - coupling 2 - risk 2 = 6

- [ ] **Step 1: Write the failing test**

New tests go into a class `DataAotStepsTests` in `tools/tests/test_workflows.py`, which reuses `DatabaseServersTests.named_steps`. `AOT_IF` is `${{ !cancelled() && steps.data-servers.outcome == 'success' && steps.data-aot.outcome == 'success' }}`.

- `tools/tests/test_workflows.py::DataAotStepsTests::test_linux_publishes_before_the_servers_start` (unit): given the `linux` job of `portable-tests.yml`, asserts a step `Publish the data test app` with the line `        id: data-aot`, the `if` line `${{ !cancelled() && inputs.database && steps.build.outcome == 'success' }}`, a position after `Corpus tests` and before `Start database servers`, and a script whose first line is `tools/ci-tool-check.sh clang pkg:zlib=zlib1g-dev` and whose second is the publish command of C12; fails today because the step does not exist.
- `tools/tests/test_workflows.py::DataAotStepsTests::test_linux_runs_the_app_against_the_same_servers` (unit): asserts a step `Data tests (NativeAOT)` after `Data tests` and before `Stop database servers`, with `        if: <AOT_IF>`, `        timeout-minutes: 10`, the argument `--minimum-expected-tests 4` followed by whitespace or the end of the text, and `--results "$GITHUB_WORKSPACE/test-results/data-aot/data-aot.trx"`; that no other step of any job of `portable-tests.yml` contains `test-results/data-aot/` followed by a file name; that the `DARKRAISE_DATA_SERVERS` and `DARKRAISE_DATA_REQUIRE` lines of this step equal those of `Data tests` line for line; that the required ids are the services of `tools/data/compose.yml`; and that in `portable-tests.yml`, `ci.yml` and `publish.yml` no step other than these two contains `DARKRAISE_DATA_`; fails today because the step does not exist.
- `tools/tests/test_workflows.py::DataAotStepsTests::test_the_runs_are_compared_and_the_summary_follows_the_publish_step` (unit): asserts a step `Data runs agree` directly after `Data tests (NativeAOT)`, with `        if: <AOT_IF>` and the run line `python3 tools/ci-summary.py --same-counts data=test-results/data data-aot=test-results/data-aot`; that the `Summary` step holds the line `if [ "${{ steps.data-aot.outcome }}" = "success" ]; then suites+=(--suite data-aot=test-results/data-aot); fi` and no line that tests `-d test-results/data-aot`; and that the `macos` job has no step named `Publish the data test app`, `Data tests (NativeAOT)` or `Data runs agree`; fails today because the step does not exist.
- `tools/tests/test_workflows.py::DataAotStepsTests::test_windows_publishes_and_starts_the_app_with_no_server` (unit): given the `windows` job of `ci.yml`, asserts a step `Publish the data test app` after `Imaging editor tests` and before `Summary`, with `        id: data-aot`, `        if: ${{ !cancelled() && steps.build.outcome == 'success' }}` and a run line containing `-r win-x64`; a step `Data test app (no server)` after it and before `Summary`, with `        if: ${{ !cancelled() && steps.data-aot.outcome == 'success' }}`, `        timeout-minutes: 10`, and a run line containing `darkraise-data-tests.exe` and `--results`; that no step of the job contains `DARKRAISE_DATA_`; and that the `Summary` step contains `--suite data-aot="$GITHUB_WORKSPACE/test-results/data-aot"`; fails today because the steps do not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: `python3 -m unittest tools.tests.test_workflows -v` from the repository root.
Expected: the four new tests fail with a `KeyError` or an assertion on the missing step names.

- [ ] **Step 3: Implement**

1. Add the Linux steps and the Summary line exactly as C12 gives them, and the Windows steps and the Summary argument exactly as C13 gives them. Nothing else in either file changes; the `Summary` line for `data` keeps its `-d` test.
2. Amend the two tests that pin "the only step that sets the two variables":
   - `tools/tests/test_workflows.py::DatabaseServersTests::test_data_tests_run_only_against_started_servers`: its loop over every step of `portable-tests.yml` and `ci.yml` now allows the two steps `Data tests` and `Data tests (NativeAOT)` and no other.
   - `tools/tests/test_data_ci_services_acceptance.py::WorkflowTests::test_A10_the_data_tests_step_runs_the_database_category_and_alone_sets_the_variables`: rename it to `test_A10_the_data_tests_step_runs_the_database_category_and_only_the_two_data_steps_set_the_variables`; the holders of each variable are exactly the `Data tests` step and the `Data tests (NativeAOT)` step, in that order, and each variable's line occurs exactly twice in the file. Its check that no other step uses the data results directory must not match `test-results/data` inside `test-results/data-aot`: compare the directory followed by `"`.
3. Run `python3 -m unittest discover -s tools/tests` and confirm no other workflow test changed its result.

- [ ] **Step 4: Run test to verify it passes**

Run: the Task check.
Expected: the tool tests pass, the four new ones and the two amended ones included.

- [ ] **Step 5: Commit**

```bash
git add .github/workflows/portable-tests.yml .github/workflows/ci.yml tools/tests/test_workflows.py tools/tests/test_data_ci_services_acceptance.py
git commit -m "ci(data): publish and run the native aot test app"
```

### Task 7: Documentation and registers

**Files:**
- Modify: `CLAUDE.md`
- Modify: `docs/dforge/specs/2026-11-29-data-architecture-design.md`
- Modify: `docs/dforge/specs/2026-11-29-data-ci-services-design.md`
- Modify: `docs/dforge/specs/2026-11-28-data-module-design.md`
- Modify: `docs/dforge/registers/2026-11-28-data-programme.md`

**Interfaces:**
- Consumes: the names and commands of C1, C2, C12 and C13.
- Produces: nothing a later task consumes.

**Items:** 3
**Depends on:** Task 6
**Evaluation:** files 1 - spec 1 - coupling 1 - risk 0 = 3

- [ ] **Step 1: No new test, because the task writes prose and register notes that no script parses beyond the register grammar, which `scripts/register check` already checks**

- [ ] **Step 2: Write the documentation**

1. `CLAUDE.md`, Build Commands block, after the `DARKRAISE_DATA_SERVERS=<that path> dotnet …` line, two lines: `dotnet publish tests/Darkraise.Data.AotTests/Darkraise.Data.AotTests.csproj -c Release -r linux-x64 -o <dir>  # the NativeAOT data test app; a trim or AOT warning fails the publish` and `DARKRAISE_DATA_SERVERS=<that path> <dir>/darkraise-data-tests [--results FILE] [--minimum-expected-tests N]  # the behaviour suite as a native binary; no variable set: two skipped results, exit 0`.
2. `CLAUDE.md`, CI section, after the sentence that ends "and stops them; `publish.yml` does not.": "The Linux job publishes the data test app (`tests/Darkraise.Data.AotTests`) with NativeAOT before the servers start, runs it against the same servers after the data tests as the suite `data-aot`, and fails in its `Data runs agree` step unless both runs have the same total and skipped counts (`tools/ci-summary.py --same-counts`). The Windows dispatch publishes the app for win-x64 and runs it with no server announced."
3. `CLAUDE.md`, Tests & Samples, after the `Darkraise.Data.Testing` entry: "**Darkraise.Data.AotTests** - the NativeAOT host of the behaviour suite (`net10.0`, console app `darkraise-data-tests`, no package): `SuiteHost` runs `BehaviourSuite.All` against the announced servers, prints one line per result and writes a TRX subset `tools/ci-summary.py` reads; the core suite tests it through internals (`tests/Darkraise.Tests/Data/Aot`). Not packed." In Testing & Build Gotchas, in the Test traits bullet, after "`Category=Database` marks the tests that need a database server." add: "Only `BehaviourSuiteTests` may carry it (a guard enforces it), because CI compares that run's counts with the NativeAOT app's."
4. Dated notes, each one line that begins `Note, 2026-11-29 (data AOT test app spec):`:
   - architecture spec §3.10, after "proved by the test app of epic 7": R1's one-provider proof moved to epic 10 (that spec's decision 6);
   - architecture spec §3.15, at the epic 7 row: the same;
   - architecture spec §3.11, at the epic 7 bullet: the Linux run is three steps of the portable Linux job, not a job of its own (decision 7);
   - CI services spec §3.6 step 3 and its A10: the two variables are set by the `Data tests` and `Data tests (NativeAOT)` steps, with equal values, and by no other step;
   - programme spec §12: R10's Windows half closes with a win-x64 run of the data test app at or after epic 11.
5. Programme register notes, each appended to the row's existing note with `bash <plugin-root>/scripts/register set docs/dforge/registers/2026-11-28-data-programme.md <id> <its current state> --note "<existing note>; <addition>"` (a row whose note is `-` gets the addition alone):
   - row 5: "the Windows half of R10 closes with a win-x64 run of the data test app at or after epic 11 (register 2026-11-29-data-aot-test-app row 6)";
   - row 7: replace "also carries the Windows half of R10 (row 5)" with "R3 on win-x64 and R10's Windows half are register 2026-11-29-data-aot-test-app rows 4 to 6";
   - row 10: "inherits register 2026-11-29-data-aot-test-app rows 7, 8 and 10: R1's one-provider proof, the second-run rule (a behaviour test passes when the suite already ran once against the server in the same job), and the one-test filter";
   - row 11: "inherits register 2026-11-29-data-aot-test-app row 6";
   - row 13: "inherits register 2026-11-29-data-aot-test-app row 9".

- [ ] **Step 3: Verify**

Run: `bash <plugin-root>/scripts/register check docs/dforge/registers/2026-11-28-data-programme.md` and `bash <plugin-root>/scripts/register check docs/dforge/registers/2026-11-29-data-aot-test-app.md`; then the Task check.
Expected: `register: 0 errors` twice; the Task check passes. A14 is then read off the files: `CLAUDE.md` names the project, the two commands, the Linux steps and the Windows dispatch steps; the three specs carry their notes; the epic's register holds seven deferred rows (4 to 10); programme rows 5, 7, 10, 11 and 13 carry their notes.

- [ ] **Step 4: Commit**

```bash
git add CLAUDE.md
git add -f docs/dforge/specs/2026-11-29-data-architecture-design.md docs/dforge/specs/2026-11-29-data-ci-services-design.md docs/dforge/specs/2026-11-28-data-module-design.md docs/dforge/registers/2026-11-28-data-programme.md
git commit -m "docs(data): describe the native aot data test app"
```

After this task the Integration check pushes the branch once. A11 is read from that push run: the publish step and the `Data tests (NativeAOT)` step are green, the `Data runs agree` step is green, and the Summary step's table has a `data-aot` row of `4 | 4 | 0 | 0` equal to the `data` row's counts.
