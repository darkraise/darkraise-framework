using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh.Channels;

// Which side of a channel an SshChannelStream shows, and so what disposing it does.
[Experimental("DRREMOTE001")]
internal enum SshStreamKind
{
    // What this side writes. Disposing it sends EOF.
    Input,

    // The server's data. Disposing it stops reading that, and the channel stays open.
    Output,

    // The server's error output, of a channel that keeps it apart. Disposing it does the same as for Output.
    Error,

    // Both directions of data, or only writing where a sink takes the server's. Disposing it closes the channel.
    Tunnel,
}
