# Darkraise.Testing

`Darkraise.Testing` is this repository's own test framework: a runner that schedules test cases under a worker cap with groups, resources and timeouts and writes a journal, TRX and JUnit reports; an authoring surface with xUnit's names and a reflection-free `Assert`; and, in `Darkraise.Testing.Generators`, a source generator that turns attributed test methods into a registry and an entry point, so a test project runs under the JIT and NativeAOT alike.

It is not the repository's only framework. Two projects run on it, `tests/Darkraise.AotTests` (`darkraise-aot`) and `tests/Darkraise.Core.Tests` (`darkraise-core-tests`, the core suite's `IO` and `Text` tests); the rest of `Darkraise.Tests`, the Win32UI suite and the editor suite stay on xUnit. It has no Microsoft Testing Platform adapter, so no IDE Test Explorer and no `dotnet test`; no fixtures (`IClassFixture`, `ICollectionFixture`, assembly fixtures), `[ClassData]`, `Assert.Equivalent` or test orderers; no supervisor that restarts a crashed run, no process per test, no sharding, no coverage and no watch mode. Neither project is packed.

## Writing a test

A test project is an executable that references both projects, the generator as an analyzer. `tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj` is the model:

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

The generator writes `DarkraiseTestRegistry.Build()` and, for an executable without an entry point, the `Main` that runs it: do not write a `Main`. A project uses one framework: a file never imports both `Xunit` and `Darkraise.Testing`, whose names are the same. The generator also hides CA1822 (member can be static) on test methods, as xUnit's analyzers do (`TestMethodSuppressor`, suppression id `DRTESTSPR1822`).

A test is a public or internal method of a public or internal class. A class's tests run one at a time, in a new instance each, and classes run side by side up to the worker cap; `[Collection("name")]` keeps the classes of one collection from running at the same time, and `[CollectionDefinition("name", DisableParallelization = true)]` runs the collection's tests with nothing else. A test's id is `Namespace.Class.Method`, and `Namespace.Class.Method[<row>]` for a theory row, rows numbered from 0 across the method's data attributes; a row's display name ends with its arguments. The runner never sets the culture: a test sees the culture its process started with.

A fact:

<!-- sample: fact -->
```csharp
[Fact]
public void Adds_two_numbers() => Assert.Equal(4, 2 + 2);
```

A theory with inline data, one case per row:

<!-- sample: inline-data -->
```csharp
[Theory]
[InlineData("a", 1)]
[InlineData("abc", 3)]
public void Counts_characters(string text, int length) => Assert.Equal(length, text.Length);
```

A theory over a static member that returns `TheoryData` or `IEnumerable<object[]>`:

<!-- sample: member-data -->
```csharp
public static TheoryData<int, int, int> Sums => new() { { 1, 2, 3 }, { -1, 1, 0 } };

[Theory]
[MemberData(nameof(Sums))]
public void Adds(int left, int right, int sum) => Assert.Equal(sum, left + right);
```

A skip, by the attribute or at run time; a skipped test does not fail the run:

<!-- sample: skip -->
```csharp
[Fact(Skip = "waiting for the parser rewrite")]
public void Parses_nested_tables() { }

[Fact]
public void Reads_the_registry()
{
    Assert.SkipUnless(OperatingSystem.IsWindows(), "the registry exists only on Windows");
    Assert.NotNull(Environment.GetEnvironmentVariable("SystemRoot"));
}
```

A class that implements `IAsyncLifetime` is initialized before each of its tests and disposed after it, and a constructor that takes an `ITestOutputHelper` gets the test's output, which goes to the reports (`TestContext.Current` gives the same helper and the test's cancellation token):

<!-- sample: lifetime -->
```csharp
public sealed class Kind09ReadmeLifetime : IAsyncLifetime
{
    private readonly ITestOutputHelper output;
    private string? connection;

    public Kind09ReadmeLifetime(ITestOutputHelper output) => this.output = output;

    public ValueTask InitializeAsync()
    {
        connection = "open";
        return default;
    }

    public ValueTask DisposeAsync()
    {
        connection = null;
        return default;
    }

    [Fact]
    public void Writes_to_its_output()
    {
        output.WriteLine("connection: " + connection);
        Assert.Equal("open", connection);
    }
}
```

`tests/Darkraise.Testing.Fixture/ReadmeSamples.cs` holds these samples as tests, and `Darkraise.Tests.Testing.ReadmeTests` checks that this file shows them as they are.

