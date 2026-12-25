using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh.Channels;

// Is told of a channel that the server wants to open. `extra` is what stands behind the maximum packet of its CHANNEL_OPEN and
// lasts as long as the call. It runs on the receiving loop and under no lock: it reads `extra`, starts what it has to do and
// returns. An exception that leaves it ends the connection.
[Experimental("DRREMOTE001")]
internal delegate void SshChannelOfferHandler(SshChannelOffer offer, ReadOnlySpan<byte> extra);
