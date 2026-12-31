using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using Darkraise.Git.Execution;

namespace Darkraise.Tests.Git;

public sealed class GitRunnerTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "darkraise-git-tests", Guid.NewGuid().ToString("N"));
    private readonly GitRunner _runner;

    public GitRunnerTests()
    {
        var home = Path.Combine(_root, "home");
        Directory.CreateDirectory(home);
        File.WriteAllText(Path.Combine(home, ".gitconfig"), string.Empty);
        var git =
            GitExecutable.ResolveAsync().GetAwaiter().GetResult()
            ?? throw new InvalidOperationException("git 2.43.1+ is required to run these tests.");
        _runner = new GitRunner(git, new GitRunnerOptions { Isolation = new GitIsolation(home) });
    }

    private async Task<string> NewRepositoryAsync()
    {
        var path = Path.Combine(_root, "repo");
        Directory.CreateDirectory(path);
        var init = await _runner.RunAsync(new GitInvocation(path, ["init", "-q"]) { IsRead = false });
        Assert.True(init.Success, init.StandardError);
        return path;
    }

    [Fact]
    public async Task RunAsync_captures_standard_output_and_the_full_argument_list()
    {
        var result = await _runner.RunAsync(new GitInvocation(_root, ["version"]));

        Assert.True(result.Success, result.StandardError);
        Assert.StartsWith("git version", result.OutputText);
        Assert.Equal("--no-pager", result.Arguments[0]);
        Assert.Equal("version", result.Arguments[^1]);
    }

    [Fact]
    public async Task RunAsync_feeds_standard_input()
    {
        var invocation = new GitInvocation(_root, ["hash-object", "--stdin"]) { StandardInput = "hello\n"u8.ToArray() };

        var result = await _runner.RunAsync(invocation);

        Assert.True(result.Success, result.StandardError);
        Assert.Equal("ce013625030ba8dba906f756967f9e9ca394464a", result.OutputText.Trim());
    }

    [Fact]
    public async Task RunAsync_returns_output_bytes_unchanged()
    {
        var repository = await NewRepositoryAsync();
        byte[] content = [0x00, 0xFF, 0x0D, 0x0A, 0x41, 0x0A];

        var write = await _runner.RunAsync(
            new GitInvocation(repository, ["hash-object", "-w", "--stdin"]) { IsRead = false, StandardInput = content }
        );
        Assert.True(write.Success, write.StandardError);
        var read = await _runner.RunAsync(new GitInvocation(repository, ["cat-file", "blob", write.OutputText.Trim()]));

        Assert.True(read.Success, read.StandardError);
        Assert.Equal(content, read.StandardOutput);
    }

    [Fact]
    public async Task Errors_are_reported_in_english()
    {
        var plain = Path.Combine(_root, "plain");
        Directory.CreateDirectory(plain);

        var result = await _runner.RunAsync(new GitInvocation(plain, ["rev-parse", "--git-dir"]));

        Assert.False(result.Success);
        Assert.Contains("not a git repository", result.StandardError);
    }

    [Fact]
    public async Task The_editor_is_disabled()
    {
        var repository = await NewRepositoryAsync();

        var result = await _runner.RunAsync(new GitInvocation(repository, ["var", "GIT_EDITOR"]));

        Assert.Equal("true", result.OutputText.Trim());
    }

    // git's sh prints "ready", then loops on one-second sleeps with stdout and stderr open until it is killed. A stopped
    // run waits only a short grace for standard error, so Completion returns whether or not sh died: a drain that was
    // not abandoned (ErrorDrainAbandonedForTest) is what proves the kill by parent id reached sh. A sleep in flight
    // outlives the kill by at most a second, inside the grace: on Windows MSYS2 orphans each exec'd program, which only
    // the Job Object reaches (WindowsJobRunnerTests proves that with a 30-second orphan).
    private static GitInvocation SlowAlias(string repository) =>
        new(repository, ["-c", "alias.slow=!echo ready; while :; do sleep 1; done", "slow"]);

    private static async Task WaitForReadyAsync(GitProcess process)
    {
        var reader = new StreamReader(process.StandardOutput, Encoding.UTF8);
        Assert.Equal("ready", await reader.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(10)));
    }

    [Fact]
    public async Task Cancellation_kills_the_whole_process_tree()
    {
        var repository = await NewRepositoryAsync();
        using var cancellation = new CancellationTokenSource();
        await using var process = _runner.Start(SlowAlias(repository), cancellation.Token);
        await WaitForReadyAsync(process);

        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => process.Completion.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.False(process.ErrorDrainAbandonedForTest);
    }

    // The inner sh starts a sleep and exits, so the sleep has no parent id that leads to git and no kill by parent id
    // reaches it, while it holds git's stdout and stderr open. It prints its id so the test can end it.
    private const string EscapingSleep = "sh -c 'sleep 60 >&2 & echo $!'";
    private const string EscapedProcessOnWindows = "the shell prints an MSYS2 process id, which cannot end the escaped sleep";

    private static async Task<int> ReadEscapedIdAsync(StreamReader reader) =>
        int.Parse((await reader.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(10)))!, CultureInfo.InvariantCulture);

    private static void EndEscaped(int id)
    {
        if (id == 0)
            return;
        try
        {
            using var escaped = Process.GetProcessById(id);
            escaped.Kill();
        }
        catch (ArgumentException)
        {
            // Already gone.
        }
    }

    [Fact]
    public async Task Cancellation_completes_while_a_process_that_escaped_the_kill_holds_standard_error()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), EscapedProcessOnWindows);
        var repository = await NewRepositoryAsync();
        using var cancellation = new CancellationTokenSource();
        var invocation = new GitInvocation(
            repository,
            ["-c", $"alias.escape=!{EscapingSleep}; echo ready; while :; do sleep 1; done", "escape"]
        );
        var escaped = 0;
        var process = _runner.Start(invocation, cancellation.Token);
        try
        {
            var reader = new StreamReader(process.StandardOutput, Encoding.UTF8);
            escaped = await ReadEscapedIdAsync(reader);
            Assert.Equal("ready", await reader.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(10)));

            cancellation.Cancel();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => process.Completion.WaitAsync(TimeSpan.FromSeconds(10)));
            Assert.True(process.ErrorDrainAbandonedForTest);
        }
        finally
        {
            EndEscaped(escaped);
            await process.DisposeAsync();
        }
    }

    [Fact]
    public async Task Disposal_returns_while_a_process_git_left_behind_holds_standard_error()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), EscapedProcessOnWindows);
        var repository = await NewRepositoryAsync();
        var escaped = 0;
        var process = _runner.Start(new GitInvocation(repository, ["-c", $"alias.escape=!{EscapingSleep}", "escape"]));
        try
        {
            escaped = await ReadEscapedIdAsync(new StreamReader(process.StandardOutput, Encoding.UTF8));

            await process.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10));

            Assert.True(process.Completion.IsCompleted);
            Assert.True(process.ErrorDrainAbandonedForTest);
        }
        finally
        {
            EndEscaped(escaped);
            await process.DisposeAsync();
        }
    }

    [Fact]
    public async Task Disposing_a_started_process_stops_its_tree()
    {
        var repository = await NewRepositoryAsync();
        var process = _runner.Start(SlowAlias(repository));
        try
        {
            await WaitForReadyAsync(process);

            await process.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10));

            Assert.True(process.Completion.IsCompleted);
            Assert.False(process.ErrorDrainAbandonedForTest);
        }
        finally
        {
            // Second disposal is a no-op on success; on an assertion failure it still tears the tree down.
            await process.DisposeAsync();
        }
    }

    private sealed class ThrowingProgress : IProgress<GitProgress>
    {
        public void Report(GitProgress value) => throw new InvalidOperationException("observer failed");
    }

    [Fact]
    public async Task A_throwing_progress_observer_does_not_stall_git()
    {
        var repository = await NewRepositoryAsync();
        // ~100 KB of progress lines: far more than a pipe buffer, so git blocks if stderr stops draining.
        var invocation = new GitInvocation(
            repository,
            [
                "-c",
                "alias.noisy=!i=0; while [ $i -lt 3000 ]; do echo \"Receiving objects:  50% ($i/3000)\" >&2; i=$((i+1)); done",
                "noisy",
            ]
        )
        {
            Progress = new ThrowingProgress(),
        };

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _runner.RunAsync(invocation).WaitAsync(TimeSpan.FromSeconds(30))
        );

        Assert.Equal("observer failed", error.Message);
    }

    private sealed class RecordingContainment : IGitProcessContainment
    {
        public int Contained;
        public int Terminated;
        public int Disposed;
        public Action? OnContain;

        public IGitProcessScope Contain(Process process)
        {
            Interlocked.Increment(ref Contained);
            OnContain?.Invoke();
            return new Scope(this);
        }

        private sealed class Scope(RecordingContainment owner) : IGitProcessScope
        {
            public void Terminate() => Interlocked.Increment(ref owner.Terminated);

            public void Dispose() => Interlocked.Increment(ref owner.Disposed);
        }
    }

    [Fact]
    public async Task A_host_containment_holds_the_process_hears_cancellation_and_is_released()
    {
        var repository = await NewRepositoryAsync();
        var containment = new RecordingContainment();
        var runner = new GitRunner(
            _runner.Git,
            new GitRunnerOptions { Isolation = _runner.Options.Isolation, Containment = containment }
        );
        using var cancellation = new CancellationTokenSource();

        await using (var process = runner.Start(SlowAlias(repository), cancellation.Token))
        {
            await WaitForReadyAsync(process);
            cancellation.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => process.Completion.WaitAsync(TimeSpan.FromSeconds(10)));
        }

        Assert.Equal(1, containment.Contained);
        Assert.True(containment.Terminated >= 1);
        Assert.Equal(1, containment.Disposed);
    }

    private sealed class KillObservingContainment : IGitProcessContainment
    {
        public GitProcess? Process;
        public int TreeKillsAtFirstTerminate = -1;

        public IGitProcessScope Contain(Process process) => new Scope(this);

        private sealed class Scope(KillObservingContainment owner) : IGitProcessScope
        {
            public void Terminate() =>
                Interlocked.CompareExchange(ref owner.TreeKillsAtFirstTerminate, owner.Process?.TreeKillsForTest ?? -2, -1);

            public void Dispose() { }
        }
    }

    [Fact]
    public async Task A19_an_unlaunched_runs_tree_kill_runs_on_the_pool_before_the_scope_terminates()
    {
        var repository = await NewRepositoryAsync();
        var containment = new KillObservingContainment();
        var runner = new GitRunner(
            _runner.Git,
            new GitRunnerOptions { Isolation = _runner.Options.Isolation, Containment = containment }
        );
        using var cancellation = new CancellationTokenSource();
        await using var process = runner.Start(SlowAlias(repository), cancellation.Token);
        containment.Process = process;
        await WaitForReadyAsync(process);
        var cancellingThreadId = 0;
        var cancelling = new Thread(() =>
        {
            cancellingThreadId = Environment.CurrentManagedThreadId;
            cancellation.Cancel();
        });

        cancelling.Start();
        cancelling.Join();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => process.Completion.WaitAsync(TimeSpan.FromSeconds(10)));
        await process.DisposeAsync();
        Assert.True(process.TreeKillsForTest >= 1);
        Assert.NotEqual(cancellingThreadId, process.TreeKillThreadIdForTest);
        Assert.True(process.TreeKillOnThreadPoolForTest);
        Assert.True(
            containment.TreeKillsAtFirstTerminate >= 1,
            $"tree kills at the first Terminate: {containment.TreeKillsAtFirstTerminate}"
        );
    }

    private sealed class DisposeTrackingContainment : IGitProcessContainment
    {
        public int TerminatedBeforeDispose;
        public int TerminatedAfterDispose;
        private volatile bool _disposed;

        public IGitProcessScope Contain(Process process) => new Scope(this);

        private sealed class Scope(DisposeTrackingContainment owner) : IGitProcessScope
        {
            public void Terminate()
            {
                if (owner._disposed)
                    Interlocked.Increment(ref owner.TerminatedAfterDispose);
                else
                    Interlocked.Increment(ref owner.TerminatedBeforeDispose);
            }

            public void Dispose() => owner._disposed = true;
        }
    }

    // Ignores its token, as a synchronous source does. Fail completes the pending read inline, so the runner's handling
    // of the failure has run by the time Fail returns.
    private sealed class LateFailingInput : Stream
    {
        private readonly TaskCompletionSource<int> _read = new();

        public TaskCompletionSource ReadStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Fail() => _read.TrySetException(new IOException("the source failed late"));

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            ReadStarted.TrySetResult();
            return new ValueTask<int>(_read.Task);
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

    [Fact]
    public async Task A19_a_late_input_failure_after_disposal_never_reaches_the_scope()
    {
        var repository = await NewRepositoryAsync();
        var containment = new DisposeTrackingContainment();
        var runner = new GitRunner(
            _runner.Git,
            new GitRunnerOptions { Isolation = _runner.Options.Isolation, Containment = containment }
        );
        var input = new LateFailingInput();
        using var cancellation = new CancellationTokenSource();
        var process = runner.Start(
            new GitInvocation(repository, ["cat-file", "--batch"]) { StandardInputStream = input },
            cancellation.Token
        );
        try
        {
            await input.ReadStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
            cancellation.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => process.Completion.WaitAsync(TimeSpan.FromSeconds(10)));
            await process.DisposeAsync();

            input.Fail();

            Assert.Equal(0, containment.TerminatedAfterDispose);
            Assert.True(containment.TerminatedBeforeDispose >= 1);
        }
        finally
        {
            input.Fail();
            await process.DisposeAsync();
        }
    }

    private sealed class ThrowingContainment : IGitProcessContainment
    {
        public IGitProcessScope Contain(Process process) => throw new InvalidOperationException("containment failed");
    }

    [Fact]
    public async Task A_containment_that_throws_fails_the_start()
    {
        var repository = await NewRepositoryAsync();
        var runner = new GitRunner(
            _runner.Git,
            new GitRunnerOptions { Isolation = _runner.Options.Isolation, Containment = new ThrowingContainment() }
        );

        var error = Assert.Throws<InvalidOperationException>(() => runner.Start(SlowAlias(repository)));

        Assert.Equal("containment failed", error.Message);
    }

    [Fact]
    public void A_failed_start_returns_only_after_its_process_exits()
    {
        var runner = new GitRunner(
            _runner.Git,
            new GitRunnerOptions { Isolation = _runner.Options.Isolation, Containment = new ThrowingContainment() }
        );

        // Under parallel load a killed process takes tens of milliseconds to exit, holding its working directory.
        Parallel.For(
            0,
            96,
            new ParallelOptions { MaxDegreeOfParallelism = 16 },
            i =>
            {
                var path = Path.Combine(_root, "start" + i);
                Directory.CreateDirectory(path);
                Assert.Throws<InvalidOperationException>(() => runner.Start(SlowAlias(path)));
                Directory.Delete(path);
            }
        );
    }

    [Fact]
    public async Task Start_streams_standard_output()
    {
        await using var process = _runner.Start(new GitInvocation(_root, ["version"]));
        using var reader = new StreamReader(process.StandardOutput, Encoding.UTF8);

        var text = await reader.ReadToEndAsync();
        var result = await process.Completion;

        Assert.True(result.Success, result.StandardError);
        Assert.StartsWith("git version", text);
        Assert.Empty(result.StandardOutput);
    }

    private sealed class CompletionObserver : IGitRunObserver
    {
        public ConcurrentQueue<GitRunCompleted> Completed { get; } = new();

        public void OnStarted(GitRunStarted run) { }

        public void OnCompleted(GitRunCompleted run) => Completed.Enqueue(run);
    }

    [Fact]
    public async Task A_token_cancelled_while_the_process_is_contained_still_completes_and_reports_cancelled()
    {
        var repository = await NewRepositoryAsync();
        using var cancellation = new CancellationTokenSource();
        var containment = new RecordingContainment { OnContain = cancellation.Cancel };
        var observer = new CompletionObserver();
        var runner = new GitRunner(
            _runner.Git,
            new GitRunnerOptions
            {
                Isolation = _runner.Options.Isolation,
                Containment = containment,
                Observer = observer,
            }
        );

        await using (var process = runner.Start(SlowAlias(repository), cancellation.Token))
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => process.Completion.WaitAsync(TimeSpan.FromSeconds(10)));
        }

        var completed = Assert.Single(observer.Completed);
        Assert.True(completed.Cancelled);
        Assert.Null(completed.ExitCode);
        Assert.True(containment.Terminated >= 1);
        Assert.Equal(1, containment.Disposed);
    }

    [Fact]
    public async Task A_run_with_an_index_file_uses_that_index_and_one_without_uses_the_repository_index()
    {
        var repository = await NewRepositoryAsync();
        await File.WriteAllTextAsync(Path.Combine(repository, "a.txt"), "a\n");
        await File.WriteAllTextAsync(Path.Combine(repository, "b.txt"), "b\n");
        Assert.True((await _runner.RunAsync(new GitInvocation(repository, ["add", "a.txt"]) { IsRead = false })).Success);
        var copy = Path.Combine(_root, "index.copy");
        File.Copy(Path.Combine(repository, ".git", "index"), copy);

        var added = await _runner.RunAsync(new GitInvocation(repository, ["add", "b.txt"]) { IsRead = false, IndexFile = copy });
        var other = await _runner.RunAsync(new GitInvocation(repository, ["ls-files"]) { IndexFile = copy });
        var real = await _runner.RunAsync(new GitInvocation(repository, ["ls-files"]));

        Assert.True(added.Success, added.StandardError);
        Assert.Equal("a.txt\nb.txt\n", other.OutputText);
        Assert.Equal("a.txt\n", real.OutputText);
    }

    public void Dispose()
    {
        if (!Directory.Exists(_root))
            return;
        foreach (var file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
            File.SetAttributes(file, FileAttributes.Normal);
        Directory.Delete(_root, recursive: true);
    }
}
