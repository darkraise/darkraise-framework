using System.Diagnostics.CodeAnalysis;
using Darkraise.Remote.Connections;

namespace Darkraise.Remote.Testing;

// Reaches the scripted server in memory, whatever the target is: starts it and hands out the client's end. One connect alone
// can go this way.
[Experimental("DRREMOTE001")]
internal sealed class PeerRoute(SshServerPeer peer) : ConnectionRoute
{
    public override Task<Stream> OpenAsync(ConnectionRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled<Stream>(cancellationToken);
        }

        request.Enter(RemotePhase.Connecting, request.Target);
        peer.Start(peer.Wire.Second);
        return Task.FromResult<Stream>(peer.Wire.First);
    }
}
