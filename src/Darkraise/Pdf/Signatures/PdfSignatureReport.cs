using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Darkraise.Pdf.Signatures;

/// <summary>What is known about a signature.</summary>
/// <remarks>
/// No part of it is enough alone. A document is as it was signed by someone who is trusted when <see cref="Status"/> is
/// <see cref="PdfSignatureStatus.Intact"/>, <see cref="Coverage"/> is not <see cref="PdfSignatureCoverage.Part"/>,
/// <see cref="LaterChanges"/> has nothing the host does not accept, and <see cref="ChainStatus"/> is
/// <see cref="X509ChainStatusFlags.NoError"/>. Fields and notes that were added later may lie over what a page shows.
/// </remarks>
public sealed record PdfSignatureReport
{
    /// <summary>Whether what it covers is what was signed.</summary>
    public PdfSignatureStatus Status { get; init; }

    /// <summary>How much of the file it covers.</summary>
    public PdfSignatureCoverage Coverage { get; init; }

    /// <summary>What was changed after it.</summary>
    public PdfLaterChanges LaterChanges { get; init; }

    /// <summary>The certificate of who signed; null when it is not there.</summary>
    public X509Certificate2? Signer { get; init; }

    /// <summary>The certificates that came with it.</summary>
    public IReadOnlyList<X509Certificate2> Certificates { get; init; } = [];

    /// <summary>
    /// What is wrong with the signer's certificate; <see cref="X509ChainStatusFlags.NoError"/> when it is trusted. What it may
    /// be used for is not looked at.
    /// </summary>
    public X509ChainStatusFlags ChainStatus { get; init; }

    /// <summary>The weakest digest that it rests on; null when it is not known. MD5 and SHA-1 can be forged.</summary>
    public HashAlgorithmName? Digest { get; init; }

    /// <summary>What an authority says about when it was made; null when there is nothing.</summary>
    public PdfTimestamp? Timestamp { get; init; }
}
