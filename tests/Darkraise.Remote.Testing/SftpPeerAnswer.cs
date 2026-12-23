using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Testing;

// What a script says in place of the server's own answer. Each of Bytes reaches the sink in a call of its own, so a script also
// chooses where a message is cut, or that it is none. Without any the server stays silent, and the request counts as open.
[Experimental("DRREMOTE001")]
internal sealed record SftpPeerAnswer(params IReadOnlyList<ReadOnlyMemory<byte>> Bytes)
{
    // The answer leaves when this task has ended, in whatever way, and the answers to later requests do not wait for it.
    public Task? After { get; init; }
}
