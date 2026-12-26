using System.Collections.Concurrent;
using System.IO.Pipes;
using System.Net.Sockets;
using Darkraise.Git.Credentials;

namespace Darkraise.Git.Execution;

internal sealed record HelperRequest(string OperationId, string Text);

// The listening half of AskpassServer and EditorServer. One pipe instance always waits for the next helper, each
// connection is served on its own task, and the pipe accepts the current user only. The owner says what one
// connection does; a handler that throws ends only its own connection.
internal sealed class HelperPipeServer : IAsyncDisposable
{
    internal static readonly TimeSpan ReplyWriteTimeout = TimeSpan.FromSeconds(5);

    // A helper writes its request as soon as it connects, so a connection still silent after this is not one; without
    // the bound it would hold a handler until disposal whenever the owner's own timeout is infinite.
    internal static readonly TimeSpan DefaultRequestTimeout = TimeSpan.FromSeconds(30);
    private const long MaxTimeoutMilliseconds = uint.MaxValue - 1;

    private readonly object _owner;
    private readonly Func<Stream, HelperRequest, CancellationToken, Task> _handle;
    private readonly CancellationTokenSource _stop = new();
    private readonly object _gate = new();
    private readonly HashSet<Task> _handlers = [];
    private readonly ConcurrentQueue<Exception> _acceptFailuresForTest = new();
    private Task? _acceptLoop;

    // On Linux and macOS all instances of one name share a listening socket, which closes with the last of them and
    // drops the helpers waiting in its queue. This instance never accepts; it keeps the socket open while the server
    // runs. Windows has no such queue, and there a helper could connect to an instance nobody serves.
    private NamedPipeServerStream? _socketHolder;
    private bool _disposed;
    private int _createFailuresForTest;

    // owner is the public server, so an ObjectDisposedException names the type the host holds.
    internal HelperPipeServer(string pipeName, object owner, Func<Stream, HelperRequest, CancellationToken, Task> handle)
    {
        PipeName = pipeName;
        _owner = owner;
        _handle = handle;
    }

    internal string PipeName { get; }

    internal TimeSpan RequestTimeout { get; set; } = DefaultRequestTimeout;

    // The range CancellationTokenSource.CancelAfter accepts; outside it, every handler would throw instead.
    internal static TimeSpan CheckTimeout(TimeSpan value)
    {
        if ((long)value.TotalMilliseconds is < -1 or > MaxTimeoutMilliseconds)
            throw new ArgumentOutOfRangeException(
                nameof(value),
                value,
                "Use a non-negative timeout or Timeout.InfiniteTimeSpan."
            );
        return value;
    }

    // A helper that stops reading would block its reply for good, and DisposeAsync waits for every handler, so a
    // reply gets a bounded time to go out.
    internal static async Task ReplyAsync(Stream connection, Func<Stream, CancellationToken, Task> write, TimeSpan timeout)
    {
        using var bound = new CancellationTokenSource(timeout);
        await write(connection, bound.Token).ConfigureAwait(false);
        await connection.FlushAsync(bound.Token).ConfigureAwait(false);
    }

    // NamedPipeClientStream.ConnectAsync takes int milliseconds and throws for a negative value other than -1, so a
    // plain cast would turn a too-long or negative timeout into an exception or a different wait.
    internal static int ConnectMilliseconds(TimeSpan timeout) =>
        timeout == Timeout.InfiniteTimeSpan ? Timeout.Infinite : (int)Math.Clamp(timeout.TotalMilliseconds, 0, int.MaxValue);

    internal void Start()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, _owner);
            if (_acceptLoop is not null)
                return;
            // The first instance exists before Start returns, so a helper started right afterwards finds the pipe.
            var first = CreateInstance();
            if (!OperatingSystem.IsWindows())
                _socketHolder = CreateInstance();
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
            if (_socketHolder is not null)
                await _socketHolder.DisposeAsync().ConfigureAwait(false);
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
                if (_acceptFailuresForTest.TryDequeue(out var failure))
                    throw failure;
            }
            catch (OperationCanceledException)
            {
                await server.DisposeAsync().ConfigureAwait(false);
                return;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // A helper that connected and vanished at once, or a refused process of another user; listen again.
                await server.DisposeAsync().ConfigureAwait(false);
                continue;
            }
            catch (SocketException)
            {
                // Accepting can fail for a while on Linux and macOS (no free file handle) with the helper still queued.
                await server.DisposeAsync().ConfigureAwait(false);
                if (!await PauseAsync().ConfigureAwait(false))
                    return;
                continue;
            }

            // Served on its own task, and before the next instance exists: a host prompt or editor that does blocking
            // work before returning its task must not stall this loop, and a failing creation must not delay this helper.
            Track(Task.Run(() => ServeAsync(server)));
            next = await CreateInstanceAsync().ConfigureAwait(false);
        }
    }

    // Creating an instance can fail for a while (the system's pipe or handle limits). The loop retries instead of
    // ending, because an ended loop would fail every later request without a trace. Null once the server stops.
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
                if (!await PauseAsync().ConfigureAwait(false))
                    return null;
            }
        }
    }

    // Waits before a retry; false once the server stops.
    private async Task<bool> PauseAsync()
    {
        try
        {
            await Task.Delay(TimeSpan.FromMilliseconds(100), _stop.Token).ConfigureAwait(false);
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    // Makes the next n instance creations fail, so a test can drive the retry path.
    internal void FailInstanceCreationForTest(int count) => Volatile.Write(ref _createFailuresForTest, count);

    // Makes the next accept end in the exception, so a test can drive the failures only the system causes.
    internal void FailAcceptForTest(Exception failure) => _acceptFailuresForTest.Enqueue(failure);

    private void Track(Task handler)
    {
        lock (_gate)
            _handlers.Add(handler);
        _ = handler.ContinueWith(
            static (task, state) =>
            {
                var pipe = (HelperPipeServer)state!;
                lock (pipe._gate)
                    pipe._handlers.Remove(task);
            },
            this,
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default
        );
    }

    private async Task ServeAsync(NamedPipeServerStream server)
    {
        await using (server.ConfigureAwait(false))
        {
            try
            {
                HelperRequest request;
                using (var read = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token))
                {
                    read.CancelAfter(RequestTimeout);
                    var operationId = await AskpassProtocol.ReadStringAsync(server, read.Token).ConfigureAwait(false);
                    var text = await AskpassProtocol.ReadStringAsync(server, read.Token).ConfigureAwait(false);
                    request = new HelperRequest(operationId, text);
                }
                await _handle(server, request, _stop.Token).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is OperationCanceledException or IOException or InvalidDataException)
            {
                // A helper that went away, stayed silent or sent a malformed request; the server keeps serving others.
            }
            catch (Exception exception)
            {
                // Anything else is a fault in the owner's handler, which would otherwise end the connection unseen.
                GitTrace.Warning($"{_owner.GetType().Name} ({PipeName}): serving a helper failed: {exception}");
            }
        }
    }
}
