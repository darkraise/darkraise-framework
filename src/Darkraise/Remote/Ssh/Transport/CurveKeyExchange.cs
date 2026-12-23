using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using Darkraise.Remote.Cryptography;

namespace Darkraise.Remote.Ssh.Transport;

// curve25519-sha256 (RFC 8731), and curve25519-sha256@libssh.org, which is the same under its older name. K is an mpint: the 32
// bytes of the X25519 result read as a big-endian number, although X25519 itself has the least byte first.
[Experimental("DRREMOTE001")]
internal sealed class CurveKeyExchange() : KexRoundTrip(HashAlgorithmName.SHA256, X25519.KeySize)
{
    private readonly KexX25519 _key = new();

    protected override ReadOnlySpan<byte> ClientValue => _key.PublicKey;

    public override void Dispose()
    {
        _key.Dispose();
        base.Dispose();
    }

    protected override void Agree(ReadOnlySpan<byte> serverValue, WireBuffer secret, RemoteEndpoint? endpoint)
    {
        Span<byte> shared = stackalloc byte[X25519.KeySize];
        _key.Agree(serverValue, shared, endpoint);
        secret.WriteUnsignedMpint(shared);
        CryptographicOperations.ZeroMemory(shared);
    }
}
