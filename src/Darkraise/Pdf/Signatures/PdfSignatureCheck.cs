using System.Security.Cryptography.X509Certificates;

namespace Darkraise.Pdf.Signatures;

/// <summary>How the certificates of a signature are checked.</summary>
public sealed record PdfSignatureCheck
{
    /// <summary>The only roots that are trusted; null for those of the system.</summary>
    public X509Certificate2Collection? TrustedRoots { get; init; }

    /// <summary>
    /// Whether certificates that are missing are fetched and revoked ones asked for, from addresses the certificates name:
    /// false unless set, because the file then decides who is asked.
    /// </summary>
    public bool IsOnline { get; init; }

    /// <summary>
    /// When the certificates have to be valid; null for the time of a trusted time stamp, or now when there is none.
    /// </summary>
    public DateTimeOffset? Time { get; init; }
}
