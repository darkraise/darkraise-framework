using System.Security.Cryptography;
using Darkraise.Imaging.Primitives;
using Darkraise.Pdf.Writing;

namespace Darkraise.Pdf.Signatures;

/// <summary>How a file is signed (PAdES, ETSI EN 319 142-1).</summary>
public sealed record PdfSigning
{
    /// <summary>Who signs; null to add only the time stamp of an authority to the document.</summary>
    public PdfSigner? Signer { get; init; }

    /// <summary>
    /// Asks a time authority (RFC 3161): it gets the bytes of a request, sends them on as
    /// <c>application/timestamp-query</c>, and gives back the bytes of the answer. Null for no time stamp.
    /// </summary>
    public Func<byte[], byte[]>? TimeAuthority { get; init; }

    /// <summary>
    /// The field that gets the signature, which is one of the document's form without a signature, or a new one; null for a new
    /// one of any name.
    /// </summary>
    public string? FieldName { get; init; }

    /// <summary>The signer's name, for people to read; null to leave it out.</summary>
    public string? Name { get; init; }

    /// <summary>Why it is signed; null to leave it out.</summary>
    public string? Reason { get; init; }

    /// <summary>Where it is signed; null to leave it out.</summary>
    public string? Location { get; init; }

    /// <summary>How to reach the signer; null to leave it out.</summary>
    public string? ContactInfo { get; init; }

    /// <summary>When it is signed, as the signer says; null to leave it out.</summary>
    public DateTimeOffset? Time { get; init; }

    /// <summary>
    /// What may be changed later without an end to the signature; null to leave it open. Only the first signature of a
    /// document can say it.
    /// </summary>
    public PdfCertification? Certification { get; init; }

    /// <summary>The page, from 0, that shows the signature, when <see cref="Area"/> is set.</summary>
    public int PageIndex { get; init; }

    /// <summary>
    /// The part of the page that shows a new field, in points from the page's upper left corner as it is shown; null for a
    /// signature that is not seen.
    /// </summary>
    public RectD? Area { get; init; }

    /// <summary>
    /// Draws how the signature looks, on a page of the size of its field; null for nothing. A document that is signed already
    /// is better drawn on here than on its pages, which its other signatures cover.
    /// </summary>
    public Action<PdfPageWriter>? Draw { get; init; }

    /// <summary>
    /// How many bytes the file keeps for the signature with its certificates and time stamp: 16 KiB, or 32 with a time stamp,
    /// unless set.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not from 1 KiB to 16 MiB.</exception>
    public int? ReservedBytes
    {
        get;
        init =>
            field = value is null or (>= 1024 and <= 1 << 24)
                ? value
                : throw new ArgumentOutOfRangeException(nameof(value), value, "From 1 KiB to 16 MiB are kept.");
    }

    internal HashAlgorithmName Digest => Signer?.Digest ?? HashAlgorithmName.SHA256;

    internal byte[] Sign(byte[] digest) =>
        Signer is { } signer
            ? Cms.MessageSigner.Sign(
                signer,
                digest,
                TimeAuthority is null ? null : signature => Stamp(CryptographicOperations.HashData(Digest, signature))
            )
            : Stamp(digest);

    private byte[] Stamp(byte[] digest)
    {
        const int NonceBytes = 8;
        byte[] nonce = RandomNumberGenerator.GetBytes(NonceBytes);
        byte[] answer = TimeAuthority!(Cms.TimestampMessage.WriteRequest(Digest, digest, nonce));
        return Cms.TimestampMessage.ReadAnswer(answer, Digest, digest, nonce);
    }
}
