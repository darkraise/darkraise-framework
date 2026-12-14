using Darkraise.Testing.Running;
using Microsoft.CodeAnalysis;

namespace Darkraise.Tests.Testing.Generators;

public sealed class RoadmapTests
{
    [Theory]
    [InlineData("SkipWhen = \"NoSuchMember\"")]
    [InlineData("SkipWhen = nameof(Flag), SkipUnless = nameof(Flag)")]
    [InlineData("Retry = -1")]
    [InlineData("Repeat = 0")]
    public void Invalid_execution_policies_are_compile_errors(string policy)
    {
        var run = GeneratorHarness.Run(
            OutputKind.DynamicallyLinkedLibrary,
            $$"""
            public class Example
            {
                public static bool Flag => true;
                [Fact({{policy}})] public void Check() { }
            }
            """
        );
        Assert.Equal("DRTEST017", Assert.Single(run.GeneratorDiagnostics).Id);
    }

    [Fact]
    public async Task Stable_keys_survive_reordering_and_reject_duplicates()
    {
        var run = Compile(
            """
            public class Example
            {
                public static IEnumerable<TheoryDataRow<int>> Rows => [new(1) { Key = "blue" }, new(2) { Key = "red" }];
                public static IEnumerable<TheoryDataRow<int>> Duplicates => [new(1) { Key = "red" }, new(2) { Key = "red" }];
                [Theory, MemberData(nameof(Rows))] public void Valid(int n) { }
                [Theory, MemberData(nameof(Duplicates))] public void Invalid(int n) { }
            }
            """
        );
        Assert.Equal(["Example.Valid[#blue]", "Example.Valid[#red]", "Example.Invalid"], run.Cases!.Select(c => c.Id));
        var summary = await GeneratorHarness.Execute(run.Cases!);
        Assert.Equal(1, summary.Failed);
        Assert.Contains("duplicate", summary.Results[2].Message, StringComparison.OrdinalIgnoreCase);
        var build = run.Assembly!.GetType("DarkraiseTestRegistry")!
            .GetMethod("BuildForRun", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!;
        var filtered = (List<TestCase>)build.Invoke(null, [new[] { "--filter", "blue" }])!;
        Assert.Contains(filtered, c => c.Id == "Example.Valid[#blue]");
    }

    [Fact]
    public async Task Exact_and_exclusion_filters_keep_explicit_tests_opt_in()
    {
        var run = Compile(
            """
            public class Example
            {
                [Fact(Explicit = true)] public void Safe() => Log.Add("safe");
                [Fact] public void Safety() => Assert.Fail("partial match");
                [Fact] public void Excluded() => Assert.Fail("excluded");
                public static IEnumerable<object[]> Broken() => throw new InvalidOperationException();
                [Theory(Explicit = true), MemberData(nameof(Broken))] public void Disabled(int n) { }
            }
            """
        );
        var cases = run.Cases!;
        Assert.Equal(2, (await GeneratorHarness.Execute([cases[0], cases[3]])).Skipped);
        Assert.Empty(run.Log);
        int code = await TestHost.RunAsync(
            ["--id", "Example.Safe", "--id", "Example.Excluded", "--exclude", "Excluded", "--explicit"],
            cases,
            TextWriter.Null,
            TextWriter.Null,
            TimeProvider.System,
            CancellationToken.None
        );
        Assert.Equal(0, code);
        Assert.Equal(["safe"], run.Log);
    }

    [Fact]
    public void Method_resources_do_not_split_a_class_across_shards()
    {
        var cases = Compile(
            """
            public class Example
            {
                [Fact] public void Ordinary() { }
                [Fact, Resource("disk")] public void Isolated() { }
            }
            """
        ).Cases!;
        Assert.Equal(TestShard.Of(cases[0], 64), TestShard.Of(cases[1], 64));
    }

    [Fact]
    public async Task A_failed_disposal_cannot_be_hidden_by_retrying_a_skipped_test()
    {
        var run = Compile(
            """
            public class Example : IDisposable
            {
                static int calls;
                [Fact(Retry = 1)] public void Check() { Log.Add("body"); if (++calls == 1) Assert.Skip("skip"); }
                public void Dispose() { if (calls == 1) throw new InvalidOperationException("cleanup"); }
            }
            """
        );
        var summary = await GeneratorHarness.Execute(run.Cases!);
        Assert.Equal(1, summary.Failed);
        Assert.Equal(["body"], run.Log);
        Assert.Contains("cleanup", summary.Results[0].Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Assertions_group_failures_preserve_async_order_and_handle_new_overloads()
    {
        GeneratorRun run = Compile(
            """
            public class Example
            {
                [Fact]
                public async Task Check()
                {
                    Assert.IsNotAssignableFrom<string>(42);
                    Assert.IsNotType<string>(new object(), false);
                    Assert.IsType(typeof(string), "text");
                    Assert.DoesNotMatch(new System.Text.RegularExpressions.Regex("bad"), "good");
                    Assert.Subset(new HashSet<int>{1,2}, new HashSet<int>{1});
                    Assert.Throws<AssertionFailedException>(() => Assert.NotEqual(new HashSet<int>{1,2},new HashSet<int>{2,1}));
                    var ex = Assert.Throws<AssertionFailedException>(() =>
                        Assert.Multiple(() => Assert.Fail("first"), () => Assert.Fail("second")));
                    Assert.Contains("first", ex.Message);
                    Assert.Contains("second", ex.Message);
                    await Assert.AllAsync(new[]{1,2}, async i => { await Task.Yield(); Log.Add(i.ToString()); });
                    await Assert.CollectionAsync(new[]{3}, async i => { await Task.Yield(); Log.Add(i.ToString()); });
                }
            }
            """
        );
        Assert.Equal(1, (await GeneratorHarness.Execute(run.Cases!)).Passed);
        Assert.Equal(["1", "2", "3"], run.Log);
    }

    [Fact]
    public async Task Property_failures_replay_by_seed_and_snapshots_are_read_only()
    {
        GeneratorRun run = Compile(
            """
            public class Example
            {
                [Fact]
                public void Check()
                {
                    PropertyCheck.Check(r => r.Next(50), n => Assert.InRange(n, 0, 49), seed: 3, iterations: 9);
                    var ex = Assert.Throws<AssertionFailedException>(() =>
                        PropertyCheck.Check(r => r.Next(50), n => Assert.Fail("bad"), seed: 7, iterations: 2));
                    Assert.Contains("7", ex.Message);
                    Assert.Snapshot("expected\r\n", "expected\n");
                    Assert.Throws<AssertionFailedException>(() => Assert.Snapshot("line 1\nexpected", "line 1\nactual"));
                }
            }
            """
        );
        Assert.Equal(1, (await GeneratorHarness.Execute(run.Cases!)).Passed);
    }

    private static GeneratorRun Compile(string code)
    {
        GeneratorRun run = GeneratorHarness.Run(OutputKind.DynamicallyLinkedLibrary, code);
        Assert.Empty(run.Errors);
        Assert.Empty(run.GeneratedProblems);
        return run;
    }

    [Fact]
    public async Task Awaitable_sources_preserve_order_and_stream_snapshots_before_the_provider_advances()
    {
        var run = Compile(
            """
            public class Example
            {
                public static async Task<TheoryData<int>> First() { await Task.Yield(); return new() { 1 }; }
                public static ValueTask<IEnumerable<TheoryDataRow<int>>> Second() =>
                    ValueTask.FromResult<IEnumerable<TheoryDataRow<int>>>([new(2) { Key = "second" }]);
                public static async IAsyncEnumerable<object[]> Stream()
                {
                    var row = new object[] { 3 };
                    yield return row;
                    await Task.Yield();
                    row[0] = 4;
                    yield return row;
                }

                [Theory, MemberData(nameof(First)), MemberData(nameof(Second)), MemberData(nameof(Stream))]
                public void Check(int n) => Log.Add(n.ToString());
            }
            """
        );
        Assert.Equal("Example.Check[#second]", run.Cases![1].Id);
        Assert.Equal(4, (await GeneratorHarness.Execute(run.Cases)).Passed);
        Assert.Equal(["1", "2", "3", "4"], run.Log);
    }

    [Fact]
    public async Task All_skipped_cases_never_construct_fixtures_and_failed_initialization_is_disposed_once()
    {
        var run = Compile(
            """
            public class Store : IAsyncLifetime
            {
                public ValueTask InitializeAsync() { Log.Add("setup"); throw new InvalidOperationException("offline"); }
                public ValueTask DisposeAsync() { Log.Add("disposed"); return default; }
            }
            public class Example : IClassFixture<Store>
            {
                [Fact(Explicit = true)] public void Explicit() => Log.Add("explicit");
                [Fact(Skip = "disabled")] public void Disabled() => Log.Add("disabled");
                [Fact] public void First() => Log.Add("first");
                [Fact] public void Second() => Log.Add("second");
            }
            """
        );
        Assert.Equal(2, (await GeneratorHarness.Execute([run.Cases![0], run.Cases[1]])).Skipped);
        Assert.Empty(run.Log);
        var summary = await GeneratorHarness.Execute(run.Cases);
        Assert.Equal(2, summary.Failed);
        Assert.Equal(2, summary.Skipped);
        Assert.Equal(["setup", "disposed"], run.Log);
    }

    [Fact]
    public async Task Member_overloads_and_widening_are_resolved_before_execution()
    {
        GeneratorRun run = Compile(
            """
            public class Example
            {
                public static TheoryData<int> Rows(int n) => new() { n };
                public static TheoryData<int> Rows() => new() { 4 };
                [Theory, MemberData(nameof(Rows)), MemberData(nameof(Rows), 5)]
                public void Check(long n) => Log.Add(n.ToString());
            }
            """
        );
        Assert.Equal(2, (await GeneratorHarness.Execute(run.Cases!)).Passed);
        Assert.Equal(["4", "5"], run.Log);
    }

    [Theory]
    [InlineData("string", "int")]
    [InlineData("int", "int n, int")]
    public void Invalid_typed_rows_are_rejected_at_build_time(string column, string parameter)
    {
        GeneratorRun run = GeneratorHarness.Run(
            OutputKind.DynamicallyLinkedLibrary,
            $$"""
            public class Example
            {
                public static TheoryData<{{column}}> Rows => new();
                [Theory, MemberData(nameof(Rows))]
                public void Check({{parameter}} x) { }
            }
            """
        );
        Assert.Equal("DRTEST010", Assert.Single(run.GeneratorDiagnostics).Id);
    }

    [Fact]
    public async Task Row_metadata_async_sources_class_data_and_matrix_produce_individual_cases()
    {
        GeneratorRun run = Compile(
            """
            public class More : List<object[]> { public More() => Add([4]); }
            public class Example
            {
                public static async IAsyncEnumerable<TheoryDataRow<int>> Rows()
                {
                    await Task.Yield();
                    yield return new(2) { TestDisplayName = "two", Traits = [new("Key", "Value")] };
                    yield return new(3) { Skip = "later" };
                }
                [Theory, InlineData(1), MemberData(nameof(Rows)), ClassData(typeof(More))]
                public void Check(int n) => Log.Add(n.ToString());
                [Theory, CombinatorialData]
                public void Matrix([Values(1, 2)] int n, [Values("a", "b")] string s) => Log.Add(n + s);
            }
            """
        );
        List<TestCase> cases = run.Cases!;
        Assert.Equal("two", cases[1].DisplayName);
        Assert.Equal("Value", Assert.Single(cases[1].Traits).Value);
        Assert.Equal("later", cases[2].Skip);
        Assert.Equal(7, (await GeneratorHarness.Execute(cases)).Passed);
        Assert.Equal(["1", "2", "4", "1a", "1b", "2a", "2b"], run.Log);
    }

    [Fact]
    public void Filters_skip_unrelated_providers_but_preserve_row_numbers()
    {
        GeneratorRun run = Compile(
            """
            public class Example
            {
                public static TheoryData<int> Rows() { Log.Add("opened"); return new() { 1, 2 }; }
                [Fact] public void Control() { }
                [Theory, MemberData(nameof(Rows))] public void Other(int x) { }
            }
            """
        );
        var build = run.Assembly!.GetType("DarkraiseTestRegistry")!
            .GetMethod("BuildForRun", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!;
        List<TestCase> Select(string text) => (List<TestCase>)build.Invoke(null, [new[] { "--filter", text }])!;
        Assert.Contains(Select("Control"), c => c.Id == "Example.Control");
        Assert.Single(run.Log);
        Assert.Contains(Select("Other[1]"), c => c.Id == "Example.Other[1]");
        Assert.Equal(2, run.Log.Count);
    }

    [Fact]
    public async Task Fixtures_are_shared_only_within_their_selected_scope_and_recreated_per_run()
    {
        GeneratorRun run = Compile(
            """
            [assembly: AssemblyFixture(typeof(Shared))]
            public class Shared : IDisposable { public Shared() => Log.Add("shared"); public void Dispose() => Log.Add("-shared"); }
            public class Group : IDisposable { public Group() => Log.Add("group"); public void Dispose() => Log.Add("-group"); }
            public class Local : IAsyncLifetime
            {
                public ValueTask InitializeAsync() { Log.Add("local"); return default; }
                public ValueTask DisposeAsync() { Log.Add("-local"); return default; }
            }
            [CollectionDefinition("db")] public class Db : ICollectionFixture<Group> { }
            [Collection("db")] public class A : IClassFixture<Local>
            {
                public A(Shared s, Group g, Local l, ITestOutputHelper o) => Log.Add("instance");
                [Fact] public void One() { }
                [Fact] public void Two() { }
            }
            [Collection("db")] public class B
            {
                public B(Shared s, Group g) => Log.Add("B");
                [Fact] public void Three() { }
            }
            """
        );
        Assert.Empty(run.Log);
        Assert.Equal(3, (await GeneratorHarness.Execute(run.Cases!)).Passed);
        Assert.Equal(1, (await GeneratorHarness.Execute([run.Cases![2]])).Passed);
        Assert.Equal(
            [
                "shared",
                "group",
                "local",
                "instance",
                "instance",
                "-local",
                "B",
                "-group",
                "-shared",
                "shared",
                "group",
                "B",
                "-group",
                "-shared",
            ],
            run.Log
        );
    }

    [Fact]
    public async Task Repeats_get_fresh_instances_retries_report_attempts_and_skips_are_safe()
    {
        GeneratorRun run = Compile(
            """
            public class Example
            {
                private static int calls;
                public static bool Offline => true;
                public Example() => Log.Add("ctor");
                [Fact(Retry = 1, Repeat = 2), Resource("db")]
                public void Flaky() { if (++calls == 1) Assert.Fail("once"); }
                [Fact(Explicit = true)] public void Dangerous() => Assert.Fail("explicit");
                [Fact(SkipWhen = nameof(Offline), Skip = "offline")] public void Conditional() => Assert.Fail("condition");
            }
            """
        );
        Assert.Equal("db", Assert.Single(run.Cases![0].Resources));
        var result = await GeneratorHarness.Execute(run.Cases);
        Assert.Equal(1, result.Passed);
        Assert.Equal(2, result.Skipped);
        Assert.Contains("once", result.Results[0].Output, StringComparison.Ordinal);
        Assert.Equal(["ctor", "ctor", "ctor"], run.Log);
    }

    [Fact]
    public async Task Fail_fast_stops_new_work_and_leaves_queued_cases_not_run()
    {
        GeneratorRun run = Compile(
            """
            public class Example
            {
                [Fact] public void One() => Assert.Fail("error");
                [Fact] public void Two() => Log.Add("unexpected");
            }
            """
        );
        var output = new StringWriter(System.Globalization.CultureInfo.InvariantCulture);
        int code = await TestHost.RunAsync(
            ["--fail-fast", "--workers", "1"],
            run.Cases!,
            output,
            TextWriter.Null,
            TimeProvider.System,
            CancellationToken.None
        );
        Assert.Equal(1, code);
        Assert.Empty(run.Log);
        Assert.Contains("1 not run", output.ToString(), StringComparison.Ordinal);
    }
}
