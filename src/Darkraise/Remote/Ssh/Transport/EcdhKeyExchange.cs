using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using Darkraise.Remote.Ssh.Keys;

namespace Darkraise.Remote.Ssh.Transport;

// ecdh-sha2-nistp256, 384 and 521 (RFC 5656 section 4) over the platform's ECDH. The values are uncompressed points, and K is
// the x coordinate of the shared point as an mpint.
[Experimental("DRREMOTE001")]
internal sealed class EcdhKeyExchange : KexRoundTrip
{
    private readonly SshCurve _curve;
    private readonly ECDiffieHellman _key;
    private readonly byte[] _clientValue;

    public EcdhKeyExchange(SshCurve curve)
        : base(curve.Hash, 1 + (2 * curve.FieldSize))
    {
        _curve = curve;
        _key = ECDiffieHellman.Create(curve.Curve);
        _clientValue = SshCurve.WritePoint(_key.ExportParameters(includePrivateParameters: false).Q);
    }

    protected override ReadOnlySpan<byte> ClientValue => _clientValue;

    public override void Dispose()
    {
        _key.Dispose();
        base.Dispose();
    }

    // The platform checks that the point is on the curve, and each one has an exception of its own for a point that is not:
    // Windows says that it is not supported.
    protected override void Agree(ReadOnlySpan<byte> serverValue, WireBuffer secret, RemoteEndpoint? endpoint)
    {
        if (!_curve.TryReadPoint(serverValue, out ECPoint point))
        {
            throw Failure($"The server's key exchange value is no uncompressed point of {_curve.Name}.", endpoint);
        }

        byte[] shared;
        try
        {
            using ECDiffieHellman server = ECDiffieHellman.Create(new ECParameters { Curve = _curve.Curve, Q = point });
            using ECDiffieHellmanPublicKey serverKey = server.PublicKey;
            shared = _key.DeriveRawSecretAgreement(serverKey);
        }
        catch (Exception e) when (e is CryptographicException or ArgumentException or PlatformNotSupportedException)
        {
            throw Failure($"The server's key exchange value is no point of {_curve.Name}.", endpoint, e);
        }

        secret.WriteUnsignedMpint(shared);
        CryptographicOperations.ZeroMemory(shared);
    }
}
