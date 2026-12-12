using System.Xml.Linq;
using Darkraise.Testing.Running;
using Microsoft.CodeAnalysis;

namespace Darkraise.Tests.Testing.Generators;

public sealed class FixtureLifetimeTests
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Cancellation_during_async_setup_prevents_further_setup_and_body_execution(bool hasInner)
    {
        GeneratorRun run = Compile(
            $$"""
            [assembly: AssemblyFixture(typeof(Outer))]
            public class Outer : IAsyncLifetime
            {
                public async ValueTask InitializeAsync()
                {
                    Gates.Entered.SetResult();
                    await Gates.Resume.Task;
                }

                public async ValueTask DisposeAsync()
                {
                    await Task.Yield();
                    Log.Add("disposed");
                }
            }
            public class Inner { public Inner() => Log.Add("inner"); }
            public class Example {{(hasInner ? ": IClassFixture<Inner>" : "")}}
            {
                [Fact] public void Test() => Log.Add("body");
            }
            """
        );
        using CancellationTokenSource stop = new();
        Task<TestRunSummary> running = Start(run.Cases!, new TestRunOptions(), stop.Token);
        try
        {
            await Signal(run, "Entered").Task.WaitAsync(Limit);
            await stop.CancelAsync();
        }
        finally
        {
            Signal(run, "Resume").TrySetResult();
        }

        TestRunSummary summary = await running.WaitAsync(Limit);
        Assert.Equal(TestOutcome.NotRun, Assert.Single(summary.Results).Outcome);
        Assert.Equal(["disposed"], run.Log);
    }

    [Fact]
    public async Task Abandoning_a_body_releases_unrelated_fixtures_and_defers_its_own_until_it_returns()
    {
        GeneratorRun run = Compile(
            """
            public class First : IDisposable { public void Dispose() => Log.Add("first disposed"); }
            public class Second : IAsyncDisposable
            {
                public async ValueTask DisposeAsync()
                {
                    await Task.Yield();
                    Log.Add("second disposed");
                    Gates.Disposed.SetResult();
                }
            }
            public class A : IClassFixture<First>
            {
                [Fact] public void Runs() => Log.Add("first");
                [Fact] public void Queued() => Log.Add("unexpected");
            }
            public class B : IClassFixture<Second>
            {
                [Fact] public async Task Blocks()
                {
                    Gates.Entered.SetResult();
                    await Gates.Resume.Task;
                    Log.Add("returned");
                }
                [Fact] public void Queued() => Log.Add("unexpected");
            }
            """
        );
        // Each scope has a queued consumer when the second case blocks.
        var cases = run.Cases!.ToDictionary(c => c.Id, StringComparer.Ordinal);
        using CancellationTokenSource stop = new();
        Task<TestRunSummary> running = Start(
            [cases["A.Runs"], cases["B.Blocks"], cases["A.Queued"], cases["B.Queued"]],
            new TestRunOptions { Workers = 1, GracePeriod = TimeSpan.FromMilliseconds(100) },
            stop.Token
        );
        try
        {
            await Signal(run, "Entered").Task.WaitAsync(Limit);
            await stop.CancelAsync();
            TestRunSummary summary = await running.WaitAsync(Limit);
            Assert.True(summary.EndedEarly);
            Assert.Equal(2, summary.NotRun);
            Assert.Equal(["first", "first disposed"], run.Log);
        }
        finally
        {
            Signal(run, "Resume").TrySetResult();
        }

        await Signal(run, "Disposed").Task.WaitAsync(Limit);
        Assert.Equal(["first", "first disposed", "returned", "second disposed"], run.Log);
    }

    [Fact]
    public async Task Fail_fast_keeps_reports_and_both_errors_when_a_shared_fixture_fails_to_dispose()
    {
        GeneratorRun run = Compile(
            """
            public class Shared : IAsyncDisposable
            {
                public async ValueTask DisposeAsync()
                {
                    await Task.Yield();
                    Log.Add("disposed");
                    throw new InvalidOperationException("teardown error");
                }
            }
            public class Example : IClassFixture<Shared>
            {
                [Fact] public void Fails() => Assert.Fail("body error");
                [Fact] public void Queued() => Log.Add("unexpected");
            }
            """
        );
        string report = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        try
        {
            TestRunSummary summary = await Start(
                    run.Cases!,
                    new TestRunOptions
                    {
                        Workers = 1,
                        FailFast = true,
                        JUnitPath = report,
                    }
                )
                .WaitAsync(Limit);
            Assert.True(summary.Failed > 0);
            Assert.Contains(summary.Results, r => r.Message?.Contains("body error", StringComparison.Ordinal) == true);
            string messages = string.Join(
                "\n",
                summary.Results.Select(r => r.Message).Append(summary.EndReason).Append(summary.WriteFailure)
            );
            Assert.Contains("teardown error", messages, StringComparison.Ordinal);
            Assert.Equal(["disposed"], run.Log);
            Assert.Equal(2, XDocument.Load(report).Descendants("testcase").Count());
        }
        finally
        {
            File.Delete(report);
        }
    }

    [Fact]
    public async Task A_hanging_fail_fast_disposer_does_not_prevent_the_run_from_returning()
    {
        GeneratorRun run = Compile(
            """
            public class Shared : IAsyncDisposable
            {
                public async ValueTask DisposeAsync()
                {
                    Gates.Entered.SetResult();
                    await Gates.Resume.Task;
                    Gates.Disposed.SetResult();
                }
            }
            public class Example : IClassFixture<Shared>
            {
                [Fact] public void Fails() => Assert.Fail("body error");
                [Fact] public void Queued() => Log.Add("unexpected");
            }
            """
        );
        Task<TestRunSummary> running = Start(
            run.Cases!,
            new TestRunOptions
            {
                Workers = 1,
                FailFast = true,
                GracePeriod = TimeSpan.FromMilliseconds(100),
            }
        );
        try
        {
            await Signal(run, "Entered").Task.WaitAsync(Limit);
            Assert.True((await running.WaitAsync(Limit)).Failed > 0);
            Assert.Empty(run.Log);
        }
        finally
        {
            Signal(run, "Resume").TrySetResult();
        }
        await Signal(run, "Disposed").Task.WaitAsync(Limit);
    }

    private static Task<TestRunSummary> Start(
        IReadOnlyList<TestCase> cases,
        TestRunOptions options,
        CancellationToken token = default
    ) => TestRunner.RunAsync(cases, options, TextWriter.Null, TextWriter.Null, TimeProvider.System, token);

    private static TaskCompletionSource Signal(GeneratorRun run, string name) =>
        (TaskCompletionSource)run.Assembly!.GetType("Gates")!.GetField(name)!.GetValue(null)!;

    private static GeneratorRun Compile(string code)
    {
        GeneratorRun run = GeneratorHarness.Run(
            OutputKind.DynamicallyLinkedLibrary,
            code,
            """
            public static class Gates
            {
                public static readonly TaskCompletionSource Entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
                public static readonly TaskCompletionSource Resume = new(TaskCreationOptions.RunContinuationsAsynchronously);
                public static readonly TaskCompletionSource Disposed = new(TaskCreationOptions.RunContinuationsAsynchronously);
            }
            """
        );
        Assert.Empty(run.Errors);
        Assert.Empty(run.GeneratedProblems);
        return run;
    }
}
