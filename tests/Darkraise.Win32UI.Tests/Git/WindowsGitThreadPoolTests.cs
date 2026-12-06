using System.Diagnostics;
using Darkraise.Git.Execution;
using Darkraise.Win32UI.Git;

namespace Darkraise.Win32UI.Tests.Git;

[CollectionDefinition("GitThreadPool", DisableParallelization = true)]
public sealed class GitThreadPoolCollectionDefinition;

[Collection("GitThreadPool")]
[Trait("Category", "Timing")]
public sealed class WindowsGitThreadPoolTests : IDisposable
{
    private const int Gits = 64;

    private readonly string _root = Path.Combine(Path.GetTempPath(), "darkraise-git-tests", Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task A2_sixty_four_waiting_gits_leave_the_thread_pool_free()
    {
        var home = Path.Combine(_root, "home");
        Directory.CreateDirectory(home);
        File.WriteAllText(Path.Combine(home, ".gitconfig"), string.Empty);
        var git =
            await GitExecutable.ResolveAsync()
            ?? throw new InvalidOperationException("git 2.43.1+ is required to run these tests.");
        var runner = new GitRunner(
            git,
            new GitRunnerOptions { Isolation = new GitIsolation(home), Containment = new WindowsJobContainment() }
        );

        using var cancellation = new CancellationTokenSource();
        var processes = new List<GitProcess>();
        var reads = new List<Task<int>>();
        try
        {
            for (var index = 0; index < Gits; index++)
            {
                var process = runner.Start(
                    new GitInvocation(_root, ["hash-object", "--stdin"]) { StandardInputStream = new NeverEndingStream() },
                    cancellation.Token
                );
                processes.Add(process);
                reads.Add(process.StandardOutput.ReadAsync(new byte[1]).AsTask());
            }
            await Task.Delay(500);

            var delay = MeasureQueueDelay();

            ThreadPool.GetMinThreads(out var minimumWorkers, out _);
            Assert.True(
                delay <= TimeSpan.FromMilliseconds(100),
                $"a queued work item waited {delay.TotalMilliseconds:F0} ms; minimum worker threads {minimumWorkers}, pool threads {ThreadPool.ThreadCount}"
            );
        }
        finally
        {
            await StopAllAsync(cancellation, processes, reads);
        }
    }

    // Disposes every process even when one fails, then reports every failure at once.
    private static async Task StopAllAsync(
        CancellationTokenSource cancellation,
        List<GitProcess> processes,
        List<Task<int>> reads
    )
    {
        cancellation.Cancel();
        var failures = new List<Exception>();
        foreach (var process in processes)
        {
            try
            {
                await process.Completion.WaitAsync(TimeSpan.FromSeconds(30));
            }
            catch (OperationCanceledException) { }
            catch (Exception exception)
            {
                failures.Add(exception);
            }
            try
            {
                await process.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(30));
            }
            catch (Exception exception)
            {
                failures.Add(exception);
            }
        }
        foreach (var read in reads)
            _ = read.Exception;
        if (failures.Count > 0)
            throw new AggregateException(failures);
    }

    // Measured from a dedicated thread, so the measurement itself never waits for a pool thread to start.
    private static TimeSpan MeasureQueueDelay()
    {
        long queued = 0;
        long ran = 0;
        using var done = new ManualResetEventSlim();
        var thread = new Thread(() =>
        {
            queued = Stopwatch.GetTimestamp();
            ThreadPool.UnsafeQueueUserWorkItem(
                _ =>
                {
                    ran = Stopwatch.GetTimestamp();
                    done.Set();
                },
                null
            );
            done.Wait(TimeSpan.FromSeconds(10));
        })
        {
            IsBackground = true,
        };
        thread.Start();
        thread.Join();
        Assert.True(done.IsSet, "the queued work item did not run within 10 s");
        return Stopwatch.GetElapsedTime(queued, ran);
    }

    private sealed class NeverEndingStream : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            new(new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously).Task);

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override void Flush() { }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }
}
