using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh.Transport;

// The layer above a packet link: the login first, then the channels. The rules that hold for its calls stand at ISshPacketLink.
[Experimental("DRREMOTE001")]
internal interface ISshPacketHandler
{
    // Takes one packet from the peer, on the receiving loop and one at a time. The loop serves the whole connection, so it
    // must not block. The span is valid during the call only. False says that this layer does not know the number the payload
    // starts with; the link then answers with UNIMPLEMENTED.
    bool OnPacket(ReadOnlySpan<byte> payload);

    // Writes the next payload and returns its length, or 0 when none is waiting. It runs on the sending loop, while OnPacket
    // may run on the other.
    int TakePacket(Span<byte> destination);

    // The link has closed. It is called once, after the last OnPacket and the last TakePacket have returned and before the
    // link's Closed completes. The cause is null when this side closed the link.
    void OnClosed(RemoteException? cause);
}
