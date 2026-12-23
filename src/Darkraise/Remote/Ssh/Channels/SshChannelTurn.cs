using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh.Channels;

// What a channel has left after a packet was taken from it, which says whose packet is the next one.
[Experimental("DRREMOTE001")]
internal enum SshChannelTurn
{
    // Nothing: the channel is no longer in the ready queue.
    Over,

    // The packet was no data, so the turn goes on: the channel gives the next packet too.
    GoesOn,

    // The packet was data, one of which ends a turn: the channel goes behind the others that are ready.
    Again,
}
