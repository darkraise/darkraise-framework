using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Testing;

// The two directions of a tunnel through a jump host as the one stream that the server behind it serves its client on.
[Experimental("DRREMOTE001")]
internal sealed class PeerTunnel(PeerSession tunnel) : PeerStream
{
    public override bool CanRead => true;

    public override bool CanWrite => true;

    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
        tunnel.Input.ReadAsync(buffer, cancellationToken);

    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) =>
        tunnel.Output.WriteAsync(buffer, cancellationToken);

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            tunnel.Input.Dispose();
            tunnel.Output.Dispose();
        }

        base.Dispose(disposing);
    }
}