## The surface

Namespace `Darkraise.Testing`, with xUnit's names so that moving a file is a `using` change:

| Kind | Names |
|---|---|
| Test attributes | `Fact` and `Theory` (`Skip`, `DisplayName`, `Timeout` in milliseconds), `InlineData`, `MemberData` (`MemberType`), `Trait`, `Collection`, `CollectionDefinition` (`DisableParallelization`); `FactAttribute` and `TheoryAttribute` are unsealed; `ITraitAttribute` with `GetTraits()` |
| Assertions | `Equal`, `NotEqual`, `True`, `False`, `Null`, `NotNull`, `Same`, `NotSame`, `Contains`, `DoesNotContain`, `Single`, `Empty`, `NotEmpty`, `All`, `Collection`, `Superset`, `InRange`, `NotInRange`, `StartsWith`, `EndsWith`, `Matches`, `DoesNotMatch`, `IsType`, `IsNotType`, `IsAssignableFrom`, `Throws`, `ThrowsAny`, `ThrowsAsync`, `ThrowsAnyAsync`, `Fail`, `Skip`, `SkipWhen`, `SkipUnless` |
| Helpers | `Record.Exception`, `Record.ExceptionAsync`, `TheoryData<T1..T8>`, `TestContext.Current` (`CancellationToken`, `TestOutputHelper`), `ITestOutputHelper` (`WriteLine`), `IAsyncLifetime` |
| Exceptions | `AssertionFailedException`, `SkipException` |

Every overload passes or fails for the same inputs as xUnit 4.0.2's, which the differential tests of `tests/Darkraise.Tests/Testing/Assertions` hold against `Xunit.Assert`, and binds where xUnit's binds (`SliceBindingTests`), with one exception: comparison uses no reflection, so a set is compared as a set only where its element type is static (`Equal<T>(IEnumerable<T>, IEnumerable<T>)`); a set reached through `Equal<T>(T, T)`, as `Assert.Equal(new HashSet<int> { 1, 2 }, new HashSet<int> { 2, 1 })` binds, or nested in another collection is compared in its enumeration order, where xUnit compares it as a set (cast to `IEnumerable<T>` to compare it as one). A sequence is compared by its contents before its own `IEquatable<T>`, and other values by `IEquatable<T>`, `IComparable<T>` and `Equals`; a failure's first line is `Assert.<Name>() Failure: <reason>`, values formatted in the invariant culture. The layer below, `Darkraise.Testing.Running` (`TestCase`, `TestRunner`, `TestHost`) and `Darkraise.Testing.Reporting`, runs any list of cases, which is how `darkraise-aot` runs its checks without the generator.

## Assertion census

The census was taken on 2026-11-30 at commit 34e361ce2: every `Xunit.Assert` and `Xunit.Record` overload that `tests/Darkraise.Tests` binds, by semantic model, with its uses in the whole suite and in the proof slice (`tests/Darkraise.Tests/IO` and `tests/Darkraise.Tests/Text`, since moved to `tests/Darkraise.Core.Tests`).

