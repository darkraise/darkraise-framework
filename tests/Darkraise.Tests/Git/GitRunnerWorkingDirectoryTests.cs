using System.Collections.Concurrent;
using System.Diagnostics;
using Darkraise.Git.Execution;

namespace Darkraise.Tests.Git;

[CollectionDefinition(nameof(GitRunnerWorkingDirectoryTests), DisableParallelization = true)]
public sealed class GitRunnerWorkingDirectoryCollectionDefinition { }

// These tests change the process's current directory, which every test running meanwhile would see, so they run alone.
[Collection(nameof(GitRunnerWorkingDirectoryTests))]
public sealed class GitRunnerWorkingDirectoryTests : IDisposable
{
    private static readonly TimeSpan PollLimit = TimeSpan.FromSeconds(10);

    private static readonly StringComparer PathComparer = OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase
        : StringComparer.Ordinal;

    private readonly GitTestEnvironment _environment = new();
    private readonly string _originalDirectory = Environment.CurrentDirectory;

    public void Dispose()
    {
        Environment.CurrentDirectory = _originalDirectory;
        _environment.Dispose();
    }

    [Fact]
    public async Task An_empty_working_directory_is_keyed_launched_and_reported_in_one_directory()
    {
        var first = await _environment.InitRepositoryAsync("first");
        var second = await _environment.InitRepositoryAsync("second");
        // Git resolves symbolic links in the path it prints, so its answer for the first repository is the oracle.
        var firstTopLevel = await _environment.GitAsync(first, "rev-parse", "--show-toplevel");
        var scheduler = new GitProcessScheduler(1, 1);
        var observer = new RecordingObserver();
        var runner = Runner(scheduler, observer);
        var holder = Hold(runner, first);
        Task<GitRunResult>? run = null;
        string expected;
        var id = NewId("empty");
        try
        {
            await WaitUntilAsync(
                () => scheduler.Snapshot().Holders.Any(entry => entry.OperationId == holder.OperationId),
                "the holder to hold the slot"
            );
            Environment.CurrentDirectory = first;
            expected = Environment.CurrentDirectory;
            run = runner.RunAsync(new GitInvocation("", ["rev-parse", "--show-toplevel"]) { OperationId = id });
            await WaitUntilAsync(
                () => scheduler.Snapshot().Waiters.Any(entry => entry.OperationId == id),
                "the run to wait for the slot"
            );
            Environment.CurrentDirectory = second;

            var waiter = Assert.Single(scheduler.Snapshot().Waiters, entry => entry.OperationId == id);
            Assert.Equal(Normalize(expected), Normalize(waiter.Repository), PathComparer);
        }
        finally
        {
            await ReleaseAsync(holder);
            // Releasing the holder admits the run, which must end before Dispose deletes its repositories.
            if (run is not null)
                await Task.WhenAny(run, Task.Delay(TimeSpan.FromSeconds(20)));
        }

        var result = await run.WaitAsync(TimeSpan.FromSeconds(20));

        Assert.True(result.Success, result.StandardError);
        Assert.Equal(Normalize(firstTopLevel), Normalize(result.OutputText.Trim()), PathComparer);
        Assert.Equal(Normalize(expected), Normalize(observer.Started[id].WorkingDirectory), PathComparer);
    }

    [Fact]
    public async Task A_relative_working_directory_is_reported_absolute()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        Directory.CreateDirectory(Path.Combine(repository, "sub"));
        var observer = new RecordingObserver();
        var runner = Runner(new GitProcessScheduler(1, 1), observer);
        Environment.CurrentDirectory = repository;
        var expected = Path.GetFullPath("sub");
        var id = NewId("relative");

        var result = await runner
            .RunAsync(new GitInvocation("sub", ["rev-parse", "--show-toplevel"]) { OperationId = id })
            .WaitAsync(TimeSpan.FromSeconds(20));

        Assert.True(result.Success, result.StandardError);
        Assert.Equal(expected, observer.Started[id].WorkingDirectory);
    }

    private GitRunner Runner(GitProcessScheduler scheduler, IGitRunObserver observer) =>
        new(
            _environment.Runner.Git,
            new GitRunnerOptions
            {
                Isolation = _environment.Runner.Options.Isolation,
                Observer = observer,
                Scheduler = scheduler,
            }
        );

    private static string Normalize(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    private static string NewId(string label) => $"{label}-{Guid.NewGuid():N}";

    private static Holder Hold(GitRunner runner, string workingDirectory)
    {
        var id = NewId("holder");
        var input = new GateStream();
        var run = runner.RunAsync(
            new GitInvocation(workingDirectory, ["-c", "alias.hold=!read x; true", "hold"])
            {
                OperationId = id,
                StandardInputStream = input,
            }
        );
        return new Holder(id, run, input);
    }

    private static async Task WaitUntilAsync(Func<bool> condition, string what)
    {
        var elapsed = Stopwatch.StartNew();
        while (!condition())
        {
            if (elapsed.Elapsed > PollLimit)
                Assert.Fail($"Timed out after {PollLimit.TotalSeconds} s waiting for {what}.");
            await Task.Delay(20);
        }
    }

    private static async Task ReleaseAsync(Holder holder)
    {
        holder.Release();
        try
        {
            await holder.Run.WaitAsync(TimeSpan.FromSeconds(20));
        }
        catch (Exception)
        {
            // Cleanup only: the test's own assertions report the outcome.
        }
    }

    private sealed class Holder(string operationId, Task<GitRunResult> run, GateStream input)
    {
        public string OperationId { get; } = operationId;

        public Task<GitRunResult> Run { get; } = run;

        public void Release() => input.Release();
    }

    private sealed class RecordingObserver : IGitRunObserver
    {
        public ConcurrentDictionary<string, GitRunStarted> Started { get; } = new();

        public void OnStarted(GitRunStarted run) => Started[run.OperationId] = run;

        public void OnCompleted(GitRunCompleted run) { }
    }

    // Reads wait until Release, then report end of input.
    private sealed class GateStream : Stream
    {
        private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Release() => _released.TrySetResult();

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await _released.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            return 0;
        }

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush() { }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
