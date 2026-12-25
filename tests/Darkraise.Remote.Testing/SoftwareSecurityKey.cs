using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text;
using Darkraise.Remote.Ssh.Keys;

namespace Darkraise.Remote.Testing;

// A security key without the device (OpenSSH's PROTOCOL.u2f): the key of a host, of a user, of an authority or in an agent. The
// two key pairs are the same in every run, one for each algorithm, and another application makes another key of a pair.
[Experimental("DRREMOTE001")]
internal static class SoftwareSecurityKey
{
    // Every signature says `flags` and `counter` of itself. Bit 0 of the flags is a touch and bit 2 a PIN.
    public static SshPrivateKey Create(
        SshSignatureAlgorithm algorithm,
        byte flags = 1,
        uint counter = 7,
        string application = "ssh:"
    )
    {
        ReadOnlySpan<byte> seed = "a security key without a device."u8;
        SshPrivateKeyMaterial pair = algorithm switch
        {
            SshSignatureAlgorithm.SecurityKeyEd25519 => SshPrivateKeyEd25519.Create(seed),
            SshSignatureAlgorithm.SecurityKeyEcdsaNistP256 => SshPrivateKeyEcdsa.Create(SshCurve.NistP256, point: default, seed),
            _ => throw new ArgumentOutOfRangeException(nameof(algorithm), algorithm, "No security key signs this way."),
        };

        // The blob is that of the plain key under a type of its own, with the application behind it.
        byte[] applicationBytes = Encoding.UTF8.GetBytes(application);
        var plain = new WireReader(pair.PublicKey.Blob.Span, "The plain key");
        _ = plain.ReadString();
        using var blob = new WireBuffer();
        blob.WriteText($"sk-{pair.PublicKey.KeyType}@openssh.com");
        blob.WriteBytes(plain.ReadBytes(plain.Remaining));
        blob.WriteString(applicationBytes);

        var material = new Material(SshPublicKey.FromBlob(blob.Span), pair, SHA256.HashData(applicationBytes), flags, counter);
        return SshPrivateKey.FromMaterial(material, "a security key in software");
    }

    // A device signs two hashes with the flags and the counter between them, and never sees the data.
    private sealed class Material(
        SshPublicKey publicKey,
        SshPrivateKeyMaterial pair,
        byte[] applicationHash,
        byte flags,
        uint counter
    ) : SshPrivateKeyMaterial(publicKey)
    {
        public override void Sign(SshSignatureAlgorithm algorithm, ReadOnlySpan<byte> data, WireBuffer blob)
        {
            using var signed = new WireBuffer();
            signed.WriteBytes(applicationHash);
            signed.WriteByte(flags);
            signed.WriteUInt32(counter);
            signed.WriteBytes(SHA256.HashData(data));
            pair.Sign(pair.PublicKey.SignatureAlgorithms[0], signed.Span, blob);
            blob.WriteByte(flags);
            blob.WriteUInt32(counter);
        }

        public override void Dispose() => pair.Dispose();
    }
}
