using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;

namespace Darkraise.Remote.Ssh.Keys;

// The one table of the three NIST curves that SSH uses (RFC 5656), for keys and for the key exchange, each with the hash that
// goes with it. A point is written as 04, x and y, both at the full length of the field (SEC 1 section 2.3.3). The compressed
// form, which RFC 5656 allows, is refused as OpenSSH refuses it: a key would have a second encoding.
[Experimental("DRREMOTE001")]
internal sealed class SshCurve
{
    private const byte Uncompressed = 4;

    private SshCurve(string name, ECCurve curve, int keySize, HashAlgorithmName hash)
    {
        Name = name;
        Curve = curve;
        KeySize = keySize;
        Hash = hash;
    }

    public static SshCurve NistP256 { get; } = new("nistp256", ECCurve.NamedCurves.nistP256, 256, HashAlgorithmName.SHA256);

    public static SshCurve NistP384 { get; } = new("nistp384", ECCurve.NamedCurves.nistP384, 384, HashAlgorithmName.SHA384);

    public static SshCurve NistP521 { get; } = new("nistp521", ECCurve.NamedCurves.nistP521, 521, HashAlgorithmName.SHA512);

    // The identifier that key types and key exchange names end in.
    public string Name { get; }

    public ECCurve Curve { get; }

    // In bits.
    public int KeySize { get; }

    // The bytes of one coordinate: 32, 48 or 66.
    public int FieldSize => (KeySize + 7) / 8;

    public HashAlgorithmName Hash { get; }

    public static bool TryGet(string name, [NotNullWhen(true)] out SshCurve? curve)
    {
        SshCurve[] all = [NistP256, NistP384, NistP521];
        curve = Array.Find(all, candidate => candidate.Name == name);
        return curve is not null;
    }

    // Judges the form alone. Whether the point is on the curve the platform says when the point is used.
    public bool TryReadPoint(ReadOnlySpan<byte> encoded, out ECPoint point)
    {
        point = default;
        if (encoded.Length != 1 + (2 * FieldSize) || encoded[0] != Uncompressed)
        {
            return false;
        }

        point.X = encoded.Slice(1, FieldSize).ToArray();
        point.Y = encoded[(1 + FieldSize)..].ToArray();
        return true;
    }

    // Takes a point as .NET exports it, with both coordinates at the full length.
    public static byte[] WritePoint(ECPoint point) => [Uncompressed, .. point.X!, .. point.Y!];
}
