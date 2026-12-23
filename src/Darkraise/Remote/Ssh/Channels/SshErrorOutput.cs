using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh.Channels;

// Where a channel puts the server's error output, which is extended data of type 1 (RFC 4254 section 5.2). It shares the one
// window of the channel with the data, so it is never left lying where nobody reads it.
[Experimental("DRREMOTE001")]
internal enum SshErrorOutput
{
    // Into a buffer of its own, for SshChannel.ReadErrorAsync. Whoever opens the channel reads both.
    Separate,

    // Into the data, in the order in which it came: a terminal shows both.
    Merge,

    // Nowhere. Its share of the window is given back as it arrives, so a server's log lines never stop the channel.
    Discard,
}
