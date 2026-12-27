using System.Formats.Asn1;
using System.Numerics;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Darkraise.Imaging;

namespace Darkraise.Pdf.Signatures.Cms;

/// <summary>What a check of a message gave.</summary>
internal enum CmsResult
{
    /// <summary>The signature is one over the content.</summary>
    Valid,

    /// <summary>The content is another than the one that was signed.</summary>
    OtherContent,

    /// <summary>The signature is none of its signer's key.</summary>
    OtherSignature,

    /// <summary>The message does not have the signer's certificate.</summary>
    NoCertificate,

    /// <summary>The signature is of a kind that is not known.</summary>
    Unsupported,
}

/// <summary>A signed message with its first signer (RFC 5652).</summary>
internal sealed class SignedMessage
{
    private const int MostCertificates = 64;

    private static readonly Asn1Tag s_first = new(TagClass.ContextSpecific, 0);
    private static readonly Asn1Tag s_second = new(TagClass.ContextSpecific, 1);

    private readonly CmsAlgorithm _algorithm;
    private readonly ReadOnlyMemory<byte> _signed;
    private readonly Dictionary<string, ReadOnlyMemory<byte>> _attributes = [];
    private readonly Dictionary<string, ReadOnlyMemory<byte>> _added = [];

    private SignedMessage(ReadOnlyMemory<byte> bytes)
    {
        AsnReader outer = new AsnReader(bytes, AsnEncodingRules.BER).ReadSequence();
        Require(outer.ReadObjectIdentifier() == CmsOids.SignedData, "is no signed message");
        AsnReader message = outer.ReadSequence(s_first).ReadSequence();
        message.ReadInteger();
        message.ReadSetOf();
        AsnReader content = message.ReadSequence();
        ContentType = content.ReadObjectIdentifier();
        if (content.HasData)
        {
            AsnReader held = content.ReadSequence(s_first);
            Content = held.PeekTag().HasSameClassAndValue(Asn1Tag.PrimitiveOctetString)
                ? held.ReadOctetString()
                : held.ReadEncodedValue().ToArray();
        }

        if (message.HasData && message.PeekTag().HasSameClassAndValue(s_first))
            ReadCertificates(message.ReadSetOf(s_first));
        if (message.HasData && message.PeekTag().HasSameClassAndValue(s_second))
            message.ReadSetOf(s_second);

        AsnReader signers = message.ReadSetOf();
        Require(signers.HasData, "has no signer");
        AsnReader signer = signers.ReadSequence();
        signer.ReadInteger();
        Signer = FindSigner(signer);
        DigestOid = CmsAlgorithm.Read(signer).Oid;
        if (signer.PeekTag().HasSameClassAndValue(s_first))
        {
            _signed = signer.PeekEncodedValue();
            ReadAttributes(signer.ReadSetOf(s_first), _attributes);
        }

        _algorithm = CmsAlgorithm.Read(signer);
        Signature = signer.ReadOctetString();
        if (signer.HasData && signer.PeekTag().HasSameClassAndValue(s_second))
            ReadAttributes(signer.ReadSetOf(s_second), _added);
    }

    /// <summary>What kind of content was signed.</summary>
    internal string ContentType { get; }

    /// <summary>The content, when the message has it with it.</summary>
    internal byte[]? Content { get; }

    /// <summary>The certificates that the message has with it.</summary>
    internal List<X509Certificate2> Certificates { get; } = [];

    /// <summary>The certificate of the signer; null when the message does not have it.</summary>
    internal X509Certificate2? Signer { get; }

    internal string DigestOid { get; }

    internal HashAlgorithmName? Digest => CmsAlgorithms.FindDigest(DigestOid);

    /// <summary>The weakest digest that the signature rests on.</summary>
    internal HashAlgorithmName? WeakestDigest =>
        Digest is { } digest
            ? Guard<HashAlgorithmName?>(() => CmsAlgorithms.GetWeaker(digest, CmsAlgorithms.FindSigned(_algorithm, digest)))
            : null;

    internal byte[] Signature { get; }

    /// <summary>When the signer says to have signed.</summary>
    internal DateTimeOffset? SigningTime
    {
        get
        {
            if (!_attributes.TryGetValue(CmsOids.SigningTime, out ReadOnlyMemory<byte> value))
                return null;
            var reader = new AsnReader(value, AsnEncodingRules.BER);
            return reader.PeekTag().HasSameClassAndValue(Asn1Tag.UtcTime) ? reader.ReadUtcTime() : reader.ReadGeneralizedTime();
        }
    }

    /// <summary>The message of a time authority about the signature.</summary>
    internal ReadOnlyMemory<byte>? Timestamp =>
        _added.TryGetValue(CmsOids.TimestampToken, out ReadOnlyMemory<byte> value) ? value : (ReadOnlyMemory<byte>?)null;

    /// <summary>Reads a message, after which other bytes may follow.</summary>
    /// <exception cref="MalformedFileException">It is damaged.</exception>
    internal static SignedMessage Read(ReadOnlyMemory<byte> bytes) =>
        Guard(() =>
        {
            AsnDecoder.ReadEncodedValue(bytes.Span, AsnEncodingRules.BER, out _, out _, out int length);
            return new SignedMessage(bytes[..length]);
        });

    /// <summary>Does what reads such a message, and gives its failures as those of a file.</summary>
    internal static T Guard<T>(Func<T> read)
    {
        try
        {
            return read();
        }
        catch (Exception error) when (error is AsnContentException or CryptographicException or ArgumentException)
        {
            throw new MalformedFileException("A signature of the PDF file is damaged.", error);
        }
    }

