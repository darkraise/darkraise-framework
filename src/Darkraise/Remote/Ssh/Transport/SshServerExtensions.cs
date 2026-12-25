using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh.Transport;

// What a server announced in an EXT_INFO (RFC 8308). A later message replaces an earlier one as a whole, so this never changes.
[Experimental("DRREMOTE001")]
internal sealed record SshServerExtensions
{
    // Nothing was announced.
    public static SshServerExtensions None { get; } = new();

    // server-sig-algs: the algorithms a login key may sign with. Null when the server did not say, which means nothing: it may
    // still take them (RFC 8308 section 3.1).
    public IReadOnlyList<string>? SignatureAlgorithms { get; init; }

    // agent-forward: the server takes the names of agent forwarding without "@openssh.com" (RFC 9987 section 7). The value is the
    // version of that, and "0" is the only one there is.
    public bool AgentForward { get; init; }

    // publickey-hostbound@openssh.com: the server takes a login with a key that names the host key it goes to (OpenSSH's PROTOCOL
    // section 3.1). The value is the version of that, and "0" is the only one there is.
    public bool HostBoundPublicKey { get; init; }

    // The message is its number, uint32 count, and so often `string name, string value`. A value may hold any bytes, and a name
    // that is not known here is passed over with its value. The count sizes nothing: each entry has to be there.
    public static SshServerExtensions Read(ReadOnlySpan<byte> payload, RemoteLimits limits, RemoteEndpoint? endpoint)
    {
        var reader = new WireReader(payload, "EXT_INFO", endpoint);
        _ = reader.ReadByte();
        string[]? signatureAlgorithms = null;
        bool agentForward = false;
        bool hostBoundPublicKey = false;
        for (uint left = reader.ReadUInt32(); left > 0; left--)
        {
            ReadOnlySpan<byte> name = reader.ReadString();
            if (name.SequenceEqual("server-sig-algs"u8))
            {
                signatureAlgorithms = reader.ReadNameList(limits.MaxNameListLength);
            }
            else if (name.SequenceEqual("agent-forward"u8))
            {
                agentForward = reader.ReadString().SequenceEqual("0"u8);
            }
            else if (name.SequenceEqual("publickey-hostbound@openssh.com"u8))
            {
                hostBoundPublicKey = reader.ReadString().SequenceEqual("0"u8);
            }
            else
            {
                _ = reader.ReadString();
            }
        }

        reader.ExpectEnd();
        return new SshServerExtensions
        {
            SignatureAlgorithms = signatureAlgorithms,
            AgentForward = agentForward,
            HostBoundPublicKey = hostBoundPublicKey,
        };
    }
}
