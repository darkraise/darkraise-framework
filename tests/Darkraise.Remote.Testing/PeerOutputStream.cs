using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Testing;

// What a program sends to a client on a channel: its data, or extended data of a type. A write that finds a window allocates
// nothing.
[Experimental("DRREMOTE001")]
internal sealed class PeerOutputStream(PeerChannel channel, uint? type) : PeerStream
{
    // Wakes the write that waits for a window.
    private readonly AsyncSignal _changed = channel.WatchWindow();

    public override bool CanWrite => true;

    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromCanceled(cancellationToken);
        }

        ReadOnlyMemory<byte> rest = buffer[channel.Send(buffer.Span, type)..];
        return rest.IsEmpty ? ValueTask.CompletedTask : new ValueTask(WriteRestAsync(rest, cancellationToken));
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && type is null)
        {
            channel.SendEof();
        }

        base.Dispose(disposing);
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
            rest = rest[channel.Send(rest.Span, type)..];
        }
    }
}
