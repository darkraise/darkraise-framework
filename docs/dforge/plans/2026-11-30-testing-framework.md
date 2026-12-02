# Testing Framework Module Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: dforge:executing-plans. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** `src/Darkraise.Testing` and `src/Darkraise.Testing.Generators` give this repository its own test framework (a runner, xUnit-shaped assertions and attributes, a source generator), proven by moving the `Darkraise.AotTests` host and the core suite's `IO` and `Text` tests onto it, under the JIT and NativeAOT.

**Architecture:** Three layers in two assemblies. Layer 1 (`Darkraise.Testing.Running`, `.Reporting`) runs a list of `TestCase` data under a worker cap with groups, resources and timeouts, writes a journal, TRX and JUnit, and owns the command line (`TestHost`). Layer 2 (`Darkraise.Testing`) is the authoring surface with xUnit's names and a reflection-free `Assert`. Layer 3 (`Darkraise.Testing.Generators`) turns attributed methods into `DarkraiseTestRegistry.Build()` and a `Main`. The framework's own tests are xUnit tests in `tests/Darkraise.Tests/Testing`, with `Xunit.Assert` as the oracle of every assertion.

**Tech Stack:** C# / .NET 10 (`net10.0`, NativeAOT), Roslyn incremental generator (`netstandard2.0`, `Microsoft.CodeAnalysis.CSharp` 4.8.0), xUnit v3 4.0.2 on Microsoft Testing Platform for the framework's own tests, Python 3 (`unittest`), Bash, GitHub Actions on the ghr pool and hosted runners.

**Spec:** docs/dforge/specs/2026-11-30-testing-framework-design.md

**Execution:** inline — `claude --model opus --effort high` — the highest task total is 8 (Tasks 8 and 9, the scheduler and the timeouts, risk 3 for concurrency), which the floor table puts on Opus at high effort

**Parallelism:** sequential — inline execution

**Task check:** `python3 -m unittest discover -s tools/tests && systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- bash -c 'set -o pipefail; dotnet build tests/Darkraise.Tests/Darkraise.Tests.csproj -c Release -m:2 && timeout 1500 dotnet tests/Darkraise.Tests/bin/Release/net10.0/Darkraise.Tests.dll --no-ansi --filter "FullyQualifiedName~Darkraise.Tests.Testing.|FullyQualifiedName~Darkraise.Tests.Aot." && if [ -f tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj ]; then dotnet build tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj -c Release -m:2 && timeout 600 dotnet tests/Darkraise.Core.Tests/bin/Release/net10.0/darkraise-core-tests.dll; fi'; rc=$?; dotnet build-server shutdown; exit $rc` — rule 3: the tool tests, a namespace filter on the xUnit suite's own dll and, once it exists, the framework's own host, on the dev host under the memory cap (spec decision 9)

**Integration check:** `ALLOW_PUSH=1 git push origin HEAD:feat/testing-framework && tools/ci-wait.sh --event push`

**CI:** `.github/workflows/ci.yml .github/workflows/portable-tests.yml .github/workflows/publish.yml` — platforms: Windows Git Bash, macOS — local: `python3 -m unittest discover -s tools/tests -v`; `dotnet build tests/Darkraise.Tests/Darkraise.Tests.csproj -c Release -m:2` — uncovered: Windows Git Bash, macOS

**Worktree setup:** none — nothing is installed; the first Task check restores and builds, and `clang` and `zlib1g-dev` are already on the dev host

**Plan review:** 2026-11-30 — dforge:judge-opus — executability 13 / coherence 13 / coverage 17 / assumptions 15 (round 1)

## Global Constraints

