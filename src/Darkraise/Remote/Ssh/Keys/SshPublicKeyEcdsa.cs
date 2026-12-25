using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text;

namespace Darkraise.Remote.Ssh.Keys;

// An ECDSA key over one of the three NIST curves (RFC 5656 section 3.1).
[Experimental("DRREMOTE001")]
internal sealed class SshPublicKeyEcdsa : SshPublicKeyMaterial
{
    private readonly Lock _gate = new();
    private readonly SshCurve _curve;

    // Used under the lock. Making it fails for a point that is not on the curve.
    private readonly Lazy<ECDsa> _key;

    private SshPublicKeyEcdsa(SshCurve curve, ECPoint point)
    {
        _curve = curve;
        _key = new Lazy<ECDsa>(() => ECDsa.Create(new ECParameters { Curve = curve.Curve, Q = point }));
    }

    public override int KeySize => _curve.KeySize;

    // The curve that the type names is named again, in front of the point.
    public static SshPublicKeyEcdsa Read(SshCurve curve, ref WireReader fields)
    {
        if (!Ascii.Equals(fields.ReadString(), curve.Name))
        {
            throw new SshKeyException(
                $"The key names another curve than {curve.Name}, which is the one of its type.",
                SshKeyError.Malformed
            );
        }

        return curve.TryReadPoint(fields.ReadString(), out ECPoint point)
            ? new SshPublicKeyEcdsa(curve, point)
            : throw new SshKeyException(
                $"The key does not hold an uncompressed point of the length that {curve.Name} has.",
                SshKeyError.Malformed
            );
    }

    public override bool Verify(SshSignatureAlgorithm algorithm, ReadOnlySpan<byte> data, ReadOnlySpan<byte> signature)
    {
        var numbers = new WireReader(ReadSingleString(signature), "The ECDSA signature");
        ReadOnlySpan<byte> r = numbers.ReadUnsignedMpint();
        ReadOnlySpan<byte> s = numbers.ReadUnsignedMpint();
        numbers.ExpectEnd();
        int size = _curve.FieldSize;
        if (r.Length > size || s.Length > size)
        {
            return false;
        }

        // .NET takes the two numbers at the field's length, one behind the other.
        byte[] joined = new byte[2 * size];
        r.CopyTo(joined.AsSpan(size - r.Length));
        s.CopyTo(joined.AsSpan((2 * size) - s.Length));
        lock (_gate)
        {
            return _key.Value.VerifyData(data, joined, _curve.Hash);
        }
    }
}
