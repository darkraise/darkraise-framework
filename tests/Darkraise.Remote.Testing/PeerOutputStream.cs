using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Testing;

// What a program sends to a client on a channel: its data, or extended data of a type. A write that finds a window allocates
// nothing.
[Experimental("DRREMOTE001")]
internal sealed class PeerOutputStream(PeerChannel channel, uint? type) : PeerStream
{
    // Wakes the write that waits for a window.
    private readonly AsyncSignal _changed = channel.WatchWindow();

    private volatile bool _isDisposed;

    public override bool CanWrite => true;

    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromCanceled(cancellationToken);
        }

        ReadOnlyMemory<byte> rest = buffer[Send(buffer.Span)..];
        return rest.IsEmpty ? ValueTask.CompletedTask : new ValueTask(WriteRestAsync(rest, cancellationToken));
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && type is null)
        {
            _isDisposed = true;
            channel.SendEof();
        }

        base.Dispose(disposing);
    }

    // The channel knows only that the output has ended. Whoever still writes while another closes the stream is to hear of that,
    // and the flag is set before the channel can say anything.
    private int Send(ReadOnlySpan<byte> data)
    {
        try
        {
            return channel.Send(data, type);
        }
        catch (InvalidOperationException) when (_isDisposed)
        {
            throw new ObjectDisposedException(nameof(PeerOutputStream));
        }
    }

    private async Task WriteRestAsync(ReadOnlyMemory<byte> rest, CancellationToken cancellationToken)
    {
        using CancellationTokenRegistration registration = cancellationToken.UnsafeRegister(
            static state => ((AsyncSignal)state!).Set(),
            _changed
        );
        while (!rest.IsEmpty)
        {
            await _changed.WaitAsync().ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            rest = rest[Send(rest.Span)..];
        }
    }
}
