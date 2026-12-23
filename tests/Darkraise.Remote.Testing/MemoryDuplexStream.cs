using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Testing;

// One end of a MemoryDuplex. It takes one read and one write at a time, as the streams of connections do, and throws an
// InvalidOperationException at a second one. Disposing it ends its direction behind what it wrote and fails the other end's
// writes with an IOException, one that waits included; its own operations, under way and later, end with an
// ObjectDisposedException.
[Experimental("DRREMOTE001")]
internal sealed class MemoryDuplexStream : PeerStream
{
    private readonly MemoryDuplexPipe _incoming;
    private readonly MemoryDuplexPipe _outgoing;
    private volatile bool _isDisposed;

    internal MemoryDuplexStream(MemoryDuplexPipe incoming, MemoryDuplexPipe outgoing)
    {
        _incoming = incoming;
        _outgoing = outgoing;
    }

    public override bool CanRead => !_isDisposed;

    public override bool CanWrite => !_isDisposed;

    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
        _incoming.ReadAsync(buffer, cancellationToken);

    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) =>
        _outgoing.WriteAsync(buffer, cancellationToken);

    // Behind what was written the other end reads 0. This end goes on reading.
    public void EndWriting() => _outgoing.End();

    // Behind what was written the other end's reads throw this very exception.
    public void BreakWriting(Exception error)
    {
        ArgumentNullException.ThrowIfNull(error);
        _outgoing.End(error);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _isDisposed = true;
            _outgoing.CloseWriter();
            _incoming.CloseReader();
        }

        base.Dispose(disposing);
    }
}
