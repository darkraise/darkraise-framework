namespace Darkraise.Pdf.Signatures;

/// <summary>How much of the file a signature covers.</summary>
public enum PdfSignatureCoverage
{
    /// <summary>All of it.</summary>
    File,

    /// <summary>All that was there when it was made; something was added after it.</summary>
    Revision,

    /// <summary>
    /// Less than what was there, or it is not certain that what the document shows as signed is what was. Such a signature
    /// says nothing about the document.
    /// </summary>
    Part,
}
