using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Security.Cryptography;
using Darkraise.Remote.Cryptography;

namespace Darkraise.Remote.Ssh.Transport;

// diffie-hellman-group-exchange-sha256 (RFC 4419, RFC 8270): Diffie-Hellman in a group that the server names. The client says how
// large a group it wants, the server answers `mpint p, mpint g`, the client sends `mpint e`, and the server ends with a
// DiffieHellmanReply. The hash takes the three sizes and p, g, e and f, each number encoded here.
// A server that wants to give its session away can do so without a bad group, and nobody on the path can put in another one,
// because the server signs p and g with the rest. So p is not tested for being a safe prime.
[Experimental("DRREMOTE001")]
internal sealed class GroupExchange(HashAlgorithmName hash) : KeyExchangeMethod
{
    // What the client asks for and takes, in bits of the modulus. Less than was wanted is taken too, for some servers have one
    // group and answer with it whatever they are asked.
    public const int MinimumBits = 2048;
    public const int PreferredBits = 3072;
    public const int MaximumBits = 8192;

    // SSH_MSG_KEX_DH_GEX_INIT, _REPLY and _REQUEST. The group comes as 31, which is the reply in every other method.
    private const byte GroupInit = 32;
    private const byte GroupReply = 33;
    private const byte GroupRequest = 34;

    // Null until the server has named the group.
    private DiffieHellmanExchangeKey? _key;

    // The number of the message whose turn it is, zero for none.
    private byte _awaited;

    public override HashAlgorithmName Hash => hash;

    // Reads message 31 whole, number included. A group of another size, an even modulus and a generator that generates nothing
    // are refused here, before anything is raised to a power.
    public static DiffieHellmanGroup ReadGroup(ReadOnlySpan<byte> message, RemoteEndpoint? endpoint = null)
    {
        var reader = new WireReader(message, "The server's group", endpoint);
        _ = reader.ReadByte();
        ReadOnlySpan<byte> modulus = reader.ReadUnsignedMpint();
        ReadOnlySpan<byte> generator = reader.ReadUnsignedMpint();
        reader.ExpectEnd();
        if (DiffieHellmanGroup.TryCreate(modulus, generator, out DiffieHellmanGroup? group))
        {
            return group;
        }

        int bits = modulus.IsEmpty ? 0 : (8 * modulus.Length) - byte.LeadingZeroCount(modulus[0]);
        throw Failure(
            string.Create(
                CultureInfo.InvariantCulture,
                $"The server named a group with a modulus of {bits} bits. Only an odd one of {MinimumBits} to {MaximumBits}"
                    + $" bits is taken, with a generator above 1 and below the modulus less 1."
            ),
            endpoint
        );
    }

    public override void Start(WireBuffer output)
    {
        output.WriteByte(GroupRequest);
        WriteSizes(output);
        WriteSizes(Fields);
        _awaited = SshMessage.KexReply;
    }

    public override bool Receive(ReadOnlySpan<byte> payload, WireBuffer output, RemoteEndpoint? endpoint)
    {
        RequireTurn(payload, _awaited, endpoint);
        _awaited = 0;
        if (_key is null)
        {
            _key = TakeGroup(payload, output, endpoint);
            _awaited = GroupReply;
            return false;
        }

        DiffieHellmanReply reply = DiffieHellmanReply.Read(payload, endpoint);
        using var secret = new WireBuffer();
        _key.Agree(reply.PublicValue, secret, endpoint);
        Fields.WriteUnsignedMpint(reply.PublicValue);
        Complete(reply.HostKey, reply.Signature, secret.Span);
        return true;
    }

    public override void Dispose()
    {
        _key?.Dispose();
        base.Dispose();
    }

    private static void WriteSizes(WireBuffer buffer)
    {
        buffer.WriteUInt32(MinimumBits);
        buffer.WriteUInt32(PreferredBits);
        buffer.WriteUInt32(MaximumBits);
    }

    // Makes the key pair in the server's group, and leaves e to be sent. The fields are written first: they are gone after
    // Dispose, and then no key is made that nobody would clear.
    private DiffieHellmanExchangeKey TakeGroup(ReadOnlySpan<byte> message, WireBuffer output, RemoteEndpoint? endpoint)
    {
        DiffieHellmanGroup group = ReadGroup(message, endpoint);
        Fields.WriteUnsignedMpint(group.Modulus);
        Fields.WriteUnsignedMpint(group.Generator);
        var key = new DiffieHellmanExchangeKey(group);
        output.WriteByte(GroupInit);
        output.WriteUnsignedMpint(key.PublicKey);
        Fields.WriteUnsignedMpint(key.PublicKey);
        return key;
    }
}
