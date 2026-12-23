using System.Diagnostics.CodeAnalysis;
using Darkraise.Remote.Cryptography;
using Darkraise.Remote.Ssh.Keys.Parsers;

namespace Darkraise.Remote.Ssh.Keys;

// An Ed25519 key: its seed, from which its public half is always derived. What a file says about the public half is compared with
// that and never signed with, because one signature under each of two public halves gives the private one away.
[Experimental("DRREMOTE001")]
internal sealed class SshPrivateKeyEd25519 : SshPrivateKeyMaterial
{
    private readonly SecretBuffer _seed;
    private readonly byte[] _publicKey;

    private SshPrivateKeyEd25519(SshPublicKey publicKey, byte[] publicBytes, SecretBuffer seed)
        : base(publicKey)
    {
        _publicKey = publicBytes;
        _seed = seed;
    }

    // The seed has 32 bytes and is copied.
    public static SshPrivateKeyEd25519 Create(ReadOnlySpan<byte> seed)
    {
        byte[] publicBytes = new byte[Ed25519.PublicKeySize];
        Ed25519.PublicKey(seed, publicBytes);
        using var blob = new WireBuffer();
        blob.WriteText(SshSignatureAlgorithms.KeyTypeOf(SshSignatureAlgorithm.Ed25519));
        blob.WriteString(publicBytes);
        SshPublicKey publicKey = SshPublicKey.FromBlob(blob.Span);

        var copy = new SecretBuffer(seed.Length);
        seed.CopyTo(copy.Span);
        return new SshPrivateKeyEd25519(publicKey, publicBytes, copy);
    }

    public override void Sign(SshSignatureAlgorithm algorithm, ReadOnlySpan<byte> data, WireBuffer blob)
    {
        Span<byte> signature = stackalloc byte[Ed25519.SignatureSize];
        Ed25519.Sign(_seed.Span, _publicKey, data, signature);
        blob.WriteString(signature);
    }

    public override void Dispose() => _seed.Dispose();
}
