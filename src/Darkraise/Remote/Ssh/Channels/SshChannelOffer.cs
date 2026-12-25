using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh.Channels;

// A channel that the server wants to open. It counts against RemoteLimits.MaxChannels and has its window reserved from its
// arrival on: a window that was reserved only when somebody takes the channel could be empty by then, and such a channel would
// never carry a byte. So whoever is handed one answers it, once, from any thread, now or later.
[Experimental("DRREMOTE001")]
internal sealed class SshChannelOffer(
    SshChannelMultiplexer multiplexer,
    string channelType,
    uint peerId,
    uint peerWindow,
    uint peerPacket,
    int window
)
{
    private int _isAnswered;

    // The type under which the handler was registered.
    public string ChannelType { get; } = channelType;

    // The server's number for the channel, its window, and the most data it takes in one packet, as the server sent them.
    internal uint PeerId { get; } = peerId;

    internal uint PeerWindow { get; } = peerWindow;

    internal uint PeerPacket { get; } = peerPacket;

    // The window that this side has reserved.
    internal int Window { get; } = window;

    // Opens the channel, which has no error output: extended data is dropped. It can be used at once, and what is sent on it
    // leaves behind the confirmation. When the connection has ended, the channel has failed with the cause.
    public SshChannel Accept()
    {
        TakeAnswer();
        return multiplexer.Accept(this);
    }

    // Tells the server why the channel is not opened. The message is escaped and cut like a text of a peer, because it is
    // written into a log there. When the connection has ended, nobody is left to be told.
    public void Refuse(SshChannelOpenFailure reason, string message)
    {
        ArgumentNullException.ThrowIfNull(message);
        TakeAnswer();
        multiplexer.Refuse(this, reason, message);
    }

    private void TakeAnswer()
    {
        if (Interlocked.Exchange(ref _isAnswered, 1) != 0)
        {
            throw new InvalidOperationException("The offer of a channel is answered once.");
        }
    }
}
