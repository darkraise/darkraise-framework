using System.Diagnostics.CodeAnalysis;
using System.Formats.Asn1;
using Darkraise.Remote.Cryptography;

namespace Darkraise.Remote.Ssh.Keys.Parsers;

// The three structures that a PEM file holds a private key in: PKCS#8 (RFC 5958), PKCS#1 (RFC 8017 appendix A.1.2) and SEC 1
// (RFC 5915). They are read by ASN.1's basic rules, as OpenSSL and .NET read them, and nothing may follow the structure.
// A fault of the structure is an AsnContentException, by which the caller of a decrypted file knows a wrong passphrase. What is
// wrong with a key that was read, or not supported, is an SshKeyException.
// Whatever is secret stays a part of the caller's buffer; the reader's methods that return arrays would copy it.
[Experimental("DRREMOTE001")]
internal static class Asn1PrivateKey
{
    private static readonly Asn1Tag Tag0 = new(TagClass.ContextSpecific, 0);
    private static readonly Asn1Tag Tag1 = new(TagClass.ContextSpecific, 1);

    public static SshPrivateKey ReadPkcs8(ReadOnlyMemory<byte> der)
    {
        AsnReader info = OpenSequence(der);

        // Version 1 is the one that may hold the public half.
        ReadVersion(info, 0, 1);
        AsnReader algorithm = info.ReadSequence();
        ReadOnlyMemory<byte> key = ReadOctets(info);
        if (IsNext(info, Tag0))
        {
            // Attributes, which say nothing about the key.
            info.ReadEncodedValue();
        }

        byte[] publicHalf = IsNext(info, Tag1) ? ReadBits(info, Tag1) : [];
        info.ThrowIfNotEmpty();

        string type = algorithm.ReadObjectIdentifier();
        return type switch
        {
            KeyFileOids.Ed25519 => ReadEd25519(key, publicHalf),
            KeyFileOids.Rsa => ReadRsa(key, publicHalf),
            KeyFileOids.EcPublicKey => ReadEc(key, ReadCurve(algorithm), publicHalf),
            _ => throw KeyFileErrors.Unsupported("The type of the key", KeyFileOids.NameOf(type)),
        };
    }

    // `publicHalf` is the copy of it that PKCS#8 may have around the structure, empty when there is none.
    public static SshPrivateKey ReadRsa(ReadOnlyMemory<byte> der, byte[] publicHalf)
    {
        AsnReader key = OpenSequence(der);
        if (ReadVersion(key, 0, 1) == 1)
        {
            throw KeyFileErrors.Unsupported("The type of the key", "RSA with more than two primes");
        }

        ReadOnlyMemory<byte> modulus = ReadUnsigned(key);
        ReadOnlyMemory<byte> exponent = ReadUnsigned(key);
        ReadOnlyMemory<byte> d = ReadUnsigned(key);
        ReadOnlyMemory<byte> p = ReadUnsigned(key);
        ReadOnlyMemory<byte> q = ReadUnsigned(key);

        // d mod (p - 1) and d mod (q - 1), which SshPrivateKeyRsa works out from the others for every format.
        ReadUnsigned(key);
        ReadUnsigned(key);
        ReadOnlyMemory<byte> inverseQ = ReadUnsigned(key);
        key.ThrowIfNotEmpty();
        if (publicHalf.Length > 0)
        {
            AsnReader copy = OpenSequence(publicHalf);
            if (
                !ReadUnsigned(copy).Span.SequenceEqual(modulus.Span)
                || !ReadUnsigned(copy).Span.SequenceEqual(exponent.Span)
                || copy.HasData
            )
            {
                throw HalvesDiffer();
            }
        }

        return SshPrivateKey.FromRsa(modulus.Span, exponent.Span, d.Span, p.Span, q.Span, inverseQ.Span, comment: "");
    }

