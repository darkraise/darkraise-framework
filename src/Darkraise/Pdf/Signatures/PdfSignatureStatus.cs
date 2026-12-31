namespace Darkraise.Pdf.Signatures;

/// <summary>Whether what a signature covers is what was signed. It does not say who signed.</summary>
public enum PdfSignatureStatus
{
    /// <summary>It is, and the key of the certificate signed it.</summary>
    Intact,

    /// <summary>The bytes are others than those that were signed.</summary>
    Changed,

    /// <summary>The signature is not one of the certificate's key.</summary>
    Forged,

    /// <summary>The signature cannot be read, or lacks its certificate.</summary>
    Damaged,

    /// <summary>The signature is of a kind that is not known.</summary>
    Unsupported,
}
