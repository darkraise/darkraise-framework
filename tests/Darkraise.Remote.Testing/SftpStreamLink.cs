using System.Diagnostics.CodeAnalysis;
using Darkraise.Remote.Sftp.Protocol;

namespace Darkraise.Remote.Testing;

// An SFTP server behind two streams: those of a process, or of a command on a server. It reads `fromServer` until its end,
// also after it was disposed, so that the server never waits for a reader. Its own end closes `toServer`, behind the writes
// that wait, and the server ends by that.
[Experimental("DRREMOTE001")]
internal sealed class SftpStreamLink : ISftpLink
{
    private readonly IRemoteByteSink _sink;
    private readonly Stream _toServer;
    private readonly Lock _gate = new();

    // Done when the last write has ended, however it did.
    private Task _writing = Task.CompletedTask;

    // Set under the lock, and read by the pump without it.
    private volatile bool _isDisposed;

    public SftpStreamLink(IRemoteByteSink sink, Stream toServer, Stream fromServer, Task<TerminalExit> completion)
    {
        _sink = sink;
        _toServer = toServer;
        Completion = completion;
        // On the pool, for a stream that never makes its reader wait would keep this thread.
        _ = Task.Run(() => PumpAsync(fromServer));
    }

    // As it was given.
    public Task<TerminalExit> Completion { get; }

    // Done when the bytes are written and flushed. Overlapping calls are written in their order.
    public ValueTask WriteAsync(ReadOnlyMemory<byte> data)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task before;
        lock (_gate)
        {
            if (_isDisposed)
            {
                return ValueTask.FromException(new ObjectDisposedException(GetType().FullName));
            }

            before = _writing;
            _writing = done.Task;
        }

        return new ValueTask(WriteBehindAsync(before, data, done));
    }

    public ValueTask DisposeAsync()
    {
        Task before;
        lock (_gate)
        {
            if (_isDisposed)
            {
                return ValueTask.CompletedTask;
            }

            _isDisposed = true;
            before = _writing;
        }

        // Not waited for: a server that reads nothing any more holds up the writes before it.
        _ = CloseAsync(before);
        return ValueTask.CompletedTask;
    }

    private async Task WriteBehindAsync(Task before, ReadOnlyMemory<byte> data, TaskCompletionSource done)
    {
        try
        {
            await before.ConfigureAwait(false);
            await _toServer.WriteAsync(data).ConfigureAwait(false);
            await _toServer.FlushAsync().ConfigureAwait(false);
        }
        finally
        {
            done.SetResult();
        }
    }

    private async Task CloseAsync(Task before)
    {
        await before.ConfigureAwait(false);
        try
        {
            await _toServer.DisposeAsync().ConfigureAwait(false);
        }
        catch (IOException)
        {
            // The server has left already.
        }
    }

    private async Task PumpAsync(Stream fromServer)
    {
        byte[] buffer = new byte[65_536];
        RemoteConnectionException? cause = null;
        try
        {
            int count;
            while ((count = await fromServer.ReadAsync(buffer).ConfigureAwait(false)) > 0)
            {
                if (!_isDisposed)
                {
                    _sink.OnData(buffer.AsSpan(0, count));
                }
            }
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException)
        {
            cause = new RemoteConnectionException(
                "What the SFTP server says cannot be read any more.",
                isTransient: false,
                innerException: e
            );
        }

        if (!_isDisposed)
        {
            _sink.OnEnd(cause);
        }
    }
}
