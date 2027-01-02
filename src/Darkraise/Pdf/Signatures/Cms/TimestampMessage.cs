using System.Formats.Asn1;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Darkraise.Imaging;

namespace Darkraise.Pdf.Signatures.Cms;

/// <summary>What a time authority says about a digest: that it was there at a time (RFC 3161).</summary>
internal sealed class TimestampMessage
{
    private readonly string _digestOid;
    private readonly byte[] _digest;

    private TimestampMessage(SignedMessage message)
    {
        Message = message;
        AsnReader info = new AsnReader(message.Content, AsnEncodingRules.BER).ReadSequence();
        info.ReadInteger();
        info.ReadObjectIdentifier();
        AsnReader imprint = info.ReadSequence();
        _digestOid = CmsAlgorithm.Read(imprint).Oid;
        _digest = imprint.ReadOctetString();
        info.ReadInteger();
        Time = info.ReadGeneralizedTime();
        while (info.HasData && !info.PeekTag().HasSameClassAndValue(Asn1Tag.Integer))
            info.ReadEncodedValue();
        Nonce = info.HasData ? info.ReadIntegerBytes().ToArray() : null;
    }

    internal SignedMessage Message { get; }

    internal DateTimeOffset Time { get; }

    internal byte[]? Nonce { get; }

    /// <summary>The weakest digest that it rests on.</summary>
    internal HashAlgorithmName? WeakestDigest =>
        Message.WeakestDigest is { } digest ? CmsAlgorithms.GetWeaker(digest, CmsAlgorithms.FindDigest(_digestOid)) : null;

    internal static TimestampMessage Read(ReadOnlyMemory<byte> bytes)
    {
        SignedMessage message = SignedMessage.Read(bytes);
        if (message.ContentType != CmsOids.TimestampInfo || message.Content is null)
            throw new MalformedFileException("A time stamp of the PDF file says no time.");
        return SignedMessage.Guard(() => new TimestampMessage(message));
    }

    /// <summary>Checks the authority's signature, and that it is about the content.</summary>
    internal CmsResult Verify(IncrementalMessage content)
    {
        if (CmsAlgorithms.FindDigest(_digestOid) is not { } digest)
            return CmsResult.Unsupported;
        if (!CryptographicOperations.FixedTimeEquals(content.GetDigest(digest), _digest))
            return CmsResult.OtherContent;
        CmsResult result = Message.Verify(IncrementalMessage.FromBytes(Message.Content!));
        return result == CmsResult.Valid && !IsForTime(Message.Signer!) ? CmsResult.OtherSignature : result;
    }

    /// <summary>Writes what an authority is asked.</summary>
    internal static byte[] WriteRequest(HashAlgorithmName name, ReadOnlySpan<byte> digest, ReadOnlySpan<byte> nonce)
    {
        var writer = new AsnWriter(AsnEncodingRules.DER);
        using (writer.PushSequence())
        {
            writer.WriteInteger(1);
            using (writer.PushSequence())
            {
                CmsAlgorithm.Write(writer, CmsAlgorithms.GetOid(name));
                writer.WriteOctetString(digest);
            }

            ReadOnlySpan<byte> number = nonce.TrimStart((byte)0);
            writer.WriteIntegerUnsigned(number.IsEmpty ? [0] : number);
            writer.WriteBoolean(true);
        }

        return writer.Encode();
    }

    /// <summary>Takes the message out of an authority's answer, and checks that it is about what was asked.</summary>
    internal static byte[] ReadAnswer(
        ReadOnlyMemory<byte> answer,
        HashAlgorithmName name,
        byte[] digest,
        ReadOnlySpan<byte> nonce
    )
    {
        ReadOnlyMemory<byte> token = SignedMessage.Guard(() =>
        {
            AsnReader reader = new AsnReader(answer, AsnEncodingRules.BER).ReadSequence();
            AsnReader status = reader.ReadSequence();
            // Granted, or granted with changes.
            if (!status.TryReadInt32(out int code) || code is not (0 or 1) || !reader.HasData)
                throw new InvalidOperationException($"The time authority refused with status {code}.");
            return reader.ReadEncodedValue();
        });
        TimestampMessage stamp = Read(token);
        ReadOnlySpan<byte> expected = nonce.TrimStart((byte)0);
        if (stamp.Nonce is { } own && !own.AsSpan().TrimStart((byte)0).SequenceEqual(expected))
            throw new InvalidOperationException("The time authority answered another request.");
        CmsResult result = stamp.Verify(new IncrementalMessage(other => other == name ? digest : []));
        return result == CmsResult.Valid
            ? token.ToArray()
            : throw new InvalidOperationException($"The time authority's answer is not valid: {result}.");
    }

    // RFC 3161, 2.3: a key that signs times signs nothing else.
    private static bool IsForTime(X509Certificate2 signer) =>
        signer.Extensions.OfType<X509EnhancedKeyUsageExtension>().FirstOrDefault() is { } usage
        && usage.EnhancedKeyUsages.Cast<Oid>().Any(oid => oid.Value == CmsOids.TimestampPurpose);
}
