using System.Diagnostics.CodeAnalysis;
using Darkraise.Logging;

namespace Darkraise.Remote.Ssh.Transport;

// The packet seam: all that the login and the channels see of the transport. The transport implements it, and tests replace
// it with a link in memory; both keep to these rules.
//
// Two loops call the handler, one that receives and one that sends. The sending loop waits on an AsyncSignal that RequestSend
// sets, so a request made while a round is under way starts another one, and none is lost. Attach counts as a request, and
// after a key exchange the loop pulls without being asked.
//
// The link holds none of its own locks while it calls a handler. So a handler may take its locks in all three methods and call
// RequestSend and Abort under them.
//
// An exception that leaves a handler, or anything else on either loop, ends the connection: a RemoteException is then the cause
// itself, any other one stands inside a RemoteProtocolException. No loop ends without closing the link, so Closed always
// completes.
//
// A close and an Attach that meet are ordered by a lock, which is not held during the call, so exactly one of them delivers
// OnClosed, to the handler that was attached last. A handler that was replaced gets nothing more, but a TakePacket that is
// running on it may end after Attach has returned.
[Experimental("DRREMOTE001")]
internal interface ISshPacketLink
{
    // The exchange hash of the first key exchange, for good. Its length depends on the method.
    ReadOnlyMemory<byte> SessionId { get; }

    // The server's host key and its signature over SessionId, both as the first key exchange brought them: `string K_S` and the
    // signature behind it, without their lengths. They prove to others which server this is, an SSH agent for one. Empty on a
    // link that had no key exchange.
    ReadOnlyMemory<byte> HostKeyBlob => default;

    ReadOnlyMemory<byte> HostKeySignature => default;

    RemoteEndpoint Endpoint { get; }

    RemoteLimits Limits { get; }

    SshAlgorithms Algorithms { get; }

    ISimpleLogger? Logger { get; }

    TimeProvider Time { get; }

    // What the server has announced so far. The object is replaced as a whole and never changed.
    SshServerExtensions Extensions { get; }

    // The names of the host key algorithms in the server's first KEXINIT, in its order. They tell the login how old a server is
    // that announces no signature algorithms. They stand here and not in Extensions, which an EXT_INFO replaces. Empty on a link
    // that had no key exchange.
    IReadOnlyList<string> HostKeyAlgorithms => [];

    // The length of the span that TakePacket is given: 32,777 bytes, a CHANNEL_DATA of 32 KiB with its 9 bytes in front.
    int MaxPayloadLength { get; }

    // Completes when this side closed the link and faults with the cause otherwise.
    Task Closed { get; }

    // Makes this the handler of the next packet, the next TakePacket and OnClosed. It may be called inside OnPacket. On a
    // link that has closed it calls the handler's OnClosed before it returns.
    void Attach(ISshPacketHandler handler);

    // Says that the handler has something to send. At least one TakePacket that starts after this call follows it, once no key
    // exchange is under way. It may be called from any thread, takes no lock and allocates nothing. A closed link ignores it.
    void RequestSend();

    // The peer broke a rule of the layer above. Keeps the cause if it is the first, starts the close and returns, without a
    // call of the handler. It may be called from any thread.
    void Abort(RemoteException cause);
}
