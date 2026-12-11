using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Darkraise.Git.Execution;

namespace Darkraise.Tests.Git;

public sealed class GitRunnerLimitsTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    // sh holds stdout and stderr open until it is killed. A stopped run waits only a short grace for standard error, so
    // Completion returns even when sh survived: ErrorDrainAbandonedForTest proves the kill reached it. One-second
    // sleeps, because on Windows MSYS2 orphans a longer sleep when the tree is killed and it would hold the pipes open
    // for its full length (GitRunnerTests).
    private static GitInvocation SlowAlias(string directory) =>
        new(directory, ["-c", "alias.slow=!echo ready; while :; do sleep 1; done", "slow"]);

    // RunAsync hands back no process to inspect, so sh appends a line to a file every 0.2 s instead: a file that stops
    // growing proves the kill reached sh.
    private const string HeartbeatFile = "heartbeat";

    private static GitInvocation HeartbeatAlias(string repository) =>
        new(repository, ["-c", $"alias.beat=!while :; do echo beat >> {HeartbeatFile}; sleep 0.2; done", "beat"]);

    private static string BlobSha(byte[] content)
    {
        var header = Encoding.ASCII.GetBytes($"blob {content.Length}\0");
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);
        hash.AppendData(header);
        hash.AppendData(content);
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    [Fact]
    public async Task A_timeout_kills_the_whole_tree_and_surfaces_as_a_TimeoutException()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var heartbeat = Path.Combine(repository, HeartbeatFile);

        await Assert.ThrowsAsync<TimeoutException>(() =>
            _environment
                .Runner.RunAsync(HeartbeatAlias(repository) with { Timeout = TimeSpan.FromSeconds(2) })
                .WaitAsync(TimeSpan.FromSeconds(20))
        );

        Assert.True(File.Exists(heartbeat), "sh never started");
        var length = new FileInfo(heartbeat).Length;
        await Task.Delay(TimeSpan.FromSeconds(1.5));
        Assert.Equal(length, new FileInfo(heartbeat).Length);
    }

    [Fact]
    public async Task A_started_process_that_times_out_fails_its_completion_with_a_TimeoutException()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await using var process = _environment.Runner.Start(SlowAlias(repository) with { Timeout = TimeSpan.FromSeconds(1) });
        using var reader = new StreamReader(process.StandardOutput, Encoding.UTF8);

        Assert.Equal("ready", await reader.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(10)));
        await Assert.ThrowsAsync<TimeoutException>(() => process.Completion.WaitAsync(TimeSpan.FromSeconds(20)));

        Assert.False(process.ErrorDrainAbandonedForTest);
    }

    [Fact]
    public async Task A_command_that_finishes_in_time_is_unaffected_by_its_timeout()
    {
        var result = await _environment.Runner.RunAsync(
            new GitInvocation(_environment.Root, ["version"]) { Timeout = TimeSpan.FromSeconds(30) }
        );

        Assert.True(result.Success, result.StandardError);
        Assert.StartsWith("git version", result.OutputText);
    }

    [Fact]
    public async Task The_observer_sees_a_timed_out_run_as_cancelled_without_an_exit_code()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var observer = new RecordingObserver();
        var runner = new GitRunner(
            _environment.Runner.Git,
            new GitRunnerOptions { Isolation = _environment.Runner.Options.Isolation, Observer = observer }
        );

        await Assert.ThrowsAsync<TimeoutException>(() =>
            runner.RunAsync(SlowAlias(repository) with { Timeout = TimeSpan.FromSeconds(1) }).WaitAsync(TimeSpan.FromSeconds(20))
        );

        var completed = Assert.Single(observer.Completed);
        Assert.True(completed.Cancelled);
        Assert.Null(completed.ExitCode);
    }

    // 50 days is past the 49.7-day limit of a timer CancellationTokenSource.
    [Theory]
    [InlineData(0d)]
    [InlineData(-1d)]
    [InlineData(50d)]
    public async Task A_timeout_that_is_not_positive_or_too_long_is_rejected_before_git_starts(double days)
    {
        var observer = new RecordingObserver();
        var runner = new GitRunner(_environment.Runner.Git, new GitRunnerOptions { Observer = observer });

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            runner.RunAsync(new GitInvocation(_environment.Root, ["version"]) { Timeout = TimeSpan.FromDays(days) })
        );

        Assert.Empty(observer.Started);
    }

    [Fact]
    public async Task A_standard_input_stream_is_copied_to_git()
    {
        using var input = new MemoryStream("hello\n"u8.ToArray());

        var result = await _environment.Runner.RunAsync(
            new GitInvocation(_environment.Root, ["hash-object", "--stdin"]) { StandardInputStream = input }
        );

        Assert.True(result.Success, result.StandardError);
        Assert.Equal("ce013625030ba8dba906f756967f9e9ca394464a", result.OutputText.Trim());
    }

    [Fact]
    public async Task An_input_stream_larger_than_the_pipe_is_streamed_whole()
    {
        var content = new byte[3 * 1024 * 1024];
        new Random(7).NextBytes(content);
        using var input = new MemoryStream(content);

        var result = await _environment.Runner.RunAsync(
            new GitInvocation(_environment.Root, ["hash-object", "--stdin"]) { StandardInputStream = input }
        );

        Assert.True(result.Success, result.StandardError);
        Assert.Equal(BlobSha(content), result.OutputText.Trim());
    }

    [Fact]
    public async Task Setting_both_kinds_of_standard_input_throws_before_git_starts()
    {
        var observer = new RecordingObserver();
        var runner = new GitRunner(_environment.Runner.Git, new GitRunnerOptions { Observer = observer });
        using var input = new MemoryStream("a"u8.ToArray());
        var invocation = new GitInvocation(_environment.Root, ["hash-object", "--stdin"])
        {
            StandardInput = "b"u8.ToArray(),
            StandardInputStream = input,
        };

        await Assert.ThrowsAsync<ArgumentException>(() => runner.RunAsync(invocation));

        Assert.Empty(observer.Started);
    }

    [Fact]
    public async Task A_failing_input_stream_fails_the_run_instead_of_handing_git_a_truncated_input()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var observer = new RecordingObserver();
        var runner = new GitRunner(
            _environment.Runner.Git,
            new GitRunnerOptions { Isolation = _environment.Runner.Options.Isolation, Observer = observer }
        );
        using var input = new FailingStream();
        await using var process = runner.Start(
            new GitInvocation(repository, ["hash-object", "-w", "--stdin"]) { IsRead = false, StandardInputStream = input }
        );

        var error = await Assert.ThrowsAsync<IOException>(() => process.Completion.WaitAsync(TimeSpan.FromSeconds(20)));

        Assert.Equal("source failed", error.Message);
        // Deterministic: stdin must not close until git is gone, whatever the kill's timing.
        Assert.False(process.FailedInputClosedWhileRunningForTest);
        var completed = Assert.Single(observer.Completed);
        Assert.True(completed.Cancelled);
        Assert.Null(completed.ExitCode);
        var truncated = await _environment.Runner.RunAsync(
            new GitInvocation(repository, ["cat-file", "-e", BlobSha("abc\n"u8.ToArray())])
        );
        Assert.False(truncated.Success, "git stored the truncated input as a complete object");
    }

    [Fact]
    public async Task A_timeout_also_stops_an_input_stream_that_never_ends()
    {
        using var input = new EndlessStream();
        var stopwatch = Stopwatch.StartNew();

        await Assert.ThrowsAsync<TimeoutException>(() =>
            _environment
                .Runner.RunAsync(
                    new GitInvocation(_environment.Root, ["hash-object", "--stdin"])
                    {
                        StandardInputStream = input,
                        Timeout = TimeSpan.FromSeconds(1),
                    }
                )
                .WaitAsync(TimeSpan.FromSeconds(20))
        );

        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(15), $"took {stopwatch.Elapsed}");
    }

    [Fact]
    public async Task A_run_that_ends_without_reading_its_input_is_not_held_by_a_stream_that_ignores_cancellation()
    {
        using var input = new StuckStream();
        var stopwatch = Stopwatch.StartNew();

        var result = await _environment
            .Runner.RunAsync(new GitInvocation(_environment.Root, ["version"]) { StandardInputStream = input })
            .WaitAsync(TimeSpan.FromSeconds(20));

        Assert.True(result.Success, result.StandardError);
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(10), $"took {stopwatch.Elapsed}");
    }

    [Fact]
    public async Task A_timeout_is_not_held_by_a_stream_that_ignores_cancellation()
    {
        using var input = new StuckStream();
        var stopwatch = Stopwatch.StartNew();

        await Assert.ThrowsAsync<TimeoutException>(() =>
            _environment
                .Runner.RunAsync(
                    new GitInvocation(_environment.Root, ["hash-object", "--stdin"])
                    {
                        StandardInputStream = input,
                        Timeout = TimeSpan.FromSeconds(1),
                    }
                )
                .WaitAsync(TimeSpan.FromSeconds(20))
        );

        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(15), $"took {stopwatch.Elapsed}");
    }

    // Random content, so neither git nor the pipe can shrink it; far more than a pipe holds, so git is still writing
    // when a consumer stops reading.
    private async Task<(string Repository, string Sha, byte[] Content)> StoreBlobAsync(int size, int seed)
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var content = new byte[size];
        new Random(seed).NextBytes(content);
        var stored = await _environment.Runner.RunAsync(
            new GitInvocation(repository, ["hash-object", "-w", "--stdin"]) { IsRead = false, StandardInput = content }
        );
        Assert.True(stored.Success, stored.StandardError);
        return (repository, stored.OutputText.Trim(), content);
    }

    [Fact]
    public async Task A_streaming_run_hands_over_all_output_as_it_arrives()
    {
        var (repository, sha, content) = await StoreBlobAsync(3 * 1024 * 1024, 11);
        using var received = new MemoryStream();
        var pieces = 0;

        var result = await _environment
            .Runner.RunStreamingAsync(
                new GitInvocation(repository, ["cat-file", "blob", sha]),
                chunk =>
                {
                    pieces++;
                    Assert.InRange(chunk.Length, 1, GitRunner.StreamChunkBytes);
                    received.Write(chunk.Span);
                    return true;
                }
            )
            .WaitAsync(TimeSpan.FromSeconds(30));

        Assert.True(result.Success, result.StandardError);
        Assert.False(result.IsTruncated);
        Assert.Empty(result.StandardOutput);
        Assert.Equal(content.Length, result.StandardOutputBytesRead);
        Assert.Equal(content, received.ToArray());
        Assert.True(pieces > 1, $"{pieces} pieces");
    }

    [Fact]
    public async Task A_consumer_that_stops_a_streaming_run_gets_a_truncated_result_and_git_is_killed()
    {
        var (repository, sha, _) = await StoreBlobAsync(8 * 1024 * 1024, 13);
        var observer = new RecordingObserver();
        var runner = new GitRunner(
            _environment.Runner.Git,
            new GitRunnerOptions { Isolation = _environment.Runner.Options.Isolation, Observer = observer }
        );
        var pieces = 0;

        var result = await runner
            .RunStreamingAsync(new GitInvocation(repository, ["cat-file", "blob", sha]), _ => ++pieces < 2)
            .WaitAsync(TimeSpan.FromSeconds(20));

        Assert.Equal(2, pieces);
        Assert.True(result.IsTruncated);
        Assert.True(result.Success);
        Assert.InRange(result.StandardOutputBytesRead, 2L, 2L * GitRunner.StreamChunkBytes);
        var completed = Assert.Single(observer.Completed, run => run.OperationId == result.OperationId);
        Assert.True(completed.Cancelled);
        Assert.Null(completed.ExitCode);
    }

    [Fact]
    public async Task A_consumer_that_throws_fails_the_streaming_run_and_stops_git()
    {
        var (repository, sha, _) = await StoreBlobAsync(8 * 1024 * 1024, 17);
        var stopwatch = Stopwatch.StartNew();

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _environment
                .Runner.RunStreamingAsync(
                    new GitInvocation(repository, ["cat-file", "blob", sha]),
                    _ => throw new InvalidOperationException("consumer failed")
                )
                .WaitAsync(TimeSpan.FromSeconds(20))
        );

        Assert.Equal("consumer failed", error.Message);
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(15), $"took {stopwatch.Elapsed}");
    }

    [Fact]
    public async Task The_observer_sees_a_streaming_run_whose_consumer_throws_as_cancelled()
    {
        var (repository, sha, _) = await StoreBlobAsync(8 * 1024 * 1024, 19);
        var observer = new RecordingObserver();
        var runner = new GitRunner(
            _environment.Runner.Git,
            new GitRunnerOptions { Isolation = _environment.Runner.Options.Isolation, Observer = observer }
        );

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            runner
                .RunStreamingAsync(
                    new GitInvocation(repository, ["cat-file", "blob", sha]),
                    _ => throw new InvalidOperationException("consumer failed")
                )
                .WaitAsync(TimeSpan.FromSeconds(20))
        );

        var completed = Assert.Single(observer.Completed);
        Assert.True(completed.Cancelled);
        Assert.Null(completed.ExitCode);
    }

    [Fact]
    public async Task The_observer_sees_a_streaming_run_cancelled_between_pieces_as_cancelled()
    {
        var (repository, sha, _) = await StoreBlobAsync(8 * 1024 * 1024, 23);
        var observer = new RecordingObserver();
        var runner = new GitRunner(
            _environment.Runner.Git,
            new GitRunnerOptions { Isolation = _environment.Runner.Options.Isolation, Observer = observer }
        );
        using var cancellation = new CancellationTokenSource();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            runner
                .RunStreamingAsync(
                    new GitInvocation(repository, ["cat-file", "blob", sha]),
                    _ =>
                    {
                        cancellation.Cancel();
                        return true;
                    },
                    cancellation.Token
                )
                .WaitAsync(TimeSpan.FromSeconds(20))
        );

        var completed = Assert.Single(observer.Completed);
        Assert.True(completed.Cancelled);
        Assert.Null(completed.ExitCode);
    }

    public void Dispose() => _environment.Dispose();

    private sealed class RecordingObserver : IGitRunObserver
    {
        public List<GitRunStarted> Started { get; } = [];

        public List<GitRunCompleted> Completed { get; } = [];

        public void OnStarted(GitRunStarted run)
        {
            lock (Started)
                Started.Add(run);
        }

        public void OnCompleted(GitRunCompleted run)
        {
            lock (Completed)
                Completed.Add(run);
        }
    }

    private abstract class ReadOnlyTestStream : Stream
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

        public override void Flush() { }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    // Hands over four bytes, then fails: git would hash the four bytes as the whole input if the runner closed stdin.
    private sealed class FailingStream : ReadOnlyTestStream
    {
        private bool _sent;

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_sent)
                throw new IOException("source failed");
            _sent = true;
            "abc\n"u8.CopyTo(buffer.Span);
            return ValueTask.FromResult(4);
        }
    }

    // Blocks its read without looking at the token, as a synchronous FileStream or an anonymous pipe does; disposing
    // it releases the read so the abandoned copy can end.
    private sealed class StuckStream : ReadOnlyTestStream
    {
        private readonly TaskCompletionSource<int> _release = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            new(_release.Task);

        protected override void Dispose(bool disposing)
        {
            _release.TrySetResult(0);
            base.Dispose(disposing);
        }
    }

    private sealed class EndlessStream : ReadOnlyTestStream
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return 0;
        }
    }
}