| Overload | Core suite uses | Slice uses | Status |
|---|---|---|---|
| `Assert.All<T>(System.Collections.Generic.IEnumerable<T>, System.Action<T>)` | 213 | 19 | implemented |
| `Assert.Collection<T>(System.Collections.Generic.IEnumerable<T>, params System.Action<T>[])` | 4 | 0 | implemented |
| `Assert.Contains(string, string)` | 265 | 19 | implemented |
| `Assert.Contains(string, string, System.StringComparison)` | 294 | 69 | implemented |
| `Assert.Contains<T>(System.Collections.Generic.IEnumerable<T>, System.Predicate<T>)` | 168 | 9 | implemented |
| `Assert.Contains<T>(T, System.Collections.Generic.HashSet<T>)` | 25 | 3 | implemented |
| `Assert.Contains<T>(T, System.Collections.Generic.IEnumerable<T>)` | 175 | 18 | implemented |
| `Assert.Contains<T>(T, System.Collections.Generic.IReadOnlySet<T>)` | 6 | 0 | implemented |
| `Assert.Contains<T>(T, System.Collections.Generic.SortedSet<T>)` | 14 | 0 | implemented |
| `Assert.DoesNotContain(string, string)` | 22 | 3 | implemented |
| `Assert.DoesNotContain(string, string, System.StringComparison)` | 50 | 0 | implemented |
| `Assert.DoesNotContain<T>(System.Collections.Generic.IEnumerable<T>, System.Predicate<T>)` | 99 | 0 | implemented |
| `Assert.DoesNotContain<T>(T, System.Collections.Generic.HashSet<T>)` | 7 | 0 | implemented |
| `Assert.DoesNotContain<T>(T, System.Collections.Generic.IEnumerable<T>)` | 28 | 1 | implemented |
| `Assert.DoesNotContain<T>(T, System.Collections.Generic.IReadOnlySet<T>)` | 2 | 0 | implemented |
| `Assert.DoesNotMatch(string, string)` | 1 | 0 | implemented |
| `Assert.Empty(System.Collections.IEnumerable)` | 491 | 38 | implemented |
| `Assert.Empty(string)` | 5 | 0 | implemented |
| `Assert.EndsWith(string, string)` | 22 | 0 | implemented |
| `Assert.EndsWith(string, string, System.StringComparison)` | 10 | 0 | implemented |
| `Assert.Equal(System.DateTime, System.DateTime)` | 12 | 0 | implemented |
| `Assert.Equal(System.DateTimeOffset, System.DateTimeOffset)` | 7 | 0 | implemented |
| `Assert.Equal(double, double, double)` | 61 | 0 | implemented |
| `Assert.Equal(double, double, int)` | 71 | 0 | implemented |
| `Assert.Equal(float, float, float)` | 49 | 0 | implemented |
| `Assert.Equal(float, float, int)` | 137 | 0 | implemented |
| `Assert.Equal(string, string)` | 2509 | 252 | implemented |
| `Assert.Equal(string, string, bool, bool, bool, bool)` | 8 | 0 | implemented |
| `Assert.Equal<T>(System.Collections.Generic.IEnumerable<T>, System.Collections.Generic.IEnumerable<T>)` | 383 | 19 | implemented |
| `Assert.Equal<T>(System.ReadOnlySpan<T>, System.ReadOnlySpan<T>)` | 1 | 0 | implemented |
| `Assert.Equal<T>(System.ReadOnlySpan<T>, T[])` | 61 | 3 | implemented |
| `Assert.Equal<T>(T, T)` | 6246 | 288 | implemented |
| `Assert.Equal<T>(T, T, System.Collections.Generic.IEqualityComparer<T>)` | 1 | 0 | implemented |
| `Assert.Equal<T>(T[], T[])` | 789 | 49 | implemented |
| `Assert.Equivalent(object, object, bool)` | 1 | 0 | excluded: not in the surface of spec §3.3 |
| `Assert.Fail(string)` | 32 | 0 | implemented |
| `Assert.False(bool)` | 831 | 40 | implemented |
| `Assert.False(bool, string)` | 67 | 0 | implemented |
| `Assert.False(bool?)` | 3 | 0 | implemented |
| `Assert.InRange<T>(T, T, T)` | 243 | 3 | implemented |
| `Assert.IsAssignableFrom<T>(object)` | 14 | 0 | implemented |
| `Assert.IsType<T>(object)` | 327 | 15 | implemented |
| `Assert.IsType<T>(object, bool)` | 1 | 0 | implemented |
| `Assert.Matches(System.Text.RegularExpressions.Regex, string)` | 1 | 0 | implemented |
| `Assert.Matches(string, string)` | 34 | 0 | implemented |
| `Assert.NotEmpty(System.Collections.IEnumerable)` | 73 | 4 | implemented |
| `Assert.NotEqual<T>(T, T)` | 142 | 2 | implemented |
| `Assert.NotEqual<T>(T[], T[])` | 24 | 0 | implemented |
| `Assert.NotInRange<T>(T, T, T)` | 1 | 0 | implemented |
| `Assert.NotNull(object)` | 440 | 106 | implemented |
| `Assert.NotNull<T>(T?)` | 45 | 0 | implemented |
| `Assert.NotSame(object, object)` | 41 | 4 | implemented |
| `Assert.Null(object)` | 625 | 56 | implemented |
| `Assert.Null<T>(T?)` | 76 | 1 | implemented |
| `Assert.Same(object, object)` | 387 | 111 | implemented |
| `Assert.Single<T>(System.Collections.Generic.IEnumerable<T>)` | 565 | 46 | implemented |
| `Assert.Single<T>(System.Collections.Generic.IEnumerable<T>, System.Predicate<T>)` | 50 | 0 | implemented |
| `Assert.Skip(string)` | 15 | 0 | implemented |
| `Assert.SkipUnless(bool, string)` | 36 | 0 | implemented |
| `Assert.StartsWith(string, string)` | 43 | 0 | implemented |
| `Assert.StartsWith(string, string, System.StringComparison)` | 31 | 0 | implemented |
| `Assert.Throws(System.Type, System.Func<object>)` | 1 | 0 | implemented |
| `Assert.Throws<T>(System.Action)` | 209 | 53 | implemented |
| `Assert.Throws<T>(System.Func<object>)` | 607 | 123 | implemented |
| `Assert.ThrowsAny<T>(System.Action)` | 14 | 0 | implemented |
| `Assert.ThrowsAny<T>(System.Func<object>)` | 50 | 12 | implemented |
| `Assert.ThrowsAnyAsync<T>(System.Func<System.Threading.Tasks.Task>)` | 64 | 0 | implemented |
| `Assert.ThrowsAsync<T>(System.Func<System.Threading.Tasks.Task>)` | 241 | 1 | implemented |
| `Assert.True(bool)` | 1744 | 73 | implemented |
| `Assert.True(bool, string)` | 1171 | 8 | implemented |
| `Assert.True(bool?)` | 7 | 0 | implemented |
| `Record.Exception(System.Action)` | 10 | 2 | implemented |
| `Record.Exception(System.Func<object>)` | 1 | 1 | implemented |
| `Record.ExceptionAsync(System.Func<System.Threading.Tasks.Task>)` | 10 | 0 | implemented |