    // `curve` and `publicHalf` are what stands around the structure in PKCS#8, null and empty when nothing does.
    public static SshPrivateKey ReadEc(ReadOnlyMemory<byte> der, SshCurve? curve, byte[] publicHalf)
    {
        AsnReader key = OpenSequence(der);
        ReadVersion(key, 1, 1);
        ReadOnlyMemory<byte> d = ReadOctets(key);
        if (IsNext(key, Tag0))
        {
            SshCurve named = ReadCurve(key.ReadSequence(Tag0));
            if (curve is not null && curve.Name != named.Name)
            {
                throw new AsnContentException("The key names two curves.");
            }

            curve = named;
        }

        byte[] point = publicHalf;
        if (IsNext(key, Tag1))
        {
            AsnReader wrapped = key.ReadSequence(Tag1);
            point = ReadBits(wrapped, Asn1Tag.PrimitiveBitString);
            wrapped.ThrowIfNotEmpty();
        }

        key.ThrowIfNotEmpty();
        if (curve is null)
        {
            throw new AsnContentException("The key does not name its curve.");
        }

        if (publicHalf.Length > 0 && !point.AsSpan().SequenceEqual(publicHalf))
        {
            throw HalvesDiffer();
        }

        return SshPrivateKey.FromEcdsa(curve, point, d.Span, comment: "");
    }

    // A string in pieces, which the basic rules allow and no writer of keys makes, would have to be put together in an array.
    public static ReadOnlyMemory<byte> ReadOctets(AsnReader reader) =>
        reader.TryReadPrimitiveOctetString(out ReadOnlyMemory<byte> octets)
            ? octets
            : throw new AsnContentException("An octet string is in pieces.");

    // The one structure that the bytes hold.
    public static AsnReader OpenSequence(ReadOnlyMemory<byte> der)
    {
        var reader = new AsnReader(der, AsnEncodingRules.BER);
        AsnReader sequence = reader.ReadSequence();
        reader.ThrowIfNotEmpty();
        return sequence;
    }

    public static bool IsNext(AsnReader reader, Asn1Tag tag) => reader.HasData && reader.PeekTag().HasSameClassAndValue(tag);

    // RFC 8410: the seed is an octet string inside the one that a key of any type is put in.
    private static SshPrivateKey ReadEd25519(ReadOnlyMemory<byte> der, byte[] publicHalf)
    {
        var reader = new AsnReader(der, AsnEncodingRules.BER);
        ReadOnlyMemory<byte> seed = ReadOctets(reader);
        reader.ThrowIfNotEmpty();
        if (seed.Length != Ed25519.SeedSize)
        {
            throw new AsnContentException("An Ed25519 key has 32 bytes.");
        }

        SshPrivateKey key = SshPrivateKey.FromEd25519(seed.Span, comment: "");
        if (publicHalf.Length == 0 || key.PublicKey.Blob.Span[^Ed25519.PublicKeySize..].SequenceEqual(publicHalf))
        {
            return key;
        }

        key.Dispose();
        throw HalvesDiffer();
    }

    private static int ReadVersion(AsnReader reader, int lowest, int highest) =>
        reader.TryReadInt32(out int version) && version >= lowest && version <= highest
            ? version
            : throw new AsnContentException("The structure is of a version that does not exist.");

    // A curve's identifier and nothing behind it. The other form spells the curve out in numbers, which a key for one of the
    // named curves does not need and which would have to be compared with them.
    private static SshCurve ReadCurve(AsnReader reader)
    {
        if (IsNext(reader, Asn1Tag.Sequence))
        {
            throw KeyFileErrors.Unsupported("The curve of the key", "explicit parameters");
        }

        string oid = reader.ReadObjectIdentifier();
        reader.ThrowIfNotEmpty();
        return oid switch
        {
            KeyFileOids.NistP256 => SshCurve.NistP256,
            KeyFileOids.NistP384 => SshCurve.NistP384,
            KeyFileOids.NistP521 => SshCurve.NistP521,
            _ => throw KeyFileErrors.Unsupported("The curve of the key", KeyFileOids.NameOf(oid)),
        };
    }

    // A public half, which may be copied.
    private static byte[] ReadBits(AsnReader reader, Asn1Tag tag)
    {
        byte[] bits = reader.ReadBitString(out int unused, tag);
        return unused == 0 && bits.Length > 0
            ? bits
            : throw new AsnContentException("The public half is empty or not a whole number of bytes.");
    }

    private static ReadOnlyMemory<byte> ReadUnsigned(AsnReader reader)
    {
        ReadOnlyMemory<byte> number = reader.ReadIntegerBytes();
        return number.Span[0] < 0x80 ? number : throw new AsnContentException("A number of the key is negative.");
    }

    private static SshKeyException HalvesDiffer() =>
        KeyFileErrors.Malformed("The key file holds a public half that is not the one of its private half.");
}
