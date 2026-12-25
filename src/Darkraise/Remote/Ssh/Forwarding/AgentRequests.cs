using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh.Forwarding;

// What a server asks of the agent that is forwarded to it (RFC 9987). A message is a uint32 length and so many bytes, the
// first of which is its type. Whoever controls the server may list the keys and have them sign for as long as the session is
// open: that is what forwarding means. Nothing else reaches the agent, for it could add a key, remove one or lock them all.
[Experimental("DRREMOTE001")]
internal static class AgentRequests
{
    private const int LengthSize = sizeof(uint);

    private const byte RequestIdentities = 11;
    private const byte SignRequest = 13;

    // The whole beginning of the two extensions that are passed on: the type 27 and the name behind its length. The first ties
    // the agent's connection to a session further on, and the second asks which extensions there are.
    private static ReadOnlySpan<byte> SessionBind => "\u001B\0\0\0\u0018session-bind@openssh.com"u8;
    private static ReadOnlySpan<byte> Query => "\u001B\0\0\0\u0005query"u8;

    // Reads the length in front of a message and holds it against the limit, before anybody makes room for that much. It is 0
    // where the stream ends instead. The four bytes are left as they came.
    public static async ValueTask<int> ReadLengthAsync(
        Stream channel,
        Memory<byte> fourBytes,
        RemoteLimits limits,
        CancellationToken cancellationToken
    )
    {
        fourBytes = fourBytes[..LengthSize];
        int count = await channel
            .ReadAtLeastAsync(fourBytes, LengthSize, throwOnEndOfStream: false, cancellationToken)
            .ConfigureAwait(false);
        if (count == 0)
        {
            return 0;
        }

        if (count < LengthSize)
        {
            throw new RemoteProtocolException("The agent message is malformed: it ends inside its length.");
        }

        uint length = BinaryPrimitives.ReadUInt32BigEndian(fourBytes.Span);
        if (length == 0)
        {
            throw new RemoteProtocolException("The agent message is malformed: it has no type.");
        }

        if (length > limits.MaxAgentMessageLength)
        {
            throw RemoteProtocolException.Exceeds(
                nameof(RemoteLimits.MaxAgentMessageLength),
                limits.MaxAgentMessageLength,
                endpoint: null
            );
        }

        return (int)length;
    }

    public static bool IsPassedOn(ReadOnlySpan<byte> request) =>
        request is [RequestIdentities or SignRequest, ..] || request.StartsWith(SessionBind) || request.StartsWith(Query);
}
