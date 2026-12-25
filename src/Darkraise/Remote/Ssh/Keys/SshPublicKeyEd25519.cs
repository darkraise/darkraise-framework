using System.Diagnostics.CodeAnalysis;
using Darkraise.Remote.Cryptography;

namespace Darkraise.Remote.Ssh.Keys;

// An ssh-ed25519 key (RFC 8709 section 4). Its 32 bytes need not be a point of the curve, and no signature holds under a key
// whose bytes are none.
[Experimental("DRREMOTE001")]
internal sealed class SshPublicKeyEd25519 : SshPublicKeyMaterial
{
    private readonly byte[] _key;

    private SshPublicKeyEd25519(byte[] key) => _key = key;

    public override int KeySize => 8 * Ed25519.PublicKeySize;

    public static SshPublicKeyEd25519 Read(ref WireReader fields)
    {
        ReadOnlySpan<byte> key = fields.ReadString();
        return key.Length == Ed25519.PublicKeySize
            ? new SshPublicKeyEd25519(key.ToArray())
            : throw new SshKeyException("An Ed25519 key has 32 bytes.", SshKeyError.Malformed);
    }

    public override bool Verify(SshSignatureAlgorithm algorithm, ReadOnlySpan<byte> data, ReadOnlySpan<byte> signature)
    {
        ReadOnlySpan<byte> value = ReadSingleString(signature);
        return value.Length == Ed25519.SignatureSize && Ed25519.Verify(_key, data, value);
    }
}
