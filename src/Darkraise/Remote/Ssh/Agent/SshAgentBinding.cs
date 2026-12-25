using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh.Agent;

// Ties a connection to an agent to the SSH connection it is used for, with OpenSSH's extension session-bind@openssh.com
// (PROTOCOL.agent section 1). The host's signature over the session's identifier proves to the agent which host that is. An agent
// that knows the extension then holds a key to the hosts it was added for, and takes what comes over a forwarded connection for
// the words of a stranger: without the binding it would load a provider library that a server names (CVE-2023-38408).
[Experimental("DRREMOTE001")]
internal static class SshAgentBinding
{
    private const byte Success = 6;
    private const byte Extension = 27;

    // Asks for the binding and reads the whole answer, so the stream stands at the next one afterwards. True when the agent has
    // bound the connection. One that does not know the extension says no and serves all the same. `hostKey` and `signature` are
    // the blobs of the first key exchange as they came. Whatever the stream throws comes out as it is, an agent that hangs up is
    // an EndOfStreamException, and an answer over the limit an SshAgentException.
    public static async Task<bool> BindAsync(
        Stream agent,
        ReadOnlyMemory<byte> hostKey,
        ReadOnlyMemory<byte> sessionId,
        ReadOnlyMemory<byte> signature,
        bool forwarding,
        RemoteLimits limits,
        CancellationToken cancellationToken
    )
    {
        using (WireBuffer request = Write(hostKey.Span, sessionId.Span, signature.Span, forwarding))
        {
            await agent.WriteAsync(request.Memory, cancellationToken).ConfigureAwait(false);
            await agent.FlushAsync(cancellationToken).ConfigureAwait(false);
        }

        byte[] prefix = new byte[SshAgentMessages.LengthSize];
        await agent.ReadExactlyAsync(prefix, cancellationToken).ConfigureAwait(false);
        int length = SshAgentMessages.ReadLength(prefix, limits);
        byte[] answer = RemoteBuffers.Rent(length);
        try
        {
            await agent.ReadExactlyAsync(answer.AsMemory(0, length), cancellationToken).ConfigureAwait(false);
            return length > 0 && answer[0] == Success;
        }
        finally
        {
            RemoteBuffers.Return(answer);
        }
    }

    // uint32 length, byte 27, string name, string host key, string session identifier, string signature, bool is_forwarding.
    private static WireBuffer Write(
        ReadOnlySpan<byte> hostKey,
        ReadOnlySpan<byte> sessionId,
        ReadOnlySpan<byte> signature,
        bool forwarding
    )
    {
        ReadOnlySpan<byte> name = "session-bind@openssh.com"u8;
        int length = (2 * sizeof(byte)) + (4 * sizeof(uint)) + name.Length + hostKey.Length + sessionId.Length + signature.Length;
        var request = new WireBuffer(sizeof(uint) + length);
        request.WriteUInt32((uint)length);
        request.WriteByte(Extension);
        request.WriteString(name);
        request.WriteString(hostKey);
        request.WriteString(sessionId);
        request.WriteString(signature);
        request.WriteBoolean(forwarding);
        return request;
    }
}
