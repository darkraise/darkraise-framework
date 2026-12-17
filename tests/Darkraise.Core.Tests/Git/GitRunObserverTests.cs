using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using Darkraise.Git.Execution;
using Darkraise.Tests.Git.CrossCheck;

namespace Darkraise.Tests.Git;

public sealed class GitRunObserverTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    private sealed class RecordingObserver(bool throws = false) : IGitRunObserver
    {
        public ConcurrentQueue<GitRunStarted> Started { get; } = new();

        public ConcurrentQueue<GitRunCompleted> Completed { get; } = new();

        public void OnStarted(GitRunStarted run)
        {
            Started.Enqueue(run);
            if (throws)
                throw new InvalidOperationException("observer failed");
        }

        public void OnCompleted(GitRunCompleted run)
        {
            Completed.Enqueue(run);
            if (throws)
                throw new InvalidOperationException("observer failed");
        }
    }

    private GitRunner Runner(IGitRunObserver observer) =>
        new(
            _environment.Runner.Git,
            new GitRunnerOptions { Isolation = _environment.Runner.Options.Isolation, Observer = observer }
        );

    private async Task<string> RepositoryAsync()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "a\n", "first");
        return repository;
    }

    // sh holds stdout and stderr open until it is killed; "ready" proves the tree is running. One-second sleeps, because
    // on Windows MSYS2 orphans a longer sleep when the tree is killed and it would hold the pipes open for its full length.
    private static GitInvocation SlowAlias(string repository) =>
        new(repository, ["-c", "alias.slow=!echo ready; while :; do sleep 1; done", "slow"]);

    [Fact]
    public async Task A_run_is_reported_when_it_starts_and_when_it_completes()
    {
        var observer = new RecordingObserver();

        var result = await Runner(observer).RunAsync(new GitInvocation(_environment.Root, ["version"]) { OperationId = "op-1" });

        var started = Assert.Single(observer.Started);
        var completed = Assert.Single(observer.Completed);
        Assert.Equal(("op-1", _environment.Root), (started.OperationId, started.WorkingDirectory));
        Assert.Equal(result.Arguments, started.Arguments);
        Assert.Equal("--no-pager", started.Arguments[0]);
        Assert.Equal("version", started.Arguments[^1]);
        Assert.True(DateTimeOffset.Now - started.StartedAt < TimeSpan.FromMinutes(1));
        Assert.Equal(("op-1", 0, false), (completed.OperationId, completed.ExitCode, completed.Cancelled));
        Assert.StartsWith("git version", completed.StandardOutputPreview);
        Assert.Equal(result.Duration, completed.Duration);
    }

    [Fact]
    public async Task The_output_preview_is_capped_and_the_result_keeps_everything()
    {
        var repository = await RepositoryAsync();
        var content = Encoding.ASCII.GetBytes(new string('x', 10_000));
        var write = await _environment.Runner.RunAsync(
            new GitInvocation(repository, ["hash-object", "-w", "--stdin"]) { IsRead = false, StandardInput = content }
        );
        var observer = new RecordingObserver();

        var read = await Runner(observer).RunAsync(new GitInvocation(repository, ["cat-file", "blob", write.OutputText.Trim()]));

        Assert.Equal(10_000, read.StandardOutput.Length);
        Assert.Equal(new string('x', GitRunner.OutputPreviewBytes), Assert.Single(observer.Completed).StandardOutputPreview);
    }

    [Fact]
    public async Task The_preview_does_not_end_inside_a_multi_byte_character()
    {
        var observer = new RecordingObserver();
        var repository = await _environment.InitRepositoryAsync("repo");
        var content = new string('x', GitRunner.OutputPreviewBytes - 1) + "é tail";
        var file = Path.Combine(repository, "f.txt");
        await File.WriteAllTextAsync(file, content, new UTF8Encoding(false));
        var write = await Runner(observer)
            .RunAsync(new GitInvocation(repository, ["hash-object", "-w", "f.txt"]) { IsRead = false });
        observer.Completed.Clear();

        await Runner(observer).RunAsync(new GitInvocation(repository, ["cat-file", "blob", write.OutputText.Trim()]));

        var preview = Assert.Single(observer.Completed).StandardOutputPreview;
        Assert.NotNull(preview);
        Assert.DoesNotContain('\uFFFD', preview);
        Assert.Equal(new string('x', GitRunner.OutputPreviewBytes - 1), preview);
    }

    [Fact]
    public async Task A_failing_run_reports_its_exit_code_and_full_error()
    {
        var repository = await RepositoryAsync();
        var observer = new RecordingObserver();

        var result = await Runner(observer).RunAsync(new GitInvocation(repository, ["rev-parse", "--verify", "no-such-ref"]));

        var completed = Assert.Single(observer.Completed);
        Assert.Equal((128, false), (completed.ExitCode, completed.Cancelled));
        Assert.Equal(result.StandardError, completed.StandardError);
        Assert.Contains("fatal: Needed a single revision", completed.StandardError);
        Assert.Equal("", completed.StandardOutputPreview);
    }

    [Fact]
    public async Task A_streamed_run_reports_no_preview()
    {
        var observer = new RecordingObserver();

        await using (var process = Runner(observer).Start(new GitInvocation(_environment.Root, ["version"])))
        {
            using var reader = new StreamReader(process.StandardOutput, Encoding.UTF8);
            await reader.ReadToEndAsync();
            await process.Completion;
        }

        var completed = Assert.Single(observer.Completed);
        Assert.Equal(0, completed.ExitCode);
        Assert.Null(completed.StandardOutputPreview);
        Assert.Equal(Assert.Single(observer.Started).OperationId, completed.OperationId);
    }

    [Fact]
    public async Task A_cancelled_run_is_reported_as_cancelled_without_an_exit_code()
    {
        var repository = await RepositoryAsync();
        var observer = new RecordingObserver();
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(1));
        var stopwatch = Stopwatch.StartNew();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Runner(observer).RunAsync(SlowAlias(repository), cancellation.Token).WaitAsync(TimeSpan.FromSeconds(10))
        );

        var completed = Assert.Single(observer.Completed);
        Assert.True(completed.Cancelled);
        Assert.Null(completed.ExitCode);
        Assert.Null(completed.StandardOutputPreview);
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(10), $"took {stopwatch.Elapsed}");
    }

    [Fact]
    public async Task A_stream_its_owner_stops_early_is_reported_as_cancelled()
    {
        var repository = await RepositoryAsync();
        var observer = new RecordingObserver();
        var process = Runner(observer).Start(SlowAlias(repository));
        try
        {
            var reader = new StreamReader(process.StandardOutput, Encoding.UTF8);
            Assert.Equal("ready", await reader.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(10)));

            await process.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10));

            var completed = Assert.Single(observer.Completed);
            Assert.True(completed.Cancelled);
            Assert.Null(completed.ExitCode);
        }
        finally
        {
            await process.DisposeAsync();
        }
    }

    [Fact]
    public async Task A_throwing_observer_does_not_affect_the_run()
    {
        var observer = new RecordingObserver(throws: true);

        var result = await Runner(observer).RunAsync(new GitInvocation(_environment.Root, ["version"]));

        Assert.True(result.Success, result.StandardError);
        Assert.Single(observer.Started);
        Assert.Single(observer.Completed);
    }

    [Fact]
    public async Task A_run_that_cannot_start_still_reports_its_completion()
    {
        var observer = new RecordingObserver();
        var missing = Path.Combine(_environment.Root, "missing");

        await Assert.ThrowsAnyAsync<Exception>(() => Runner(observer).RunAsync(new GitInvocation(missing, ["version"])));

        var started = Assert.Single(observer.Started);
        var completed = Assert.Single(observer.Completed);
        Assert.Equal(started.OperationId, completed.OperationId);
        Assert.Equal((null, false), (completed.ExitCode, completed.Cancelled));
        Assert.NotEmpty(completed.StandardError);
    }

    [Fact]
    public async Task A_streamed_run_preview_does_not_end_inside_a_multi_byte_character()
    {
        var observer = new RecordingObserver();
        var repository = await _environment.InitRepositoryAsync("repo");
        var content = new string('x', GitRunner.OutputPreviewBytes - 1) + "é tail";
        await File.WriteAllTextAsync(Path.Combine(repository, "f.txt"), content, new UTF8Encoding(false));
        var write = await Runner(observer)
            .RunAsync(new GitInvocation(repository, ["hash-object", "-w", "f.txt"]) { IsRead = false });
        observer.Completed.Clear();

        var result = await Runner(observer)
            .RunStreamingAsync(new GitInvocation(repository, ["cat-file", "blob", write.OutputText.Trim()]), _ => true);

        Assert.True(result.Success);
        Assert.Equal(new string('x', GitRunner.OutputPreviewBytes - 1), Assert.Single(observer.Completed).StandardOutputPreview);
    }

    [Fact]
    public async Task A_streaming_stop_reports_budget()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await SyntheticHistory.ImportAsync(_environment, repository, SyntheticHistory.MainLineScript(2000));
        var observer = new RecordingObserver();

        var result = await Runner(observer).RunStreamingAsync(new GitInvocation(repository, ["log", "--all"]), _ => false);

        Assert.True(result.IsTruncated);
        var completed = Assert.Single(observer.Completed);
        Assert.Equal((GitRunStopReason.Budget, true), (completed.StopReason, completed.Cancelled));
    }

    [Theory]
    [InlineData("completes", GitRunStopReason.None, false)]
    [InlineData("is cancelled", GitRunStopReason.Cancelled, true)]
    [InlineData("exits 128", GitRunStopReason.None, false)]
    public async Task Stop_reasons_by_outcome(string outcome, GitRunStopReason reason, bool cancelled)
    {
        var repository = await RepositoryAsync();
        var observer = new RecordingObserver();

        if (outcome == "is cancelled")
        {
            using var cancellation = new CancellationTokenSource();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                Runner(observer)
                    .RunStreamingAsync(
                        SlowAlias(repository),
                        _ =>
                        {
                            cancellation.Cancel();
                            return true;
                        },
                        cancellation.Token
                    )
                    .WaitAsync(TimeSpan.FromSeconds(10))
            );
        }
        else
        {
            string[] arguments = outcome == "completes" ? ["version"] : ["rev-parse", "--verify", "no-such-ref"];
            var result = await Runner(observer).RunAsync(new GitInvocation(repository, arguments));
            Assert.Equal(outcome == "completes" ? 0 : 128, result.ExitCode);
        }

        var completed = Assert.Single(observer.Completed);
        Assert.Equal((reason, cancelled), (completed.StopReason, completed.Cancelled));
    }

    // Throws for its own message only: a listener is process-wide, and a throw hides the event from the listeners after it.
    private sealed class ThrowingListener(string trigger) : TraceListener
    {
        public override void TraceEvent(TraceEventCache? cache, string source, TraceEventType type, int id, string? message)
        {
            if (message == trigger)
                throw new InvalidOperationException("listener failed");
        }

        public override void Write(string? message) { }

        public override void WriteLine(string? message) { }
    }

    private sealed class RecordingListener : TraceListener
    {
        public ConcurrentQueue<(TraceEventType Type, string? Message)> Events { get; } = new();

        public override void TraceEvent(TraceEventCache? cache, string source, TraceEventType type, int id, string? message) =>
            Events.Enqueue((type, message));

        public override void Write(string? message) { }

        public override void WriteLine(string? message) { }
    }

    [Fact]
    public void Information_swallows_a_throwing_listener()
    {
        const string Message = "information from GitRunObserverTests";
        using var recorder = new RecordingListener();
        using var thrower = new ThrowingListener(Message);
        Trace.Listeners.Add(recorder);
        Trace.Listeners.Add(thrower);
        try
        {
            GitTrace.Information(Message);
        }
        finally
        {
            Trace.Listeners.Remove(thrower);
            Trace.Listeners.Remove(recorder);
        }

        Assert.Contains((TraceEventType.Information, (string?)Message), recorder.Events);
    }

    public void Dispose() => _environment.Dispose();
}
