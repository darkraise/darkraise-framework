# Review record: 2026-11-30-testing-framework

Plan: docs/dforge/plans/2026-11-30-testing-framework.md
Retained: 2026-11-30

Final review: Ruling: (unseated) ManualClockTests allowed one TimeProvider subclass in the test assembly; the framework tests (Tasks 8-12) need clocks that step on each reading to check the runner clock discipline, so the guard now leaves out the Darkraise.Tests.Testing namespaces; ImagingAssemblyTests allowed grants gain darkraise-core-tests (C13) — fix 1c75d98e5, pushed; local whole core suite: both pass, 3 dev-host failures not seen on the pool (data AOT A7, gates a20 LFS asset, DontStarve locked folder as root) — a reader may prefer the framework tests on ManualClock
Review depth: full (spec,task-risk:8)
Final review: ci-mirror pass at 22006b1d9 (tools tests, Darkraise.Tests build); ui-proof ok (gate off); Claude review (judge-opus) with fixes: 0C 3I 6M; lenses security 0C 0I 1M, silent-failures 0C 2I 3M, test-quality 0C 1I 4M, code-quality 0C 0I 7M; external round agy OK (no findings), codex SKIPPED (setting): one list, no dedupe judge
Acceptance QA: complete — 35 pass, 1 fail, 0 flaky, 2 cannot-test, 2 demo
Final review: fix wave in progress (uncommitted, review HEAD a60811c45 after QA): done so far — record classes now hold tests (ModelBuilder.MayHoldTests/MayDefineCollection take record classes; MappingTests.A_record_class_holds_tests); TimeoutTests grace 1 s; SequenceEquality compares sequences before IEquatable (ImmutableArray differential cases) and README names the set divergence (sets via Equal<T>(T,T) in order: plan step 3.2 fallback, Task 4 ruling) — QA A13 to be recorded REJECTED with that evidence; empty MemberData and wrong-length rows fail the method (ClassEmitter; MappingTests theory); TestHostTests.Only_the_two_argument_overload_listens_for_signals. Remaining minors: test_workflows main guard, OutcomeTests tr-TR, Scheduler group order, ManualClockTests named types, ci.yml aot-leg rebuild gating and core-tests-aot upload, census writer SliceSources, compare.py XML escape, Dispose exception masking, Differential.Outcome crash vs fail, macOS rebuild/summary, CommandLineTests rows, large --timeout, CTS dispose, README lifetime sample / --report-from exit 5 / DRTEST006 wording, AotTests README exit codes; census writer skip-test to reject (a writer by design); QA A22/A23 no-surface: A22 evidenced by push run 46390354298, A23 owed (hosted runners refused for billing)
Final review: fix wave checkpoint (all uncommitted, not yet built or run in C#): also done — test_workflows main guard moved to the end; OutcomeTests picks fr-FR on a tr-TR host; Scheduler: a later case of a group waits behind an earlier waiting one (SchedulingTests.A_later_case_of_a_group_waits_behind_an_earlier_one_waiting_for_a_resource); ManualTimeProvider deleted (staged removal), its users (TimeoutTests, TestHostTests, testing-framework.acceptance.cs: type name only) use ManualClock; ManualClockTests exempts the three named stepping clocks; census writer adds SliceSources.Read() and counts slice sites by SliceSources.Directories; compare.py msbuild_path escapes project paths (+ test; Python compare and workflow tests OK); Differential.Outcome returns Crash for non-assertion exceptions. Still to do: ci.yml aot-leg rebuild gating (!cancelled()) and core-tests-aot upload; macOS rebuild step and Summary row for a missing suite; CommandLineTests rows (--minimum-expected-tests abc, --trait =v); --timeout above the timer limit a usage error; dispose each case CancellationTokenSource; Dispose exception masking the test failure (generated body); README lifetime sample class line, --report-from exit 5, DRTEST006 public or internal; AotTests README exit codes; then build + Testing.|Aot. run + darkraise-core-tests + tools tests (scratchpad run-tc.sh), commit, final-fix-report.md, scoped re-review (FIX_BASE 22006b1d9), push for CI and ci-wait, Retained lines, Final review: clean, finishing (keep). Rejections to record: census writer skip-test (a writer by design); QA A13 (a set via Equal<T>(T,T) compares in order: plan step 3.2 fallback and Task 4 ruling, README now names it); QA A22 (evidence: push run 46390354298 green), A23 (owed: hosted runners refused for billing, register row 2)
Final review: fix wave committed (commits 22006b1d9..a243edf0d: ea17ebe2d d6f33f668 5ce27d6da 2e32c7af4 4aeb82a4c 8f6096ca3 ae6051532 a243edf0d); verified: task check tools 546 OK (17 skipped), xUnit Testing.|Aot. 777 passed 1 skipped, darkraise-core-tests 959 passed; acceptance classes 39/40 (A13 disputed); final-fix-report.md written; scoped re-review dispatched (dforge:judge-sonnet-high, FIX_BASE 22006b1d9)
Final review: scoped re-review (22006b1d9..a243edf0d, dforge:judge-sonnet-high) — open 4: findings 1-21 addressed, rejections 22-25 upheld (census writer, A13, A22, A23); open: A13 set row not yet deferred (Important), struct tests dropped (Minor), census writer unexercised (Minor), register row 2 note (Minor, out of scope). Follow-up: A24 tool check fixed for CI (772359e36, 19c175a23), A13 deferred to register row 10 with its set row skipped naming it (c93107426), census writer run (77 lines, 1451 slice uses); second re-review dispatched over a243edf0d..c93107426
Final review: minor (deferred): a [Fact] in a struct or record struct is silently not discovered (ModelBuilder.AsClass); xUnit does not discover struct tests either; a DRTEST diagnostic would close it
Final review: minor (deferred): each case's CancellationTokenSource is never disposed (TestRunner CaseRun.Cancellation); the final review allowed it to stay deferred
final review lens security — 0 Critical, 0 Important, 1 Minor; fixed 1, rejected 0
final review lens silent-failures — 0 Critical, 2 Important, 3 Minor; fixed 5, rejected 0
final review lens test-quality — 0 Critical, 1 Important, 4 Minor; fixed 4, rejected 1
final review lens code-quality — 0 Critical, 0 Important, 7 Minor; fixed 6, rejected 0; parts lang-csharp=2,lang-python=1,docs-comments=4
Final review: re-review 2 (a243edf0d..c93107426) addressed, open 0 (2 Minor: acceptance file reformat churn; branch_base on a shallow clone); re-review 3 (c93107426..9c16ead4b, A24 branch_changes) addressed, open 0 (3 Minor limits: a topic merge's second parent, HEAD already in master, untracked files); CI push 46402085088 failed A10 (darkraise-core-tests not built before the xUnit step) -> 1b5afec2c (Darkraise.Tests builds Darkraise.Core.Tests, ReferenceOutputAssembly=false; task check green, acceptance 40 passed 1 skipped); waiting: CI push run on 1b5afec2c (scratchpad ci-wait8.out) and re-review 4 (final-rereview-4-report.md); then Test ratio, gates 5/6, Final review: clean (commits 081837f..<head7>), finishing (keep)
Test ratio: 10614 test / 5801 code lines (081837f..1b5afec)
Final review: re-review 4 (9c16ead4b..1b5afec2c) addressed, open 0 (1 Minor: A10 hardcodes bin/Release); CI push run 46405435382 on 1b5afec2c: portable / linux success
Final review: clean (commits 081837f..1b5afec, 0 parked)
Final review: re-review 5 (1b5afec2c..9cea060c4, the master merge, dforge:judge-sonnet-high) dispatched; fix report item 29: no combined diff, no file overlap with the branch
Final review: re-review 5 (1b5afec2c..9cea060c4) addressed, open 0 (0 Critical, 0 Important, 0 Minor)
Final review: clean (commits 081837f..9cea060, 0 parked)

## Amendments

## A1 — Task 22
Reason: the readme fixture tests change the listing that Task 16's `--list` test may pin id by id, in a file Task 22 does not list.
Cost if wrong: one listed file that needs no change.
### Old
````text
- Create: `tests/Darkraise.Testing.Fixture/ReadmeSamples.cs`
````
### New
````text
- Create: `tests/Darkraise.Testing.Fixture/ReadmeSamples.cs`
- Modify: `tests/Darkraise.Tests/Testing/Containment/ContainmentTests.cs` (only when `The_list_is_stable_and_names_every_fixture_test` names the fixture's ids one by one: add the `Kind09Readme` ids at their place in ordinal class order)
````

## A2 — Task 1
Reason: the helper move touches a file and creates a class that are not in Task 1's Files, against the repository's private-copy pattern.
Cost if wrong: one more private copy of the root walk.
### Old
````text
4. The repository root is found as `tests/Darkraise.Tests/Aot/AotProjectTests.cs::RepositoryRoot` finds it; move that helper to an internal static class both can call if it is private.
````
### New
````text
4. The repository root is found as `tests/Darkraise.Tests/Aot/AotProjectTests.cs::RepositoryRoot` finds it. That helper is private, and each test class keeps its own copy, so give `CallSiteCensus` an `internal static string RepositoryRoot()` with the same walk, for the census and framework tests to call, and leave `AotProjectTests.cs` unchanged.
````

## A3 — Task 4
Reason: C10 requires the task that adds a list to add it to `All` in `DifferentialCase.cs`, which Task 4's Files omit.
Cost if wrong: none.
### Old
````text
- Test: `tests/Darkraise.Tests/Testing/Assertions/CollectionCases.cs`
````
### New
````text
- Test: `tests/Darkraise.Tests/Testing/Assertions/CollectionCases.cs`
- Modify: `tests/Darkraise.Tests/Testing/Assertions/DifferentialCase.cs` (`DifferentialCases.Collections` joins `All`, C10)
````

## A4 — Task 5
Reason: the same omission for the four lists Task 5 adds.
Cost if wrong: none.
### Old
````text
- Test: `tests/Darkraise.Tests/Testing/Assertions/ExceptionCases.cs`
````
### New
````text
- Test: `tests/Darkraise.Tests/Testing/Assertions/ExceptionCases.cs`
- Modify: `tests/Darkraise.Tests/Testing/Assertions/DifferentialCase.cs` (`Strings`, `Ranges`, `Types` and `Exceptions` join `All`, C10)
````

## A5 — Task 18
Reason: register row 5 is `doing`; the command would move it back to `planned` while only its note should change.
Cost if wrong: a row state the finish reconciles.
### Old
````text
7. Record in the register, keeping row 5's existing note and appending: `bash <plugin-root>/scripts/register set <register> 5 planned --note "<the existing note>; move commit: xUnit listed <S> cases for IO and Text and <T> for the core suite before the move; after it darkraise-core-tests --list prints <S> and the xUnit core suite lists <T minus S>"`.
````
### New
````text
7. Record in the register, keeping row 5's existing note and appending: `bash <plugin-root>/scripts/register set <register> 5 doing --note "<the existing note>; move commit: xUnit listed <S> cases for IO and Text and <T> for the core suite before the move; after it darkraise-core-tests --list prints <S> and the xUnit core suite lists <T minus S>"`.
````

## A6 — Task 21
Reason: register row 3 is `doing`; the command would move it back to `planned` while only its note should change.
Cost if wrong: a row state the finish reconciles.
### Old
````text
5. Record the tool's whole output in the register: `bash <plugin-root>/scripts/register set <register> 3 planned --note "<the existing note>; compare.py on the dev host, <date>: <its output lines joined with ' | '>"`.
````
### New
````text
5. Record the tool's whole output in the register: `bash <plugin-root>/scripts/register set <register> 3 doing --note "<the existing note>; compare.py on the dev host, <date>: <its output lines joined with ' | '>"`.
````

## A7 — Header
Reason: spec §3.3 requires the census and binding compilations to use the build's language version, not the Roslyn package's default.
Cost if wrong: none while the package default is C# 14; if it is not, A32 checks a binding the build does not make.
### Old
````text
**C9. The census.** `CallSiteCensus` (`tests/Darkraise.Tests/Testing/Census/CallSiteCensus.cs`, internal static): `Compile(string assemblyName, IReadOnlyList<(string Path, string Text)> sources, IReadOnlyList<string> globalUsings, bool withSdkGenerators = false)` returns a `CSharpCompilation` (with `withSdkGenerators`, the output of `System.Text.RegularExpressions.Generator.dll` and `System.Text.Json.SourceGeneration.dll` is added first: both are loaded from `<dotnet root>/packs/Microsoft.NETCore.App.Ref/<the highest 10.* version>/analyzers/dotnet/cs`, the root being three directories above `typeof(object).Assembly.Location`, and run through `CSharpGeneratorDriver`; parse options: the Roslyn package's default language version, the symbols `NET`, `NETCOREAPP`, `NET10_0`, `NET5_0_OR_GREATER` to `NET10_0_OR_GREATER`, `RELEASE`; compilation options: a library, nullable enabled, unsafe allowed; references: every assembly of the test process's `TRUSTED_PLATFORM_ASSEMBLIES` except `Darkraise.Tests` itself and any assembly named as the compilation is (the sources under test are compiled, never referenced); the usings of `Microsoft.NET.Sdk`'s implicit set plus `globalUsings`, as one generated `global using` file) and throws `InvalidOperationException` naming the first error diagnostic when there is one. `Sites(CSharpCompilation, string namespaceName)` returns, in ordinal order of file path and then syntax order, one `CallSite(string Path, int Ordinal, string Signature)` per invocation that binds to a method of a type named `Assert` or `Record` in that namespace; `Ordinal` counts such invocations within the file from 0. `Count(…)` returns `(Signature, Uses)` in ordinal order of signature. A **signature** is the bound method's `OriginalDefinition` printed as `<Type>.<Method>[<type parameters>](<parameter types>)`: C# keywords for special types, other types qualified by namespace except a type declared in `Xunit`, `Xunit.Sdk` or `Darkraise.Testing`, which is printed without its namespace (so counterpart types compare equal), `params`/`ref`/`out`/`in` kept, no parameter names, no nullable annotations, the containing type without its namespace. The README's census table (`## Assertion census` in `src/Darkraise.Testing/README.md`) has the columns `Overload`, `Core suite uses`, `Slice uses`, `Status`; `Overload` holds the signature in a code span, and `Status` is `pending`, `implemented` or `excluded: <reason>`.
````
### New
````text
**C9. The census.** `CallSiteCensus` (`tests/Darkraise.Tests/Testing/Census/CallSiteCensus.cs`, internal static): `Compile(string assemblyName, IReadOnlyList<(string Path, string Text)> sources, IReadOnlyList<string> globalUsings, bool withSdkGenerators = false)` returns a `CSharpCompilation` (with `withSdkGenerators`, the output of `System.Text.RegularExpressions.Generator.dll` and `System.Text.Json.SourceGeneration.dll` is added first: both are loaded from `<dotnet root>/packs/Microsoft.NETCore.App.Ref/<the highest 10.* version>/analyzers/dotnet/cs`, the root being three directories above `typeof(object).Assembly.Location`, and run through `CSharpGeneratorDriver`; parse options: the language version `LanguageVersion.CSharp14`, which is the version `tests/Darkraise.Tests` and `tests/Darkraise.Core.Tests` build with (neither sets `LangVersion`, and `net10.0` defaults to C# 14), the symbols `NET`, `NETCOREAPP`, `NET10_0`, `NET5_0_OR_GREATER` to `NET10_0_OR_GREATER`, `RELEASE`; compilation options: a library, nullable enabled, unsafe allowed; references: every assembly of the test process's `TRUSTED_PLATFORM_ASSEMBLIES` except `Darkraise.Tests` itself and any assembly named as the compilation is (the sources under test are compiled, never referenced); the usings of `Microsoft.NET.Sdk`'s implicit set plus `globalUsings`, as one generated `global using` file) and throws `InvalidOperationException` naming the first error diagnostic when there is one. `Sites(CSharpCompilation, string namespaceName)` returns, in ordinal order of file path and then syntax order, one `CallSite(string Path, int Ordinal, string Signature)` per invocation that binds to a method of a type named `Assert` or `Record` in that namespace; `Ordinal` counts such invocations within the file from 0. `Count(…)` returns `(Signature, Uses)` in ordinal order of signature. A **signature** is the bound method's `OriginalDefinition` printed as `<Type>.<Method>[<type parameters>](<parameter types>)`: C# keywords for special types, other types qualified by namespace except a type declared in `Xunit`, `Xunit.Sdk` or `Darkraise.Testing`, which is printed without its namespace (so counterpart types compare equal), `params`/`ref`/`out`/`in` kept, no parameter names, no nullable annotations, the containing type without its namespace. The README's census table (`## Assertion census` in `src/Darkraise.Testing/README.md`) has the columns `Overload`, `Core suite uses`, `Slice uses`, `Status`; `Overload` holds the signature in a code span, and `Status` is `pending`, `implemented` or `excluded: <reason>`.
````

## A8 — Header
Reason: C2's failure-message rule needs `AssertionFailedException`, which the same clause's type list forbids to layer 1.
Cost if wrong: one more permitted type in a layering sentence.
### Old
````text
- In namespace `Darkraise.Testing`, used by layer 1: `sealed class TestContext` (`static TestContext Current`, `CancellationToken CancellationToken`, `ITestOutputHelper TestOutputHelper`; outside a case `Current` is an idle context whose token is `default` and whose helper discards), `interface ITestOutputHelper { void WriteLine(string message); }`, `sealed class SkipException(string reason) : Exception(reason)`. `Darkraise.Testing.Running` and `.Reporting` use no other type of the root namespace.
````
### New
````text
- In namespace `Darkraise.Testing`, used by layer 1: `sealed class TestContext` (`static TestContext Current`, `CancellationToken CancellationToken`, `ITestOutputHelper TestOutputHelper`; outside a case `Current` is an idle context whose token is `default` and whose helper discards), `interface ITestOutputHelper { void WriteLine(string message); }`, `sealed class SkipException(string reason) : Exception(reason)`, and `AssertionFailedException` (C7), which the runner names only to choose its failure message ("Failure messages" below). `Darkraise.Testing.Running` and `.Reporting` use no other type of the root namespace.
````

## A9 — Header
Reason: Task 7 asserts one of two exclusion reasons; only one has an exact text, and Tasks 3 to 5 see only the header.
Cost if wrong: none; the texts are new and nothing else reads them.
### Old
````text
- Census exclusions: a census row may be `excluded` only when the slice does not bind it, and only for one of two reasons, written in the row: its method is not in the name table of spec §3.3, or it cannot be written without reflection. Every other row is implemented with the parameter list of the xUnit overload it replaces.
````
### New
````text
- Census exclusions: a census row may be `excluded` only when the slice does not bind it, and only for one of two reasons, written in the row's `Status` as exactly one of two texts: `excluded: not in the surface of spec §3.3` (its method is not in the name table of spec §3.3) or `excluded: cannot be written without reflection`. Every other row is implemented with the parameter list of the xUnit overload it replaces.
````

## A10 — Task 1
Reason: the compiler binds `Equal("a", "b")` to the generic overload when the string overload needs a default argument, so the expected census value cannot be produced.
Cost if wrong: the probe no longer shows that a default-valued parameter prints without its default.
### Old
````text
Each test compiles a snippet that declares its own `namespace Probe { static class Assert { public static void Equal<T>(T a, T b) {} public static void Equal(string a, string b, bool ignoreCase = false) {} } static class Record { public static System.Exception? Exception(System.Action a) => null; } }`.

- `tests/Darkraise.Tests/Testing/Census/CallSiteCensusTests.cs::A_call_is_counted_under_its_original_definition` (unit): given a method body calling `Probe.Assert.Equal(1, 2)`, `Probe.Assert.Equal(3L, 4L)` and `Probe.Assert.Equal("a", "b")`, asserts `CallSiteCensus.Count(compilation, "Probe")` is exactly `[("Assert.Equal(string, string, bool)", 1), ("Assert.Equal<T>(T, T)", 2)]`; fails today because `CallSiteCensus` does not exist.
````
### New
````text
Each test compiles a snippet that declares its own `namespace Probe { static class Assert { public static void Equal<T>(T a, T b) {} public static void Equal(string a, string b) {} } static class Record { public static System.Exception? Exception(System.Action a) => null; } }`.

- `tests/Darkraise.Tests/Testing/Census/CallSiteCensusTests.cs::A_call_is_counted_under_its_original_definition` (unit): given a method body calling `Probe.Assert.Equal(1, 2)`, `Probe.Assert.Equal(3L, 4L)` and `Probe.Assert.Equal("a", "b")`, asserts `CallSiteCensus.Count(compilation, "Probe")` is exactly `[("Assert.Equal(string, string)", 1), ("Assert.Equal<T>(T, T)", 2)]` (the string call binds the non-generic overload, as xUnit's `Assert.Equal(string?, string?)` does); fails today because `CallSiteCensus` does not exist.
````

## A11 — Task 2
Reason: the source sweep asserts at least one file per directory, and Task 2 leaves no `.cs` file under `src/Darkraise.Testing`, so the extended test cannot pass in this task.
Cost if wrong: none for coverage; Task 2 has no source file for the sweep to check.
### Old
````text
- Extend `tests/Darkraise.Tests/Aot/AotProjectTests.cs::Neither_assembly_switches_trim_or_aot_warnings_off`: the same `AotProjectGuard.SettingProblems` and `SourceProblems` sweep also covers `src/Darkraise.Testing/Darkraise.Testing.csproj` and every `.cs` file under `src/Darkraise.Testing`; fails today because that project file does not exist (the sweep throws on the missing file).
````
### New
````text
- Extend `tests/Darkraise.Tests/Aot/AotProjectTests.cs::Neither_assembly_switches_trim_or_aot_warnings_off`: the same `AotProjectGuard.SettingProblems` sweep also covers `src/Darkraise.Testing/Darkraise.Testing.csproj` (add it to `projects` only; the directory joins the source sweep in Task 3, whose files are its first sources, because that sweep fails a directory with no `.cs` file); fails today because that project file does not exist (the sweep throws on the missing file).
````

## A12 — Task 3
Reason: Task 3 creates the first sources under `src/Darkraise.Testing`, so it is the first task in which the source sweep (spec A35) can cover that directory.
Cost if wrong: the framework's sources would be checked one task later than the first point at which they could be.
### Old
````text
- Test: `tests/Darkraise.Tests/Testing/Assertions/FailureMessageTests.cs`
````
### New
````text
- Test: `tests/Darkraise.Tests/Testing/Assertions/FailureMessageTests.cs`
- Modify: `tests/Darkraise.Tests/Aot/AotProjectTests.cs` (the source sweep covers `src/Darkraise.Testing`)
````
