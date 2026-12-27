using System.Formats.Asn1;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Darkraise.Pdf.Signatures.Cms;

/// <summary>An algorithm with its parameters, as RFC 5280 names one.</summary>
internal readonly record struct CmsAlgorithm(string Oid, ReadOnlyMemory<byte> Parameters)
{
    internal static CmsAlgorithm Read(AsnReader reader)
    {
        AsnReader own = reader.ReadSequence();
        return new CmsAlgorithm(own.ReadObjectIdentifier(), own.HasData ? own.ReadEncodedValue() : default);
    }

    internal static void Write(AsnWriter writer, string oid, bool hasNull = false)
    {
        using (writer.PushSequence())
        {
            writer.WriteObjectIdentifier(oid);
            if (hasNull)
                writer.WriteNull();
        }
    }
}

/// <summary>What signatures are made and checked with.</summary>
internal static class CmsAlgorithms
{
    /// <summary>The digest of a name; null for one that is not known.</summary>
    internal static HashAlgorithmName? FindDigest(string oid) =>
        oid switch
        {
            "1.2.840.113549.2.5" => HashAlgorithmName.MD5,
            CmsOids.Sha1 => HashAlgorithmName.SHA1,
            CmsOids.Sha256 => HashAlgorithmName.SHA256,
            CmsOids.Sha384 => HashAlgorithmName.SHA384,
            CmsOids.Sha512 => HashAlgorithmName.SHA512,
            _ => null,
        };

    internal static string GetOid(HashAlgorithmName digest) =>
        digest.Name switch
        {
            "SHA256" => CmsOids.Sha256,
            "SHA384" => CmsOids.Sha384,
            "SHA512" => CmsOids.Sha512,
            _ => throw new ArgumentException($"Signatures are made with SHA-256, SHA-384 or SHA-512, not with {digest.Name}."),
        };

    /// <summary>The weaker of two digests, on which what both are used for rests.</summary>
    internal static HashAlgorithmName GetWeaker(HashAlgorithmName one, HashAlgorithmName? other)
    {
        return other is { } second && GetStrength(second) < GetStrength(one) ? second : one;

        static int GetStrength(HashAlgorithmName digest) =>
            digest == HashAlgorithmName.MD5 ? 0
            : digest == HashAlgorithmName.SHA1 ? 1
            : 2;
    }

    /// <summary>The digest that a signature is made over; null when its algorithm is not known.</summary>
    /// <param name="algorithm">What it was made with.</param>
    /// <param name="digest">The digest that the message names beside it.</param>
    internal static HashAlgorithmName? FindSigned(CmsAlgorithm algorithm, HashAlgorithmName digest) =>
        algorithm.Oid switch
        {
            CmsOids.Rsa or CmsOids.Ec => digest,
            CmsOids.RsaPss => ReadPss(algorithm.Parameters)?.Digest,
            "1.2.840.113549.1.1.4" => HashAlgorithmName.MD5,
            "1.2.840.113549.1.1.5" or "1.2.840.10045.4.1" => HashAlgorithmName.SHA1,
            "1.2.840.113549.1.1.11" or "1.2.840.10045.4.3.2" => HashAlgorithmName.SHA256,
            "1.2.840.113549.1.1.12" or "1.2.840.10045.4.3.3" => HashAlgorithmName.SHA384,
            "1.2.840.113549.1.1.13" or "1.2.840.10045.4.3.4" => HashAlgorithmName.SHA512,
            _ => null,
        };

