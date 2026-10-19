using System.IO.Pipes;
using Darkraise.Git.Credentials;

namespace Darkraise.Git.Editing;

// Listens on a named pipe for EditorClient helpers that git starts as GIT_EDITOR / GIT_SEQUENCE_EDITOR, and hands
// each file to the host's IGitEditor. It mirrors AskpassServer: one task per connection, current user only, and the
// request strings use AskpassProtocol's framing. The reply is one status byte (Answered or Cancelled).
public sealed class EditorServer : IAsyncDisposable
{
    private static readonly TimeSpan ResponseWriteTimeout = TimeSpan.FromSeconds(5);
    private const long MaxEditTimeoutMilliseconds = uint.MaxValue - 1;

    private readonly IGitEditor _editor;
    private readonly CancellationTokenSource _stop = new();
    private readonly object _gate = new();
    private readonly HashSet<Task> _handlers = [];
    private Task? _acceptLoop;
    private bool _disposed;
    private int _createFailuresForTest;

    public EditorServer(IGitEditor editor, string? pipeName = null)
    {
        ArgumentNullException.ThrowIfNull(editor);
        _editor = editor;
        // Short: .NET puts a Unix named pipe at $TMPDIR/CoreFxPipe_<name>, and macOS caps socket paths at 104 bytes.
        PipeName = pipeName ?? $"dr-editor-{Environment.ProcessId}-{Guid.NewGuid().ToString("N")[..16]}";
    }

    public string PipeName { get; }

    // Editing a to-do list takes as long as the user needs, so there is no limit unless the host sets one. Checked
    // against the range CancellationTokenSource.CancelAfter accepts, which would otherwise throw inside every handler.
    public TimeSpan EditTimeout
    {
        get;
        init
        {
            if ((long)value.TotalMilliseconds is < -1 or > MaxEditTimeoutMilliseconds)
                throw new ArgumentOutOfRangeException(
                    nameof(value),
                    value,
                    "Use a non-negative timeout or Timeout.InfiniteTimeSpan."
                );
            field = value;
        }
    } = Timeout.InfiniteTimeSpan;

    public void Start()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_acceptLoop is not null)
                return;
            // The first instance exists before Start returns, so a helper started right afterwards finds the pipe.
            var first = CreateInstance();
            _acceptLoop = Task.Run(() => AcceptLoopAsync(first));
        }
    }

    public async ValueTask DisposeAsync()
    {
        Task? acceptLoop;
        lock (_gate)
        {
            if (_disposed)
                return;
            _disposed = true;
            acceptLoop = _acceptLoop;
        }

        await _stop.CancelAsync().ConfigureAwait(false);
        try
        {
            if (acceptLoop is not null)
                await acceptLoop.ConfigureAwait(false);
        }
        finally
        {
            Task[] handlers;
            lock (_gate)
                handlers = [.. _handlers];
            await Task.WhenAll(handlers).ConfigureAwait(false);
            _stop.Dispose();
        }
    }

    private NamedPipeServerStream CreateInstance() =>
        new(
            PipeName,
            PipeDirection.InOut,
            NamedPipeServerStream.MaxAllowedServerInstances,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly
        );

    private async Task AcceptLoopAsync(NamedPipeServerStream first)
    {
        NamedPipeServerStream? next = first;
        while (true)
        {
            next ??= await CreateInstanceAsync().ConfigureAwait(false);
            if (next is null)
                return;
            var server = next;
            next = null;
            try
            {
                await server.WaitForConnectionAsync(_stop.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                await server.DisposeAsync().ConfigureAwait(false);
                return;
            }
            catch (IOException)
            {
                // A helper that connected and vanished at once; listen again.
                await server.DisposeAsync().ConfigureAwait(false);
                continue;
            }

            // Served on its own task, and before the next instance exists: a host editor that does blocking work
            // before returning its task must not stall this loop, and a failing creation must not delay this helper.
            Track(Task.Run(() => HandleAsync(server)));
            next = await CreateInstanceAsync().ConfigureAwait(false);
        }
    }

    // Creating an instance can fail for a while (the system's pipe or handle limits). The loop retries instead of
    // ending, because an ended loop would fail every later edit without a trace. Null once the server stops.
    private async Task<NamedPipeServerStream?> CreateInstanceAsync()
    {
        while (true)
        {
            try
            {
                if (Interlocked.Decrement(ref _createFailuresForTest) >= 0)
                    throw new IOException("Simulated pipe creation failure.");
                return CreateInstance();
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                try
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(100), _stop.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return null;
                }
            }
        }
    }

    // Makes the next n instance creations fail, so a test can drive the retry path.
    internal void FailInstanceCreationForTest(int count) => Volatile.Write(ref _createFailuresForTest, count);

    private void Track(Task handler)
    {
        lock (_gate)
            _handlers.Add(handler);
        _ = handler.ContinueWith(
            static (task, state) =>
            {
                var server = (EditorServer)state!;
                lock (server._gate)
                    server._handlers.Remove(task);
            },
            this,
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default
        );
    }

    private async Task HandleAsync(NamedPipeServerStream server)
    {
        await using (server.ConfigureAwait(false))
        {
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
                timeout.CancelAfter(EditTimeout);
                var operationId = await AskpassProtocol.ReadStringAsync(server, timeout.Token).ConfigureAwait(false);
                var filePath = await AskpassProtocol.ReadStringAsync(server, timeout.Token).ConfigureAwait(false);

                using var stopWatching = new CancellationTokenSource();
                var watcher = CancelOnDisconnectAsync(server, timeout, stopWatching.Token);
                bool accepted;
                try
                {
                    var request = new EditorRequest(operationId, filePath, EditorProtocol.Classify(filePath));
                    // WaitAsync answers on timeout or shutdown even when the host's editor ignores its token.
                    accepted = await _editor.EditAsync(request, timeout.Token).WaitAsync(timeout.Token).ConfigureAwait(false);
                }
                catch (Exception)
                {
                    // Timeout, shutdown, a helper that went away or a failing editor all mean git is told to abort.
                    accepted = false;
                }
                await stopWatching.CancelAsync().ConfigureAwait(false);
                await watcher.ConfigureAwait(false);

                using var write = new CancellationTokenSource(ResponseWriteTimeout);
                await server
                    .WriteAsync(new[] { accepted ? AskpassProtocol.Answered : AskpassProtocol.Cancelled }, write.Token)
                    .ConfigureAwait(false);
                await server.FlushAsync(write.Token).ConfigureAwait(false);
            }
            catch (Exception)
            {
                // A helper that went away or sent a malformed request; the server keeps serving others.
            }
        }
    }

    // The helper sends nothing after its request, so this read ends only when the helper goes away: cancelling the
    // git run kills its process tree, helper included. The edit is then cancelled, so the host's editor closes
    // instead of staying open for an operation that no longer exists.
    private static async Task CancelOnDisconnectAsync(Stream server, CancellationTokenSource edit, CancellationToken stop)
    {
        try
        {
            await server.ReadAsync(new byte[1], stop).ConfigureAwait(false);
        }
        catch (Exception) when (stop.IsCancellationRequested)
        {
            return;
        }
        catch (Exception)
        {
            // A broken pipe is a helper that went away too.
        }
        if (!stop.IsCancellationRequested)
            await edit.CancelAsync().ConfigureAwait(false);
    }
}