- The execution workspace is the worktree `../darkraise-framework-testing` (`/root/repositories/darkraise-framework-testing`), branch `feat/testing-framework`, cut from `master` (spec `Worktree: worktree`). Never switch the primary checkout off `master`, and never touch another project's worktree (`../darkraise-framework-*` other than this one).
- `src/Darkraise.Testing` has no `PackageReference` and no `ProjectReference`, sets `IsAotCompatible`, and uses no reflection: no `System.Reflection`, no `Type.GetMethod`-style lookups, no `Activator`, no `dynamic`. No `IL2xxx` or `IL3xxx` code is named in a `NoWarn` or `WarningsNotAsErrors`, and no assembly-wide `UnconditionalSuppressMessage` exists, in `src/Darkraise.Testing` or `tests/Darkraise.Core.Tests` (A1, A35).
- No project under `src/` other than the two new ones references `Darkraise.Testing` (A2). Neither new project is packed (`IsPackable` false) or added to `publish.yml`.
- Every public type and member in the two new projects has an XML documentation comment: CS1591 is an error there (A27, gate 8). Keep the public surface to what Contracts names; everything else is `internal`.
- The runner never sets the current culture, never calls `Environment.Exit`, and registers no signal handler. Only the generated `Main` calls `Environment.Exit` (for code 4), and only `TestHost`'s two-argument overload listens for signals (A29, A30).
- xUnit is the oracle. A differential case's `ExpectPass` is what `Xunit.Assert` does for that input, observed by running it, and is never changed to make the framework side pass. The framework's own tests stay on xUnit, in `tests/Darkraise.Tests/Testing` (namespaces `Darkraise.Tests.Testing.<Folder>`), and name the two assertion classes through the aliases `X` (`Xunit.Assert`) and `D` (`Darkraise.Testing.Assert`) where both appear. `tests/Darkraise.Tests/Darkraise.Tests.csproj` has the global using `Xunit`, so no file of that project writes `using Darkraise.Testing;` (`Assert`, `TestContext`, `ITestOutputHelper`, `FactAttribute` and others would be ambiguous): a framework test imports `Darkraise.Testing.Running` and `Darkraise.Testing.Reporting` and names a root-namespace type through an alias or its full name.
- No test of the slice is rewritten to fit the framework. A slice test that does not compile or pass unchanged is a framework defect to fix. A slice call site the framework cannot support without reflection goes up the ruling ladder as a blocked item; no later task starts until it is ruled (spec §3.3).
- Census exclusions: a census row may be `excluded` only when the slice does not bind it, and only for one of two reasons, written in the row: its method is not in the name table of spec §3.3, or it cannot be written without reflection. Every other row is implemented with the parameter list of the xUnit overload it replaces.
- Not touched: `tests/Darkraise.AotTests/Modules`, `tests/Darkraise.AotTests/Simd`, `Check.cs`, `CheckRegistry.cs`, `Platform.cs`, the `--minimum-expected-checks` values in the workflows (A24); the data programme's files (`tests/Darkraise.Data.AotTests`, `tests/Darkraise.Data.Testing`, `src/Darkraise/Data`, its specs, plans and registers).
- Every exact string a test asserts (console lines, messages, journal fields, exit codes) comes from Contracts. Where a task needs a string Contracts does not give, the task's text gives it.
- Builds, tests and publishes on the dev host run only under `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800%` with `-m:2` and an explicit `timeout`, followed by `dotnet build-server shutdown`. A failed build piped into another command looks green without `set -o pipefail`. The volume has 28 GB free: delete every NativeAOT publish directory and every temporary build directory as soon as its step has been checked.
- The dev host and the pool have no AVX2. `tools/test.sh` is a Windows tool and cannot run on the dev host; `bash -n` can check its syntax.
- The branch is pushed once, by the Integration check after the last task; then gate 6 runs one `corpus=true` dispatch on the pushed branch (dforge:running-gates runs it from `docs/dforge/gates.md` after the Integration check; it is not part of that check's command). `master` and tags are never pushed; a push needs `ALLOW_PUSH=1`. Hosted runners are refused for billing until the owner restores it, so the hosted steps this plan writes are checked only by the workflow tests (A23 stays owed, spec decision 11).
- The finish keeps the branch: local commits, no merge, no pull request (spec `Finish: keep`).
- xUnit's `--filter` cannot be combined with `--filter-trait`, `--filter-not-trait` or `--filter-namespace` in one run: use one kind per command.
- File-scoped namespaces, one namespace per file. `csharpier format <files>` (printWidth 130) on every C# file touched; never `dotnet csharpier`. `rg --files` instead of `fd`, which is not installed on the dev host.
- Comments only where the reason is not obvious from the code; never a comment that names this plan, a task or an acceptance statement.
- Commits: `<type>(<scope>): <subject>`, subject at most 50 characters, imperative, no attribution line. `docs/dforge` is git-ignored: files there need `git add -f` with an explicit pathspec.
- `<plugin-root>` in a command is the dforge plugin directory that the session start prints as `Plugin root:`; `<register>` is `docs/dforge/registers/2026-11-30-testing-framework.md`.
- Windows Git Bash: a native program given a path built from `$PWD`, `$(pwd)` or `$TMPDIR` gets a POSIX form it cannot open; convert with `cygpath -m` first.
- Windows Git Bash: the same directory is `/c/Users/x` in the shell and `C:/Users/x` from a native tool; normalise both sides with `cygpath -m`, or compare with `-ef`.
- Windows Git Bash: files a Windows tool wrote, and native program output, end lines with `\r`; pipe through `tr -d '\r'` before comparing or parsing.
- Windows Git Bash: `awk -v name=value` processes backslash escapes in the value; pass it in the environment and read `ENVIRON["NAME"]`.
- Windows Git Bash: Node's `import()` of an absolute `D:/x/y.mjs` fails; import with `import(pathToFileURL(path).href)`.
- macOS: BSD `sed -i` requires a suffix argument; write a temporary file and `mv` it over the original.
- macOS: BSD `date` has no `date -d`; use `date -r <epoch>` or compute the value in awk.
- macOS: BSD `readlink` lacks `readlink -f` before 12.3; resolve with `cd "$(dirname "$p")" && pwd -P`.

## Contracts

**C0. Commands.** Tasks name two command forms.
`XUNIT(<filter>)` is `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- bash -c 'set -o pipefail; dotnet build tests/Darkraise.Tests/Darkraise.Tests.csproj -c Release -m:2 && timeout 900 dotnet tests/Darkraise.Tests/bin/Release/net10.0/Darkraise.Tests.dll --no-ansi --filter "<filter>"'; rc=$?; dotnet build-server shutdown; exit $rc`, where `<filter>` is one or more `FullyQualifiedName~<text>` terms joined by `|`.
`TOOLS(<file>)` is `timeout 600 python3 -m unittest discover -s tools/tests -p '<file>' -v`.

**C1. The projects.** `src/Darkraise.Testing/Darkraise.Testing.csproj`, complete:

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <LangVersion>latest</LangVersion>
    <IsPackable>false</IsPackable>
    <IsAotCompatible>true</IsAotCompatible>
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
    <AnalysisLevel>latest-recommended</AnalysisLevel>
    <GenerateDocumentationFile>true</GenerateDocumentationFile>
  </PropertyGroup>
  <ItemGroup>
    <InternalsVisibleTo Include="Darkraise.Tests" />
  </ItemGroup>
</Project>
```

`src/Darkraise.Testing.Generators/Darkraise.Testing.Generators.csproj`, complete:

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>netstandard2.0</TargetFramework>
    <LangVersion>latest</LangVersion>
    <Nullable>enable</Nullable>
    <EnforceExtendedAnalyzerRules>true</EnforceExtendedAnalyzerRules>
    <IsRoslynComponent>true</IsRoslynComponent>
    <IsPackable>false</IsPackable>
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
    <GenerateDocumentationFile>true</GenerateDocumentationFile>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Microsoft.CodeAnalysis.Analyzers" Version="3.3.4" PrivateAssets="all" />
    <PackageReference Include="Microsoft.CodeAnalysis.CSharp" Version="4.8.0" PrivateAssets="all" />
  </ItemGroup>
  <ItemGroup>
    <AdditionalFiles Include="AnalyzerReleases.Shipped.md" />
    <AdditionalFiles Include="AnalyzerReleases.Unshipped.md" />
  </ItemGroup>
  <ItemGroup>
    <InternalsVisibleTo Include="Darkraise.Tests" />
  </ItemGroup>
</Project>
```

Each folder's `.editorconfig`, complete: `[*.cs]` then `dotnet_diagnostic.CS1591.severity = error`. Both projects are in the `/src/` folder of `Darkraise Framework.slnx`, after `Darkraise.Win32UI.Generators`. `tools/gates/src-projects.txt` gains, between the `Darkraise.Logging.Serilog` line and the `Darkraise.Win32UI.Generators` line, `src/Darkraise.Testing.Generators/Darkraise.Testing.Generators.csproj` and then `src/Darkraise.Testing/Darkraise.Testing.csproj` (the gate sorts with `LC_ALL=C`, where `.` precedes `/`). `tests/Darkraise.Tests/Darkraise.Tests.csproj` references both as plain `ProjectReference`s (never `OutputItemType="Analyzer"`) and takes `<PackageReference Include="Microsoft.CodeAnalysis.CSharp" Version="$(RoslynTestVersion)" />`; `RoslynTestVersion` is a property of `tests/Directory.Build.props` (Task 1 sets its value).

**C2. Layer 1, namespace `Darkraise.Testing.Running`** (public unless marked):

- `sealed class TestCase`: `required string Id`, `string? DisplayName` (null means the id), `string? Group`, `IReadOnlyList<string> Resources` (default empty), `bool RunsAlone`, `IReadOnlyList<KeyValuePair<string, string>> Traits` (default empty), `TimeSpan? Timeout`, `string? Skip`, `required Func<TestContext, ValueTask> Body`; all `init`.
- `enum TestOutcome { Passed, Failed, Skipped, NotRun }`.
- `sealed record TestResult(TestCase Case, TestOutcome Outcome, TimeSpan Duration, string? Message, string Output)`.
- `sealed class TestRunOptions`: `int Workers` (default `Environment.ProcessorCount`), `TimeSpan DefaultTimeout` (default 600 s; `TimeSpan.Zero` means none), `bool Verbose`, `string? JournalPath`, `string? ResultsPath`, `string? JUnitPath`, `string ProgramName` (default `darkraise-testing`), `string? Banner` (a line the runner writes first, C3), and `internal TimeSpan GracePeriod` (default 5 s); all `init`.
- `sealed record TestRunSummary(int Passed, int Failed, int Skipped, int NotRun, IReadOnlyList<TestResult> Results, bool EndedEarly, bool WriteFailed)`; `Results` is in registry order.
- `static class TestRunner`: `static Task<TestRunSummary> RunAsync(IReadOnlyList<TestCase> cases, TestRunOptions options, TextWriter output, TextWriter error, TimeProvider timeProvider, CancellationToken cancellationToken)`. Duplicate ids throw `ArgumentException` with the message `duplicate test id: <id>` (the first duplicate in registry order) before any body runs.
- `sealed class TestFailedException(string message) : Exception(message)`.
- `static class TestHost`: `static Task<int> RunAsync(string[] args, IReadOnlyList<TestCase> cases)` and `static Task<int> RunAsync(IReadOnlyList<string> args, IReadOnlyList<TestCase> cases, TextWriter output, TextWriter error, TimeProvider timeProvider, CancellationToken cancellationToken)`.
- `static class TestCaseNames`: `static string WithArguments(string name, object?[] arguments)` returns `<name>(<arguments>)`, each argument formatted as C8 formats a value, separated by `, `. Generated code calls it for a theory row's display name (Task 14 writes it).
- In namespace `Darkraise.Testing`, used by layer 1: `sealed class TestContext` (`static TestContext Current`, `CancellationToken CancellationToken`, `ITestOutputHelper TestOutputHelper`; outside a case `Current` is an idle context whose token is `default` and whose helper discards), `interface ITestOutputHelper { void WriteLine(string message); }`, `sealed class SkipException(string reason) : Exception(reason)`. `Darkraise.Testing.Running` and `.Reporting` use no other type of the root namespace.
- **Clock discipline.** The runner reads `timeProvider.GetUtcNow()` once when the run starts and once when it ends (the reports' times). A case's duration is `timeProvider.GetElapsedTime(before, after)`, where `before` and `after` are single `GetTimestamp()` readings taken immediately before the body is called and immediately after it completes. Limits and grace periods use `timeProvider.CreateTimer`. The runner makes no other clock reading.
- **Failure messages.** `TestFailedException`: exactly its message. `AssertionFailedException`: its message, a line end, then its stack trace. Any other exception: `<full type name>: <message>`, a line end, then its stack trace. Timeout: `timed out after <n> s`, `<n>` being the limit's seconds formatted `0.###` in the invariant culture. Early end: the blocked case keeps its timeout message; a case still running after the grace period is `Failed` with `the run ended while this test was running`; a case that never started is `NotRun` with `the run ended: <id> did not stop after its timeout`, or `the run was cancelled` when the run's token was cancelled. A case in progress when the run ends early that then throws `OperationCanceledException` is `NotRun` with that same run-level reason; one that returns normally keeps its own outcome.

**C3. Console lines.** To the error writer, flushed, before a body is called: `start <id>`. To the output writer, first: the `Banner` when one is set, as one line, written once the journal (if any) is open and before the first `start` line, also when no case was given, and never when the journal could not be created. Then, to the output writer: `pass <display name> <seconds> s` (only with `Verbose`), `FAIL <display name> <seconds> s` followed by each line of the message indented by two spaces (the message split on `\n`, a trailing `\r` trimmed), `skip <display name>: <reason>`, and last `result: <p> passed, <f> failed[, <s> skipped][, <n> not run]`, the bracketed parts only when the count is above zero. `<seconds>` is `0.00` in the invariant culture. Every line ends with `\n`. A case with a `Skip` reason and a case that never started print no `start` line. One lock covers every write to both writers and the journal, one whole event at a time.

**C4. The journal.** UTF-8 without a byte order mark, `\n` line ends, tab-separated fields, each field escaped as `\\`, `\t`, `\n`, `\r`. Line 1: `darkraise-journal`, `1`, the number of selected cases. Then one line per selected case in registry order: `case`, id, display name. Then events, each appended and flushed: `start`, id; and `end`, id, outcome (`Passed`, `Failed`, `Skipped`, `NotRun`), duration in ticks, message, output. A case with a `Skip` reason and a case that never started get an `end` line with no `start` line. The file is created, with its directory, and the header written before the first `start`; when that fails no body runs, the error writer gets the one line `<ProgramName>: cannot write <path>: <message>`, nothing is written to the output writer (no banner, no `result:` line), no report is written, and the summary has `WriteFailed` set with every case `NotRun`. A reader ignores a last line with no line end; a case with `start` and no `end` is `Failed` with `the process ended while this test was running`; a header case with neither is `NotRun` with `the process ended before this test started`.

**C5. Reports.** TRX: the elements, attributes and id derivation that `tests/Darkraise.AotTests/TrxReport.cs` writes at `master`, plus `Output/StdOut` holding a result's output when it is not empty; `testName` is the display name; `Skipped` and `NotRun` are `outcome="NotExecuted"` with the reason in `Output/ErrorInfo/Message`; written to `<path>.tmp` and renamed. JUnit: one `testsuite` (`name` = `ProgramName`, `tests`, `failures`, `skipped`, `time`), one `testcase` per result (`name` = display name, `classname` = the group or empty, `time` in seconds `0.000`), a `failure` child (`message` = the first line; text = the whole message) for `Failed`, a `skipped` child (`message` = the reason) for `Skipped` and `NotRun`. Both are written once, when the run ends, an early end included. A report that cannot be written puts `<ProgramName>: cannot write <path>: <message>` on the error writer and sets `WriteFailed`; the other report is still written.

**C6. The command line.** Options: `--filter TEXT` (repeatable), `--trait NAME=VALUE`, `--not-trait NAME=VALUE` (repeatable), `--list`, `--workers N` (an integer of 1 or more), `--timeout SECONDS` (an integer of 0 or more), `--results FILE`, `--junit FILE`, `--journal FILE`, `--report-from JOURNAL`, `--minimum-expected-tests N`, `--verbose`, `--help`. Exit codes, first match wins: 2 usage error (the error writer gets `darkraise-testing: <problem>` and the usage text; nothing runs), 4 the run ended early, 1 a test failed, 5 a report or the journal could not be written, 3 no case was selected or fewer than `--minimum-expected-tests`, else 0. A duplicate id: the error writer gets `darkraise-testing: duplicate test id: <id>`, nothing runs, code 1. No selection: the error writer gets `darkraise-testing: no test was selected (<the selection options as given, separated by spaces>)`, or without the parentheses when none was given. Too few: the output writer gets `ran <n> tests, expected at least <m>`. `--list` prints the selected ids in registry order, one per line, and exits 0, or 3 when none is selected. `--help` prints the usage text to the output writer and exits 0. `--report-from` may be combined only with `--results` and `--junit` (anything else is a usage error); it runs no test, writes the reports from the journal, and exits 1 when the journal holds a `Failed` result, a case with no `end` line or (C4) an unfinished case, 5 when the journal cannot be read or its first line is not a journal header (`darkraise-testing: cannot read <path>: <message>`), else 0.

**C7. Layer 2, namespace `Darkraise.Testing`** (all public): `FactAttribute` (unsealed; `string? Skip`, `string? DisplayName`, `int Timeout` in milliseconds, 0 meaning none declared), `TheoryAttribute : FactAttribute` (unsealed), `InlineDataAttribute(params object?[]? data)`, `MemberDataAttribute(string memberName)` with `Type? MemberType`, `TraitAttribute(string name, string value)`, `interface ITraitAttribute { IReadOnlyCollection<KeyValuePair<string, string>> GetTraits(); }`, `CollectionAttribute(string name)`, `CollectionDefinitionAttribute(string name)` with `bool DisableParallelization`, `interface IAsyncLifetime : IAsyncDisposable { ValueTask InitializeAsync(); }`, `TheoryData<T1>` to `TheoryData<T1, …, T8>` (each with `Add(…)`, usable with a collection initializer, and implementing `IEnumerable<object?[]>` in insertion order), `static partial class Assert`, `static class Record` (`Exception`, `ExceptionAsync`), `AssertionFailedException : Exception`, `SkipException` (C2).

**C8. Assertion messages.** Every failure's first line is `Assert.<Name>() Failure: <reason>`. `Equal` over two values: `Assert.Equal() Failure: Values differ`, then `Expected: <e>`, then `Actual:   <a>`. Over two strings: `Assert.Equal() Failure: Strings differ at index <i>`, then the two lines with the strings quoted. Over two sequences: `Assert.Equal() Failure: Sequences differ at index <i>`, then the two lines, each sequence shown as `[<elements 0 to i>]` with `, ...` before the `]` when more elements follow. Values are formatted without reflection: `null` as `null`; a string in double quotes with `\"`, `\\`, `\n`, `\r`, `\t` escaped; a `char` in single quotes; an `IFormattable` with the invariant culture; a sequence as `[a, b, c]`, at most five elements then `, ...`; anything else through `ToString()`.

**C9. The census.** `CallSiteCensus` (`tests/Darkraise.Tests/Testing/Census/CallSiteCensus.cs`, internal static): `Compile(string assemblyName, IReadOnlyList<(string Path, string Text)> sources, IReadOnlyList<string> globalUsings, bool withSdkGenerators = false)` returns a `CSharpCompilation` (with `withSdkGenerators`, the output of `System.Text.RegularExpressions.Generator.dll` and `System.Text.Json.SourceGeneration.dll` is added first: both are loaded from `<dotnet root>/packs/Microsoft.NETCore.App.Ref/<the highest 10.* version>/analyzers/dotnet/cs`, the root being three directories above `typeof(object).Assembly.Location`, and run through `CSharpGeneratorDriver`; parse options: the Roslyn package's default language version, the symbols `NET`, `NETCOREAPP`, `NET10_0`, `NET5_0_OR_GREATER` to `NET10_0_OR_GREATER`, `RELEASE`; compilation options: a library, nullable enabled, unsafe allowed; references: every assembly of the test process's `TRUSTED_PLATFORM_ASSEMBLIES` except `Darkraise.Tests` itself and any assembly named as the compilation is (the sources under test are compiled, never referenced); the usings of `Microsoft.NET.Sdk`'s implicit set plus `globalUsings`, as one generated `global using` file) and throws `InvalidOperationException` naming the first error diagnostic when there is one. `Sites(CSharpCompilation, string namespaceName)` returns, in ordinal order of file path and then syntax order, one `CallSite(string Path, int Ordinal, string Signature)` per invocation that binds to a method of a type named `Assert` or `Record` in that namespace; `Ordinal` counts such invocations within the file from 0. `Count(…)` returns `(Signature, Uses)` in ordinal order of signature. A **signature** is the bound method's `OriginalDefinition` printed as `<Type>.<Method>[<type parameters>](<parameter types>)`: C# keywords for special types, other types qualified by namespace except a type declared in `Xunit`, `Xunit.Sdk` or `Darkraise.Testing`, which is printed without its namespace (so counterpart types compare equal), `params`/`ref`/`out`/`in` kept, no parameter names, no nullable annotations, the containing type without its namespace. The README's census table (`## Assertion census` in `src/Darkraise.Testing/README.md`) has the columns `Overload`, `Core suite uses`, `Slice uses`, `Status`; `Overload` holds the signature in a code span, and `Status` is `pending`, `implemented` or `excluded: <reason>`.

**C10. Differential cases.** `tests/Darkraise.Tests/Testing/Assertions/DifferentialCase.cs`: `sealed record DifferentialCase(string Overload, string Name, bool ExpectPass, Action Xunit, Action Framework)`; `Overload` is a C9 signature. `static partial class DifferentialCases`: one `static IReadOnlyList<DifferentialCase>` property per family file (`Basic` in `BasicCases.cs`, `Equality`, `Collections`, `Strings`, `Ranges`, `Types`, `Exceptions` likewise) and, in `DifferentialCase.cs`, `All`, the concatenation of the lists that exist so far (each task that adds a list adds it to `All`). `Differential.Outcome(Action)` (`static class Differential`, also in `DifferentialCase.cs`) returns `Pass` when the action returns, `Skip` when it throws an exception whose type is named `SkipException`, else `Fail`.

**C11. The generator.** `Darkraise.Testing.Generators.TestRegistryGenerator` (`[Generator] public sealed class`, an `IIncrementalGenerator`, the project's only public type) matches attributes by symbol: `Darkraise.Testing.FactAttribute` and types derived from it. It emits, in the global namespace, `internal static class DarkraiseTestRegistry` with `public static List<TestCase> Build()` and, for a compilation whose output kind is an application and that has no entry point, `internal static class DarkraiseTestProgram` with `private static async Task<int> Main(string[] args)`, which awaits `TestHost.RunAsync(args, DarkraiseTestRegistry.Build())`, calls `Environment.Exit(4)` when the code is 4, and returns the code. Ids: `<Namespace>.<Class>.<Method>`, and `<Namespace>.<Class>.<Method>[<row>]` for a theory row, rows numbered from 0 across the method's data attributes in declaration order. Display name: the attribute's `DisplayName`, else the id without its row suffix; a theory row appends `(<arguments>)`, each formatted as C8 formats a value, separated by `, `. Group: the class's full name. Order: classes in ordinal order of full name; methods in source order, a partial class's files in ordinal order of path, an inherited method before the class's own. Diagnostics, all errors: `DRTEST001` generic test method; `DRTEST002` open generic test class that is not abstract; `DRTEST003` `params` parameter; `DRTEST004` `async void`; `DRTEST005` a test method or class the registry cannot reach (private, protected or private protected; an internal one is a case); `DRTEST006` a constructor parameter other than `ITestOutputHelper`, or more than one public constructor; `DRTEST007` two test methods of one class with the same name; `DRTEST008` a `[Theory]` with no data attribute; `DRTEST009` an `[InlineData]` row whose count or types do not fit; `DRTEST010` a `[MemberData]` member that is missing, not static or of an unsupported type; `DRTEST011` a return type other than `void`, `Task` or `ValueTask`; `DRTEST012` a `[Fact]` method with parameters. When no method of the compilation carries a matching attribute the generator emits nothing: no registry, no `Main`, no diagnostic.

**C12. The fixture app.** `tests/Darkraise.Testing.Fixture/Darkraise.Testing.Fixture.csproj`: assembly `darkraise-testing-fixture`, `OutputType` `Exe`, `net10.0`, `<Using Include="Darkraise.Testing" />`, the two framework references as C13 writes them; in the `/tests/` folder of the solution; referenced by `tests/Darkraise.Tests/Darkraise.Tests.csproj` so the build copies its executable beside the tests, as `Darkraise.Tests.AskpassHost` is. Its tests carry the trait `Kind`, one class per kind in namespace `Darkraise.Testing.Fixture`, named so that their ordinal order is the order of this list (the registry order the containment tests rely on): `pass` (`Kind01Pass`, three tests), `fail` (`Kind02Fail`, one), `skip` (`Kind03Skip`, one by `Skip =`, one by `Assert.Skip`), `cancel` (`Kind04Cancel`, awaits its token, `Timeout = 1000`), `block` (`Kind05Block`, blocks its thread for ever, `Timeout = 1000`), `block-foreground` (`Kind06BlockForeground`, starts a foreground thread that never ends, then blocks, `Timeout = 1000`), `failfast` (`Kind07FailFast`, calls `Environment.FailFast`), `slow` (`Kind08Slow`, awaits its token for up to 60 s), `readme` (`Kind09Readme`, Task 22), `after` (`Kind10After`, three passing tests).

**C13. The slice project.** `tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj`, complete:

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
    <AssemblyName>darkraise-core-tests</AssemblyName>
    <RootNamespace>Darkraise.Tests</RootNamespace>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <AllowUnsafeBlocks>true</AllowUnsafeBlocks>
    <IsPackable>false</IsPackable>
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
    <AnalysisLevel>latest-recommended</AnalysisLevel>
    <IsAotCompatible>true</IsAotCompatible>
    <PublishAot>true</PublishAot>
    <!-- CA1707: Method_Scenario_Result names; CA1861: literal arrays in assertions. -->
    <NoWarn>$(NoWarn);CA1707;CA1861</NoWarn>
  </PropertyGroup>
  <ItemGroup>
    <Using Include="Darkraise.Testing" />
  </ItemGroup>
  <ItemGroup>
    <ProjectReference Include="../../src/Darkraise/Darkraise.csproj" />
    <ProjectReference Include="../../src/Darkraise.Testing/Darkraise.Testing.csproj" />
    <ProjectReference Include="../../src/Darkraise.Testing.Generators/Darkraise.Testing.Generators.csproj" OutputItemType="Analyzer" ReferenceOutputAssembly="false" />
  </ItemGroup>
</Project>
```

It is in the `/tests/` folder of the solution after `Darkraise.AotTests`. `src/Darkraise/Darkraise.csproj` grants `<InternalsVisibleTo Include="darkraise-core-tests" />` beside its other grants (Task 7 adds it). The slice's location is one constant: `SliceSources.Directories` in `tests/Darkraise.Tests/Testing/Census/SliceSources.cs`, relative to the repository root: `tests/Darkraise.Tests/IO` and `tests/Darkraise.Tests/Text` until Task 18, `tests/Darkraise.Core.Tests` after it.

## Assumptions (evidence)

- The riskiest assumption (a reflection-free `Assert` matches xUnit's pass or fail and its overload binding): unverified — Task 1 verifies it. Task 1 builds the census of bound overloads; Tasks 2 to 7 finish the verification (the differential tests of A13, the binding test of A32), and no other layer is built before Task 7 is complete.
- The slice is 24 files using 19 assertion methods, 19 `[Theory]`, 84 `[InlineData]`, 3 `[MemberData]` over `TheoryData` methods, `Record.Exception`, one `IDisposable` class, and no `[Trait]`, `[Collection]`, `ITestOutputHelper`, `TestContext`, `IAsyncLifetime`, `Skip`, `DisplayName` or `Timeout`: `rg -c` over `tests/Darkraise.Tests/IO` and `tests/Darkraise.Tests/Text`, 2026-11-30. `HtmlFixture`, its one internal helper, is used only inside the slice (`rg -l HtmlFixture tests`, 2026-11-30).
- The SDK on the dev host is 10.0.404 and its compiler is Roslyn 5.9.0 (`strings -el <dotnet>/sdk/10.0.404/Roslyn/bincore/Microsoft.CodeAnalysis.CSharp.dll`, 2026-11-30); `Microsoft.CodeAnalysis.CSharp` 5.0.0 is in the NuGet cache. Which 5.x package versions nuget.org holds: unverified — Task 1 verifies it and sets `RoslynTestVersion` to the newest stable one not above the SDK's compiler. The spec's "5.0.x" names the first such release; the ruling it records asks for the release that carries the SDK's compiler.
- The test process's `TRUSTED_PLATFORM_ASSEMBLIES` lists the xUnit assemblies, `Darkraise.dll` and `Darkraise.Testing.dll` under the Microsoft Testing Platform host: unverified — Task 1 verifies it (its tests compile against that list), and falls back to the `.dll` files of `AppContext.BaseDirectory` for any it lacks.
- xUnit's `--list-tests` lists one line per theory row for the slice's data (all rows are serializable primitives), so its count is comparable with `--list`: unverified — Task 18 verifies it when it records the counts; a difference is reconciled there by counting xUnit's rows from the executed total instead.
- `tests/Darkraise.Tests/Darkraise.Tests.csproj` already references executables it starts as child processes (`Darkraise.Tests.AskpassHost`), and `tests/Darkraise.Tests/Aot/aot-matrix.acceptance.cs::a3_results_are_read_by_ci_summary_with_the_same_totals` already runs `tools/ci-summary.py` from a test: read 2026-11-30.
- The Windows job of `ci.yml` builds the whole solution (`dotnet build "Darkraise Framework.slnx"`), so a project in the solution is built before `tools/test.sh --no-build` runs: `.github/workflows/ci.yml` lines 75-80, 2026-11-30.
- The Integration check pushes the branch: the owner's standing rule (`CLAUDE.md`, Standing Rules: a `feat/**` branch may be pushed for CI with `ALLOW_PUSH=1`) and spec decision 9 (pushed once, at the epic's end).
- Decided here, where the spec left the detail open: a duplicate id is exit code 1 with nothing run (the spec says only that it fails the run); a case cancelled by the run's own early end that throws `OperationCanceledException` is `NotRun`, not `Failed` (it did not complete, and its test did not fail); `TestRunOptions.ProgramName` exists so `darkraise-aot` keeps the `darkraise-aot:` prefix of its messages; `DRTEST011` (return type) and `DRTEST012` (a fact with parameters) are added so that no attributed method is dropped silently; an Exe project with no test method gets no generated `Main` and fails with the compiler's CS5001.
- Ruling (`dforge:judge-opus`, 2026-11-30): the spec's last listed generator error, "a `[CollectionDefinition]` property the generator does not know", has no diagnostic. `CollectionDefinitionAttribute` is sealed with the one property `DisableParallelization`, so the C# compiler rejects any other named argument before the generator runs; A17 is met for every shape that can be written.
- Ruling (`dforge:judge-opus`, 2026-11-30): `TestRunOptions.Banner` exists so `darkraise-aot` keeps an empty output when its results path cannot be written (C3, C4, Task 19).
- Plan review round 1 scored executability 13 and coherence 13 (borderline). Decision: its five Important findings and its Minor ones are fixed in place and no second round runs, because none was Critical and no score was 8 or below. One Minor finding is accepted as it is: between Task 17's commit and Task 18's, `tools/test.sh --project core` names a project that does not exist yet; nothing runs the script between the two commits (it is a Windows tool, and CI runs once at the epic's end), and A41 needs the change in place at the move commit.
- Six files of the core suite need a source generator's output (`[GeneratedRegex]` in `Aot/AotProjectGuard.cs`, `Data/Aot/ProjectGuard.cs`, `Data/Aot/data-aot-test-app.acceptance.cs` and `Games/DontStarve/Lua/DstAssetManifestCorpusTests.cs`; a `JsonSerializerContext` in `Settings/SettingsStoreTests.cs`), so the whole-suite census compiles with `withSdkGenerators` (C9); no slice file needs one: `rg -l "GeneratedRegex|JsonSerializable|LibraryImport" tests/Darkraise.Tests`, 2026-11-30. The two generator assemblies are in `/usr/local/share/dotnet/packs/Microsoft.NETCore.App.Ref/10.0.15/analyzers/dotnet/cs` on the dev host (`ls`, 2026-11-30). That they load and run under the Roslyn package of `RoslynTestVersion`: unverified — Task 1 verifies it (`Write_the_core_suite_census` requires a compilation with no error).
- `tests/Darkraise.Tests/Darkraise.Tests.csproj` has `<Using Include="Xunit" />`; 16 of the 24 slice files also carry their own `using Xunit;` line and 8 rely on the global one (`rg -c '^using Xunit;'`, 2026-11-30). The slice's other usings are all namespaces of the `Darkraise` assembly or of .NET, and it reads no repository file and uses no reflection (`rg` over the two folders, 2026-11-30).
- A13 asks for a passing and a failing input per census row. Three kinds of row cannot have both and are held another way (Task 7's completeness test says how): `Assert.Fail` always fails, so its rows need a failing case only; `Assert.Skip`, `SkipWhen` and `SkipUnless` skip, and `Skip_assertions_skip_on_both_sides` holds them; a `Record` method neither passes nor fails, and `RecordTests.cs` compares what it returns with xUnit's.
- File counts in the Evaluation lines count file shapes: the partial files of `Assert`, the test files of one folder and the lines that register a project (solution, gate list, a reference) are one shape each.

## Task index

1. Call-site census tool
2. Project skeletons and the census table
3. Assertion core and scalar equality
4. Collection assertions and collection equality
5. String, range, type and exception assertions
6. Authoring attributes and theory data
7. Slice binding test and census completeness
8. Runner: cases, scheduling, outcomes, console lines
9. Runner: timeouts, early end, cancellation
10. The journal
11. TRX and JUnit reports
12. Command line and exit codes
13. Generator: registry, facts, lifetime, entry point
14. Generator: theories, traits, collections, inheritance
15. Generator diagnostics
16. Fixture app and containment tests
17. The second core host in tools/test.sh
18. Move the slice to tests/Darkraise.Core.Tests
19. darkraise-aot on the runner
20. Workflow steps
21. Measuring against xUnit
22. Documentation

---

### Task 1: Call-site census tool

**Files:**
- Modify: `tests/Directory.Build.props` (the property RoslynTestVersion)
- Modify: `tests/Darkraise.Tests/Darkraise.Tests.csproj` (the Roslyn package reference of C1)
- Create: `tests/Darkraise.Tests/Testing/Census/CallSiteCensus.cs`
- Test: `tests/Darkraise.Tests/Testing/Census/CallSiteCensusTests.cs`

**Interfaces:**
- Consumes: nothing.
- Produces: C9 (`CallSiteCensus`, the signature format), `RoslynTestVersion`.

**Depends on:** none
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 0 = 5

- [ ] **Step 1: Write the failing test**

Each test compiles a snippet that declares its own `namespace Probe { static class Assert { public static void Equal<T>(T a, T b) {} public static void Equal(string a, string b, bool ignoreCase = false) {} } static class Record { public static System.Exception? Exception(System.Action a) => null; } }`.

- `tests/Darkraise.Tests/Testing/Census/CallSiteCensusTests.cs::A_call_is_counted_under_its_original_definition` (unit): given a method body calling `Probe.Assert.Equal(1, 2)`, `Probe.Assert.Equal(3L, 4L)` and `Probe.Assert.Equal("a", "b")`, asserts `CallSiteCensus.Count(compilation, "Probe")` is exactly `[("Assert.Equal(string, string, bool)", 1), ("Assert.Equal<T>(T, T)", 2)]`; fails today because `CallSiteCensus` does not exist.
- `…::Record_calls_are_counted` (unit): given `Probe.Record.Exception(() => { })`, asserts one entry `Record.Exception(System.Action)` with 1 use; fails today for the same reason.
- `…::Sites_are_in_path_then_syntax_order_with_ordinals_per_file` (unit): given two sources `b.cs` (two calls) and `a.cs` (one call), asserts `Sites` returns the paths `a.cs`, `b.cs`, `b.cs` with ordinals 0, 0, 1; fails today for the same reason.
- `…::A_call_outside_the_namespace_is_not_a_site` (unit): given a call to a method `Other.Assert.Equal`, asserts `Sites(compilation, "Probe")` is empty; fails today for the same reason.
- `…::A_compilation_with_an_error_is_refused` (unit): given a source with an undeclared identifier, asserts `Compile` throws `InvalidOperationException` whose message contains `CS0103`; fails today for the same reason.
- `…::The_package_parses_the_builds_language_version` (unit): asserts `LanguageVersionFacts.MapSpecifiedToEffectiveVersion(LanguageVersion.Default) >= LanguageVersion.CSharp14`; fails today because the suite does not reference Roslyn.
- `…::The_references_hold_xunit_and_core` (unit): given `Compile("x", [("a.cs", "class C { void M() { Xunit.Assert.True(true); _ = typeof(Darkraise.IO.ByteSource); } }")], [])`, asserts it returns without throwing; fails today for the same reason.
- `…::Write_the_core_suite_census` (integration): skipped with `Assert.SkipUnless` unless `DARKRAISE_TESTING_CENSUS` names a file; with it, compiles every `.cs` file under `tests/Darkraise.Tests` (outside `bin` and `obj`) as assembly `Darkraise.Tests` with the global using `Xunit` and `withSdkGenerators` (the compilation has no error, or `Compile` throws), and writes one line per `Count(compilation, "Xunit")` entry: signature, uses, and the uses in files under the `IO` and `Text` folders, tab-separated; asserts the file has at least 19 lines; fails today because `CallSiteCensus` does not exist.

- [ ] **Step 2: Run the tests to verify they fail**

Run: `XUNIT(FullyQualifiedName~Darkraise.Tests.Testing.Census.)`
Expected: the build fails with CS0246 (`CallSiteCensus`, `Microsoft.CodeAnalysis`).

- [ ] **Step 3: Implement**

1. Find the SDK compiler's version (`dotnet --version`, then `strings -el "$(dirname "$(readlink -f "$(command -v dotnet)")")/sdk/<version>/Roslyn/bincore/Microsoft.CodeAnalysis.CSharp.dll" | rg -m1 '^[0-9]+\.[0-9]+\.[0-9]+'`) and the published package versions (`curl -s https://api.nuget.org/v3-flatcontainer/microsoft.codeanalysis.csharp/index.json`). Set `<RoslynTestVersion>` in `tests/Directory.Build.props` to the newest stable version not above the compiler's, with a one-line comment giving the reason (overload resolution must match the build's compiler).
2. Add the package reference to `Darkraise.Tests.csproj`.
3. Write `CallSiteCensus` as C9 states. A reduced extension method or a constructed generic method is counted under its `OriginalDefinition`. An invocation whose symbol is null is an error of the compilation and is already refused by `Compile`. With `withSdkGenerators`, load the two generator assemblies with `Assembly.LoadFrom`, create every public or internal type that carries `[Generator]` (reflection is allowed in the xUnit suite), and run them with `CSharpGeneratorDriver.Create(…).RunGeneratorsAndUpdateCompilation` before the error check; a pack directory or assembly that is missing throws `InvalidOperationException` naming the path.
4. The repository root is found as `tests/Darkraise.Tests/Aot/AotProjectTests.cs::RepositoryRoot` finds it; move that helper to an internal static class both can call if it is private.

- [ ] **Step 4: Run the tests to verify they pass**

Run: `XUNIT(FullyQualifiedName~Darkraise.Tests.Testing.Census.)`, then the same command with `DARKRAISE_TESTING_CENSUS="$PWD/.dforge/census.tsv"` exported inside the `bash -c` string.
Expected: PASS both times (`Write_the_core_suite_census` skipped in the first); `.dforge/census.tsv` exists and its third column sums to the slice's call count (above 1,000).

- [ ] **Step 5: Commit**

```bash
csharpier format tests/Darkraise.Tests/Testing/Census
git add tests/Directory.Build.props tests/Darkraise.Tests/Darkraise.Tests.csproj tests/Darkraise.Tests/Testing/Census tests/Darkraise.Tests/Aot
git commit -m "test(testing): add the assertion call-site census"
```

### Task 2: Project skeletons and the census table

**Files:**
- Create: `src/Darkraise.Testing/Darkraise.Testing.csproj`
- Create: `src/Darkraise.Testing/.editorconfig`
- Create: `src/Darkraise.Testing/README.md`
- Create: `src/Darkraise.Testing.Generators/Darkraise.Testing.Generators.csproj`
- Create: `src/Darkraise.Testing.Generators/.editorconfig`
- Create: `src/Darkraise.Testing.Generators/AnalyzerReleases.Shipped.md`
- Create: `src/Darkraise.Testing.Generators/AnalyzerReleases.Unshipped.md`
- Modify: `Darkraise Framework.slnx`
- Modify: `tools/gates/src-projects.txt`
- Modify: `tests/Darkraise.Tests/Darkraise.Tests.csproj`
- Modify: `tests/Darkraise.Tests/Aot/AotProjectTests.cs`
- Test: `tools/tests/test_testing_framework_acceptance.py`

**Interfaces:**
- Consumes: C9 (the census file Task 1 wrote, `.dforge/census.tsv`).
- Produces: C1 (both projects, their registration), the README's `## Assertion census` table of C9.

**Depends on:** Task 1
**Evaluation:** files 2 - spec 1 - coupling 2 - risk 0 = 5

- [ ] **Step 1: Write the failing test**

- `tools/tests/test_testing_framework_acceptance.py::test_a1_the_two_projects_have_their_settings` (unit): given the two project files, asserts `Darkraise.Testing.csproj` has `TargetFramework` `net10.0`, no `PackageReference` and no `ProjectReference` element, and `IsAotCompatible`, `TreatWarningsAsErrors` equal to `true` and `AnalysisLevel` equal to `latest-recommended`; that `Darkraise.Testing.Generators.csproj` has `TargetFramework` `netstandard2.0` and that each of its `PackageReference`s has the `Include` and `Version` of one in `src/Darkraise.Win32UI.Generators/Darkraise.Win32UI.Generators.csproj`; that both paths are `Project` entries of `Darkraise Framework.slnx` and lines of `tools/gates/src-projects.txt`; fails today because the files do not exist.
- `…::test_a2_no_other_src_project_references_the_framework` (unit): asserts no `src/**/*.csproj` other than the two contains the text `Darkraise.Testing`; and a planted temporary project text containing `<ProjectReference Include="../Darkraise.Testing/Darkraise.Testing.csproj" />` is reported by the same check function; fails today because the test file does not exist.
- `…::test_a18_the_xunit_suite_never_runs_the_generator` (unit): asserts `tests/Darkraise.Tests/Darkraise.Tests.csproj` references both projects and that neither reference carries `OutputItemType`; fails today because the references do not exist.
- `…::test_a27_cs1591_is_an_error_in_both_folders` (unit): asserts each folder's `.editorconfig` holds `dotnet_diagnostic.CS1591.severity = error` under `[*.cs]` and each project sets `GenerateDocumentationFile` to `true`; fails today because the files do not exist.
- `…::test_the_census_table_is_well_formed` (unit): asserts the README has a `## Assertion census` table with the four columns of C9, at least 19 rows, every `Status` one of `pending`, `implemented` or `excluded: <non-empty reason>`, and that no row with `Slice uses` above 0 is excluded; fails today because the README does not exist.
- Extend `tests/Darkraise.Tests/Aot/AotProjectTests.cs::Neither_assembly_switches_trim_or_aot_warnings_off`: the same `AotProjectGuard.SettingProblems` and `SourceProblems` sweep also covers `src/Darkraise.Testing/Darkraise.Testing.csproj` and every `.cs` file under `src/Darkraise.Testing`; fails today because that project file does not exist (the sweep throws on the missing file).

- [ ] **Step 2: Run the tests to verify they fail**

Run: `TOOLS(test_testing_framework_acceptance.py)`
Expected: FAIL, each test with a missing file.

- [ ] **Step 3: Implement**

1. Create the two project files and the two `.editorconfig` files exactly as C1 gives them. The two `AnalyzerReleases` files copy the headers of `src/Darkraise.Win32UI.Generators/AnalyzerReleases.*.md` with no rule rows.
2. Add the solution entries, the two gate lines in C1's order, and the two plain `ProjectReference`s in `Darkraise.Tests.csproj`.
3. Write `README.md` with a title, one paragraph saying what the module is, and `## Assertion census`: a sentence giving the date and the commit the census was taken at, then the table built from `.dforge/census.tsv`, one row per line in its order. Set `Status` to `excluded: not in the surface of spec §3.3` for a row whose method name is outside the assertion and helper names of spec §3.3 and whose slice uses are 0; every other row is `pending`. A row outside those names with slice uses above 0 is the blocked item of Global Constraints.
4. Check that CS1591 fires: add a public class without a comment to `src/Darkraise.Testing`, build the project, see error CS1591, and remove the class.

- [ ] **Step 4: Run the tests to verify they pass**

Run: `TOOLS(test_testing_framework_acceptance.py)`, then `git ls-files 'src/*.csproj' | LC_ALL=C sort | diff - tools/gates/src-projects.txt` after `git add`, then `XUNIT(FullyQualifiedName~Darkraise.Tests.Aot.AotProjectTests)`.
Expected: PASS; the `diff` prints nothing.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise.Testing src/Darkraise.Testing.Generators "Darkraise Framework.slnx" tools/gates/src-projects.txt tests/Darkraise.Tests tools/tests/test_testing_framework_acceptance.py
git commit -m "feat(testing): add the two framework projects"
```

### Task 3: Assertion core and scalar equality

**Files:**
- Create: `src/Darkraise.Testing/AssertionFailedException.cs`
- Create: `src/Darkraise.Testing/SkipException.cs`
- Create: `src/Darkraise.Testing/Assert.cs`
- Create: `src/Darkraise.Testing/Assert.Equality.cs`
- Create: `src/Darkraise.Testing/Internal/ValueFormatter.cs`
- Modify: `src/Darkraise.Testing/README.md` (the status of the rows this task implements)
- Test: `tests/Darkraise.Tests/Testing/Assertions/DifferentialCase.cs`
- Test: `tests/Darkraise.Tests/Testing/Assertions/DifferentialTests.cs`
- Test: `tests/Darkraise.Tests/Testing/Assertions/BasicCases.cs`
- Test: `tests/Darkraise.Tests/Testing/Assertions/EqualityCases.cs`
- Test: `tests/Darkraise.Tests/Testing/Assertions/FailureMessageTests.cs`

**Interfaces:**
- Consumes: C1, the README census rows (C9).
- Produces: C7 (`Assert` as a partial class, `AssertionFailedException`, `SkipException`), C8 (messages, `ValueFormatter`), C10 (the differential case type and the `Basic` and `Equality` lists).

**Depends on:** Task 2
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

This task implements the census rows of `True`, `False`, `Null`, `NotNull`, `Same`, `NotSame`, `Fail`, `Skip`, `SkipWhen`, `SkipUnless`, and the rows of `Equal` and `NotEqual` whose first parameter is not a collection shape (an array, a span, a memory, an `IEnumerable`, a set or a dictionary): the generic `T` overloads, the string overloads with their options, the numeric overloads with a precision or tolerance, and the date overloads, each only if the census holds it.

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Testing/Assertions/DifferentialTests.cs::Every_case_agrees_with_xunit` (unit, a theory over the indexes of `DifferentialCases.All`): given a case, asserts `Differential.Outcome(case.Xunit)` equals `Pass` when `ExpectPass` and `Fail` otherwise, and that `Differential.Outcome(case.Framework)` equals the xUnit outcome; fails today because `Darkraise.Testing.Assert` does not exist.
- `…::Skip_assertions_skip_on_both_sides` (unit): given `X.Skip("r")` and `D.Skip("r")`, `SkipWhen(true, "r")`, `SkipUnless(false, "r")`, asserts both outcomes are `Skip`, that `D.Skip("r")` throws `Darkraise.Testing.SkipException` with the message `r`, and that `SkipWhen(false, …)` and `SkipUnless(true, …)` return on both sides; fails today for the same reason.
- `tests/Darkraise.Tests/Testing/Assertions/BasicCases.cs` and `EqualityCases.cs` hold the lists `DifferentialCases.Basic` and `DifferentialCases.Equality`: for every census row this task implements, at least one case with `ExpectPass` true and one with it false, and for the `Equal` and `NotEqual` rows also: a null against a non-null, two nulls, two boxed numbers of different types under an `object`-typed call, a `double` `NaN` against itself, and for a string overload two strings equal under the current culture but not ordinally (`"\u00e9"` against `"e\u0301"`) and two differing only in case.
- `tests/Darkraise.Tests/Testing/Assertions/FailureMessageTests.cs::Equal_names_the_expected_and_the_actual_value` (unit): given `D.Equal(1, 2)`, asserts it throws `AssertionFailedException` whose message is exactly `Assert.Equal() Failure: Values differ\nExpected: 1\nActual:   2`; fails today because the type does not exist.
- `…::Equal_over_strings_names_the_first_differing_index` (unit): given `D.Equal("abcd", "abXd")`, asserts the message is exactly `Assert.Equal() Failure: Strings differ at index 2\nExpected: "abcd"\nActual:   "abXd"`; fails today for the same reason.
- `…::Values_are_formatted_without_reflection` (unit, a theory): given `ValueFormatter.Format` of `null`, `"a\"b\n"`, `'c'`, `1.5` under the culture `de-DE`, `new[] { 1, 2, 3, 4, 5, 6 }` and an object whose `ToString()` returns `custom`, asserts `null`, `"a\"b\n"` with the quote and line end escaped as C8 states, `'c'`, `1.5`, `[1, 2, 3, 4, 5, ...]` and `custom`; fails today for the same reason.

- [ ] **Step 2: Run the tests to verify they fail**

Run: `XUNIT(FullyQualifiedName~Darkraise.Tests.Testing.Assertions.)`
Expected: the build fails with CS0234 or CS0246 for `Darkraise.Testing.Assert`.

- [ ] **Step 3: Implement**

1. For each row, first write its cases with the framework action throwing `NotImplementedException`, run the theory, and read xUnit's outcome for each input; set `ExpectPass` from that observation. Then implement the overload.
2. `Assert` is `public static partial class Assert`; each overload has the parameter list of its census row (types, order, optional parameters and their defaults) and the same return type as xUnit's. Equality of two `T` uses `EqualityComparer<T>.Default`, except where the observed xUnit outcome differs (for example boxed numbers of different types, or a `T` that is itself a sequence): there, follow xUnit's outcome with static type tests (`is IEnumerable`, numeric type switches), never reflection. A sequence met through a generic `T` overload is handed to the internal sequence comparison Task 4 writes; until then this task's cases do not include one.
3. `AssertionFailedException(string message) : Exception(message)` is public and sealed. `SkipException` as C2. `ValueFormatter` is internal, as C8.
4. Set the `Status` of every row implemented to `implemented` in the README.

- [ ] **Step 4: Run the tests to verify they pass**

Run: `XUNIT(FullyQualifiedName~Darkraise.Tests.Testing.Assertions.)`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise.Testing tests/Darkraise.Tests/Testing/Assertions
git add src/Darkraise.Testing tests/Darkraise.Tests/Testing/Assertions
git commit -m "feat(testing): add the core assertions"
```

### Task 4: Collection assertions and collection equality

**Files:**
- Create: `src/Darkraise.Testing/Assert.Collections.cs`
- Create: `src/Darkraise.Testing/Assert.Equality.Collections.cs`
- Create: `src/Darkraise.Testing/Internal/SequenceEquality.cs`
- Modify: `src/Darkraise.Testing/Assert.Equality.cs` (a sequence met through a generic overload)
- Modify: `src/Darkraise.Testing/README.md`
- Test: `tests/Darkraise.Tests/Testing/Assertions/CollectionCases.cs`
- Test: `tests/Darkraise.Tests/Testing/Assertions/FailureMessageTests.cs`

**Interfaces:**
- Consumes: C7, C8, C10 (Task 3's `Assert`, `ValueFormatter`, `DifferentialCase`, `DifferentialTests.cs::Every_case_agrees_with_xunit`).
- Produces: C7 (`Contains`, `DoesNotContain` over collections, `Single`, `Empty`, `NotEmpty`, `All`, `Collection`, `Superset`, and the collection-shape rows of `Equal` and `NotEqual`), `DifferentialCases.Collections`.

**Depends on:** Task 3
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Testing/Assertions/DifferentialTests.cs::Every_case_agrees_with_xunit` (unit): given the new list `DifferentialCases.Collections`, which joins `All`, asserts for each of its cases that `Differential.Outcome(case.Xunit)` is `Pass` when `ExpectPass` and `Fail` otherwise, and that `Differential.Outcome(case.Framework)` equals the xUnit outcome. For every census row this task implements, at least one passing and one failing case; for each collection-shape row of `Equal` and `NotEqual` also: equal contents in two different collection types, one differing element, a differing length, a null against an empty collection, nested sequences equal by content (`int[][]`), two sets with the same elements added in different orders, two dictionaries with the same pairs added in different orders and two differing in one value, and an `object[]` holding boxed numbers of different types. Each new row's cases fail today because the framework overload does not exist (the call does not compile, or binds a generic overload and disagrees with xUnit).
- `tests/Darkraise.Tests/Testing/Assertions/FailureMessageTests.cs::Equal_over_sequences_names_the_first_differing_index` (unit): given `D.Equal(new[] { 1, 2, 3, 4 }, new[] { 1, 2, 9, 4 })`, asserts the message is exactly `Assert.Equal() Failure: Sequences differ at index 2\nExpected: [1, 2, 3, ...]\nActual:   [1, 2, 9, ...]`; fails today because the collection overload does not exist.
- `…::Single_returns_its_element` (unit): given `D.Single(new[] { 7 })`, asserts it returns 7, and that `D.Single(new[] { 1, 2 })` and `D.Single(Array.Empty<int>())` throw `AssertionFailedException` whose first line starts with `Assert.Single() Failure:`; fails today for the same reason.

- [ ] **Step 2: Run the tests to verify they fail**

Run: `XUNIT(FullyQualifiedName~Darkraise.Tests.Testing.Assertions.)`
Expected: the build fails, or `Every_case_agrees_with_xunit` fails for the new rows.

- [ ] **Step 3: Implement**

1. For each row, first write its cases with the framework action throwing `NotImplementedException`, run the theory, read xUnit's outcome for each input and set `ExpectPass` from that observation; then implement the overload.
2. `SequenceEquality` (internal) compares two sequences element by element; an element that is itself a sequence (and not a string) is compared the same way; a set is compared as a set and a dictionary as a dictionary where xUnit does so; the fallback for a sequence known only as `object` is non-generic `IEnumerable` enumeration. It reports the first differing index for C8's message.
3. Give each collection-shape overload the parameter list of its census row. Where two overloads would otherwise be ambiguous for an argument shape the census binds (arrays against spans, `IEnumerable<T>` against `T`), rank them with `[OverloadResolutionPriority]` so the call binds as xUnit's does; Task 7's binding test is the check.
4. Set the rows' `Status` to `implemented` in the README.

- [ ] **Step 4: Run the tests to verify they pass**

Run: `XUNIT(FullyQualifiedName~Darkraise.Tests.Testing.Assertions.)`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise.Testing tests/Darkraise.Tests/Testing/Assertions
git add src/Darkraise.Testing tests/Darkraise.Tests/Testing/Assertions
git commit -m "feat(testing): add the collection assertions"
```

### Task 5: String, range, type and exception assertions

**Files:**
- Create: `src/Darkraise.Testing/Assert.Strings.cs`
- Create: `src/Darkraise.Testing/Assert.Ranges.cs`
- Create: `src/Darkraise.Testing/Assert.Types.cs`
- Create: `src/Darkraise.Testing/Assert.Exceptions.cs`
- Create: `src/Darkraise.Testing/Record.cs`
- Modify: `src/Darkraise.Testing/README.md`
- Test: `tests/Darkraise.Tests/Testing/Assertions/StringCases.cs`
- Test: `tests/Darkraise.Tests/Testing/Assertions/RangeCases.cs`
- Test: `tests/Darkraise.Tests/Testing/Assertions/TypeCases.cs`
- Test: `tests/Darkraise.Tests/Testing/Assertions/ExceptionCases.cs`
- Test: `tests/Darkraise.Tests/Testing/Assertions/RecordTests.cs`

**Interfaces:**
- Consumes: C7, C8, C10 (Task 3's `Assert`, `DifferentialCase`, `DifferentialTests.cs::Every_case_agrees_with_xunit`).
- Produces: C7 (the string overloads of `Contains` and `DoesNotContain`, `StartsWith`, `EndsWith`, `Matches`, `DoesNotMatch`, `InRange`, `NotInRange`, `IsType`, `IsNotType`, `IsAssignableFrom`, `Throws`, `ThrowsAny`, `ThrowsAsync`, `ThrowsAnyAsync`, `Record.Exception`, `Record.ExceptionAsync`), the `Strings`, `Ranges`, `Types` and `Exceptions` lists.

**Depends on:** Task 3
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Testing/Assertions/DifferentialTests.cs::Every_case_agrees_with_xunit` (unit): given the four new lists `Strings`, `Ranges`, `Types` and `Exceptions`, which join `All`, asserts for each of their cases that `Differential.Outcome(case.Xunit)` is `Pass` when `ExpectPass` and `Fail` otherwise, and that `Differential.Outcome(case.Framework)` equals the xUnit outcome. For every census row this task implements, at least one passing and one failing case, and also: for each string assertion, the pair `"\u00e9"` and `"e\u0301"` and a pair differing only in case, under each `StringComparison` overload the census holds; for `Throws<T>` and `ThrowsAny<T>`, an action that throws exactly `T`, one that throws a type derived from `T`, one that throws an unrelated type, and one that does not throw; for the asynchronous forms the same four through a `Func<Task>` that throws before and after its first `await` (a case's action blocks on the returned task); for `IsType<T>` an exact and a derived instance; for `InRange` both bounds. Each new row's cases fail today because the framework overload does not exist.
- `tests/Darkraise.Tests/Testing/Assertions/RecordTests.cs::Exception_returns_what_was_thrown_or_null` (unit): given `Darkraise.Testing.Record.Exception` over an action that throws an `InvalidOperationException` instance and one that does not throw, asserts it returns that same instance and `null`, as `Xunit.Record.Exception` does for the same actions; `ExceptionAsync` the same over a `Func<Task>`; fails today because `Record` does not exist.
- `…::Throws_returns_the_exception` (unit): given `D.Throws<ArgumentNullException>(() => ArgumentNullException.ThrowIfNull(null, "p"))`, asserts the returned exception's `ParamName` is `p`; fails today because the overload does not exist.

- [ ] **Step 2: Run the tests to verify they fail**

Run: `XUNIT(FullyQualifiedName~Darkraise.Tests.Testing.Assertions.)`
Expected: the build fails, or the new cases fail.

- [ ] **Step 3: Implement**

1. For each row, first write its cases with the framework action throwing `NotImplementedException`, run the theory, read xUnit's outcome for each input and set `ExpectPass` from that observation; then implement the overload. String comparison is ordinal exactly where the observed xUnit outcome is ordinal.
2. Each overload has the parameter list and return type of its census row (`Throws<T>` returns `T`; the asynchronous forms return `Task<T>`). `Throws<T>` requires the exact type, `ThrowsAny<T>` accepts a derived one; type tests use `is` and `GetType() == typeof(T)`.
3. `Record` is a public static class with the census's overloads.
4. Set the rows' `Status` to `implemented`. No row is left `pending` after this task, except a row Global Constraints lets be excluded, which gets its reason.

- [ ] **Step 4: Run the tests to verify they pass**

Run: `XUNIT(FullyQualifiedName~Darkraise.Tests.Testing.Assertions.)`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise.Testing tests/Darkraise.Tests/Testing/Assertions
git add src/Darkraise.Testing tests/Darkraise.Tests/Testing/Assertions
git commit -m "feat(testing): add string, type and throw assertions"
```

### Task 6: Authoring attributes and theory data

**Files:**
- Create: `src/Darkraise.Testing/Attributes/FactAttribute.cs`
- Create: `src/Darkraise.Testing/Attributes/TheoryAttribute.cs`
- Create: `src/Darkraise.Testing/Attributes/InlineDataAttribute.cs`
- Create: `src/Darkraise.Testing/Attributes/MemberDataAttribute.cs`
- Create: `src/Darkraise.Testing/Attributes/TraitAttribute.cs`
- Create: `src/Darkraise.Testing/Attributes/ITraitAttribute.cs`
- Create: `src/Darkraise.Testing/Attributes/CollectionAttribute.cs`
- Create: `src/Darkraise.Testing/Attributes/CollectionDefinitionAttribute.cs`
- Create: `src/Darkraise.Testing/IAsyncLifetime.cs`
- Create: `src/Darkraise.Testing/TheoryData.cs`
- Test: `tests/Darkraise.Tests/Testing/Authoring/AuthoringTests.cs`

**Interfaces:**
- Consumes: C1.
- Produces: C7 (the attributes, `ITraitAttribute`, `IAsyncLifetime`, `TheoryData<…>`); the attribute types stay in namespace `Darkraise.Testing` whatever their folder.

**Depends on:** Task 2
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 0 = 5

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Testing/Authoring/AuthoringTests.cs::Theory_data_yields_its_rows_in_order` (unit): given `new Darkraise.Testing.TheoryData<int, string> { { 1, "a" }, { 2, null! } }` and one more row through `Add(3, "c")`, asserts enumerating it as `IEnumerable<object?[]>` yields `[1, "a"]`, `[2, null]`, `[3, "c"]`; fails today because the type does not exist.
- `…::Theory_data_exists_for_one_to_eight_columns` (unit): given one instance of each arity from 1 to 8 with one row added, asserts each row's length equals its arity; fails today for the same reason.
- `…::A_fact_subclass_can_set_its_members` (unit): given a class deriving from `Darkraise.Testing.FactAttribute` whose constructor sets `Skip = "r"`, and one deriving from `TheoryAttribute`, asserts the first's `Skip` is `r`, that a new `FactAttribute` has `Skip` and `DisplayName` null and `Timeout` 0, and that `TheoryAttribute` derives from `FactAttribute`; fails today for the same reason.
- `…::Attribute_usage_allows_what_tests_write` (unit): asserts through `AttributeUsageAttribute` that `InlineData` and `Trait` allow multiple uses, `Trait` and `Collection` are valid on a class, `Trait` on a method too, and `Fact` only on a method; fails today for the same reason.
- `…::A_collection_definition_carries_its_flag` (unit): given `new CollectionDefinitionAttribute("X") { DisableParallelization = true }`, asserts `Name` is `X` and the flag is true; `new MemberDataAttribute("M") { MemberType = typeof(string) }` keeps both values; fails today for the same reason.

- [ ] **Step 2: Run the tests to verify they fail**

Run: `XUNIT(FullyQualifiedName~Darkraise.Tests.Testing.Authoring.)`
Expected: the build fails with CS0234 for the missing types.

- [ ] **Step 3: Implement**

1. The attributes exactly as C7 names them, each `sealed` except `FactAttribute` and `TheoryAttribute`; constructor arguments are exposed as get-only properties (`Name`, `Value`, `MemberName`, `Data`).
2. `TheoryData<…>`: eight sealed generic classes over one internal non-generic base that holds `List<object?[]>` and implements `IEnumerable<object?[]>`; `Add` boxes its arguments into one row. No reflection.

- [ ] **Step 4: Run the tests to verify they pass**

Run: `XUNIT(FullyQualifiedName~Darkraise.Tests.Testing.Authoring.)`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise.Testing tests/Darkraise.Tests/Testing/Authoring
git add src/Darkraise.Testing tests/Darkraise.Tests/Testing/Authoring
git commit -m "feat(testing): add attributes and theory data"
```

### Task 7: Slice binding test and census completeness

**Files:**
- Modify: `src/Darkraise/Darkraise.csproj` (the grant of C13)
- Create: `tests/Darkraise.Tests/Testing/Census/SliceSources.cs`
- Create: `tests/Darkraise.Tests/Testing/Census/BindingComparison.cs`
- Test: `tests/Darkraise.Tests/Testing/Census/SliceBindingTests.cs`
- Test: `tests/Darkraise.Tests/Testing/Census/CensusCompletenessTests.cs`

**Interfaces:**
- Consumes: C9 (`CallSiteCensus`, the README table), C10 (`DifferentialCases.All`), C7 (the whole authoring surface of Tasks 3 to 6).
- Produces: C13's `SliceSources.Directories` and the `darkraise-core-tests` grant; the gate of the riskiest assumption.

**Depends on:** Task 1, Task 3, Task 4, Task 5, Task 6
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Testing/Census/SliceBindingTests.cs::Every_call_site_binds_the_same_overload_under_both_frameworks` (integration): given every `.cs` file under `SliceSources.Directories`, compiled twice as assembly `darkraise-core-tests` (once with the global using `Xunit`, once with every line `using Xunit;` removed and the global using `Darkraise.Testing`), asserts `BindingComparison.Differences(Sites(a, "Xunit"), Sites(b, "Darkraise.Testing"))` is empty, each difference printed as `<path> call <ordinal>: <xunit signature> became <framework signature>`; fails today because `SliceSources` and `BindingComparison` do not exist.
- `…::The_slice_has_its_call_sites` (integration): asserts the first compilation has at least 1,000 call sites and both have the same number; fails today for the same reason.
- `…::A_changed_binding_is_reported` (unit): given two site lists that differ in one signature at one path and ordinal, and two of different lengths for one path, asserts `Differences` reports that one site, and the path with both counts; fails today for the same reason.
- `tests/Darkraise.Tests/Testing/Census/CensusCompletenessTests.cs::No_row_is_pending` (unit): given the README's census table, asserts no `Status` is `pending`, and every excluded row has slice uses 0 and one of the two reasons of Global Constraints; fails today if any row is still pending, and because the test's table reader does not exist.
- `…::Every_implemented_row_exists_with_xunits_parameter_list` (unit): given a compilation referencing both frameworks, asserts that for every implemented row the signature is printed (C9 format) by a method of `Xunit.Assert` or `Xunit.Record` and by a method of the same-named type of `Darkraise.Testing`, with equal return types once the namespace of framework types is removed; fails today for the same reason.
- `…::Every_implemented_row_has_a_passing_and_a_failing_case` (unit): asserts each implemented row's signature is the `Overload` of at least one `DifferentialCases.All` case with `ExpectPass` true and one with it false, and that no case names an `Overload` absent from the table. Three exemptions, by the signature's type and method name: an `Assert.Fail` row needs a failing case only; `Assert.Skip`, `Assert.SkipWhen` and `Assert.SkipUnless` rows need none (`Skip_assertions_skip_on_both_sides` holds them); a `Record.` row needs none (`RecordTests.cs` holds it). Fails today for the same reason.
- `…::Differential_cases_bind_the_overload_they_name` (integration): given the case files of `tests/Darkraise.Tests/Testing/Assertions` compiled with `CallSiteCensus.Compile`, asserts that inside each `new DifferentialCase("<signature>", …)` expression every call site of `Xunit` and every call site of `Darkraise.Testing` has that signature; fails today for the same reason.

- [ ] **Step 2: Run the tests to verify they fail**

Run: `XUNIT(FullyQualifiedName~Darkraise.Tests.Testing.Census.)`
Expected: the build fails with CS0103 for `SliceSources` and `BindingComparison`.

- [ ] **Step 3: Implement**

1. Add the `darkraise-core-tests` grant to `src/Darkraise/Darkraise.csproj`.
2. `SliceSources.Directories` as C13 gives it for now (`tests/Darkraise.Tests/IO`, `tests/Darkraise.Tests/Text`), with `Read()` returning `(Path, Text)` pairs, paths relative to the repository root with `/` separators.
3. `BindingComparison.Differences` pairs sites by path and ordinal.
4. Fix what the tests find: a slice call that binds differently is fixed in `Darkraise.Testing` (an overload added, a priority changed), never in the slice file. A case list labelled with the wrong overload is relabelled or rewritten so both sides bind it.
5. This task is the gate of the riskiest assumption: Task 8 starts only when every test of `Darkraise.Tests.Testing.Census.` and `Darkraise.Tests.Testing.Assertions.` passes. A slice call site that cannot be bound without reflection is the blocked item of Global Constraints.

- [ ] **Step 4: Run the tests to verify they pass**

Run: `XUNIT(FullyQualifiedName~Darkraise.Tests.Testing.)`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
csharpier format tests/Darkraise.Tests/Testing src/Darkraise.Testing
git add src/Darkraise/Darkraise.csproj src/Darkraise.Testing tests/Darkraise.Tests/Testing
git commit -m "test(testing): pin the slice's overload binding"
```

### Task 8: Runner: cases, scheduling, outcomes, console lines

**Files:**
- Create: `src/Darkraise.Testing/Running/TestCase.cs`
- Create: `src/Darkraise.Testing/Running/TestOutcome.cs`
- Create: `src/Darkraise.Testing/Running/TestResult.cs`
- Create: `src/Darkraise.Testing/Running/TestRunOptions.cs`
- Create: `src/Darkraise.Testing/Running/TestRunSummary.cs`
- Create: `src/Darkraise.Testing/Running/TestRunner.cs`
- Create: `src/Darkraise.Testing/Running/TestFailedException.cs`
- Create: `src/Darkraise.Testing/Running/Scheduler.cs`
- Create: `src/Darkraise.Testing/Running/RunWriter.cs`
- Create: `src/Darkraise.Testing/TestContext.cs`
- Create: `src/Darkraise.Testing/ITestOutputHelper.cs`
- Test: `tests/Darkraise.Tests/Testing/Running/SchedulingTests.cs`
- Test: `tests/Darkraise.Tests/Testing/Running/OutcomeTests.cs`
- Test: `tests/Darkraise.Tests/Testing/Running/ConsoleLineTests.cs`
- Test: `tests/Darkraise.Tests/Testing/Running/RunProbe.cs`

**Interfaces:**
- Consumes: C7 (`AssertionFailedException`, `SkipException`).
- Produces: C2 (every layer 1 type except `TestHost` and `TestCaseNames`; `TestRunOptions.JournalPath`, `ResultsPath` and `JUnitPath` exist and are not read yet), C3.

**Depends on:** Task 7
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 3 = 8
**Lenses:** lang-csharp, silent-failures

`RunProbe` is the tests' helper: it builds cases whose bodies record entry and exit under a lock, counts the bodies in progress, and can hold bodies at a gate the test opens. Every test passes `StringWriter`s and `TimeProvider.System` unless it says otherwise, and bounds every wait with a 30 s timeout that fails the test.

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Testing/Running/SchedulingTests.cs::Never_more_bodies_than_workers` (unit): given 40 cases in 40 groups held at a gate and `Workers = 3`, asserts exactly 3 bodies enter, no fourth enters within 300 ms, and after the gate opens the highest count in progress over the run is 3 and all 40 pass; fails today because `TestRunner` does not exist.
- `…::Cases_of_one_group_never_overlap_and_start_in_registry_order` (unit): given 30 cases in 3 groups interleaved in the registry and `Workers = 8`, asserts no two bodies of one group were in progress together and each group's start order is its registry order; fails today for the same reason.
- `…::Two_cases_naming_one_resource_never_overlap` (unit): given 20 cases in 20 groups, each naming resource `a` or `b` or both, `Workers = 8`, asserts no two bodies sharing a resource name were in progress together; fails today for the same reason.
- `…::A_case_waiting_for_a_resource_does_not_hold_back_a_free_one` (unit): given cases 1 and 2 naming resource `a` and case 3 naming none, `Workers = 2`, case 1 held at a gate, asserts case 3 starts while case 1 is held and case 2 does not; fails today for the same reason.
- `…::A_run_alone_case_overlaps_nothing_and_runs_after_the_rest` (unit): given 10 ordinary cases with two `RunsAlone` cases placed first and fifth in the registry, `Workers = 4`, asserts each run-alone body ran with a count in progress of 1, both started after every ordinary case had ended, in registry order; fails today for the same reason.
- `…::One_worker_starts_in_registry_order` (unit): given 25 cases in mixed groups and `Workers = 1`, asserts the start order equals the registry order; fails today for the same reason.
- `…::Workers_are_background_threads_and_awaits_resume` (unit): given a body that records `Thread.CurrentThread.IsBackground` and then awaits `Task.Yield()` and `Task.Delay(10)`, asserts the flag is true, the case passes and `SynchronizationContext.Current` inside the body is null; fails today for the same reason.
- `tests/Darkraise.Tests/Testing/Running/OutcomeTests.cs::Each_way_a_body_ends_has_its_outcome` (unit): given six cases — one returns, one throws `SkipException("why")`, one has `Skip = "off"` and a body that sets a flag, one throws `TestFailedException("m1\nm2")`, one throws `InvalidOperationException("boom")` after `await Task.Yield()`, one throws `AssertionFailedException("a")` — asserts the outcomes `Passed`, `Skipped` (message `why`), `Skipped` (message `off`, flag not set), `Failed` with the message exactly `m1\nm2`, `Failed` with a message whose first line is `System.InvalidOperationException: boom` followed by a stack trace line, `Failed` with a message whose first line is `a`; the summary counts are 1, 3, 2, 0 and `Results` is in registry order; fails today for the same reason.
- `…::Duplicate_ids_throw_before_any_body` (unit): given three cases of which the second and third share the id `x`, asserts `RunAsync` throws `ArgumentException` with the message `duplicate test id: x` and no body ran; fails today for the same reason.
- `…::The_context_belongs_to_the_case` (unit): given two cases on 2 workers that each write their id through `TestContext.Current.TestOutputHelper` before and after `await Task.Delay(20)`, asserts each result's `Output` is its own two lines, each ending with `\n`, and that `TestContext.Current` outside a run has a token that cannot be cancelled and a helper that accepts a line; fails today for the same reason.
- `…::The_runner_never_sets_the_culture` (unit): given the culture a new `Thread` reports and a case that records `CultureInfo.CurrentCulture` and `CurrentUICulture`, asserts they are equal; fails today for the same reason.
- `…::A_culture_a_test_sets_does_not_reach_the_next` (unit): given `Workers = 1`, a first case that sets `CultureInfo.CurrentCulture` to `tr-TR` (also after an `await`) and a second that records its culture, asserts the second sees the starting culture; fails today for the same reason.
- `tests/Darkraise.Tests/Testing/Running/ConsoleLineTests.cs::Default_output_is_failures_skips_and_the_result_line` (unit): given `Workers = 1`, a clock (`TimeProvider` subclass) whose `GetTimestamp` advances a quarter second per reading, and the cases pass `a`, fail `b` (display name `B`, `TestFailedException("l1\r\nl2")`), skip `c` (`why`), asserts the output is exactly `FAIL B 0.25 s\n  l1\n  l2\nskip c: why\nresult: 1 passed, 1 failed, 1 skipped\n`; fails today for the same reason.
- `…::Verbose_adds_a_pass_line` (unit): the same run with `Verbose`, asserts the output starts with `pass a 0.25 s\n`; fails today for the same reason.
- `…::The_banner_comes_first` (unit): given `Banner = "hello"` and one passing case whose body reads both writers, asserts the body sees an output of exactly `hello\n` and the whole output is `hello\nresult: 1 passed, 0 failed\n`; given the same banner and an empty case list, asserts the output is `hello\nresult: 0 passed, 0 failed\n`; given no banner, asserts the output does not start with a line end; fails today for the same reason.
- `…::The_start_line_is_flushed_before_the_body` (unit): given an error writer that records its text at each `Flush`, and a body that reads that record, asserts the body sees a flushed text ending with `start a\n`, and that a `Skip` reason case writes no `start` line; fails today for the same reason.
- `…::The_clock_is_read_as_the_contract_states` (unit): given a counting clock and 3 passing cases with `DefaultTimeout = TimeSpan.Zero`, asserts `GetUtcNow` was read exactly twice and `GetTimestamp` exactly 6 times; fails today for the same reason.
- `…::Blocks_of_one_event_are_never_interleaved` (unit): given 200 failing cases with three-line messages naming their id and `Workers = 8`, asserts every `FAIL <id>` line is followed at once by that id's three message lines; fails today for the same reason.

- [ ] **Step 2: Run the tests to verify they fail**

Run: `XUNIT(FullyQualifiedName~Darkraise.Tests.Testing.Running.)`
Expected: the build fails with CS0234 for `Darkraise.Testing.Running`.

- [ ] **Step 3: Implement**

1. The data types exactly as C2 states. `TestContext.Current` is backed by an `AsyncLocal<TestContext?>`.
2. `Scheduler` (internal) owns the state under one lock: the pending cases in registry order, the busy groups, the held resources, the count in progress. `options.Workers` dedicated background threads each ask it for the next case: the first pending ordinary case, in registry order, whose group is idle and whose resources are all free; it takes the group and all the resources at once. Run-alone cases are handed out only when no ordinary case is pending or in progress, one at a time, in registry order. A worker with nothing eligible waits on the lock's condition until a case ends.
3. A worker runs a case through `ExecutionContext.Run` on a captured copy of the context, so `TestContext.Current` and any ambient value the body sets stay with that case. It calls the body and waits for the returned `ValueTask` on its own thread. It installs no synchronization context.
4. Outcomes and messages as C2 states. `RunWriter` (internal) holds the one lock of C3 and writes whole events.
5. A case with a `Skip` reason is recorded without a worker calling its body. The summary is built after every worker has returned; `RunAsync` completes on a thread-pool thread and never blocks its caller's thread.
6. The token, `Timeout`, `DefaultTimeout` and the file options are accepted and not acted on yet (Tasks 9 to 11).

- [ ] **Step 4: Run the tests to verify they pass**

Run: `XUNIT(FullyQualifiedName~Darkraise.Tests.Testing.Running.)`, three times in a row.
Expected: PASS each time.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise.Testing tests/Darkraise.Tests/Testing/Running
git add src/Darkraise.Testing tests/Darkraise.Tests/Testing/Running
git commit -m "feat(testing): add the runner and its scheduler"
```

### Task 9: Runner: timeouts, early end, cancellation

**Files:**
- Modify: `src/Darkraise.Testing/Running/TestRunner.cs`
- Modify: `src/Darkraise.Testing/Running/Scheduler.cs`
- Test: `tests/Darkraise.Tests/Testing/Running/TimeoutTests.cs`
- Test: `tests/Darkraise.Tests/Testing/Running/ManualTimeProvider.cs`

**Interfaces:**
- Consumes: C2, C3 (Task 8's runner, `RunProbe`).
- Produces: C2's timeout, early-end and cancellation behaviour (`EndedEarly`, the messages of "Failure messages"), `ManualTimeProvider` for later tests.

**Depends on:** Task 8
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 3 = 8
**Lenses:** lang-csharp, silent-failures

`ManualTimeProvider` is a `TimeProvider` whose time moves only through `Advance(TimeSpan)`, which fires the timers that came due; `GetTimestamp` follows the same time.

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Testing/Running/TimeoutTests.cs::A_cooperative_body_fails_at_its_limit_and_the_run_goes_on` (unit): given `Workers = 1`, a case with `Timeout` 30 s whose body awaits `Task.Delay(Timeout.Infinite, context.CancellationToken)`, then a passing case, under `ManualTimeProvider`, asserts that after `Advance(30 s)` the first is `Failed` with the message `timed out after 30 s`, the second `Passed`, and `EndedEarly` is false; fails today because the limit is not enforced.
- `…::The_default_limit_is_600_seconds_and_zero_removes_it` (unit): given a case with no `Timeout` and default options under `ManualTimeProvider`, asserts it is still running after `Advance(599 s)` and `Failed` with `timed out after 600 s` after one more second; given `DefaultTimeout = TimeSpan.Zero`, asserts it is still running after `Advance(100,000 s)` and passes when the test releases it; fails today for the same reason.
- `…::A_fractional_limit_is_printed_in_the_invariant_culture` (unit): given `Timeout` 1,500 ms under the culture `de-DE`, asserts the message is `timed out after 1.5 s`; fails today for the same reason.
- `…::A_body_that_will_not_stop_ends_the_run` (unit): given `Workers = 3`, `GracePeriod` 100 ms, `DefaultTimeout = TimeSpan.Zero`, `TimeProvider.System`, five cases in five groups in this registry order: `blocked` (`Timeout` 100 ms, blocks its thread on an event the test owns and ignores its token), `stuck` (no limit, blocks the same way), `polite` (no limit, awaits its token and lets the `OperationCanceledException` out), and two more that would pass, asserts `RunAsync` completes within 10 s; `EndedEarly` is true; `blocked` is `Failed` with `timed out after 0.1 s`; `stuck` is `Failed` with `the run ended while this test was running`; `polite` is `NotRun` with `the run ended: blocked did not stop after its timeout` and has a `start` line; the two cases that never started are `NotRun` with the same reason and no `start` line was written for them; the test then releases the event and the calling process is still running; fails today for the same reason.
- `…::Cancelling_the_run_ends_it_early` (unit): given `Workers = 1`, a first case that cancels the test's `CancellationTokenSource` and returns, and two more cases, asserts the first is `Passed`, the others `NotRun` with `the run was cancelled`, `EndedEarly` is true and the result line reads `result: 1 passed, 0 failed, 2 not run`; fails today because the token is not observed.
- `…::A_case_cancelled_by_the_run_is_not_run` (unit): given a case in progress that awaits its token when the run's token is cancelled and then throws `OperationCanceledException`, asserts it is `NotRun` with `the run was cancelled`; a second variant that returns normally after the cancellation is `Passed`; fails today for the same reason.
- `…::A_timed_out_group_is_released_only_when_its_body_returns` (unit): given two cases of one group, the first cooperative with a limit under `ManualTimeProvider`, asserts the second starts only after the first body has returned; fails today for the same reason.

- [ ] **Step 2: Run the tests to verify they fail**

Run: `XUNIT(FullyQualifiedName~Darkraise.Tests.Testing.Running.TimeoutTests)`
Expected: FAIL (the runs never time out; each test's own 30 s bound fails it).

- [ ] **Step 3: Implement**

1. Each case gets a `CancellationTokenSource`; its token is `TestContext.CancellationToken`. A case's limit is `Timeout ?? options.DefaultTimeout`, zero meaning none; a `timeProvider.CreateTimer` fires at the limit, records the case as timed out and cancels its token.
2. When a timed-out body returns within `GracePeriod` (a second timer), the case is `Failed` with the timeout message, its group and resources are released, and the run goes on.
3. When it does not, the run ends early: the scheduler hands out no further case; every case in progress has its token cancelled and gets one `GracePeriod`; each is then recorded as C2's "Failure messages" states; every pending case is `NotRun`. `RunAsync` completes without waiting for a worker thread that is still blocked.
4. Cancelling the token passed to `RunAsync` ends the run early the same way, with the reason `the run was cancelled`.
5. No `Environment.Exit`, no signal registration, no thread interruption.

- [ ] **Step 4: Run the tests to verify they pass**

Run: `XUNIT(FullyQualifiedName~Darkraise.Tests.Testing.Running.)`, three times in a row.
Expected: PASS each time.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise.Testing tests/Darkraise.Tests/Testing/Running
git add src/Darkraise.Testing tests/Darkraise.Tests/Testing/Running
git commit -m "feat(testing): add timeouts and the early end"
```

### Task 10: The journal

**Files:**
- Create: `src/Darkraise.Testing/Reporting/Journal.cs`
- Create: `src/Darkraise.Testing/Reporting/JournalReader.cs`
- Modify: `src/Darkraise.Testing/Running/TestRunner.cs`
- Modify: `src/Darkraise.Testing/Running/RunWriter.cs`
- Test: `tests/Darkraise.Tests/Testing/Reporting/JournalTests.cs`

**Interfaces:**
- Consumes: C2, C3 (the runner and its one lock).
- Produces: C4 (the file format; internal `Journal` writer; internal `JournalReader.Read(string path)` returning the header's cases and one `TestResult` per case, built as C4's reader rules state).

**Depends on:** Task 9
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Testing/Reporting/JournalTests.cs::The_file_is_the_format` (unit): given `Workers = 1`, a counting clock of a quarter second per reading, `JournalPath` in a new directory that does not exist yet, and the cases pass `a` (display name `A`), fail `b` with `TestFailedException("x\ty\nz")`, `Skip = "off"` `c`, asserts the file's bytes are exactly `darkraise-journal\t1\t3\ncase\ta\tA\ncase\tb\tb\ncase\tc\tc\nstart\ta\nend\ta\tPassed\t2500000\t\t\nstart\tb\nend\tb\tFailed\t2500000\tx\\ty\\nz\t\nend\tc\tSkipped\t0\toff\t\n`; fails today because `JournalPath` is not acted on.
- `…::A_line_is_complete_as_soon_as_a_test_ends` (unit): given `Workers = 1` and a second case whose body reads the journal file, asserts what it reads ends with `start <second id>\n` and contains the first case's whole `end` line; fails today for the same reason.
- `…::Every_line_of_a_parallel_run_parses` (unit): given 200 cases (every third failing with a message holding a tab, a line end and a backslash; every fifth writing output) and `Workers = 8`, asserts every line has the field count of its kind, `JournalReader.Read` returns 200 results equal in outcome, message and output to the summary's, and each id has its `start` line before its `end` line; fails today for the same reason.
- `…::A_torn_last_line_is_ignored` (unit): given a finished run's journal cut in the middle of its last `end` line, asserts the reader reports that case `Failed` with `the process ended while this test was running`, and the cases before it unchanged; fails today because `JournalReader` does not exist.
- `…::A_case_never_started_is_not_run` (unit): given a journal cut after the second case's `end` line of five, asserts cases three to five are `NotRun` with `the process ended before this test started`; fails today for the same reason.
- `…::An_early_end_writes_the_not_run_lines` (unit): given a run cancelled by its first case, asserts the journal holds an `end` line with `NotRun` and `the run was cancelled` for every later case; fails today for the same reason.
- `…::A_journal_that_cannot_be_created_runs_no_test` (unit): given `JournalPath` below a path that is a file, `ProgramName = "p"` and `Banner = "hello"`, asserts no body ran, the error writer holds exactly one line, starting with `p: cannot write ` and naming the path, the output is empty, `WriteFailed` is true and every case is `NotRun`; fails today for the same reason.
- `…::A_file_without_the_header_is_refused` (unit): given a text file whose first line is `hello`, asserts `JournalReader.Read` throws `InvalidDataException`; fails today for the same reason.

- [ ] **Step 2: Run the tests to verify they fail**

Run: `XUNIT(FullyQualifiedName~Darkraise.Tests.Testing.Reporting.JournalTests)`
Expected: the build fails with CS0103 for `JournalReader`.

- [ ] **Step 3: Implement**

1. `Journal` (internal, disposable) opens a `FileStream` for writing with read sharing, creates the directory, writes the header and flushes; each event is one `Write` of a whole line followed by `Flush`, called by `RunWriter` inside its lock.
2. The runner opens the journal before the first case starts and closes it when the run ends. The `start` journal line is written in the same locked event as the `start` console line; the `end` line in the same event as the result's console lines.
3. `JournalReader` reads with read-write sharing, applies C4's reader rules, and unescapes fields.
4. A journal write that fails after the header sets `WriteFailed`, writes C4's error line once, and the run goes on without the journal.

- [ ] **Step 4: Run the tests to verify they pass**

Run: `XUNIT(FullyQualifiedName~Darkraise.Tests.Testing.)`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise.Testing tests/Darkraise.Tests/Testing/Reporting
git add src/Darkraise.Testing tests/Darkraise.Tests/Testing/Reporting
git commit -m "feat(testing): add the run journal"
```

### Task 11: TRX and JUnit reports

**Files:**
- Create: `src/Darkraise.Testing/Reporting/TrxWriter.cs`
- Create: `src/Darkraise.Testing/Reporting/JUnitWriter.cs`
- Modify: `src/Darkraise.Testing/Running/TestRunner.cs`
- Test: `tests/Darkraise.Tests/Testing/Reporting/ReportTests.cs`

**Interfaces:**
- Consumes: C2 (the runner, `TestResult`).
- Produces: C5 (internal `TrxWriter.Write(string path, DateTimeOffset start, DateTimeOffset finish, IReadOnlyList<TestResult> results)` and `JUnitWriter.Write` with the same parameters plus the program name; the runner writing both at the run's end).

**Depends on:** Task 9
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

Every test uses one run with `Workers = 1`: two passing cases (one writes two lines of output), one failing with a two-line message, one skipped with `why`, and a fifth made `NotRun` because the fourth cancels the run's token.

- `tests/Darkraise.Tests/Testing/Reporting/ReportTests.cs::Ci_summary_reads_the_trx_with_the_same_totals` (integration): given that run's `ResultsPath` file, asserts `tools/ci-summary.py`, started and parsed as `tests/Darkraise.Tests/Aot/aot-matrix.acceptance.cs::a3_results_are_read_by_ci_summary_with_the_same_totals` does, reports total 5, passed 2, failed 1, skipped 2; fails today because `ResultsPath` is not acted on.
- `…::The_trx_holds_names_outcomes_messages_and_output` (unit): given the same file parsed as XML, asserts five `UnitTestResult` elements whose `testName`s are the display names in registry order, `outcome`s `Passed`, `Passed`, `Failed`, `NotExecuted`, `NotExecuted`; the failed one's `Output/ErrorInfo/Message` is the two-line message; the skipped one's is `why` and the not-run one's `the run was cancelled`; the first passing one's `Output/StdOut` is its two lines; fails today for the same reason.
- `…::The_junit_file_matches_the_results` (unit): given that run's `JUnitPath` file, asserts it parses as XML with one `testsuite` whose `tests`, `failures` and `skipped` are 5, 1, 2, five `testcase` children, one `failure` child whose `message` is the first line and whose text is both lines, and two `skipped` children with their reasons; fails today for the same reason.
- `…::Reports_are_written_once_at_the_end` (unit): given a second case whose body checks the two report paths, asserts neither file exists while a body runs, and both exist after `RunAsync` completes with no `.tmp` file left beside them; fails today for the same reason.
- `…::An_unwritable_report_sets_the_flag_and_spares_the_other` (unit): given `ResultsPath` below a path that is a file, a valid `JUnitPath` and `ProgramName = "p"`, asserts `WriteFailed` is true, the error writer holds a line starting with `p: cannot write `, and the JUnit file exists; fails today for the same reason.
- `…::A_journal_that_cannot_be_created_writes_no_report` (unit): given `JournalPath` below a path that is a file and valid `ResultsPath` and `JUnitPath`, asserts neither report file exists after the run and the error writer holds exactly one line; fails today because the reports are not written at all, and holds the rule once they are.
- `…::A_run_that_ended_early_still_writes_its_reports` (unit): given a run that ends early (`Workers = 1`, `GracePeriod` 100 ms, `TimeProvider.System`, a first case with `Timeout` 100 ms that blocks its thread on an event the test owns and releases afterwards, then two more cases) with both paths set, asserts both files exist and the TRX holds the first case `Failed` and the two others `NotExecuted`; fails today for the same reason.

- [ ] **Step 2: Run the tests to verify they fail**

Run: `XUNIT(FullyQualifiedName~Darkraise.Tests.Testing.Reporting.ReportTests)`
Expected: FAIL (no file is written).

- [ ] **Step 3: Implement**

1. Read `tests/Darkraise.AotTests/TrxReport.cs` and write `TrxWriter` (internal) to produce the same document for the same results, adding `StdOut` and the `NotExecuted` mapping of C5; `XmlWriter` to `<path>.tmp`, then a rename over the target; create the directory.
2. `JUnitWriter` (internal) as C5 states, written the same way.
3. The runner writes both after the last result, inside a `try` that maps `IOException`, `UnauthorizedAccessException`, `NotSupportedException` and `ArgumentException` to C5's error line and `WriteFailed`.

- [ ] **Step 4: Run the tests to verify they pass**

Run: `XUNIT(FullyQualifiedName~Darkraise.Tests.Testing.)`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise.Testing tests/Darkraise.Tests/Testing/Reporting
git add src/Darkraise.Testing tests/Darkraise.Tests/Testing/Reporting
git commit -m "feat(testing): add the TRX and JUnit reports"
```

### Task 12: Command line and exit codes

**Files:**
- Create: `src/Darkraise.Testing/Running/TestHost.cs`
- Create: `src/Darkraise.Testing/Running/CommandLine.cs`
- Test: `tests/Darkraise.Tests/Testing/Running/CommandLineTests.cs`
- Test: `tests/Darkraise.Tests/Testing/Running/TestHostTests.cs`

**Interfaces:**
- Consumes: C2, C4, C5 (the runner, `JournalReader`, the two writers).
- Produces: C6 (`TestHost`, both overloads).

**Depends on:** Task 10, Task 11
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

Every `TestHostTests` test calls the six-argument overload with `StringWriter`s. Its cases: `ns.A.one` (passes, trait `Kind=fast`), `ns.A.two` (passes, traits `Kind=slow` and `Area=io`), `ns.B.three` (fails, trait `Kind=fast`), `ns.B.four` (`Skip = "off"`).

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Testing/Running/CommandLineTests.cs::Every_option_parses` (unit): given one argument list holding every option of C6 once (two `--filter`s), asserts the parsed values: both filter texts, the trait pairs, workers, timeout seconds, the three paths, the minimum, and the flags; fails today because `CommandLine` does not exist.
- `…::Bad_arguments_are_usage_errors` (unit, a theory): given each of `--nope`, `--workers 0`, `--workers x`, `--timeout -1`, `--trait novalue`, `--filter` as the last argument, `--report-from j --filter a`, `--report-from j --list`, asserts parsing fails with a problem text that names the option; fails today for the same reason.
- `tests/Darkraise.Tests/Testing/Running/TestHostTests.cs::An_unknown_option_exits_2_and_runs_nothing` (unit): given `--nope`, asserts the code is 2, the error writer holds `darkraise-testing: ` and the usage text, and no body ran; fails today because `TestHost` does not exist.
- `…::Filters_select_by_substring_and_any_match` (unit): given `--list --filter A.o --filter three`, asserts the output is `ns.A.one\nns.B.three\n`, the code 0 and no body ran; `--list --filter a.o` (wrong case) gives code 3; fails today for the same reason.
- `…::Traits_include_and_exclude` (unit, a theory): given `--list` with `--trait Kind=fast` (lists `one`, `three`), `--trait Kind=fast --trait Area=io` (`one`, `two`, `three`), `--not-trait Kind=slow` (`one`, `three`, `four`), `--trait Kind=fast --not-trait Kind=fast` (none, code 3), `--filter ns.A --trait Kind=slow` (`two`), asserts each listing; fails today for the same reason.
- `…::The_list_is_the_same_on_two_runs` (unit): given `--list` twice, asserts the two outputs are equal and in registry order; fails today for the same reason.
- `…::No_selection_exits_3_and_names_the_filter` (unit): given `--filter zzz --trait Kind=none`, asserts the code is 3 and the error writer holds `darkraise-testing: no test was selected (--filter zzz --trait Kind=none)`; fails today for the same reason.
- `…::Too_few_tests_exit_3` (unit): given `--filter ns.A --minimum-expected-tests 3`, asserts the code is 3 and the output holds `ran 2 tests, expected at least 3`; fails today for the same reason.
- `…::Exit_codes_follow_the_table_order` (unit, a theory): given, in turn, a failing test with an unwritable `--results` path (1); a run cancelled through the token with a failing test (4); an unwritable `--results` path with all selected tests passing and `--minimum-expected-tests 99` (5); all passing with `--minimum-expected-tests 99` (3); only `ns.A` (0), asserts each code; fails today for the same reason.
- `…::Skips_do_not_fail_a_run` (unit): given `--filter ns.A --filter four`, asserts the code is 0 and the output holds `skip ns.B.four: off` and `result: 2 passed, 0 failed, 1 skipped`; fails today for the same reason.
- `…::The_timeout_option_sets_the_default_limit` (unit): given a case that awaits its token under `ManualTimeProvider`, asserts that with no option it fails after `Advance(600 s)` with `timed out after 600 s`, with `--timeout 5` after 5 s, and with `--timeout 0` it is still running after 100,000 s; fails today for the same reason.
- `…::A_duplicate_id_exits_1_before_any_test` (unit): given two cases with the id `x`, asserts the code is 1, the error writer holds `darkraise-testing: duplicate test id: x` and no body ran; fails today for the same reason.
- `…::Report_from_rebuilds_a_finished_run` (unit): given the journal and the TRX of a run of the four cases, asserts `--report-from <journal> --results <new> --junit <new>` runs no body, exits 1 (the journal holds a failure), and writes a TRX whose `testName` and `outcome` pairs and messages equal the original's; for a journal of `ns.A` alone the code is 0; fails today for the same reason.
- `…::Report_from_fails_an_unfinished_run` (unit): given a journal cut after `start ns.A.two`, asserts the code is 1 and the rebuilt TRX has `ns.A.two` `Failed` with `the process ended while this test was running` and the later cases `NotExecuted`; a journal that is missing gives code 5 and `darkraise-testing: cannot read `; fails today for the same reason.
- `…::Help_prints_the_usage_and_exits_0` (unit): given `--help`, asserts the code is 0 and the output names every option of C6; fails today for the same reason.

- [ ] **Step 2: Run the tests to verify they fail**

Run: `XUNIT(FullyQualifiedName~Darkraise.Tests.Testing.Running.)`
Expected: the build fails with CS0103 for `TestHost` and `CommandLine`.

- [ ] **Step 3: Implement**

1. `CommandLine` (internal) parses the arguments into a record or a problem text; the usage text lists every option of C6 with one line each.
2. The six-argument `TestHost.RunAsync` does all the work: parse; `--help`; `--report-from` (read the journal, write the reports, compute the code); duplicate ids; selection (C6's rule: any filter matches or none given, any `--trait` carried or none given, no `--not-trait` carried); `--list`; the run through `TestRunner.RunAsync`; the code by C6's order. It never names `Console`.
3. The two-argument overload passes `Console.Out`, `Console.Error`, `TimeProvider.System` and a token it cancels from `PosixSignalRegistration` handlers for `SIGINT` and `SIGTERM` (each handler sets `Cancel = true` on its context so the runtime does not end the process), disposing the registrations when the run completes.

- [ ] **Step 4: Run the tests to verify they pass**

Run: `XUNIT(FullyQualifiedName~Darkraise.Tests.Testing.)`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise.Testing tests/Darkraise.Tests/Testing/Running
git add src/Darkraise.Testing tests/Darkraise.Tests/Testing/Running
git commit -m "feat(testing): add the test host command line"
```

### Task 13: Generator: registry, facts, lifetime, entry point

**Files:**
- Create: `src/Darkraise.Testing.Generators/TestRegistryGenerator.cs`
- Create: `src/Darkraise.Testing.Generators/Model/*.cs`
- Create: `src/Darkraise.Testing.Generators/Emit/*.cs`
- Test: `tests/Darkraise.Tests/Testing/Generators/GeneratorHarness.cs`
- Test: `tests/Darkraise.Tests/Testing/Generators/RegistryTests.cs`

**Interfaces:**
- Consumes: C2 (`TestCase`, `TestRunner`, `TestHost`), C7 (`FactAttribute`, `ITestOutputHelper`, `IAsyncLifetime`), C9 (`CallSiteCensus.Compile`'s references and parse options).
- Produces: C11 (the generator class, `DarkraiseTestRegistry.Build()`, `DarkraiseTestProgram.Main`, ids, groups, order), `GeneratorHarness` for Tasks 14 and 15.

**Depends on:** Task 12
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

`GeneratorHarness.RunWith(IIncrementalGenerator generator, string globalUsing, OutputKind kind, params string[] sources)` compiles the sources (with that one global using besides the SDK's implicit ones, and `CallSiteCensus.Compile`'s references and parse options) with the generator through `CSharpGeneratorDriver`; `GeneratorHarness.Run(OutputKind kind, params string[] sources)` is `RunWith(new TestRegistryGenerator(), "Darkraise.Testing", kind, sources)`. Both return the generator's diagnostics, the diagnostics of the resulting compilation, the generated source texts and, when there is no error, the `List<TestCase>` obtained by emitting the compilation to memory, loading it in a collectible `AssemblyLoadContext` and calling `DarkraiseTestRegistry.Build()`. `GeneratorHarness.Execute(cases)` runs them through `TestRunner.RunAsync` with one worker and returns the summary. Snippets record what they do in a public static list of their own assembly, which the harness reads back.

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Testing/Generators/RegistryTests.cs::A_fact_is_one_case` (integration): given `namespace N; public class C { [Fact] public void M() { } [Fact] public void F() => Assert.Fail("no"); }`, asserts two cases with the ids `N.C.M` and `N.C.F`, both with group `N.C`, no resource and no trait, and that executing them gives `Passed` and `Failed` with a message whose first line is `Assert.Fail() Failure: no`; fails today because the generator emits nothing.
- `…::Classes_are_in_ordinal_order_and_methods_in_source_order` (integration): given classes `N.b`, `N.B` and `M.z` declared in that order, each with facts `Y` then `X`, and a partial class whose two files are named `p2.cs` (method `Late`) and `p1.cs` (method `Early`), asserts the id order `M.z.Y`, `M.z.X`, `N.B.Y`, `N.B.X`, `N.b.Y`, `N.b.X`, and `Early` before `Late`; fails today for the same reason.
- `…::Each_case_gets_a_new_instance_and_its_lifetime_in_order` (integration): given a class implementing `IAsyncLifetime` with two facts, one of which throws, whose constructor, `InitializeAsync`, methods and `DisposeAsync` append to the static list, asserts the list is `ctor, init, <method 1>, dispose, ctor, init, <method 2>, dispose` and that the throwing case is `Failed`; a second class implementing only `IDisposable` has `Dispose` called after each method; fails today for the same reason.
- `…::Static_methods_need_no_instance` (integration): given a static fact in a class whose constructor appends to the list, asserts the list stays empty and the case passes; fails today for the same reason.
- `…::The_output_helper_reaches_the_constructor` (integration): given a class whose one constructor takes `ITestOutputHelper` and whose fact writes `hello` through it, asserts the result's `Output` is `hello\n`; fails today for the same reason.
- `…::Task_and_value_task_methods_are_awaited` (integration): given facts returning `Task` and `ValueTask` that throw after `await Task.Yield()`, asserts both are `Failed`; fails today for the same reason.
- `…::An_application_gets_a_main_and_a_library_does_not` (integration): given `OutputKind.ConsoleApplication`, asserts the compilation's entry point is `DarkraiseTestProgram.Main` and there is no error; given a snippet with its own `Main`, asserts no generated tree declares `DarkraiseTestProgram`; given `OutputKind.DynamicallyLinkedLibrary`, the same; fails today for the same reason.
- `…::The_generated_main_passes_code_4_to_exit` (unit): asserts the generated program text contains `Environment.Exit(4)` inside a branch on the returned code being 4, and awaits `TestHost.RunAsync(args, DarkraiseTestRegistry.Build())`; fails today for the same reason.
- `…::An_xunit_compilation_gets_no_output` (integration): given `RunWith(new TestRegistryGenerator(), "Xunit", OutputKind.DynamicallyLinkedLibrary, …)` over a snippet whose tests use `[Fact]` and `[Theory]` with `[InlineData]` (bound to xUnit's attributes by the global using; `Darkraise.Testing.dll` is still among the references), asserts the generator produced no source and no diagnostic; and given `Run` over a snippet with a class and no attributed method, the same; fails today because the harness does not exist.
- `…::Internal_tests_are_cases` (integration): given `internal class C { [Fact] internal void M() { } }`, asserts one case `N.C.M` that passes; fails today because the generator emits nothing.

- [ ] **Step 2: Run the tests to verify they fail**

Run: `XUNIT(FullyQualifiedName~Darkraise.Tests.Testing.Generators.)`
Expected: the build fails with CS0246 for `TestRegistryGenerator`.

- [ ] **Step 3: Implement**

1. `TestRegistryGenerator` is an `IIncrementalGenerator`. The pipeline finds classes with at least one method carrying an attribute whose class is or derives from `Darkraise.Testing.FactAttribute` (looked up with `GetTypeByMetadataName`; when the compilation has no such type, or no method carries such an attribute, the generator emits nothing: no registry, no `Main`, no diagnostic), and maps each to an equatable model holding no symbol and no syntax node.
2. One generated file per test class holds `internal static void Register(List<TestCase> cases)`; the registry file calls them in C11's order; names of generated types and files derive from the class's full name so two classes never collide.
3. A generated body: construct the class with `new` (passing `context.TestOutputHelper` when the constructor asks for it), `await` `InitializeAsync` when the class implements `IAsyncLifetime`, call the method and await a returned task, and in a `finally` call `DisposeAsync` when the class implements `IAsyncDisposable`, else `Dispose` when it implements `IDisposable`. A static method skips construction and disposal.
4. The generated code uses fully qualified names (`global::…`), no reflection, and compiles with nullable enabled under warnings as errors.
5. The generator keeps to Roslyn 4.8.0's API and to `netstandard2.0`.

- [ ] **Step 4: Run the tests to verify they pass**

Run: `XUNIT(FullyQualifiedName~Darkraise.Tests.Testing.Generators.)`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise.Testing.Generators tests/Darkraise.Tests/Testing/Generators
git add src/Darkraise.Testing.Generators tests/Darkraise.Tests/Testing/Generators
git commit -m "feat(testing): add the test registry generator"
```

### Task 14: Generator: theories, traits, collections, inheritance

**Files:**
- Modify: `src/Darkraise.Testing.Generators/TestRegistryGenerator.cs`
- Modify: `src/Darkraise.Testing.Generators/Model/*.cs`
- Modify: `src/Darkraise.Testing.Generators/Emit/*.cs`
- Create: `src/Darkraise.Testing/Running/TestCaseNames.cs`
- Test: `tests/Darkraise.Tests/Testing/Generators/MappingTests.cs`

**Interfaces:**
- Consumes: C11 (Task 13's generator and `GeneratorHarness`), C7 (the data, trait and collection attributes, `TheoryData`), C8 (`ValueFormatter`).
- Produces: the rest of C11's mapping (theory rows, display names, traits, resources, run-alone, attribute subclasses, inherited methods); `public static class TestCaseNames` with `static string WithArguments(string name, object?[] arguments)` in `Darkraise.Testing.Running`, which generated code calls.

**Depends on:** Task 13
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

Each test is one row of spec §3.4's mapping table and fails today because Task 13's generator handles only `[Fact]`.

- `tests/Darkraise.Tests/Testing/Generators/MappingTests.cs::Inline_data_is_one_case_per_row` (integration): given `[Theory] [InlineData(1, "a")] [InlineData(2, null)] public void M(long x, string? s)` recording its arguments, asserts the ids `N.C.M[0]`, `N.C.M[1]`, the display names `N.C.M(1, "a")` and `N.C.M(2, null)`, and that executing records `(1L, "a")` and `(2L, null)`.
- `…::Inline_data_converts_at_compile_time` (integration): given rows for parameters of the types `double` (from an `int`), `decimal` (from an `int`), `int?`, an enum, `char`, `Type` (a `typeof`), `object` and `int[]` (an array argument), asserts every case passes its own equality check on the received value.
- `…::Member_data_rows_are_read_when_the_registry_is_built` (integration): given members that are a static method returning `TheoryData<int, string>`, a static property returning `IEnumerable<object?[]>` and a static field, one of them on another class through `MemberType`, asserts one case per row with the ids numbered from 0 in the member's order and each row's arguments received; and with two data attributes on one method, rows numbered across both in declaration order.
- `…::A_member_that_throws_is_one_failed_case` (integration): given a member whose getter throws `InvalidOperationException("boom")`, asserts one case with the id `N.C.M` that is `Failed` with a message starting `MemberData member N.C.Rows threw System.InvalidOperationException: boom`, and that the other classes' cases are still built.
- `…::Traits_come_from_the_method_and_the_class` (integration): given `[Trait("a", "1")]` on the class, `[Trait("b", "2")]` on the method and a class-level attribute implementing `ITraitAttribute` whose `GetTraits()` returns `("Category", "Corpus")` from code, asserts the case's traits are those three pairs.
- `…::A_fact_subclass_is_asked_at_registry_build` (integration): given a `FactAttribute` subclass with a constructor parameter whose constructor sets `Skip` from a static field of the snippet, asserts the case's `Skip` is the field's value when the registry is built, and that `[Fact(Skip = "s", DisplayName = "shown", Timeout = 30000)]` gives `Skip` `s`, `DisplayName` `shown` and `Timeout` 30 s.
- `…::A_collection_is_a_resource` (integration): given two classes with `[Collection("X")]` and one without, asserts the first two classes' cases have the resources `["X"]` and their own class as group, the third none, and none runs alone.
- `…::A_non_parallel_collection_definition_runs_its_cases_alone` (integration): given `[CollectionDefinition("X", DisableParallelization = true)]` on a class elsewhere in the compilation, asserts every case of collection `X` has `RunsAlone` true and a case of collection `Y` has it false.
- `…::An_inherited_test_runs_once_per_concrete_class` (integration): given, in namespace `N`, `public abstract class Base` with `[Fact] public void Inherited()` and then `[Theory] [InlineData(1)] [InlineData(2)] public void Row(int x)`; `public class Derived1 : Base` and `public class Derived2 : Base`, each with `[Fact] public void Own()`; `public abstract class GenericBase<T>` with `[Fact] public void Generic()`; and `public class Closed : GenericBase<int>` with no method of its own — every method recording `GetType().Name` — asserts the ids are exactly, in this order, `N.Closed.Generic`, `N.Derived1.Inherited`, `N.Derived1.Row[0]`, `N.Derived1.Row[1]`, `N.Derived1.Own`, `N.Derived2.Inherited`, `N.Derived2.Row[0]`, `N.Derived2.Row[1]`, `N.Derived2.Own`; that no id starts with `N.Base.` or `N.GenericBase`; that each case's group is its concrete class's full name; and that executing each records the name of its own concrete class.

- [ ] **Step 2: Run the tests to verify they fail**

Run: `XUNIT(FullyQualifiedName~Darkraise.Tests.Testing.Generators.MappingTests)`
Expected: FAIL (theory methods produce no case; traits, resources and inherited methods are missing).

- [ ] **Step 3: Implement**

1. `[InlineData]`: each argument's `TypedConstant` is written as a C# literal converted to the parameter's type at compile time (numeric widening the C# language allows, `null` for a reference or nullable type, enum members by cast, arrays as array creation expressions).
2. `[MemberData]`: the generated `Register` enumerates the member as `IEnumerable<object?[]>` inside a `try`, adds one case per row whose body casts each element to the parameter's type, and on an exception adds the one failed case.
3. Display names go through `TestCaseNames.WithArguments`, which formats each argument as C8 states.
4. Attribute instances the generator must ask at run time (a `FactAttribute` or `TheoryAttribute` subclass, an `ITraitAttribute` implementation) are created in the generated code with `new`, their constructor and named arguments written from the attribute's data. `Timeout` in milliseconds becomes a `TimeSpan`; 0 leaves `TestCase.Timeout` null.
5. `[CollectionDefinition]` classes are collected over the whole compilation and combined with each test class's `[Collection]`.
6. Inherited methods: for each concrete class, walk its base types from the most distant to the nearest, then its own methods.

- [ ] **Step 4: Run the tests to verify they pass**

Run: `XUNIT(FullyQualifiedName~Darkraise.Tests.Testing.Generators.)`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise.Testing.Generators src/Darkraise.Testing tests/Darkraise.Tests/Testing/Generators
git add src/Darkraise.Testing.Generators src/Darkraise.Testing tests/Darkraise.Tests/Testing/Generators
git commit -m "feat(testing): generate theories and traits"
```

### Task 15: Generator diagnostics

**Files:**
- Create: `src/Darkraise.Testing.Generators/Diagnostics.cs`
- Modify: `src/Darkraise.Testing.Generators/TestRegistryGenerator.cs`
- Modify: `src/Darkraise.Testing.Generators/AnalyzerReleases.Unshipped.md`
- Modify: `tests/Darkraise.Tests/Testing/Generators/GeneratorHarness.cs`
- Test: `tests/Darkraise.Tests/Testing/Generators/DiagnosticTests.cs`

**Interfaces:**
- Consumes: C11 (Tasks 13 and 14's generator, `GeneratorHarness`).
- Produces: C11's twelve diagnostics; internal `Diagnostics.All` listing the descriptors (Task 22's README test reads it).

**Depends on:** Task 14
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 0 = 4

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Testing/Generators/DiagnosticTests.cs::Each_unsupported_shape_is_its_error` (integration, a theory of at least one snippet per id): given, for `DRTEST001` to `DRTEST012` in order, a generic fact; a non-abstract open generic class with a fact; a theory with a `params` parameter; an `async void` fact; a private fact, a protected fact, and a public fact in a private nested class; a constructor taking an `int`, and two public constructors; two theories named `M` with different parameter lists, each with one `[InlineData]` row; a `[Theory]` with no data attribute; an `[InlineData]` row with too few values, too many, and a `string` for an `int`; a `[MemberData]` naming no member, an instance member and a member returning `int`; a fact returning `int`; a `[Fact]` with a parameter — asserts the generator reports exactly one diagnostic with that id and error severity, located on the offending declaration, and builds no case for that method; fails today because no diagnostic is reported.
- `…::A_method_is_never_dropped` (unit): given `GeneratorHarness.Dropped(compilation, cases, diagnostics)` over a compilation with two facts, a case list holding only the first and no diagnostic, asserts it returns the second method's full name; with both cases, or with a `DRTEST` diagnostic located on the second, asserts it returns nothing; fails today because `Dropped` does not exist.
- `…::The_harness_checks_every_run` (integration): asserts `GeneratorHarness.RunWith` throws when `Dropped` returns a method, by calling it with a test-local `IIncrementalGenerator` that emits a `DarkraiseTestRegistry` whose `Build()` returns an empty list, over a snippet with one fact; fails today for the same reason.
- `…::The_release_file_lists_every_id` (unit): asserts `AnalyzerReleases.Unshipped.md` has one row per descriptor of `Diagnostics.All` with the same id and the severity `Error`; fails today because `Diagnostics` does not exist.

- [ ] **Step 2: Run the tests to verify they fail**

Run: `XUNIT(FullyQualifiedName~Darkraise.Tests.Testing.Generators.DiagnosticTests)`
Expected: the build fails with CS0103 for `Diagnostics`.

- [ ] **Step 3: Implement**

1. `Diagnostics` (internal static) holds one `DiagnosticDescriptor` per id of C11, category `Darkraise.Testing`, severity error, enabled by default, each message naming the method or class.
2. The generator reports a diagnostic where it would otherwise skip a method, and emits no case for that method; other methods and classes are unaffected.
3. `GeneratorHarness.Dropped` returns every method that carries an attribute derived from `FactAttribute` on a concrete, non-abstract class (inherited ones per concrete class) for which no case id starts with `<class full name>.<method name>` and no `DRTEST` diagnostic is located inside its declaration or its class's declaration; `RunWith` (and so `Run`) throws when it is not empty. Every test of Tasks 13 and 14 thereby checks the rule.

- [ ] **Step 4: Run the tests to verify they pass**

Run: `XUNIT(FullyQualifiedName~Darkraise.Tests.Testing.Generators.)`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise.Testing.Generators tests/Darkraise.Tests/Testing/Generators
git add src/Darkraise.Testing.Generators tests/Darkraise.Tests/Testing/Generators
git commit -m "feat(testing): report unsupported test shapes"
```

### Task 16: Fixture app and containment tests

**Files:**
- Create: `tests/Darkraise.Testing.Fixture/Darkraise.Testing.Fixture.csproj`
- Create: `tests/Darkraise.Testing.Fixture/FixtureTests.cs`
- Modify: `Darkraise Framework.slnx`
- Modify: `tests/Darkraise.Tests/Darkraise.Tests.csproj`
- Test: `tests/Darkraise.Tests/Testing/Containment/FixtureProcess.cs`
- Test: `tests/Darkraise.Tests/Testing/Containment/ContainmentTests.cs`

**Interfaces:**
- Consumes: C2, C4, C5, C6 (the runner through the generated `Main`), C11, C12.
- Produces: C12 (the fixture app); `FixtureProcess.Run(string[] args, TimeSpan timeout)` returning the exit code, both streams and the elapsed time (Task 22 uses it).

**Depends on:** Task 15
**Evaluation:** files 2 - spec 2 - coupling 1 - risk 1 = 6

`FixtureProcess` starts the executable copied beside the tests (as `tests/Darkraise.Tests/Git/AskpassHostTests.cs` locates its host), with `DOTNET_DbgEnableMiniDump=0`, reads both streams to their end, and kills the process tree and fails the test when the timeout passes. Every test uses its own temporary directory and `--workers 1`.

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Testing/Containment/ContainmentTests.cs::A_blocked_test_ends_the_run_with_code_4` (e2e, a theory over `block` and `block-foreground`): given `--trait Kind=<kind> --trait Kind=after --results r.trx --journal r.journal`, asserts the exit code is 4; the process ended no later than 16 s after it started (a 1 s limit and at most 15 s after it); the TRX holds the blocked test `Failed` with `timed out after 1 s` and the three `after` tests `NotExecuted` with a message starting `the run ended: ` and naming the blocked test's id; the error stream holds `start <blocked id>` and no `start` line of an `after` test; fails today because the fixture app does not exist.
- `…::A_cooperative_timeout_fails_one_test_and_the_rest_run` (e2e): given `--trait Kind=cancel --trait Kind=after --results r.trx`, asserts the exit code is 1, the `cancel` test is `Failed` with `timed out after 1 s` and the three `after` tests are `Passed`; fails today for the same reason.
- `…::Fail_fast_leaves_a_journal_that_rebuilds` (e2e): given `--trait Kind=pass --trait Kind=failfast --trait Kind=after --results r.trx --journal r.journal`, asserts the exit code is neither 0 nor 4, no `r.trx` exists, and the last `start` line of the error stream names the `failfast` test; then given `--report-from r.journal --results rebuilt.trx`, asserts the exit code is 1 and the TRX holds the three `pass` tests `Passed`, the `failfast` test `Failed` with `the process ended while this test was running`, and the three `after` tests `NotExecuted`; fails today for the same reason.
- `…::Sigterm_ends_the_run_with_code_4` (e2e; `Assert.SkipWhen(OperatingSystem.IsWindows(), …)`): given `--trait Kind=slow --trait Kind=after --results r.trx`, the test waits for `start <slow id>` on the error stream and then runs `kill -TERM <pid>`; asserts the exit code is 4 and the three `after` tests are `NotExecuted` with `the run was cancelled`; fails today for the same reason.
- `…::Skips_exit_0_with_their_reasons` (e2e): given `--trait Kind=pass --trait Kind=skip`, asserts the exit code is 0 and the output holds two `skip ` lines with the two reasons and `result: 3 passed, 0 failed, 2 skipped`; fails today for the same reason.
- `…::The_list_is_stable_and_names_every_fixture_test` (e2e): given `--list` twice, asserts the two outputs are byte-identical and hold one id per fixture test in ordinal class order; fails today for the same reason.

- [ ] **Step 2: Run the tests to verify they fail**

Run: `XUNIT(FullyQualifiedName~Darkraise.Tests.Testing.Containment.)`
Expected: FAIL, every test with the fixture executable not found.

- [ ] **Step 3: Implement**

1. The project as C12 states, with `Nullable`, `ImplicitUsings`, `TreatWarningsAsErrors` and `IsPackable` false; the solution entry after `Darkraise.Tests.AskpassHost`; the `ProjectReference` in `Darkraise.Tests.csproj` beside the `AskpassHost` one.
2. `FixtureTests.cs` holds the classes of C12 under their names there, except `Kind09Readme` (Task 22). The `block` tests wait on a `ManualResetEventSlim` that is never set; `block-foreground` first starts a `Thread` with `IsBackground = false` that waits the same way.
3. A defect these tests find in the runner, the host or the generator is fixed there, with a unit test beside the tests of the task that owns the code.

- [ ] **Step 4: Run the tests to verify they pass**

Run: `XUNIT(FullyQualifiedName~Darkraise.Tests.Testing.)`
Expected: PASS; afterwards `pgrep -f darkraise-testing-fixture` prints nothing.

- [ ] **Step 5: Commit**

```bash
csharpier format tests/Darkraise.Testing.Fixture tests/Darkraise.Tests/Testing/Containment
git add tests/Darkraise.Testing.Fixture "Darkraise Framework.slnx" tests/Darkraise.Tests src/Darkraise.Testing
git commit -m "test(testing): prove containment in a child process"
```

### Task 17: The second core host in tools/test.sh

**Files:**
- Modify: `tools/test.sh`
- Test: `tools/tests/test_testing_framework_acceptance.py`

**Interfaces:**
- Consumes: C6 (the options and exit codes), C13 (the project path and assembly name).
- Produces: nothing a later task consumes.

**Depends on:** Task 12
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

- `tools/tests/test_testing_framework_acceptance.py::test_a41_test_sh_runs_the_second_core_host` (unit): given the text of `tools/test.sh`, asserts it holds: a path matching `tests/Darkraise\.Core\.Tests/bin/[^/]+/net10\.0/darkraise-core-tests\.exe`; `tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj` on a `dotnet build` line; the option texts `--filter`, `--not-trait`, `--results`, `--junit`; the file names `core-native.trx` and `core-native.xml`; a test of the exit code against 3; and `darkraise-core-tests` among the images its cleanup kills; fails today because the script names none of them.
- `…::test_a41_test_sh_parses` (unit): asserts `bash -n tools/test.sh` exits 0; passes today and fails on a syntax error introduced by this task.

- [ ] **Step 2: Run the tests to verify they fail**

Run: `TOOLS(test_testing_framework_acceptance.py)`
Expected: `test_a41_test_sh_runs_the_second_core_host` FAILS.

- [ ] **Step 3: Implement**

Read the whole script first. Then, for suite `core` only, as spec §3.7 lists item by item:

1. Unless `--no-build`, build `tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj` as well as the xUnit project.
2. After the xUnit process, run `tests/Darkraise.Core.Tests/bin/<configuration>/net10.0/darkraise-core-tests.exe` under the same per-process timeout, with: one `--filter` per `|` alternative of the filter text, a leading `FullyQualifiedName~` removed from each; one `--not-trait` per `--exclude-trait`; `--results <trx dir>/core-native.trx` and `--junit <junit dir>/core-native.xml` when those directories are given.
3. Read the counts from the `result:` line and print them in the totals line the script prints for every process; print the `skip` lines; print each `FAIL` line with its indented message lines once, as the script prints xUnit's failures.
4. Treat exit code 3 as "no test matched", as the script treats xUnit's 8. The suite ran a test when either process did; print `core: no match` only when neither matched; the suite fails when either process failed.
5. Add `darkraise-core-tests` to the images the cleanup kills.
6. Update the usage comment at the top of the script.

- [ ] **Step 4: Run the tests to verify they pass**

Run: `TOOLS(test_testing_framework_acceptance.py)`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add tools/test.sh tools/tests/test_testing_framework_acceptance.py
git commit -m "feat(tools): run the framework host in test.sh"
```

### Task 18: Move the slice to tests/Darkraise.Core.Tests

**Files:**
- Create: `tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj`
- Move: `tests/Darkraise.Tests/IO` to `tests/Darkraise.Core.Tests/IO`, `tests/Darkraise.Tests/Text` to `tests/Darkraise.Core.Tests/Text` (24 files, `git mv`)
- Modify: `Darkraise Framework.slnx`
- Modify: `tests/Darkraise.Tests/Testing/Census/SliceSources.cs`
- Modify: `tests/Darkraise.Tests/Aot/AotProjectTests.cs`
- Modify: `docs/dforge/registers/2026-11-30-testing-framework.md`
- Test: `tests/Darkraise.Tests/Testing/SliceGuardTests.cs`

**Interfaces:**
- Consumes: C13 (the project file, `SliceSources.Directories`), C11 (the generator as an analyzer), C6.
- Produces: C13 (`darkraise-core-tests`), the slice count `<S>` recorded in the register (Task 20 reads it).

**Items:** 5
**Depends on:** Task 16, Task 17
**Evaluation:** files 2 - spec 1 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Testing/SliceGuardTests.cs::The_old_folders_hold_no_file` (unit): asserts neither `tests/Darkraise.Tests/IO` nor `tests/Darkraise.Tests/Text` holds a file, with the failure message `move the file to tests/Darkraise.Core.Tests: <the first file found>`; fails today because both folders hold the slice.
- `…::The_new_project_holds_the_moved_files` (unit): asserts each of the 24 relative paths (`IO/AllocationHookTests.cs`, `IO/Bits/BitReaderTests.cs`, `IO/Bits/BitWriterTests.cs`, `IO/ByteSourceTests.cs`, `IO/Compression/BoolCoderTests.cs`, `IO/Compression/HuffmanCodeBuilderTests.cs`, `IO/Compression/HuffmanDecodeTableTests.cs`, `IO/Compression/LzwTests.cs`, `IO/Compression/QmDecoderTests.cs`, `IO/Containers/ContainerLimitsTests.cs`, `IO/Containers/HeifMetaTests.cs`, `IO/Containers/IsoBmffReaderTests.cs`, `IO/Containers/IsoTrackTests.cs`, `IO/Containers/RiffReaderTests.cs`, `IO/Containers/TiffIfdWriterTests.cs`, `IO/Containers/TiffReaderTests.cs`, `Text/FuzzyMatcherTests.cs`, `Text/Html/HtmlCollectionConcurrencyTests.cs`, `Text/Html/HtmlDomTests.cs`, `Text/Html/HtmlExtensionsTests.cs`, `Text/Html/HtmlParserTests.cs`, `Text/Html/XPathTests.cs`, `Text/Structured/StructuredTextReaderTests.cs`, `Text/TextEncryptorTests.cs`) exists under `tests/Darkraise.Core.Tests`; fails today because the project does not exist.
- `…::No_file_of_the_new_project_names_xunit` (unit): asserts no file under `tests/Darkraise.Core.Tests` outside `bin` and `obj` contains the text `Xunit`; fails today because the project does not exist (the test requires at least 24 files).
- Extend `tests/Darkraise.Tests/Aot/AotProjectTests.cs::Neither_assembly_switches_trim_or_aot_warnings_off`: the sweep also covers `tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj` and its sources; fails today because the project file does not exist.
- `tests/Darkraise.Tests/Testing/Census/SliceBindingTests.cs::Every_call_site_binds_the_same_overload_under_both_frameworks` (Task 7) runs over the new location once `SliceSources.Directories` is repointed; it fails if the constant still names the emptied folders, because `The_slice_has_its_call_sites` requires 1,000 sites.

- [ ] **Step 2: Record the counts before, and run the tests to verify they fail**

Run, at the commit before the move, under the memory cap: build `tests/Darkraise.Tests`, then `dotnet tests/Darkraise.Tests/bin/Release/net10.0/Darkraise.Tests.dll --list-tests --no-ansi` once with no filter and once with `--filter "FullyQualifiedName~Darkraise.Tests.IO.|FullyQualifiedName~Darkraise.Tests.Text."`, counting the listed tests as `tools/test.sh`'s `run_sharded` counts its listing. Keep the two numbers as `<T>` (whole suite) and `<S>` (slice) and the two listings in `.dforge/`.
Then: `XUNIT(FullyQualifiedName~Darkraise.Tests.Testing.SliceGuardTests)`
Expected: FAIL (the old folders hold files).

- [ ] **Step 3: Implement**

1. Create the project file exactly as C13 gives it and add the solution entry.
2. `git mv tests/Darkraise.Tests/IO tests/Darkraise.Core.Tests/IO` and `git mv tests/Darkraise.Tests/Text tests/Darkraise.Core.Tests/Text`; then remove the explicit usings: `rg -l '^using Xunit;$' tests/Darkraise.Core.Tests | xargs sed -i '/^using Xunit;$/d'`. No other line of a moved file changes.
3. Repoint `SliceSources.Directories` to `tests/Darkraise.Core.Tests` (excluding `bin` and `obj`).
4. Build `tests/Darkraise.Core.Tests` and run `dotnet tests/Darkraise.Core.Tests/bin/Release/net10.0/darkraise-core-tests.dll --results "$JIT_OUT/jit.trx" --journal "$JIT_OUT/jit.journal"` with `JIT_OUT=$(mktemp -d)` (deleted after step 6). A compile error, a `DRTEST` error or a failing test is a framework defect: fix it in `src/Darkraise.Testing` or the generator with a test beside the owning task's tests, never in the moved file.
5. Count: `darkraise-core-tests.dll --list | wc -l` must equal `<S>`, and the xUnit suite's listing after the move must equal `<T>` minus `<S>`. When xUnit lists a theory as one line (Assumptions), take `<S>` and `<T>` from the executed totals of the two xUnit runs instead and say so in the register.
6. Publish natively under the cap: `export OUT=$(mktemp -d); systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- bash -c 'timeout 900 dotnet publish tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj -c Release -r linux-x64 -o "$OUT" -m:2'`; the publish prints no `IL2` or `IL3` warning; `"$OUT/darkraise-core-tests"` exits 0 with the same `result:` line as the JIT run, and its `--list` output is byte-identical (`cmp`) to the JIT build's. Delete `$OUT`.
7. Record in the register, keeping row 5's existing note and appending: `bash <plugin-root>/scripts/register set <register> 5 planned --note "<the existing note>; move commit: xUnit listed <S> cases for IO and Text and <T> for the core suite before the move; after it darkraise-core-tests --list prints <S> and the xUnit core suite lists <T minus S>"`.

- [ ] **Step 4: Run the tests to verify they pass**

Run: the plan header's Task check.
Expected: PASS; `darkraise-core-tests` prints `result: <n> passed, 0 failed` with no `not run` part.

- [ ] **Step 5: Commit**

```bash
git add tests/Darkraise.Core.Tests tests/Darkraise.Tests "Darkraise Framework.slnx" src/Darkraise.Testing src/Darkraise.Testing.Generators
git add -f docs/dforge/registers/2026-11-30-testing-framework.md
git commit -m "test(core): move IO and Text onto the framework"
```

### Task 19: darkraise-aot on the runner

**Files:**
- Modify: `tests/Darkraise.AotTests/CheckHost.cs`
- Modify: `tests/Darkraise.AotTests/Darkraise.AotTests.csproj`
- Modify: `tests/Darkraise.AotTests/README.md`
- Delete: `tests/Darkraise.AotTests/TrxReport.cs`
- Modify: `tests/Darkraise.Tests/Aot/aot-matrix.acceptance.cs`
- Modify: `tests/Darkraise.Tests/Aot/CheckHostTests.cs`
- Modify: `tests/Darkraise.Tests/Aot/CheckIsolationTests.cs`
- Modify: `tests/Darkraise.Tests/Aot/AotProjectTests.cs`
- Modify: `tools/tests/test_aot_matrix_acceptance.py`
- Modify: `tools/tests/fixtures/trx/aot.trx`

**Interfaces:**
- Consumes: C2 (`TestRunner.RunAsync`, `TestCase`, `TestRunOptions`, `TestFailedException`), C3, C4, C5, C6 (`--report-from` through `TestHost`).
- Produces: nothing a later task consumes.

**Depends on:** Task 12
**Evaluation:** files 2 - spec 2 - coupling 1 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Aot/CheckHostTests.cs::A_journal_line_follows_every_check_and_the_results_file_is_written_once` (unit; it replaces `The_results_file_is_rewritten_after_every_check_and_a_later_failure_exits_1`): given `--results F` and three checks of which the second fails and the third's body reads the disk, asserts that inside the third check `F.journal` holds the complete `end` lines of the first two and `F` does not exist; that after the run `F` exists with three results and the code is 1; fails today because the host rewrites `F` after every check and writes no journal.
- `tests/Darkraise.Tests/Aot/aot-matrix.acceptance.cs::a3_results_file_is_written_before_and_after_every_result` is rewritten under the name `a3_a_journal_line_is_written_after_every_result` to the same statement through the acceptance file's own helpers; fails today for the same reason.
- `tests/Darkraise.Tests/Aot/CheckHostTests.cs::A_torn_run_rebuilds_through_a_framework_host` (unit): given the journal of a run of three checks cut after `start <second label>`, asserts `TestHost.RunAsync(["--report-from", journal, "--results", rebuilt], [], …)` returns 1 and the rebuilt TRX holds the first check with its outcome, the second `Failed` and the third `NotExecuted`; fails today because the host writes no journal.
- `…::A_cancelled_run_returns_1_with_the_later_checks_not_run` (unit): given the internal overload of `CheckHost.Run` with a token the second check cancels, three checks all passing, asserts the code is 1, the third check's body never ran and the output's last line is `result: 2 passed, 0 failed, 1 not run`; fails today because the overload does not exist.
- `…::The_app_registers_no_signal_handler` (unit): asserts no `.cs` file under `tests/Darkraise.AotTests` contains `PosixSignalRegistration` or `CancelKeyPress`; passes today and holds the rule.
- Extend `tests/Darkraise.Tests/Aot/AotProjectTests.cs::The_app_is_a_plain_native_aot_host`: the project's `ProjectReference`s are exactly `Darkraise.csproj` and `Darkraise.Testing.csproj`; fails today because there is one.
- `tools/tests/test_aot_matrix_acceptance.py::test_a2_no_package_no_other_project_no_instruction_set`: the reference list becomes those two; its two A2 sweeps (`test_a2_no_warning_is_hidden_in_either_project_or_the_props_they_import`, `test_a2_no_assembly_or_module_level_suppression_in_the_sources`) also cover `src/Darkraise.Testing`; fail today because the app has one reference.
- The existing tests of `CheckHostTests.cs`, `CheckArgumentsTests.cs`, `CheckRegistryTests.cs` and the `a3_`, `a5_` and `a8_` tests of the acceptance file keep their assertions on exit codes and on the `start`, `pass`, `FAIL` and `result:` lines unchanged; they are this task's regression net.

- [ ] **Step 2: Run the tests to verify they fail**

Run: `XUNIT(FullyQualifiedName~Darkraise.Tests.Aot.)` and `TOOLS(test_aot_matrix_acceptance.py)`
Expected: the build fails for the missing overload; the tool test fails on the reference list.

- [ ] **Step 3: Implement**

1. `Darkraise.AotTests.csproj` gains `<ProjectReference Include="../../src/Darkraise.Testing/Darkraise.Testing.csproj" />`. Delete `TrxReport.cs`.
2. `CheckHost.Run` keeps its six-parameter signature and gains an internal overload with a trailing `CancellationToken`; the six-parameter one passes `default`. It parses and selects by module prefix as today. It checks `--expect` before it calls the runner: on a mismatch it writes the platform line to the output, the `darkraise-aot: expected widths <expected>, found <found>` line to the error writer and returns 1, as `Expect_fails_before_any_check_when_the_widths_differ` asserts. Otherwise it prints nothing itself: the platform line is `TestRunOptions.Banner`, so with an unwritable results path the output stays empty and the error writer holds one `darkraise-aot: cannot write ` line (C4), as `An_unwritable_results_path_exits_1_before_any_check` asserts. One behaviour changes and no test holds it: with an unwritable results path and an `--expect` mismatch together, the app reports the width mismatch, not `cannot write` (still code 1, no check run), and an `--expect` mismatch leaves no results file. Then it turns each selected check into a `TestCase` (id and display name `<Module> <Name>`, no group needed with one worker, body: run the check as `RunOne` does today and throw `TestFailedException` with the text `RunOne` returns) and calls `TestRunner.RunAsync` with `Workers = 1`, `Verbose = true`, `DefaultTimeout = TimeSpan.Zero`, `ProgramName = "darkraise-aot"`, `Banner` = the platform line, `ResultsPath` and, when `--results` is given, `JournalPath` = the results path plus `.journal`, blocking on the returned task.
3. The clock: a private `TimeProvider` subclass over the `Func<DateTimeOffset>` whose `GetUtcNow()` returns `clock()`, whose `GetTimestamp()` returns `clock().UtcTicks` and whose `TimestampFrequency` is `TimeSpan.TicksPerSecond`, so the seconds the existing tests pin stay as they are (C2's clock discipline).
4. After the run: the `ran <n> checks, expected at least <m>` line as today; the code is 1 when a check failed, the run ended early, a check was not run, too few checks were selected or `WriteFailed` is set, else 0.
5. Guards, each with its reason: `CheckIsolationTests.cs` drops `using Darkraise.Testing.Trx` and the `TrxReport` entry of its allow-list (the type is gone); the acceptance file's `FileAndNetworkReferences` skips only the outer type `Program`, no longer `TrxReport` (the type is gone and no app type writes a file any more; the runner is outside the app), while `a8_nothing_but_the_temp_directory_lifecycle_offends` keeps its exemption of `CheckContext`'s `CreateTempDirectory` and `Dispose` (A24); any test that built `TrxResult` values reads the TRX file instead; `test_a14_a_failed_publish_skips_only_the_run_step` is left for Task 20, which adds the step it must allow.
6. Regenerate `tools/tests/fixtures/trx/aot.trx` from the runner's writer through the test that compares it (`The_results_file_is_the_fixture`): run it once to write the new file, read the difference from the old fixture (it must be limited to what C5 changes and the run's finish time), then keep the test comparing. `tools/tests/test_ci_summary.py` must still pass on it.
7. `tests/Darkraise.AotTests/README.md`: the sentence that says the results file is rewritten after every check now says a journal `<results>.journal` gets a line after every check and the results file is written once at the end, and that `darkraise-core-tests --report-from` rebuilds a report from the journal.
8. Check: `git diff master -- tests/Darkraise.AotTests/Modules tests/Darkraise.AotTests/Simd tests/Darkraise.AotTests/Check.cs tests/Darkraise.AotTests/CheckRegistry.cs tests/Darkraise.AotTests/Platform.cs` prints nothing. Publish the app natively under the cap (the command in `CLAUDE.md`) with no warning, run `"$AOT_OUT/darkraise-aot" --expect v128 --results "$AOT_OUT/r.trx"`: exit 0, the same line shapes as before, `r.trx` and `r.trx.journal` exist. Delete `$AOT_OUT`.

- [ ] **Step 4: Run the tests to verify they pass**

Run: `XUNIT(FullyQualifiedName~Darkraise.Tests.Aot.)` and `python3 -m unittest discover -s tools/tests`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
csharpier format tests/Darkraise.AotTests/CheckHost.cs tests/Darkraise.Tests/Aot
git add tests/Darkraise.AotTests tests/Darkraise.Tests/Aot tools/tests
git commit -m "refactor(aot): host the check app on the runner"
```

### Task 20: Workflow steps

**Files:**
- Modify: `.github/workflows/portable-tests.yml`
- Modify: `.github/workflows/ci.yml`
- Test: `tools/tests/test_workflows.py`
- Test: `tools/tests/test_aot_matrix_acceptance.py`
- Test: `tools/tests/test_testing_framework_acceptance.py`

**Interfaces:**
- Consumes: C6 (options, exit codes), C13 (the project, the recorded slice count `<S>` in register row 5).
- Produces: nothing a later task consumes.

**Items:** 2, 4
**Depends on:** Task 18, Task 19
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 2 = 6

- [ ] **Step 1: Write the failing test**

- `tools/tests/test_workflows.py::test_pool_builds_runs_publishes_and_compares_the_framework_tests` (unit): given the `linux` job of `portable-tests.yml`, asserts these steps exist in this order after `AOT tests (linux-x64)` and before `Publish the data test app`, each with `!cancelled()` and the outcome of the step it depends on in its `if`: `Build the framework tests` (id `core-tests`; `dotnet build tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj -c Release -m:2`), `Framework tests (JIT)` (runs `tests/Darkraise.Core.Tests/bin/Release/net10.0/darkraise-core-tests.dll` with `--minimum-expected-tests <S>`, `--results "$GITHUB_WORKSPACE/test-results/core-tests/core-tests.trx"`, `--journal "$RUNNER_TEMP/core-tests.journal"`, and writes `--list` to `$RUNNER_TEMP/core-tests.list`), `Publish the framework tests` (id `core-tests-aot`, `timeout-minutes: 15`, `dotnet publish tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj -c Release -r linux-x64 -o "$RUNNER_TEMP/core-tests-aot" -m:2`), `Framework tests (linux-x64)` (`timeout-minutes: 10`; the published binary with the same minimum, `--results "$GITHUB_WORKSPACE/test-results/core-tests-aot/core-tests-aot.trx"`, `--journal "$RUNNER_TEMP/core-tests-aot.journal"`, and `--list` to `$RUNNER_TEMP/core-tests-aot.list`), `Framework runs agree` (`python3 tools/ci-summary.py --same-counts core-tests=test-results/core-tests core-tests-aot=test-results/core-tests-aot` and `cmp "$RUNNER_TEMP/core-tests.list" "$RUNNER_TEMP/core-tests-aot.list"`); fails today because the steps do not exist.
- `…::test_a_crashed_run_gets_its_report_from_the_journal` (unit): asserts a step `Rebuild reports from journals` follows `Framework runs agree`, runs when `!cancelled() && steps.core-tests.outcome == 'success'`, and for each of the three pairs (`test-results/aot/aot.trx` with its `.journal`, the two framework runs with their journals) calls `darkraise-core-tests.dll --report-from <journal> --results <trx>` only when the journal exists and the TRX does not, never failing the job; and that the `Summary` step adds the suites `core-tests` and `core-tests-aot` when their directories exist and comes after it; fails today for the same reason.
- `…::test_macos_runs_the_framework_tests_under_the_jit` (unit): asserts the `macos` job builds the project, runs the dll with the same minimum, a `--results` path under `test-results/core-tests` and a `--journal`, and that its `Summary` step names the suite; fails today for the same reason.
- `…::test_aot_dispatch_legs_publish_and_run_the_framework_tests` (unit): asserts each matrix leg of `ci.yml`'s `aot` job carries a `tests_exe` (`darkraise-core-tests.exe` on win-x64, `darkraise-core-tests` elsewhere) and the job has, after `AOT tests (win-x64, x86-64-v3)` and before `Upload test results`, the steps `Publish the framework tests` (id `core-tests-publish`, `timeout-minutes: 15`), `Framework tests (${{ matrix.rid }})` (`timeout-minutes: 10`, the same minimum, `--results` under `test-results/core-tests-aot/${{ matrix.rid }}` and a `--journal`), and `Rebuild reports from journals` (the published binary with `--report-from`), each with `shell: bash`; fails today for the same reason.
- `…::test_the_windows_job_runs_both_core_hosts` (unit): asserts the `windows` job's `Core tests` step still calls `tools/test.sh --project core` with `--trx`, and that its Summary reads the directory that receives `core-native.trx`; passes today and holds the step.
- Update `tools/tests/test_aot_matrix_acceptance.py::test_a14_a_failed_publish_skips_only_the_run_step`: the steps that read `steps.aot` are the run step and nothing else; the rebuild step is conditioned on `steps.core-tests` (this is the spec's second option); fails if the rebuild step reads `steps.aot`.
- `tools/tests/test_testing_framework_acceptance.py::test_a20_the_minimum_is_the_recorded_slice_count` (unit): given register row 5's note, asserts the number after `darkraise-core-tests --list prints ` equals every `--minimum-expected-tests` value passed to `darkraise-core-tests` in the two workflow files, and that the `--minimum-expected-checks` values are still 67; fails today because the workflows pass no such option.

- [ ] **Step 2: Run the tests to verify they fail**

Run: `TOOLS(test_workflows.py)` and `TOOLS(test_testing_framework_acceptance.py)`
Expected: FAIL for the missing steps.

- [ ] **Step 3: Implement**

1. Write the steps exactly as the tests name them, with a comment above the publish step saying the native compiler runs before the database servers start. The pool's AOT run step is unchanged (its `--results` already makes the host write `aot.trx.journal` beside it).
2. `Rebuild reports from journals` is a `bash` loop over the pairs with `|| true` on each rebuild, so a failed rebuild never hides the run's own red step.
3. The `Summary` steps add the new suites the way they add `aot`.
4. Keep every existing step's name, condition and command (the workflow tests pin them); raise no timeout of a job unless a test requires it, and say why in a comment if so.

- [ ] **Step 4: Run the tests to verify they pass**

Run: `python3 -m unittest discover -s tools/tests`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add .github/workflows tools/tests
git commit -m "ci: build and run the framework tests"
```

### Task 21: Measuring against xUnit

**Files:**
- Create: `tools/testing/compare.py`
- Modify: `docs/dforge/registers/2026-11-30-testing-framework.md`
- Test: `tools/tests/test_testing_compare.py`

**Interfaces:**
- Consumes: C6 (`--filter`, `--list`), C13 (the slice project), the two framework projects.
- Produces: nothing a later task consumes.

**Items:** 3
**Depends on:** Task 18
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

`compare.py [--runs N] [--only synthetic|slice] [--keep DIR]` (default 5 runs). It prints one line per measurement, `<measurement>: framework-jit <s> s, framework-aot <s> s, xunit-jit <s> s`, and for a gated one ` — <host> ratio <r> (limit <l>): ok|FAILED` per gated host; it exits 1 when a gated ratio is above its limit, 2 on a build or publish failure.

- [ ] **Step 1: Write the failing test**

- `tools/tests/test_testing_compare.py::test_the_synthetic_suite_is_20000_empty_tests_in_400_classes` (unit): given `compare.synthetic_sources()`, asserts 400 class declarations, 20,000 `[Fact]` methods with empty bodies, 50 per class, no `using Xunit` and no `using Darkraise.Testing` line (the global using supplies the framework); fails today because the module does not exist.
- `…::test_the_xunit_copy_differs_only_in_its_project_file` (unit): given the two project texts `compare.py` writes for one source directory, asserts the xUnit one references `xunit.v3` at the version of `tests/Directory.Build.props` with `<Using Include="Xunit" />`, the framework one references the two framework projects with `<Using Include="Darkraise.Testing" />`, and the source files are the same list; fails today for the same reason.
- `…::test_the_median_of_five` (unit): given the times 5, 1, 4, 2, 3, asserts 3; fails today for the same reason.
- `…::test_the_gates_and_the_exit_code` (unit): given medians where the synthetic full run is 0.25 of xUnit's for the framework's JIT host, asserts the exit code 0; at 0.26, 1; for the one-test measurement, limits 0.5 (JIT) and 0.1 (native), each against the xUnit JIT median; and the slice's three times printed with no ratio and no effect on the code; fails today for the same reason.
- `…::test_builds_run_under_the_memory_cap` (unit): given the command lists `compare.py` builds for `dotnet build` and `dotnet publish`, asserts each starts with `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% --` when `systemd-run` is on the path, carries `-m:2` and has a timeout; fails today for the same reason.

- [ ] **Step 2: Run the tests to verify they fail**

Run: `TOOLS(test_testing_compare.py)`
Expected: FAIL (`No module named`, or the import of `tools/testing/compare.py` fails).

- [ ] **Step 3: Implement**

1. For each of the two source sets (the synthetic suite it writes; a copy of `tests/Darkraise.Core.Tests`'s sources), in a temporary directory: build the framework host for the JIT, publish it with NativeAOT for the host's runtime identifier, and build an xUnit 4.0.2 host from the same sources with the global using swapped (the slice copy also needs the `InternalsVisibleTo` name: build the xUnit copy with the assembly name `darkraise-core-tests`).
2. Measure the wall time of the whole process with `time.perf_counter()`, five runs each, after one unmeasured warm-up run: the synthetic suite in full; one test of it selected by a filter (`--filter <one id>` for the framework, `--filter-method` for xUnit); the slice in full. Both JIT hosts run with their default parallelism.
3. Print the lines and compute the code as the tests state. Remove the temporary directory unless `--keep` is given. Shut the build server down at the end.
4. Run it on the dev host: `timeout 3000 python3 tools/testing/compare.py`. It must exit 0, and the synthetic framework host's `--list | wc -l` must print 20000 (add that check to the tool: it fails with exit 2 otherwise). A ratio above its limit is a performance defect in the runner or the generated registry: find the cost with dforge:systematic-debugging and fix it there, with a test where a test can hold it; never loosen a limit.
5. Record the tool's whole output in the register: `bash <plugin-root>/scripts/register set <register> 3 planned --note "<the existing note>; compare.py on the dev host, <date>: <its output lines joined with ' | '>"`.

- [ ] **Step 4: Run the tests to verify they pass**

Run: `TOOLS(test_testing_compare.py)`
Expected: PASS; step 3's run exited 0 and its output is in the register.

- [ ] **Step 5: Commit**

```bash
git add tools/testing/compare.py tools/tests/test_testing_compare.py src/Darkraise.Testing src/Darkraise.Testing.Generators
git add -f docs/dforge/registers/2026-11-30-testing-framework.md
git commit -m "feat(tools): measure the framework against xUnit"
```

### Task 22: Documentation

**Files:**
- Modify: `src/Darkraise.Testing/README.md`
- Modify: `CLAUDE.md`
- Create: `tests/Darkraise.Testing.Fixture/ReadmeSamples.cs`
- Test: `tests/Darkraise.Tests/Testing/ReadmeTests.cs`

**Interfaces:**
- Consumes: C6, C11 (`Diagnostics.All`), C12 (`FixtureProcess`, the `readme` kind).
- Produces: nothing a later task consumes.

**Items:** 1
**Depends on:** Task 16, Task 20, Task 21
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 0 = 4

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Testing/ReadmeTests.cs::Each_sample_is_a_test_body` (unit): given every fenced `csharp` block of `src/Darkraise.Testing/README.md` that follows a line `<!-- sample: <name> -->`, asserts its text equals, after the common indentation is removed, the lines between `// README:<name>` and `// README:end` in `tests/Darkraise.Testing.Fixture/ReadmeSamples.cs`, as `tests/Darkraise.Tests/Imaging/Architecture/CodecDocumentationTests.cs` compares its samples; asserts there are at least five samples (a fact, a theory with inline data, member data, a skip, a lifetime with output); fails today because the README has no sample.
- `…::The_samples_run` (e2e): given `FixtureProcess.Run(["--trait", "Kind=readme"], TimeSpan.FromSeconds(60))`, asserts the exit code is 0 and the result line counts at least five passed tests; fails today because the fixture has no such test.
- `…::The_readme_lists_every_diagnostic` (unit): asserts the README's `## Diagnostics` table has one row per descriptor of `Diagnostics.All`, with its id; fails today because the section does not exist.
- `…::The_readme_states_the_command_line` (unit): asserts the README's `## Command line` section names every option of C6 and its exit-code table has the codes 2, 4, 1, 5, 3, 0 in that order; fails today for the same reason.

- [ ] **Step 2: Run the tests to verify they fail**

Run: `XUNIT(FullyQualifiedName~Darkraise.Tests.Testing.ReadmeTests)`
Expected: FAIL.

- [ ] **Step 3: Implement**

1. `README.md`, in this order: what the module is and what it is not (spec §1's out-of-scope list in one paragraph); `## Writing a test` (the project file of C13 as the model, the samples); `## The surface` (the name table of spec §3.3); `## Assertion census` (already there); `## Command line` (options, exit codes, selection rule); `## The journal` (the format of C4 and `--report-from`); `## Diagnostics` (the `DRTEST` table); `## Moving a file from xUnit` (the steps Task 18 took, what stays on xUnit and why: fixtures, `[ClassData]`, `Assert.Equivalent`, orderers).
2. `ReadmeSamples.cs`: class `Kind09Readme` (C12) with the sample tests and their markers, each with the trait `Kind=readme`.
3. `CLAUDE.md`: in Build Commands, the `tools/test.sh` line's note that `core` runs two hosts, and lines for `dotnet tests/Darkraise.Core.Tests/bin/Release/net10.0/darkraise-core-tests.dll [options]`, its NativeAOT publish and `python3 tools/testing/compare.py`; in CI, the pool's framework steps, the macOS step and the `aot=true` legs; in Testing & Build Gotchas, one framework per project and that the runner never sets the culture; in Project Architecture, a section for `Darkraise.Testing` and `Darkraise.Testing.Generators`; in Tests & Samples, `Darkraise.Core.Tests` and `Darkraise.Testing.Fixture`, and the changed `Darkraise.AotTests` and `Darkraise.Tests` entries; the suite counts where they are stated.
4. Check gate 2 once more: `git ls-files 'src/*.csproj' | LC_ALL=C sort | diff - tools/gates/src-projects.txt` prints nothing.

- [ ] **Step 4: Run the tests to verify they pass**

Run: the plan header's Task check.
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
csharpier format tests/Darkraise.Testing.Fixture tests/Darkraise.Tests/Testing
git add src/Darkraise.Testing/README.md CLAUDE.md tests/Darkraise.Testing.Fixture tests/Darkraise.Tests/Testing
git commit -m "docs(testing): document the testing framework"
```
