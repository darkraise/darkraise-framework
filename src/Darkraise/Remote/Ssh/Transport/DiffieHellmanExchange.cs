using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using Darkraise.Remote.Cryptography;

namespace Darkraise.Remote.Ssh.Transport;

// diffie-hellman-group14-sha256, -group14-sha1, -group16-sha512 and -group18-sha512 (RFC 4253 section 8, RFC 8268):
// Diffie-Hellman in a group that both sides know. The client sends `mpint e`, the server answers with a DiffieHellmanReply, and
// the hash takes `mpint e, mpint f`. Both numbers are encoded here, whatever zero bytes the server put in front of its own.
[Experimental("DRREMOTE001")]
internal sealed class DiffieHellmanExchange(DiffieHellmanGroup group, HashAlgorithmName hash) : KeyExchangeMethod
{
    private readonly DiffieHellmanExchangeKey _key = new(group);

    // The number of the message whose turn it is, zero for none.
    private byte _awaited;

    public override HashAlgorithmName Hash => hash;

    public override void Start(WireBuffer output)
    {
        output.WriteByte(SshMessage.KexFirst);
        output.WriteUnsignedMpint(_key.PublicKey);
        Fields.WriteUnsignedMpint(_key.PublicKey);
        _awaited = SshMessage.KexReply;
    }

    public override bool Receive(ReadOnlySpan<byte> payload, WireBuffer output, RemoteEndpoint? endpoint)
    {
        RequireTurn(payload, _awaited, endpoint);
        _awaited = 0;
        DiffieHellmanReply reply = DiffieHellmanReply.Read(payload, endpoint);
        using var secret = new WireBuffer();
        _key.Agree(reply.PublicValue, secret, endpoint);
        Fields.WriteUnsignedMpint(reply.PublicValue);
        Complete(reply.HostKey, reply.Signature, secret.Span);
        return true;
    }

    public override void Dispose()
    {
        _key.Dispose();
        base.Dispose();
    }
}
