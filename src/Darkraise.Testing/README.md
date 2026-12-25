# Darkraise.Testing

`Darkraise.Testing` is this repository's own test framework: a runner that schedules test cases under a worker cap with groups, resources and timeouts and writes a journal, TRX and JUnit reports; an authoring surface with xUnit's names and a reflection-free `Assert`; and, in `Darkraise.Testing.Generators`, a source generator that turns attributed test methods into a registry and an entry point, so a test project runs under the JIT and NativeAOT alike.

It is not the repository's only framework. Two projects run on it, `tests/Darkraise.AotTests` (`darkraise-aot`) and `tests/Darkraise.Core.Tests` (`darkraise-core-tests`, the core suite's portable tests); the rest of `Darkraise.Tests` (Imaging, Data, Api, Aot, Benchmarks, `Games/DontStarve`, the reflection guards and the framework's own tests), the Win32UI suite and the editor suite stay on xUnit. `darkraise-core-tests` runs on the Microsoft Testing Platform through the adapter `Darkraise.Testing.Platform` (see [Platform](#platform)), which gives it `dotnet test`, IDE Test Explorers and coverage under the JIT. Start a project with the [local template](../../tools/testing/templates.md). The runtime has no dependency on Roslyn. The generator and optional editor fixes run at build or edit time. Reflection-based equivalence, test orderers, process supervision and watch mode remain outside the framework.

## Writing a test

A test project is an executable that references both projects, the generator as an analyzer. `tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj` is the model:

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net11.0</TargetFramework>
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

An inherited test keeps the concrete class's ID and calls the method declared on the base class. Virtual overrides still run. Classes inherit the nearest collection and any traits whose attribute usage permits inheritance. A member-data provider can reuse its row array. The registry takes a shallow copy of each row. Sequence arguments appear as `<sequence>` to avoid consuming them during discovery. An explicitly skipped theory with member data registers one skipped method without reading any providers.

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

A one-column `TheoryData<T>` also takes a collection expression such as `[.. names]`, as xUnit's does, and enumerating it directly yields the values (the rows are its `IEnumerable<object?[]>`).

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

### Data providers and row IDs

`[MemberData(nameof(Rows), 3)]` calls a static provider with the given constant arguments. C# overload resolution selects the method. `[ClassData(typeof(Rows))]` constructs an accessible parameterless provider. Either source can yield object arrays or `TheoryDataRow` instances synchronously or as an `IAsyncEnumerable<T>`. Members can also return `Task<T>` or `ValueTask<T>` of the sequence. The registry waits for these during discovery. Keep providers finite and independent of test fixtures. Test timeouts apply to execution, so they cannot interrupt a blocked provider.

```csharp
public static IEnumerable<TheoryDataRow<int>> Rows(int n)
{
    yield return new(n) { Key = "positive", TestDisplayName = "positive value", Traits = [new("Sign", "+")] };
    yield return new(-n) { Key = "negative", Skip = "waiting for signed input" };
}

[Theory, MemberData(nameof(Rows), 3)]
public void Positive(int n) => Assert.True(n > 0);
```

Typed data and typed rows support one through eight columns. The generator checks arity and implicit conversions. A row's traits append to the class and method traits. A method skip takes precedence. A display name changes only the label. Optional keys use ASCII letters, digits, underscores and hyphens and give IDs such as `Example.Positive[#positive]` that survive reordering. Duplicate or invalid keys fail the theory. Unkeyed rows keep their zero-based ordinal across all sources.

`[Theory, CombinatorialData]` with parameters such as `[Values(1, 2)] int n, [Values("a", "b")] string text` produces four cases. The rightmost parameter varies fastest. The generator limits this product to 4,096 cases per method.

### Shared fixtures and execution policies

Declare `IClassFixture<Database>` on a test class, `ICollectionFixture<Database>` on a `[CollectionDefinition("db")]` class, or `[assembly: AssemblyFixture(typeof(Database))]`. Use `[Collection("db")]` to join the collection. The generator calls an accessible parameterless fixture constructor and injects registered types into the test class's single accessible constructor, alongside an optional `ITestOutputHelper`. Use distinct types for different scopes. A run creates each fixture on first use, awaits `IAsyncLifetime.InitializeAsync` once, then releases it after the last consumer, preferring async disposal. Tests sharing an assembly fixture can run concurrently.

- `[Fact(Explicit = true)]` appears in listings and skips execution unless the host receives `--explicit`. Providers still participate in discovery.
- `SkipWhen` and `SkipUnless` name an accessible static Boolean field, property or parameterless method on the declaring type. Supply one condition and optionally a `Skip` reason.
- `[Fact(Repeat = 3, Retry = 1)]` runs three successful iterations with one additional attempt available per iteration. Each attempt constructs a fresh test instance. All share the same fixture scopes, output, timeout and reported test ID. Retried failures go to test output. A skip, cancellation or combined failure stops retries.
- `[Resource("db")]` serializes users of the same resource within a process. It can be repeated on classes and methods. Method-only resources do not change a class's shard. Use a collection for cases that must share a shard.

The [smoke suite](../../tools/testing/SmokeTests.cs) exercises these features under JIT and NativeAOT.

## The surface

These APIs live in `Darkraise.Testing`. Check the [migration notes](#moving-a-file-from-xunit) when porting xUnit files.

| Kind | Names |
|---|---|
| Test attributes | `Fact` and `Theory` (`Explicit`, `Retry`, `Repeat`, `SkipWhen`, `SkipUnless`, `Skip`, `DisplayName`, `Timeout` in milliseconds; xUnit v3's caller-info constructor `(sourceFilePath, sourceLineNumber)`, both optional, with `SourceFilePath` and `SourceLineNumber`, null when the line is below 1), `InlineData`, `MemberData` (`MemberType`, arguments), `ClassData`, `CombinatorialData`, `Values`, `Resource`, `AssemblyFixture`, `Trait`, `Collection`, `CollectionDefinition` (`DisableParallelization`); `FactAttribute` and `TheoryAttribute` are unsealed; `ITraitAttribute` with `GetTraits()` |
| Assertions | `Equal`, `NotEqual`, `True`, `False`, `Null`, `NotNull`, `Same`, `NotSame`, `Contains`, `DoesNotContain`, `Single`, `Empty`, `NotEmpty`, `All`, `AllAsync`, `Collection`, `CollectionAsync`, `Multiple`, `MultipleAsync`, `Subset`, `Superset`, `InRange`, `NotInRange`, `StartsWith`, `EndsWith`, `Matches`, `DoesNotMatch`, `IsType`, `IsNotType`, `IsAssignableFrom`, `IsNotAssignableFrom`, `Throws`, `ThrowsAny`, `ThrowsAsync`, `ThrowsAnyAsync`, `Fail`, `Skip`, `SkipWhen`, `SkipUnless` |
| Generated examples and text snapshots | `PropertyCheck.Check`, `Assert.Snapshot`, `Assert.SnapshotFile` |
| Helpers | `Record.Exception`, `Record.ExceptionAsync`, `TheoryData<T1..T8>`, `TheoryDataRow`, `TheoryDataRow<T1..T8>`, `IClassFixture<T>`, `ICollectionFixture<T>`, `TestContext.Current` (`CancellationToken`, `TestOutputHelper`), `ITestOutputHelper` (`WriteLine`), `IAsyncLifetime` |
| Exceptions | `AssertionFailedException`, `SkipException` |

The differential tests in `tests/Darkraise.Tests/Testing/Assertions` compare results with xUnit 4.0.2. `SliceBindingTests` checks the overloads selected by the compiler. Two limits of reflection-free comparison matter when moving tests.

- Direct calls to `Equal` and `NotEqual` on sets such as `HashSet<T>` and `SortedSet<T>` compare counts and membership using the expected set's comparer. The `ISet<T>` and `IReadOnlySet<T>` overloads preserve this behavior. A nested set, boxed set or explicitly selected generic value overload uses enumeration order. `Assert.Subset(allowed, actual)` requires every actual member to be allowed. `Assert.Superset(required, actual)` requires every required member to be present.
- Direct calls to `Equal` and `NotEqual` with two typed `KeyValuePair<TKey, TValue>` arguments compare the contents of both keys and values, including sequences. A boxed pair, a pair nested inside another value or a pair passed through an explicitly selected generic value overload uses the pair's own equality. Compare the keys and values separately when you need sequence comparison there.

A sequence is compared by its contents before its own `IEquatable<T>`, and other values by `IEquatable<T>`, `IComparable<T>` and `Equals`. A failure's first line is `Assert.<Name>() Failure: <reason>`, with values formatted in the invariant culture.

The lower layers `Darkraise.Testing.Running` (`TestCase`, `TestRunner`, `TestHost`) and `Darkraise.Testing.Reporting` run any list of cases. This is how `darkraise-aot` runs its checks without the generator. The generated registry uses `TestClassCases` and `TestCaseNames`. A hand-built list creates each `TestCase` directly.

## Grouped and asynchronous assertions

`Assert.Multiple` calls each check in order. `await Assert.MultipleAsync(...)` awaits each check before starting the next. Both rethrow a single failure and report multiple failures together with zero-based check indices. A skip before any failure skips the test. A later skip leaves the prior failures visible. Cancellation propagates immediately when a check throws `OperationCanceledException`.

```csharp
Assert.Multiple(
    () => Assert.StartsWith("v", version),
    () => Assert.DoesNotContain(" ", version)
);

await Assert.AllAsync(paths, async (path, index) =>
{
    string text = await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken);
    Assert.True(text.Length > 0, $"Empty file at index {index}");
});
```

`AllAsync` and `CollectionAsync` accept `IEnumerable<T>` and `IAsyncEnumerable<T>`. Both inspect items in order and pass the test's cancellation token to async streams. `AllAsync` collects failures by index. For an `IEnumerable<T>` pass `throwIfEmpty: true` to require at least one item. `CollectionAsync` requires exactly one inspector per item and stops at the first mismatch.

## Property checks

`PropertyCheck.Check` supplies a seeded `Random` to a generator and runs a synchronous check for each example. The defaults are seed 0 and 100 iterations. This example checks hexadecimal round trips for byte arrays of different lengths.

```csharp
PropertyCheck.Check(
    random =>
    {
        var bytes = new byte[random.Next(257)];
        random.NextBytes(bytes);
        return bytes;
    },
    bytes => Assert.Equal(bytes, Convert.FromHexString(Convert.ToHexString(bytes))),
    seed: 37,
    iterations: 250,
    shrink: bytes => bytes.Length == 0 ? [] : [bytes[..(bytes.Length / 2)]]
);
```

The first failure reports the seed, one-based iteration and failing input. To replay it, use the same seed, generator and runtime with at least that many iterations. Draw randomness from the supplied `Random` and keep checks independent. The optional shrinker suggests simpler inputs. The framework takes the first candidate that fails with the same exception type, then tries to simplify that input again. It tries at most 100 candidates in total.

## Text snapshots

`Assert.Snapshot` compares expected and actual text. `Assert.SnapshotFile` reads an existing baseline. Keep the file under source control and copy it to the output directory when using `AppContext.BaseDirectory`, including for a NativeAOT publish.

```csharp
Assert.Snapshot("ready\n", status);
string baseline = Path.Combine(AppContext.BaseDirectory, "Snapshots", "report.txt");
Assert.SnapshotFile(baseline, report);
```

Both normalize line endings and preserve spaces and trailing newlines. A mismatch reports the first differing line and column, counting from one, with an excerpt from each side. A missing file fails the check. Snapshot assertions never create or update files. For structured data, supply a stable text representation such as JSON produced with a source-generated serializer context.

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

A host whose generated `Main` is the framework's takes these options (`TestHost.RunAsync`); `darkraise-aot` keeps its own (`tests/Darkraise.AotTests/README.md`), and a project on the platform takes the platform's ([Platform](#platform)).

| Option | Meaning |
|---|---|
| `--id ID` | select exact IDs, repeatable with any match |
| `--exclude TEXT` | omit IDs containing any excluded substring |
| `--explicit` | enable explicit tests in the selected set |
| `--fail-fast` | stop scheduling after the first failed case and finish running cases |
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
| `--shard I/N` | run only shard I of N (`1 <= I <= N <= 64`): a test's shard is the 32-bit FNV-1a hash of its first class or collection resource, else its group, else its id, modulo N, plus 1, so a class and a collection stay in one shard; applied after the other selection options |
| `--minimum-expected-tests N` | fail with code 3 when fewer than N tests are selected |
| `--verbose` | print a `pass` line for each passed test too |
| `--help` | print the usage text |

The hosts intersect the positive filter groups and apply all exclusions. Positive ID filters can bypass unrelated generated classes and theory providers. A bare substring can match a row key, so discovery retains providers that may supply such keys. Trait filters need row metadata. Listing and executing with the same selectors use the same IDs.

Within those constraints, a test is selected when its id contains at least one `--filter` text (or none was given), it carries at least one `--trait` (or none was given), and it carries no `--not-trait`.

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

An attribute skip and an unstarted test have an `end` line without a `start` line. A runtime skip can have both. Replay rejects repeated starts, repeated ends, a start after an end, and a pass or failure without a start.

`--report-from JOURNAL --results FILE [--junit FILE]` rebuilds reports without constructing the generated registry or evaluating data providers. A test with a start and no end becomes `Failed` with `the process ended while this test was running`. A test with neither event becomes `NotRun` with `the process ended before this test started`. A final line without a line ending is ignored.

Use distinct paths for the journal, TRX and JUnit files, including during replay. A conflicting path is a usage error. An unreadable or malformed journal exits 5. A failed or unfinished case, including an explicit `NotRun` after cancellation, exits 1. Otherwise a report write failure exits 5 and success exits 0. Any host can rebuild any runner journal, including `darkraise-aot`'s `<results>.journal`.

## Platform

`Darkraise.Testing.Platform` adapts the runner to Microsoft Testing Platform 2.5.1: a project that opts in runs under `dotnet test` and in IDE Test Explorers, with the platform's command line, TRX report and coverage, and still publishes with NativeAOT. The adapter keeps the runner's scheduling, timeouts, journal and JUnit report; `Darkraise.Testing` itself references nothing.

### Opting in

A project opts in with this whole set (`tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj`):

```xml
<PropertyGroup>
  <IsTestingPlatformApplication>true</IsTestingPlatformApplication>
  <GenerateTestingPlatformEntryPoint>false</GenerateTestingPlatformEntryPoint>
  <GenerateSelfRegisteredExtensions>true</GenerateSelfRegisteredExtensions>
</PropertyGroup>
<ItemGroup>
  <ProjectReference Include="../../src/Darkraise.Testing.Platform/Darkraise.Testing.Platform.csproj" />
  <PackageReference Include="Microsoft.Testing.Platform.MSBuild" Version="$(TestingPlatformVersion)" />
  <PackageReference Include="Microsoft.Testing.Extensions.TrxReport" Version="$(TestingPlatformVersion)" />
</ItemGroup>
<PropertyGroup Condition="'$(RuntimeIdentifier)' == '' and '$(_IsPublishing)' != 'true'">
  <DynamicCodeSupport>true</DynamicCodeSupport>
</PropertyGroup>
<ItemGroup Condition="'$(RuntimeIdentifier)' == '' and '$(_IsPublishing)' != 'true'">
  <PackageReference Include="Microsoft.Testing.Extensions.CodeCoverage" Version="$(TestingCodeCoverageVersion)" PrivateAssets="all" />
</ItemGroup>
```

- When the compilation references `Darkraise.Testing.Platform`, the generator writes a `Main` that calls `DarkraisePlatform.RunAsync(args, DarkraiseTestRegistry.BuildForRun(args), <the platform's SelfRegisteredExtensions>)`. The platform's own entry point would leave no `Main` for the registry, so `GenerateTestingPlatformEntryPoint` stays `false`, and `DRTEST014` reports it otherwise.
- The two platform packages carry no `PrivateAssets`. With it, neither assembly reaches the NativeAOT compile and the native binary dies at start.
- Coverage is referenced only under the JIT condition, so no NativeAOT publish references it. A `PublishAot` project also keeps dynamic code under that condition: otherwise `PublishAot` writes `IsDynamicCodeSupported=false` into the JIT build's runtimeconfig, the coverage provider then runs in process, and the report has no module.

### Options

The adapter adds these options to the platform's.

| Option | Meaning |
|---|---|
| `--id ID` | select exact IDs, repeatable with any match |
| `--exclude TEXT` | omit IDs containing any excluded substring |
| `--explicit` | enable explicit tests in the selected set |
| `--fail-fast` | stop scheduling after the first failed case and finish running cases |
| `--filter TEXT` | run the tests whose id contains the text (ordinal); repeatable, any one matches |
| `--trait NAME=VALUE` | run only the tests that carry one of these traits; repeatable |
| `--not-trait NAME=VALUE` | leave out the tests that carry this trait; repeatable |
| `--workers N` | run at most N tests at the same time (1 or more; default the processor count) |
| `--test-timeout SECONDS` | the limit of a test that declares none (default 600; `0` means no limit; at most 4294967) |
| `--shard I/N` | run only shard I of N, by the same `TestShard.Of` as the framework's `--shard` |
| `--journal FILE` | write the run's journal to FILE |
| `--junit FILE` | write a JUnit report to FILE |

The platform's options used with them:
- `--list-tests` (`json` prints each test's `uid`, `displayName`, `type` and `location`).
- `--minimum-expected-tests N`.
- `--results-directory DIR`: pass an absolute path, because a relative one resolves against the application's folder.
- `--report-trx [--report-trx-filename NAME]`.
- `--treenode-filter`, over the paths `/<assembly>/<namespace>/<class>/<method>`, or `/<assembly>/<id>` for a case with no source location, each segment escaped with `Uri.EscapeDataString`.
- `--help`.

Under `dotnet test --project <csproj>` the options follow on the same line. A test's uid is its id, so the IDE's run of selected tests is the platform's uid filter.

A run with no `--journal` writes one to `<results directory>/darkraise-<yyMMddHHmmssfff>-<pid>.journal`; listing tests writes none. The runner's error lines go to the platform's logger (category `Darkraise.Testing`, level Information).

### Exit codes and session failures

| Exit code | When |
|---|---|
| 0 | every selected test passed or was skipped |
| 2 | a test failed |
| 3 | the session was aborted, for example by SIGINT (Ctrl+C) |
| 5 | bad arguments |
| 7 | the test process crashed: with `--report-trx`, the controller saw its test host exit |
| 8 | zero tests ran |
| 9 | fewer tests ran than `--minimum-expected-tests` |
| 10 | the session failed, even when a test also failed |

A session fails with one of these messages, printed on its own line before the summary:
- `cannot open the journal <path>: <message>`
- `the run ended early: <reason>`: a test did not stop after its timeout. A cancelled run is no session failure: it exits 3 with no message.
- a report that could not be written
- `the runner failed: <message>`
- `cannot publish a result: <message>`
- `unsupported test filter <type>`

When the run ended early or the runner threw, `DarkraisePlatform.RunAsync` ends the process with the code once the platform returns, so a test that never stops cannot hold the process open.

In the platform's TRX, a timed-out test is `Failed` and is counted under `timeout`; a skipped or unstarted test is `NotExecuted`.

### Reports after a crash

`--report-from JOURNAL [--results FILE] [--junit FILE]` is handled before the platform starts, exactly as [The journal](#the-journal) describes, and keeps the framework's exit codes 0, 1, 2 and 5. With `--report-trx`, the platform runs a controller process and a test-host child. Killing the controller leaves no TRX and leaves the child running, so a harness that stops a run kills the whole process tree. When the test host alone dies, the controller writes a TRX with no result at the report path, so CI's rebuild step treats a report without a `<UnitTestResult` as missing. The journal is the record a crash leaves either way.

### Sharding

`--shard I/N` splits the selected tests across N processes: a class and a collection always stay in one shard. For example, `dotnet test --project tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj -c Release --shard 2/4` runs the second of four shards. The union of the N shards is the unsharded selection.

### Coverage

Coverage runs under the JIT only:

`dotnet test --project tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj -c Release --results-directory "$PWD/coverage" --coverage --coverage-output-format cobertura --coverage-output core-tests.cobertura.xml`

This writes `coverage/core-tests.cobertura.xml`. The other formats are `coverage` and `xml`. The NativeAOT binary has no coverage options. CI measures coverage in its own `Framework coverage` step, so the two runs it compares stay uninstrumented.

### Test Explorer

To check the IDE path on Linux:
1. Open the repository in VS Code with C# Dev Kit and build `tests/Darkraise.Core.Tests`.
2. Test Explorer lists `darkraise-core-tests` by namespace and class.
3. Run one test: its result shows beside it.
4. "Go to test" opens the test method's line.

Both fixture projects set `IsTestingPlatformApplication` and `IsTestProject` to `false`. The framework's containment tests launch them explicitly. The crash case exits the fixture with code 42 on Windows to leave an incomplete journal without opening a system warning dialog. On other systems it calls `Environment.FailFast`. Run `tools/testing/check-windows-fixtures.ps1` after building `Darkraise.Tests` to check recovery, Windows popup events and leftover fixture processes.

## Diagnostics

The generator and companion analyzer report these errors. The [editor quick fix](../../tools/testing/templates.md#async-checks-in-the-editor-and-build) can insert an await for a directly discarded asynchronous assertion.

| Id | Error |
|---|---|
| `DRTEST001` | a generic test method |
| `DRTEST002` | an open generic test class that is not abstract |
| `DRTEST003` | a parameter the registry cannot pass: `params`, `ref`, `out`, `in`, a pointer or a ref struct |
| `DRTEST004` | an `async void` test method |
| `DRTEST005` | a test method or class the registry cannot reach: private, protected or private protected |
| `DRTEST006` | a class it cannot construct: a constructor parameter without a matching fixture or output helper, or more than one public or internal constructor, or none |
| `DRTEST007` | two test methods of one class with the same name |
| `DRTEST008` | a `[Theory]` with no data attribute |
| `DRTEST009` | invalid inline data or combinatorial choices |
| `DRTEST010` | invalid member or class data source, ambiguous overload or incompatible typed row |
| `DRTEST011` | a return type other than `void`, `Task` or `ValueTask` |
| `DRTEST012` | a `[Fact]` with parameters |
| `DRTEST013` | a test method declared in a struct or record struct |
| `DRTEST014` | a project that references `Darkraise.Testing.Platform` and still has the platform's own entry point (`GenerateTestingPlatformEntryPoint` not set to `false`) |
| `DRTEST015` | a discarded asynchronous assertion or `Record.ExceptionAsync` |
| `DRTEST016` | an asynchronous callback passed to a synchronous check |
| `DRTEST017` | invalid skip condition, negative retry count or nonpositive repeat count |

## Moving a file from xUnit

`tests/Darkraise.Core.Tests` was made this way, first from the 24 files of `tests/Darkraise.Tests/IO` and `Text`, then from the rest of the portable core suite:

1. Move the files with `git mv` into a project made like the model above, and delete their `using Xunit;` lines: the project's `<Using Include="Darkraise.Testing" />` supplies the same names. Change nothing else; a test that does not compile or pass unchanged is a framework defect to fix here.
2. Grant the project's assembly name the internals it needs (`src/Darkraise/Darkraise.csproj` grants `darkraise-core-tests`).
3. Compare the counts: xUnit's `--list-tests` over the moved tests before the move, the host's `--list` after it (`--list-tests` once the project is on the platform), and a run under the JIT and as a NativeAOT binary, which must publish with no trim or AOT warning.
4. Run the host where the suite ran: `tools/test.sh --project core` runs both core hosts, and the CI steps run it with `--minimum-expected-tests` set to the moved count.

A moved file keeps its path, namespace and class names. Beyond its `using Xunit;` and `using Xunit.Sdk;` lines, it changes only in these ways:

- A test that serializes JSON passes a source-generated `JsonSerializerContext`, declared in the test's own file with `[JsonSerializable(typeof(...))]` for the types it serializes, through the API's `TypeInfoResolver` option: the host runs with reflection-based JSON off, under the JIT as in a NativeAOT binary. What the test asserts does not change.
- A private nested type the JSON context must name becomes `internal`, and an anonymous request body it must name becomes a named type.
- A throw of `XunitException` becomes `AssertionFailedException`.
- An assertion this framework leaves out is rewritten only where the spec of the move names the rewrite. `QmConversionTests` replaces its `Assert.Equivalent` with two assertions: the headers are equal, and both documents write the same bytes under the QMM v7 header, because the writer rejects a `.qm` header.
- A test of what happens without a resolver, which needs reflection-based JSON, stays on xUnit (`tests/Darkraise.Tests/Portability/ReflectionFallbackTests.cs`), with its test types copied beside it.

A shared helper file that a staying file still uses is compiled into it as a link (`<Compile Include="../Darkraise.Core.Tests/<path>" Link="<path>" />`), never copied. A test that starts a helper executable finds it beside the test binary: `Darkraise.Core.Tests.csproj` references `Darkraise.Tests.AskpassHost` without its assembly and copies it into the build output, and its publish target publishes it with NativeAOT into the same folder.

A test that walks up from `AppContext.BaseDirectory` for inputs outside the repository (the modder's fixtures, a real repository) and returns without asserting when none is found moves unchanged. Only a JIT run on a host with those inputs beside the checkout covers it; CI runs neither host with them, and the native run, from a publish folder, never finds them.

A file stays on xUnit when it uses what this framework leaves out: `Assert.Equivalent` (it compares by reflection), test orderers, or an overload the census marks excluded. The framework's own tests stay on xUnit too, in `tests/Darkraise.Tests/Testing`, because `Xunit.Assert` is the oracle every assertion here is measured against, and so do the guards that inspect an assembly by reflection (`CorePortabilityTests`, `CoreAotGuardTests`, `EpubNamespaceTests`, `ManualClockGuardTests`) and a test whose types the trimmer cannot follow (`QuestModelCopyTests`). `MigrationBaselineTests` holds that every test of the migration baseline runs on exactly one host, and `The_moved_folders_hold_no_xunit_file` that no xUnit file is added under a moved folder: a branch that adds one merges `master` and moves the file by this procedure.

## Measuring against xUnit

`python3 tools/testing/compare.py [--runs N] [--only synthetic|slice] [--keep DIR]` builds, in a temporary directory and under the memory cap, the framework host under the JIT, the same host published with NativeAOT and an xUnit host from the same sources, for 20,000 empty tests and for the IO and Text slice of `tests/Darkraise.Core.Tests`. It prints each host's median wall time over five runs and exits 1 when the full synthetic run of the JIT host takes more than 0.25 of the xUnit host's time, or one test selected from it more than 0.5 (JIT) or 0.1 (NativeAOT). It is a dev-host tool: wall-clock gates are not run in CI.

For a before-and-after comparison run `python tools/testing/compare.py --baseline <other-checkout> --runs 11`. The tool compares both framework revisions against the same workload and core library. It checks listings and pass counts, alternates host order after warm-up and fails if any median increases. Use a fresh directory with `--keep` to retain executables, logs and individual measurements in `runs/*-seconds.json`.
