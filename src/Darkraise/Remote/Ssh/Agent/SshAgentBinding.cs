using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh.Agent;

// Ties a connection to an agent to the SSH connection it is used for, with OpenSSH's extension session-bind@openssh.com
// (PROTOCOL.agent section 1). The host's signature over the session's identifier proves to the agent which host that is. An agent
// that knows the extension then holds a key to the hosts it was added for: OpenSSH's lists one that was added with a destination
// and signs with it only over a connection that is bound. And it takes what comes over a forwarded connection for the words of a
// stranger: without the binding it would load a provider library that a server names (CVE-2023-38408).
[Experimental("DRREMOTE001")]
internal static class SshAgentBinding
{
    private const byte Success = 6;
    private const byte Extension = 27;

    // Connects to the agent and has it bind the connection, before anything else is said over it. An agent that refuses to bind
    // serves all the same, over the same stream, and so does one that has never heard of the extension. One that hangs up, or
    // whose answer has a length that no answer has, is connected to once more and left unbound: Windows' agent up to 8.6
    // closes its pipe on every message it does not know, and later ones close it when they refuse a binding. With an empty
    // `hostKey` nothing is bound: there is no key exchange behind the link then.
    //
    // A failure is an SshAgentException, but for a cancellation: of the caller's token, or of a stream that gave up by
    // itself. The stream is the caller's. Neither the connector nor the stream need look at the token, for the wait does.
    public static async Task<(Stream Agent, bool IsBound)> OpenAsync(
        SshAgentConnector connector,
        ReadOnlyMemory<byte> hostKey,
        ReadOnlyMemory<byte> sessionId,
        ReadOnlyMemory<byte> signature,
        bool forwarding,
        RemoteLimits limits,
        CancellationToken cancellationToken
    )
    {
        Stream agent = await SshAgentStreams.ConnectAsync(connector, cancellationToken).ConfigureAwait(false);
        if (hostKey.IsEmpty)
        {
            return (agent, false);
        }

        Task<bool> binding = BindAsync(agent, hostKey, sessionId, signature, forwarding, limits, cancellationToken);
        try
        {
            return (agent, await binding.WaitAsync(cancellationToken).ConfigureAwait(false));
        }
        catch (Exception error)
        {
            // Closing the stream is what ends a binding that still waits for it.
            _ = SshAgentStreams.CloseAsync(agent);
            SshAgentStreams.ObserveLater(binding);
            cancellationToken.ThrowIfCancellationRequested();
            if (error is OperationCanceledException)
            {
                throw;
            }

            if (error is not IOException)
            {
                throw SshAgentStreams.Unavailable("The connection to the SSH agent broke", error);
            }
        }

        return (await SshAgentStreams.ConnectAsync(connector, cancellationToken).ConfigureAwait(false), false);
    }

    // Asks for the binding and reads the whole answer, so the stream stands at the next one afterwards. True when the agent has
    // bound the connection. One that does not know the extension says no and serves all the same. `hostKey` and `signature` are
    // the blobs of the first key exchange as they came. Whatever the stream throws comes out as it is, an agent that hangs up is
    // an EndOfStreamException, and an answer that is empty or over the limit an SshAgentException.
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
            return IsBound(answer.AsSpan(0, length));
        }
        finally
        {
            RemoteBuffers.Return(answer);
        }
    }

    // Windows' agent, from 8.9 on, wraps its success into a second message: the answer's content is a length of its own and then
    // the byte.
    private static bool IsBound(ReadOnlySpan<byte> answer) => answer is [Success, ..] or [0, 0, 0, 1, Success];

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