    /// <summary>Checks a signature over a digest; null when its algorithm is not known.</summary>
    /// <param name="signer">The certificate whose key made it.</param>
    /// <param name="algorithm">What it was made with.</param>
    /// <param name="digest">The digest that the message names beside it.</param>
    /// <param name="message">What was signed.</param>
    /// <param name="signature">The signature.</param>
    internal static bool? Verify(
        X509Certificate2 signer,
        CmsAlgorithm algorithm,
        HashAlgorithmName digest,
        IncrementalMessage message,
        ReadOnlySpan<byte> signature
    )
    {
        if (FindSigned(algorithm, digest) is not { } signed)
            return null;
        byte[] hash = message.GetDigest(signed);
        if (algorithm.Oid == CmsOids.RsaPss)
        {
            int salt = ReadPss(algorithm.Parameters)!.Value.SaltLength;
            if (hash.Length == salt)
                return VerifyRsa(signer, hash, signed, RSASignaturePadding.Pss, signature);
            using RSA? key = GetKey(signer);
            return key is not null && PssSignature.Verify(key.ExportParameters(false), hash, signed, salt, signature);
        }

        if (!algorithm.Oid.StartsWith(CmsOids.EcPrefix, StringComparison.Ordinal))
            return VerifyRsa(signer, hash, signed, RSASignaturePadding.Pkcs1, signature);
        using ECDsa? curve = signer.GetECDsaPublicKey();
        return curve?.VerifyHash(hash, signature, DSASignatureFormat.Rfc3279DerSequence) ?? false;
    }

    private static bool VerifyRsa(
        X509Certificate2 signer,
        byte[] digest,
        HashAlgorithmName name,
        RSASignaturePadding padding,
        ReadOnlySpan<byte> signature
    )
    {
        using RSA? key = GetKey(signer);
        return key?.VerifyHash(digest, signature, name, padding) ?? false;
    }

    // A key that is for PSS alone has a name of its own, which the certificate class does not know.
    private static RSA? GetKey(X509Certificate2 signer)
    {
        if (signer.PublicKey.Oid.Value != CmsOids.RsaPss)
            return signer.GetRSAPublicKey();
        var key = RSA.Create();
        key.ImportRSAPublicKey(signer.PublicKey.EncodedKeyValue.RawData, out _);
        return key;
    }

    // RFC 4055: SHA-1 and 20 bytes of salt are what is meant when nothing is said.
    private static (HashAlgorithmName Digest, int SaltLength)? ReadPss(ReadOnlyMemory<byte> parameters)
    {
        HashAlgorithmName? digest = HashAlgorithmName.SHA1,
            mask = HashAlgorithmName.SHA1;
        int salt = 20;
        if (parameters.Length > 0)
        {
            AsnReader reader = new AsnReader(parameters, AsnEncodingRules.BER).ReadSequence();
            for (int tag = 0; tag <= 3; tag++)
            {
                var own = new Asn1Tag(TagClass.ContextSpecific, tag);
                if (!reader.HasData || !reader.PeekTag().HasSameClassAndValue(own))
                    continue;
                AsnReader value = reader.ReadSequence(own);
                switch (tag)
                {
                    case 0:
                        digest = FindDigest(CmsAlgorithm.Read(value).Oid);
                        break;
                    case 1:
                        CmsAlgorithm generation = CmsAlgorithm.Read(value);
                        mask =
                            generation.Oid == CmsOids.MaskGeneration1
                                ? FindDigest(CmsAlgorithm.Read(new AsnReader(generation.Parameters, AsnEncodingRules.BER)).Oid)
                                : null;
                        break;
                    case 2 when !value.TryReadInt32(out salt) || salt < 0:
                        return null;
                }
            }
        }

        return digest is { } one && one == mask ? (one, salt) : null;
    }
}

/// <summary>What was signed, or already its digest.</summary>
internal sealed class IncrementalMessage(Func<HashAlgorithmName, byte[]> getDigest)
{
    private readonly Dictionary<HashAlgorithmName, byte[]> _known = [];

    internal static IncrementalMessage FromBytes(ReadOnlyMemory<byte> bytes) =>
        new(name => CryptographicOperations.HashData(name, bytes.Span));

    internal byte[] GetDigest(HashAlgorithmName name)
    {
        if (!_known.TryGetValue(name, out byte[]? digest))
            _known.Add(name, digest = getDigest(name));
        return digest;
    }
}
