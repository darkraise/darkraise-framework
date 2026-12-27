using System.Security.Cryptography.X509Certificates;

namespace Darkraise.Pdf.Signatures;

/// <summary>What an authority says about when a signature was there.</summary>
/// <param name="Time">The time.</param>
/// <param name="Status">Whether the authority signed it for this signature.</param>
/// <param name="Authority">The authority's certificate; null when it is not there.</param>
/// <param name="ChainStatus">What is wrong with that certificate; <see cref="X509ChainStatusFlags.NoError"/> when it is trusted.</param>
public sealed record PdfTimestamp(
    DateTimeOffset Time,
    PdfSignatureStatus Status,
    X509Certificate2? Authority,
    X509ChainStatusFlags ChainStatus
);
