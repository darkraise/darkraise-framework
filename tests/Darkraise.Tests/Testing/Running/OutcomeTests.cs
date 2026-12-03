using System.Globalization;
using Darkraise.Testing.Running;
using FrameworkContext = Darkraise.Testing.TestContext;

namespace Darkraise.Tests.Testing.Running;

public sealed class OutcomeTests
{
    [Fact]
    public async Task Each_way_a_body_ends_has_its_outcome()
    {
        bool skippedBodyRan = false;
        TestCase[] cases =
        [
            new() { Id = "returns", Body = _ => ValueTask.CompletedTask },
            new() { Id = "skip-exception", Body = _ => throw new Darkraise.Testing.SkipException("why") },
            new()
            {
                Id = "skip-reason",
                Skip = "off",
                Body = _ =>
                {
                    skippedBodyRan = true;
                    return ValueTask.CompletedTask;
                },
            },
            new() { Id = "failed", Body = _ => throw new TestFailedException("m1\nm2") },
            new()
            {
                Id = "throws",
                Body = async _ =>
                {
                    await Task.Yield();
                    throw new InvalidOperationException("boom");
                },
            },
            new() { Id = "assertion", Body = _ => throw new Darkraise.Testing.AssertionFailedException("a") },
        ];

        TestRunSummary summary = await Run(cases, 4).WaitAsync(RunProbe.Limit);

        Assert.Equal(cases.Select(c => c.Id), summary.Results.Select(r => r.Case.Id));
        Assert.Equal(
            [
                TestOutcome.Passed,
                TestOutcome.Skipped,
                TestOutcome.Skipped,
                TestOutcome.Failed,
                TestOutcome.Failed,
                TestOutcome.Failed,
            ],
            summary.Results.Select(r => r.Outcome)
        );
        Assert.Null(summary.Results[0].Message);
        Assert.Equal("why", summary.Results[1].Message);
        Assert.Equal("off", summary.Results[2].Message);
        Assert.False(skippedBodyRan);
        Assert.Equal("m1\nm2", summary.Results[3].Message);
        string[] thrown = summary.Results[4].Message!.Split('\n');
        Assert.Equal("System.InvalidOperationException: boom", thrown[0]);
        Assert.StartsWith("   at ", thrown[1]);
        string[] assertion = summary.Results[5].Message!.Split('\n');
        Assert.Equal("a", assertion[0]);
        Assert.StartsWith("   at ", assertion[1]);
        Assert.Equal((1, 3, 2, 0), (summary.Passed, summary.Failed, summary.Skipped, summary.NotRun));
        Assert.False(summary.EndedEarly);
        Assert.False(summary.WriteFailed);
    }

    [Fact]
    public async Task Duplicate_ids_throw_before_any_body()
    {
        int bodies = 0;
        TestCase[] cases =
        [
            .. new[] { "y", "x", "x" }.Select(id => new TestCase
            {
                Id = id,
                Body = _ =>
                {
                    Interlocked.Increment(ref bodies);
                    return ValueTask.CompletedTask;
                },
            }),
        ];

        ArgumentException error = await Assert.ThrowsAsync<ArgumentException>(() => Run(cases, 2));

        Assert.Equal("duplicate test id: x", error.Message);
        Assert.Equal(0, bodies);
    }

    [Fact]
    public async Task The_context_belongs_to_the_case()
    {
        int foreignContexts = 0;
        TestCase[] cases =
        [
            .. new[] { "a", "b" }.Select(id => new TestCase
            {
                Id = id,
                Body = async context =>
                {
                    if (!ReferenceEquals(context, FrameworkContext.Current))
                        Interlocked.Increment(ref foreignContexts);
                    FrameworkContext.Current.TestOutputHelper.WriteLine($"{id} before");
                    await Task.Delay(20);
                    FrameworkContext.Current.TestOutputHelper.WriteLine($"{id} after");
                },
            }),
        ];

        TestRunSummary summary = await Run(cases, 2).WaitAsync(RunProbe.Limit);

        Assert.Equal(0, foreignContexts);
        Assert.Equal(["a before\na after\n", "b before\nb after\n"], summary.Results.Select(r => r.Output));
        Assert.False(FrameworkContext.Current.CancellationToken.CanBeCanceled);
        FrameworkContext.Current.TestOutputHelper.WriteLine("discarded");
    }