## Command line

Every host takes the same options (`TestHost.RunAsync`); `darkraise-aot` keeps its own (`tests/Darkraise.AotTests/README.md`).

| Option | Meaning |
|---|---|
| `--filter TEXT` | run the tests whose id contains the text (ordinal); repeatable, any one matches |
| `--trait NAME=VALUE` | run only the tests that carry one of these traits; repeatable |
| `--not-trait NAME=VALUE` | leave out the tests that carry this trait; repeatable |
| `--list` | print the selected ids in registry order, one per line, and run nothing |
| `--workers N` | run at most N tests at the same time (1 or more; default the processor count) |
| `--timeout SECONDS` | the limit of a test that declares none (default 600; `0` means no limit; at most 4294967) |
| `--results FILE` | write a TRX report when the run ends |
| `--junit FILE` | write a JUnit report when the run ends |
| `--journal FILE` | write the run's journal as it goes |
| `--report-from JOURNAL` | write the reports from a journal and run nothing; only `--results` and `--junit` go with it |
| `--shard I/N` | run only shard I of N (`1 <= I <= N <= 64`): a test's shard is the 32-bit FNV-1a hash of its first resource, else its group, else its id, modulo N, plus 1, so a class and a collection stay in one shard; applied after the other selection options |
| `--minimum-expected-tests N` | fail with code 3 when fewer than N tests are selected |
| `--verbose` | print a `pass` line for each passed test too |
| `--help` | print the usage text |

A test is selected when its id contains at least one `--filter` text (or none was given), it carries at least one `--trait` (or none was given), and it carries no `--not-trait`.

| Exit code | When, first match wins |
|---|---|
| 2 | a usage error, an unknown option included: nothing runs and the usage text goes to the error stream |
| 4 | the run ended early: a test did not stop after its timeout, or the run was cancelled (SIGINT, SIGTERM) |
| 1 | a test failed, or two tests have the same id (nothing runs) |
| 5 | a report or the journal could not be written |
| 3 | no test was selected, or fewer than `--minimum-expected-tests` |
| 0 | otherwise; skipped tests do not fail a run |

The error stream gets `start <id>` before each test, so a crash names the test that was running. The output gets `FAIL <name> <seconds> s` with the message indented by two spaces, `skip <name>: <reason>`, with `--verbose` `pass <name> <seconds> s`, and last `result: <p> passed, <f> failed[, <s> skipped][, <n> not run]`. A test over its limit fails with `timed out after <n> s`; one that does not stop within five seconds after that ends the run (code 4), and the tests not started are `NotRun`.

## The journal

