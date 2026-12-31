using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Darkraise.Pdf.Signatures;

/// <summary>What an authority says about when a signature was there.</summary>
/// <param name="Time">The time.</param>
/// <param name="Status">Whether the authority signed it for this signature.</param>
/// <param name="Digest">The weakest digest it rests on; null when it is not known. MD5 and SHA-1 can be forged.</param>
/// <param name="Authority">The authority's certificate; null when it is not there.</param>
/// <param name="ChainStatus">What is wrong with that certificate; <see cref="X509ChainStatusFlags.NoError"/> when it is trusted.</param>
public sealed record PdfTimestamp(
    DateTimeOffset Time,
    PdfSignatureStatus Status,
    HashAlgorithmName? Digest,
    X509Certificate2? Authority,
    X509ChainStatusFlags ChainStatus
);
