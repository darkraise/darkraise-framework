using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh.Transport;

// The server's last message in both finite-field methods, `string K_S, mpint f, string signature`: 31 in a fixed group
// (RFC 4253 section 8) and 33 after a group exchange (RFC 4419 section 3). All of it is a part of the message.
[Experimental("DRREMOTE001")]
internal readonly ref struct DiffieHellmanReply
{
    private DiffieHellmanReply(ReadOnlySpan<byte> hostKey, ReadOnlySpan<byte> publicValue, ReadOnlySpan<byte> signature)
    {
        HostKey = hostKey;
        PublicValue = publicValue;
        Signature = signature;
    }

    // K_S, a key blob that nobody has looked at yet.
    public ReadOnlySpan<byte> HostKey { get; }

    // f, without the zero bytes in front of it. Whether it is a number of the group shows when it is used.
    public ReadOnlySpan<byte> PublicValue { get; }

    public ReadOnlySpan<byte> Signature { get; }

    // Reads a whole message, number included. Which number that is, and whether its turn has come, is for the method to judge.
    public static DiffieHellmanReply Read(ReadOnlySpan<byte> message, RemoteEndpoint? endpoint = null)
    {
        var reader = new WireReader(message, "The key exchange reply", endpoint);
        _ = reader.ReadByte();
        ReadOnlySpan<byte> hostKey = reader.ReadString();
        ReadOnlySpan<byte> publicValue = reader.ReadUnsignedMpint();
        ReadOnlySpan<byte> signature = reader.ReadString();
        reader.ExpectEnd();
        return new DiffieHellmanReply(hostKey, publicValue, signature);
    }
}
