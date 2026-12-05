using System.Collections.Concurrent;
using System.Diagnostics;
using Darkraise.Git.Execution;

namespace Darkraise.Tests.Git;

[CollectionDefinition(nameof(GitTraceTests), DisableParallelization = true)]
public sealed class GitTraceCollectionDefinition { }

// These tests install process-wide trace listeners, which every test running meanwhile would write to, so they run alone.
[Collection(nameof(GitTraceTests))]
public sealed class GitTraceTests : IDisposable
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);

    private readonly string _root = Path.Combine(Path.GetTempPath(), "darkraise-git-tests", Guid.NewGuid().ToString("N"));
    private readonly GitExecutable _git;
    private readonly GitIsolation _isolation;

    public GitTraceTests()
    {
        var home = Path.Combine(_root, "home");
        Directory.CreateDirectory(home);
        File.WriteAllText(Path.Combine(home, ".gitconfig"), string.Empty);
        _git =
            GitExecutable.ResolveAsync().GetAwaiter().GetResult()
            ?? throw new InvalidOperationException("git 2.43.1+ is required to run these tests.");
        _isolation = new GitIsolation(home);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    [Fact]
    public async Task A_throwing_trace_listener_does_not_skip_the_scope_terminate()
    {
        var gate = new GateStream();
        var containment = new TrackingContainment(onTerminate: gate.Release);
        var listener = new ThrowingListener();
        using var cancel = new CancellationTokenSource();
        var process = Runner(containment).Start(Hold(gate), cancel.Token);
        Trace.Listeners.Add(listener);
        try
        {
            process.FailTreeKillForTest();

            cancel.Cancel();

            await WaitUntilAsync(() => containment.Terminations > 0);
        }
        finally
        {
            try
            {
                // Disposal waits for git to exit and for the tree-kill task, so the gate opens first.
                gate.Release();
                await process.DisposeAsync().AsTask().WaitAsync(Limit);
            }
            finally
            {
                Trace.Listeners.Remove(listener);
            }
        }

        Assert.Equal(1, containment.Terminations);
    }

    [Fact]
    public async Task A_throwing_scope_terminate_is_traced_and_swallowed()
    {
        var gate = new GateStream();
        var containment = new TrackingContainment(onTerminate: () => throw new InvalidOperationException("scope failed"));
        var recorder = new TraceRecorder("containment scope");
        using var cancel = new CancellationTokenSource();
        var process = Runner(containment).Start(Hold(gate), cancel.Token);
        Trace.Listeners.Add(recorder);
        try
        {
            cancel.Cancel();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => process.Completion.WaitAsync(Limit));
        }
        finally
        {
            try
            {
                gate.Release();
                await process.DisposeAsync().AsTask().WaitAsync(Limit);
            }
            finally
            {
                Trace.Listeners.Remove(recorder);
            }
        }

        Assert.Equal(1, containment.Terminations);
        Assert.Contains(recorder.Lines, line => line.Contains("scope failed", StringComparison.Ordinal));
    }

    private GitRunner Runner(IGitProcessContainment containment) =>
        new(_git, new GitRunnerOptions { Isolation = _isolation, Containment = containment });

    private GitInvocation Hold(GateStream gate) =>
        new(_root, ["-c", "alias.hold=!read x; true", "hold"]) { StandardInputStream = gate };

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var elapsed = Stopwatch.StartNew();
        while (!condition() && elapsed.Elapsed < Limit)
            await Task.Delay(20);
    }

    // Contain only, never Launch: the runner then kills git's tree itself before it calls the scope's Terminate.
    private sealed class TrackingContainment(Action onTerminate) : IGitProcessContainment
    {
        private readonly Action _onTerminate = onTerminate;
        private int _terminations;

        public int Terminations => Volatile.Read(ref _terminations);

        public IGitProcessScope Contain(Process process) => new Scope(this);

        private sealed class Scope(TrackingContainment owner) : IGitProcessScope
        {
            public void Terminate()
            {
                Interlocked.Increment(ref owner._terminations);
                owner._onTerminate();
            }

            public void Dispose() { }
        }
    }

    private sealed class ThrowingListener : TraceListener
    {
        public override void Write(string? message) => throw new InvalidOperationException("listener failed");

        public override void WriteLine(string? message) => throw new InvalidOperationException("listener failed");
    }

    private sealed class TraceRecorder(string prefix) : TraceListener
    {
        public ConcurrentQueue<string> Lines { get; } = new();

        public override void TraceEvent(
            TraceEventCache? eventCache,
            string source,
            TraceEventType eventType,
            int id,
            string? message
        ) => Record(message);

        public override void TraceEvent(
            TraceEventCache? eventCache,
            string source,
            TraceEventType eventType,
            int id,
            string? format,
            params object?[]? args
        ) => Record(args is null ? format : string.Format(System.Globalization.CultureInfo.InvariantCulture, format!, args));

        public override void Write(string? message) { }

        public override void WriteLine(string? message) { }

        private void Record(string? message)
        {
            if (message is not null && message.Contains(prefix, StringComparison.Ordinal))
                Lines.Enqueue(message);
        }
    }

    // Reads wait until Release, then report end of input, so git's `read` returns and git exits.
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
