using System.Formats.Asn1;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Darkraise.Pdf.Signatures.Cms;

/// <summary>Makes signed messages, whose content is elsewhere (RFC 5652 with RFC 5035, as ETSI EN 319 122 asks).</summary>
internal static class MessageSigner
{
    private static readonly Asn1Tag s_first = new(TagClass.ContextSpecific, 0);
    private static readonly Asn1Tag s_second = new(TagClass.ContextSpecific, 1);

    /// <summary>Signs a digest.</summary>
    /// <param name="signer">The certificate and key.</param>
    /// <param name="digest">The digest of the content.</param>
    /// <param name="stamp">Gives a time authority's message about the signature; null for none.</param>
    internal static byte[] Sign(PdfSigner signer, ReadOnlySpan<byte> digest, Func<byte[], byte[]>? stamp)
    {
        byte[] attributes = WriteAttributes(signer, digest);
        byte[] signature = Sign(signer, attributes);
        string digestOid = CmsAlgorithms.GetOid(signer.Digest);
        var writer = new AsnWriter(AsnEncodingRules.DER);
        using (writer.PushSequence())
        {
            writer.WriteObjectIdentifier(CmsOids.SignedData);
            using (writer.PushSequence(s_first))
            using (writer.PushSequence())
            {
                writer.WriteInteger(1);
                using (writer.PushSetOf())
                    CmsAlgorithm.Write(writer, digestOid);
                using (writer.PushSequence())
                    writer.WriteObjectIdentifier(CmsOids.Data);
                using (writer.PushSetOf(s_first))
                {
                    foreach (X509Certificate2 one in signer.Chain.Prepend(signer.Certificate).DistinctBy(one => one.Thumbprint))
                        writer.WriteEncodedValue(one.RawData);
                }

                using (writer.PushSetOf())
                using (writer.PushSequence())
                {
                    writer.WriteInteger(1);
                    using (writer.PushSequence())
                    {
                        writer.WriteEncodedValue(signer.Certificate.IssuerName.RawData);
                        writer.WriteInteger(signer.Certificate.SerialNumberBytes.Span);
                    }

                    CmsAlgorithm.Write(writer, digestOid);
                    attributes[0] = 0xA0;
                    writer.WriteEncodedValue(attributes);
                    WriteAlgorithm(writer, signer);
                    writer.WriteOctetString(signature);
                    if (stamp?.Invoke(signature) is { } token)
                    {
                        using (writer.PushSetOf(s_second))
                        using (writer.PushSequence())
                        {
                            writer.WriteObjectIdentifier(CmsOids.TimestampToken);
                            using (writer.PushSetOf())
                                writer.WriteEncodedValue(token);
                        }
                    }
                }
            }
        }

        return writer.Encode();
    }

    private static byte[] WriteAttributes(PdfSigner signer, ReadOnlySpan<byte> digest)
    {
        var writer = new AsnWriter(AsnEncodingRules.DER);
        using (writer.PushSetOf())
        {
            using (writer.PushSequence())
            {
                writer.WriteObjectIdentifier(CmsOids.ContentType);
                using (writer.PushSetOf())
                    writer.WriteObjectIdentifier(CmsOids.Data);
            }

            using (writer.PushSequence())
            {
                writer.WriteObjectIdentifier(CmsOids.MessageDigest);
                using (writer.PushSetOf())
                    writer.WriteOctetString(digest);
            }

            using (writer.PushSequence())
            {
                writer.WriteObjectIdentifier(CmsOids.SigningCertificateV2);
                using (writer.PushSetOf())
                using (writer.PushSequence())
                using (writer.PushSequence())
                using (writer.PushSequence())
                {
                    // SHA-256 is what is meant when no digest is named.
                    if (signer.Digest != HashAlgorithmName.SHA256)
                        CmsAlgorithm.Write(writer, CmsAlgorithms.GetOid(signer.Digest));
                    writer.WriteOctetString(signer.Certificate.GetCertHash(signer.Digest));
                }
            }
        }

        return writer.Encode();
    }

    private static byte[] Sign(PdfSigner signer, byte[] attributes) =>
        signer.Key switch
        {
            RSA rsa => rsa.SignData(
                attributes,
                signer.Digest,
                signer.UsesPss ? RSASignaturePadding.Pss : RSASignaturePadding.Pkcs1
            ),
            var key => ((ECDsa)key).SignData(attributes, signer.Digest, DSASignatureFormat.Rfc3279DerSequence),
        };

    private static void WriteAlgorithm(AsnWriter writer, PdfSigner signer)
    {
        string digest = CmsAlgorithms.GetOid(signer.Digest);
        if (signer.Key is ECDsa)
        {
            CmsAlgorithm.Write(
                writer,
                digest switch
                {
                    CmsOids.Sha256 => "1.2.840.10045.4.3.2",
                    CmsOids.Sha384 => "1.2.840.10045.4.3.3",
                    _ => "1.2.840.10045.4.3.4",
                }
            );
            return;
        }

        if (!signer.UsesPss)
        {
            CmsAlgorithm.Write(writer, CmsOids.Rsa, hasNull: true);
            return;
        }

        using (writer.PushSequence())
        {
            writer.WriteObjectIdentifier(CmsOids.RsaPss);
            using (writer.PushSequence())
            {
                using (writer.PushSequence(s_first))
                    CmsAlgorithm.Write(writer, digest);
                using (writer.PushSequence(s_second))
                using (writer.PushSequence())
                {
                    writer.WriteObjectIdentifier(CmsOids.MaskGeneration1);
                    CmsAlgorithm.Write(writer, digest);
                }

                using (writer.PushSequence(new Asn1Tag(TagClass.ContextSpecific, 2)))
                    writer.WriteInteger(CryptographicOperations.HashData(signer.Digest, []).Length);
            }
        }
    }
}