`--journal FILE` writes one line per event, appended and flushed, so the file is complete after every test: UTF-8 without a byte order mark, `\n` line ends, tab-separated fields with `\\`, `\t`, `\n` and `\r` escaped.

| Line | Fields |
|---|---|
| header | `darkraise-journal`, `1`, the number of selected tests |
| one per selected test, in registry order | `case`, id, display name |
| a test starts | `start`, id |
| a test ends | `end`, id, outcome (`Passed`, `Failed`, `Skipped`, `NotRun`), duration in ticks, message, output |

A skipped test and a test that never started have an `end` line and no `start` line. When a host crashed, its TRX and JUnit reports were never written; `--report-from JOURNAL --results FILE [--junit FILE]` writes them from the journal: a test with `start` and no `end` is `Failed` with `the process ended while this test was running`, a test with neither is `NotRun` with `the process ended before this test started`, and a last line with no line end is ignored. It exits 5 when the journal cannot be read, else 1 when the journal holds a failed or unfinished test, else 5 when a report cannot be written, else 0. Any host can rebuild any journal of the runner, `darkraise-aot`'s included (`<results>.journal`).

## Diagnostics

The generator reports these errors; a method with one builds no case, and the rest of its class is unaffected.

| Id | Error |
|---|---|
| `DRTEST001` | a generic test method |
| `DRTEST002` | an open generic test class that is not abstract |
| `DRTEST003` | a parameter the registry cannot pass: `params`, `ref`, `out`, `in`, a pointer or a ref struct |
| `DRTEST004` | an `async void` test method |
| `DRTEST005` | a test method or class the registry cannot reach: private, protected or private protected |
| `DRTEST006` | a class it cannot construct: a constructor parameter other than `ITestOutputHelper`, or more than one public or internal constructor, or none |
| `DRTEST007` | two test methods of one class with the same name |
| `DRTEST008` | a `[Theory]` with no data attribute |
| `DRTEST009` | an `[InlineData]` row whose count or types do not fit the parameters |
| `DRTEST010` | a `[MemberData]` member that is missing, not static, not accessible or of an unsupported type |
| `DRTEST011` | a return type other than `void`, `Task` or `ValueTask` |
| `DRTEST012` | a `[Fact]` with parameters |
| `DRTEST013` | a test method declared in a struct or record struct |
| `DRTEST014` | a project that references `Darkraise.Testing.Platform` and still has the platform's own entry point (`GenerateTestingPlatformEntryPoint` not set to `false`) |

## Moving a file from xUnit

`tests/Darkraise.Core.Tests` was made this way, from the 24 files of `tests/Darkraise.Tests/IO` and `Text`:

1. Move the files with `git mv` into a project made like the model above, and delete their `using Xunit;` lines: the project's `<Using Include="Darkraise.Testing" />` supplies the same names. Change nothing else; a test that does not compile or pass unchanged is a framework defect to fix here.
2. Grant the project's assembly name the internals it needs (`src/Darkraise/Darkraise.csproj` grants `darkraise-core-tests`).
3. Compare the counts: xUnit's `--list-tests` over the moved tests before the move, the host's `--list` after it, and a run under the JIT and as a NativeAOT binary, which must publish with no trim or AOT warning.
4. Run the host where the suite ran: `tools/test.sh --project core` runs both core hosts, and the CI steps run it with `--minimum-expected-tests` set to the moved count.

A file stays on xUnit when it uses what this framework leaves out: fixtures (`IClassFixture`, `ICollectionFixture`, assembly fixtures), `[ClassData]`, `Assert.Equivalent` (it compares by reflection), test orderers, or an overload the census marks excluded. The framework's own tests stay on xUnit too, in `tests/Darkraise.Tests/Testing`, because `Xunit.Assert` is the oracle every assertion here is measured against.

## Measuring against xUnit

`python3 tools/testing/compare.py [--runs N] [--only synthetic|slice] [--keep DIR]` builds, in a temporary directory and under the memory cap, the framework host under the JIT, the same host published with NativeAOT and an xUnit host from the same sources, for 20,000 empty tests and for a copy of `tests/Darkraise.Core.Tests`. It prints each host's median wall time over five runs and exits 1 when the full synthetic run of the JIT host takes more than 0.25 of the xUnit host's time, or one test selected from it more than 0.5 (JIT) or 0.1 (NativeAOT). It is a dev-host tool: wall-clock gates are not run in CI.
