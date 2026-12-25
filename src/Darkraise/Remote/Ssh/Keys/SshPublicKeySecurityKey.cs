using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;

namespace Darkraise.Remote.Ssh.Keys;

// The public half of a key that lives in a security key (PROTOCOL.u2f of OpenSSH): an Ed25519 or a P-256 key, and behind it the
// application the key was made for, "ssh:" as a rule. The device does not sign the data itself but
//
//     SHA-256(application) || flags || counter || SHA-256(data)
//
// and flags, one byte, and counter, four, stand behind its signature in the blob, so that the other side can put this together.
// They say whether somebody touched the device, and how often it has signed. Both are signed, so neither can be changed on the
// way, and neither is judged here: a host's or an authority's signature without a touch holds, as in OpenSSH.
[Experimental("DRREMOTE001")]
internal sealed class SshPublicKeySecurityKey : SshPublicKeyMaterial
{
    private const int FlagsAndCounterSize = 1 + sizeof(uint);

    // How the key in the device signs, and that key.
    private readonly SshSignatureAlgorithm _algorithm;
    private readonly SshPublicKeyMaterial _key;

    // The application is any bytes. Nothing but its hash is ever used.
    private readonly byte[] _applicationHash;

    private SshPublicKeySecurityKey(SshSignatureAlgorithm algorithm, SshPublicKeyMaterial key, byte[] applicationHash)
    {
        _algorithm = algorithm;
        _key = key;
        _applicationHash = applicationHash;
    }

    public override int KeySize => _key.KeySize;

    // `key` is the key in the device, whose fields come first and are read already, and `algorithm` the one it signs with.
    public static SshPublicKeySecurityKey Read(
        SshSignatureAlgorithm algorithm,
        SshPublicKeyMaterial key,
        ref WireReader fields
    ) => new(algorithm, key, SHA256.HashData(fields.ReadString()));

    public override bool Verify(SshSignatureAlgorithm algorithm, ReadOnlySpan<byte> data, ReadOnlySpan<byte> signature)
    {
        int signatureLength = signature.Length - FlagsAndCounterSize;
        if (signatureLength < 0)
        {
            return false;
        }

        Span<byte> signed = stackalloc byte[SHA256.HashSizeInBytes + FlagsAndCounterSize + SHA256.HashSizeInBytes];
        _applicationHash.CopyTo(signed);
        signature[signatureLength..].CopyTo(signed[SHA256.HashSizeInBytes..]);
        SHA256.HashData(data, signed[(SHA256.HashSizeInBytes + FlagsAndCounterSize)..]);

        // What stands before the two has to be the key's own signature to its last byte.
        return _key.Verify(_algorithm, signed, signature[..signatureLength]);
    }
}