    /// <summary>Checks the message against the content.</summary>
    internal CmsResult Verify(IncrementalMessage content) =>
        Guard(() =>
        {
            if (Signer is null)
                return CmsResult.NoCertificate;
            if (Digest is not { } digest)
                return CmsResult.Unsupported;
            if (_signed.IsEmpty)
                return ToResult(CmsAlgorithms.Verify(Signer, _algorithm, digest, content, Signature));
            if (!_attributes.TryGetValue(CmsOids.MessageDigest, out ReadOnlyMemory<byte> written) || !NamesContent())
                return CmsResult.OtherContent;
            byte[] expected = new AsnReader(written, AsnEncodingRules.BER).ReadOctetString();
            if (!CryptographicOperations.FixedTimeEquals(expected, content.GetDigest(digest)))
                return CmsResult.OtherContent;
            if (!NamesSigner())
                return CmsResult.OtherSignature;
            // What is signed is the set in its shortest form, which few messages do not have already.
            byte[] signed = _signed.ToArray();
            signed[0] = 0x31;
            bool? isValid = CmsAlgorithms.Verify(Signer, _algorithm, digest, IncrementalMessage.FromBytes(signed), Signature);
            if (isValid == false && Normalize(signed) is { } other && !other.AsSpan().SequenceEqual(signed))
                isValid = CmsAlgorithms.Verify(Signer, _algorithm, digest, IncrementalMessage.FromBytes(other), Signature);
            return ToResult(isValid);
        });

    private static CmsResult ToResult(bool? isValid) =>
        isValid switch
        {
            null => CmsResult.Unsupported,
            true => CmsResult.Valid,
            false => CmsResult.OtherSignature,
        };

    // The kind of content is signed too, so that one cannot be taken for another.
    private bool NamesContent() =>
        _attributes.TryGetValue(CmsOids.ContentType, out ReadOnlyMemory<byte> kind)
        && new AsnReader(kind, AsnEncodingRules.BER).ReadObjectIdentifier() == ContentType;

    // A message may say which certificate it means, so that no other of the same key can be put in its place.
    private bool NamesSigner()
    {
        bool isSecond = _attributes.TryGetValue(CmsOids.SigningCertificateV2, out ReadOnlyMemory<byte> value);
        if (!isSecond && !_attributes.TryGetValue(CmsOids.SigningCertificate, out value))
            return true;
        AsnReader first = new AsnReader(value, AsnEncodingRules.BER).ReadSequence().ReadSequence().ReadSequence();
        HashAlgorithmName? digest = isSecond ? HashAlgorithmName.SHA256 : HashAlgorithmName.SHA1;
        if (isSecond && first.PeekTag().HasSameClassAndValue(Asn1Tag.Sequence))
            digest = CmsAlgorithms.FindDigest(CmsAlgorithm.Read(first).Oid);
        return digest is { } name && first.ReadOctetString().AsSpan().SequenceEqual(Signer!.GetCertHash(name));
    }

    private static byte[] Normalize(byte[] signed)
    {
        var writer = new AsnWriter(AsnEncodingRules.DER);
        AsnReader set = new AsnReader(
            signed,
            AsnEncodingRules.BER,
            new AsnReaderOptions { SkipSetSortOrderVerification = true }
        ).ReadSetOf();
        using (writer.PushSetOf())
        {
            while (set.HasData)
            {
                AsnReader attribute = set.ReadSequence();
                using (writer.PushSequence())
                {
                    writer.WriteObjectIdentifier(attribute.ReadObjectIdentifier());
                    AsnReader values = attribute.ReadSetOf();
                    using (writer.PushSetOf())
                    {
                        while (values.HasData)
                            writer.WriteEncodedValue(values.ReadEncodedValue().Span);
                    }
                }
            }
        }

        return writer.Encode();
    }

    private void ReadCertificates(AsnReader certificates)
    {
        while (certificates.HasData)
        {
            Require(Certificates.Count < MostCertificates, $"has more than {MostCertificates} certificates");
            bool isPlain = certificates.PeekTag().HasSameClassAndValue(Asn1Tag.Sequence);
            ReadOnlyMemory<byte> one = certificates.ReadEncodedValue();
            if (isPlain)
                Certificates.Add(X509CertificateLoader.LoadCertificate(one.Span));
        }
    }

    private X509Certificate2? FindSigner(AsnReader signer)
    {
        if (signer.PeekTag().HasSameClassAndValue(s_first))
        {
            byte[] key = signer.ReadOctetString(s_first);
            return Certificates.Find(one =>
                one.Extensions.OfType<X509SubjectKeyIdentifierExtension>()
                    .FirstOrDefault()
                    ?.SubjectKeyIdentifierBytes.Span.SequenceEqual(key) == true
            );
        }

        AsnReader names = signer.ReadSequence();
        ReadOnlyMemory<byte> issuer = names.ReadEncodedValue();
        BigInteger number = names.ReadInteger();
        return Certificates.Find(one =>
            one.IssuerName.RawData.AsSpan().SequenceEqual(issuer.Span)
            && new BigInteger(one.SerialNumberBytes.Span, isUnsigned: false, isBigEndian: true) == number
        );
    }

    private static void ReadAttributes(AsnReader attributes, Dictionary<string, ReadOnlyMemory<byte>> all)
    {
        while (attributes.HasData)
        {
            AsnReader attribute = attributes.ReadSequence();
            string oid = attribute.ReadObjectIdentifier();
            AsnReader values = attribute.ReadSetOf();
            // One that is there twice could be read in two ways.
            Require(all.TryAdd(oid, values.HasData ? values.ReadEncodedValue() : default), "has an attribute twice");
        }
    }

    private static void Require(bool isTrue, string what)
    {
        if (!isTrue)
            throw new MalformedFileException($"A signature of the PDF file {what}.");
    }
}
