namespace Darkraise.Pdf.Signatures.Cms;

/// <summary>The names of what signed messages are made of.</summary>
internal static class CmsOids
{
    internal const string Data = "1.2.840.113549.1.7.1",
        SignedData = "1.2.840.113549.1.7.2",
        TimestampInfo = "1.2.840.113549.1.9.16.1.4",
        ContentType = "1.2.840.113549.1.9.3",
        MessageDigest = "1.2.840.113549.1.9.4",
        SigningTime = "1.2.840.113549.1.9.5",
        SigningCertificate = "1.2.840.113549.1.9.16.2.12",
        SigningCertificateV2 = "1.2.840.113549.1.9.16.2.47",
        TimestampToken = "1.2.840.113549.1.9.16.2.14",
        TimestampPurpose = "1.3.6.1.5.5.7.3.8",
        Rsa = "1.2.840.113549.1.1.1",
        RsaPss = "1.2.840.113549.1.1.10",
        MaskGeneration1 = "1.2.840.113549.1.1.8",
        EcPrefix = "1.2.840.10045.",
        Ec = EcPrefix + "2.1",
        Sha1 = "1.3.14.3.2.26",
        Sha256 = "2.16.840.1.101.3.4.2.1",
        Sha384 = "2.16.840.1.101.3.4.2.2",
        Sha512 = "2.16.840.1.101.3.4.2.3";
}