    [Fact]
    public async Task The_runner_never_sets_the_culture()
    {
        CultureInfo culture = CultureInfo.CurrentCulture;
        CultureInfo uiCulture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("de-DE");
        try
        {
            (CultureInfo Culture, CultureInfo UiCulture)? onThread = null;
            Thread thread = new(() => onThread = (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture));
            thread.Start();
            Assert.True(thread.Join(RunProbe.Limit));
            (CultureInfo Culture, CultureInfo UiCulture)? inBody = null;
            TestCase[] cases =
            [
                new()
                {
                    Id = "a",
                    Body = _ =>
                    {
                        inBody = (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture);
                        return ValueTask.CompletedTask;
                    },
                },
            ];

            await Run(cases, 1).WaitAsync(RunProbe.Limit);

            Assert.Equal(("fr-FR", "de-DE"), (onThread!.Value.Culture.Name, onThread.Value.UiCulture.Name));
            Assert.Equal(onThread, inBody);
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
            CultureInfo.CurrentUICulture = uiCulture;
        }
    }

    [Fact]
    public async Task A_culture_a_test_sets_does_not_reach_the_next()
    {
        CultureInfo starting = CultureInfo.CurrentCulture;
        // A culture other than the one the process started with, whatever the host's culture is.
        CultureInfo turkish = CultureInfo.GetCultureInfo(CultureInfo.CurrentCulture.Name == "tr-TR" ? "fr-FR" : "tr-TR");
        CultureInfo? seen = null;
        TestCase[] cases =
        [
            new()
            {
                Id = "sets",
                Body = _ =>
                {
                    CultureInfo.CurrentCulture = turkish;
                    return SetAgainAsync(turkish);
                },
            },
            new()
            {
                Id = "reads",
                Body = _ =>
                {
                    seen = CultureInfo.CurrentCulture;
                    return ValueTask.CompletedTask;
                },
            },
        ];

        TestRunSummary summary = await Run(cases, 1).WaitAsync(RunProbe.Limit);

        Assert.Equal(2, summary.Passed);
        Assert.NotEqual(turkish, starting);
        Assert.Equal(starting, seen);
        Assert.Equal(starting, CultureInfo.CurrentCulture);
    }

    private static async ValueTask SetAgainAsync(CultureInfo culture)
    {
        await Task.Yield();
        CultureInfo.CurrentCulture = culture;
    }

    [Fact]
    public async Task A_cancelled_run_names_its_reason()
    {
        TaskCompletionSource entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using CancellationTokenSource cancel = new();
        TestCase[] cases =
        [
            new()
            {
                Id = "held",
                Body = async context =>
                {
                    entered.TrySetResult();
                    await Task.Delay(Timeout.Infinite, context.CancellationToken);
                },
            },
        ];

        Task<TestRunSummary> run = TestRunner.RunAsync(
            cases,
            new TestRunOptions { Workers = 1 },
            new StringWriter(),
            new StringWriter(),
            TimeProvider.System,
            cancel.Token
        );
        await entered.Task.WaitAsync(RunProbe.Limit);
        await cancel.CancelAsync();
        TestRunSummary cancelled = await run.WaitAsync(RunProbe.Limit);
        TestRunSummary completed = await Run([new() { Id = "a", Body = _ => ValueTask.CompletedTask }], 1)
            .WaitAsync(RunProbe.Limit);

        Assert.True(cancelled.EndedEarly);
        Assert.Equal("the run was cancelled", cancelled.EndReason);
        Assert.False(completed.EndedEarly);
        Assert.Null(completed.EndReason);
    }

    [Fact]
    public async Task A_write_failure_is_named()
    {
        string directory = Path.Combine(Path.GetTempPath(), "darkraise-outcome-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        TestCase[] cases = [new() { Id = "a", Body = _ => ValueTask.CompletedTask }];
        try
        {
            TestRunSummary failed = await TestRunner
                .RunAsync(
                    cases,
                    new TestRunOptions { Workers = 1, ResultsPath = directory },
                    new StringWriter(),
                    new StringWriter(),
                    TimeProvider.System,
                    CancellationToken.None
                )
                .WaitAsync(RunProbe.Limit);
            TestRunSummary clean = await Run(cases, 1).WaitAsync(RunProbe.Limit);

            Assert.True(failed.WriteFailed);
            Assert.StartsWith("cannot write " + directory + ": ", failed.WriteFailure);
            Assert.DoesNotContain("darkraise-testing:", failed.WriteFailure, StringComparison.Ordinal);
            Assert.Null(clean.WriteFailure);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static Task<TestRunSummary> Run(IReadOnlyList<TestCase> cases, int workers) =>
        TestRunner.RunAsync(
            cases,
            new TestRunOptions { Workers = workers },
            new StringWriter(),
            new StringWriter(),
            TimeProvider.System,
            CancellationToken.None
        );
}
