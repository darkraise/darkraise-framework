using Darkraise.Testing.Running;
using TestResult = Darkraise.Testing.Running.TestResult;

namespace Darkraise.Tests.Testing.Running;

public sealed class ObserverTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "darkraise-observer-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(root))
            Directory.Delete(root, recursive: true);
    }

    [Fact]
    public async Task The_observer_sees_the_journal_events_in_order()
    {
        Directory.CreateDirectory(root);
        string path = Path.Combine(root, "journal.txt");
        TestCase[] cases =
        [
            .. Enumerable
                .Range(0, 20)
                .Select(i =>
                    (i % 4) switch
                    {
                        0 => new TestCase { Id = $"pass {i}", Body = _ => new ValueTask(Task.Delay(5)) },
                        1 => new TestCase { Id = $"fail {i}", Body = _ => throw new TestFailedException("no") },
                        2 => new TestCase
                        {
                            Id = $"skip {i}",
                            Skip = "off",
                            Body = _ => ValueTask.CompletedTask,
                        },
                        _ => new TestCase
                        {
                            Id = $"timeout {i}",
                            Timeout = TimeSpan.FromMilliseconds(50),
                            Body = context => new ValueTask(Task.Delay(Timeout.Infinite, context.CancellationToken)),
                        },
                    }
                ),
        ];
        RecordingObserver observer = new();

        TestRunSummary summary = await RunAsync(
            cases,
            new TestRunOptions
            {
                Workers = 4,
                JournalPath = path,
                Observer = observer,
            }
        );

        string[] journal =
        [
            .. File.ReadAllLines(path)
                .Select(line => line.Split('\t'))
                .Where(fields => fields[0] is "start" or "end")
                .Select(fields => fields[0] == "start" ? $"start {fields[1]}" : $"end {fields[1]} {fields[2]}"),
        ];
        Assert.Equal(20, summary.Results.Count);
        Assert.Equal(5, summary.Results.Count(result => result.Message == "timed out after 0.05 s"));
        Assert.Equal(35, journal.Length);
        Assert.Equal(journal, observer.Events);
    }

    [Fact]
    public async Task A_run_ended_early_ends_every_case_it_did_not_run()
    {
        Directory.CreateDirectory(root);
        string path = Path.Combine(root, "journal.txt");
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
            new() { Id = "b", Body = _ => ValueTask.CompletedTask },
            new() { Id = "c", Body = _ => ValueTask.CompletedTask },
        ];
        RecordingObserver observer = new();

        Task<TestRunSummary> run = TestRunner.RunAsync(
            cases,
            new TestRunOptions
            {
                Workers = 1,
                JournalPath = path,
                Observer = observer,
            },
            new StringWriter(),
            new StringWriter(),
            TimeProvider.System,
            cancel.Token
        );
        await entered.Task.WaitAsync(RunProbe.Limit);
        await cancel.CancelAsync();
        TestRunSummary summary = await run.WaitAsync(RunProbe.Limit);

        Assert.True(summary.EndedEarly);
        Assert.Equal(["start held", "end held NotRun", "end b NotRun", "end c NotRun"], observer.Events);
        Assert.Equal(
            observer.Events,
            File.ReadAllLines(path)
                .Select(line => line.Split('\t'))
                .Where(fields => fields[0] is "start" or "end")
                .Select(fields => fields[0] == "start" ? $"start {fields[1]}" : $"end {fields[1]} {fields[2]}")
        );
    }

    [Fact]
    public async Task A_skipped_case_is_ended_but_not_started()
    {
        TestCase[] cases =
        [
            new()
            {
                Id = "skipped",
                Skip = "off",
                Body = _ => ValueTask.CompletedTask,
            },
        ];
        RecordingObserver observer = new();

        await RunAsync(cases, new TestRunOptions { Workers = 1, Observer = observer });

        Assert.Equal(["end skipped Skipped"], observer.Events);
        Assert.Equal("off", Assert.Single(observer.Ended).Message);
    }

    [Fact]
    public async Task An_observer_that_throws_fails_the_run_like_a_writer()
    {
        TestCase[] cases = [new() { Id = "a", Body = _ => ValueTask.CompletedTask }];

        InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            RunAsync(cases, new TestRunOptions { Workers = 1, Observer = new ThrowingObserver() })
        );

        Assert.Equal("boom", error.Message);
    }

    [Fact]
    public async Task An_unopenable_journal_observes_nothing()
    {
        Directory.CreateDirectory(root);
        string file = Path.Combine(root, "a-file");
        File.WriteAllText(file, "x");
        string path = Path.Combine(file, "journal.txt");
        TestCase[] cases =
        [
            new() { Id = "a", Body = _ => ValueTask.CompletedTask },
            new()
            {
                Id = "b",
                Skip = "off",
                Body = _ => ValueTask.CompletedTask,
            },
        ];
        RecordingObserver observer = new();

        TestRunSummary summary = await RunAsync(
            cases,
            new TestRunOptions
            {
                Workers = 1,
                JournalPath = path,
                Observer = observer,
            }
        );

        Assert.True(summary.WriteFailed);
        Assert.Empty(observer.Events);
    }

    private static Task<TestRunSummary> RunAsync(IReadOnlyList<TestCase> cases, TestRunOptions options) =>
        TestRunner
            .RunAsync(cases, options, new StringWriter(), new StringWriter(), TimeProvider.System, CancellationToken.None)
            .WaitAsync(RunProbe.Limit, CancellationToken.None);

    private sealed class RecordingObserver : ITestRunObserver
    {
        private readonly Lock gate = new();
        private readonly List<string> events = [];
        private readonly List<TestResult> ended = [];

        public IReadOnlyList<string> Events
        {
            get
            {
                lock (gate)
                    return [.. events];
            }
        }

        public IReadOnlyList<TestResult> Ended
        {
            get
            {
                lock (gate)
                    return [.. ended];
            }
        }

        public void OnStarted(TestCase testCase)
        {
            lock (gate)
                events.Add($"start {testCase.Id}");
        }

        public void OnEnded(TestResult result)
        {
            lock (gate)
            {
                events.Add($"end {result.Case.Id} {result.Outcome}");
                ended.Add(result);
            }
        }
    }

    private sealed class ThrowingObserver : ITestRunObserver
    {
        public void OnStarted(TestCase testCase) { }

        public void OnEnded(TestResult result) => throw new InvalidOperationException("boom");
    }
}
