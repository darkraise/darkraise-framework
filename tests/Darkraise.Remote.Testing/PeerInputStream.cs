using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Testing;

// What a client sends on a channel. Disposing it drops what comes from then on, and the client gets its window back for that.
[Experimental("DRREMOTE001")]
internal sealed class PeerInputStream(MemoryDuplexPipe input) : PeerStream
{
    public override bool CanRead => true;

    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
        input.ReadAsync(buffer, cancellationToken);

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            input.CloseReader();
        }

        base.Dispose(disposing);
    }
}
