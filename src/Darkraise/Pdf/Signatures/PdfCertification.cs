namespace Darkraise.Pdf.Signatures;

/// <summary>What the first signature of a document allows to be changed after it. Other changes end it.</summary>
public enum PdfCertification
{
    /// <summary>Nothing.</summary>
    NoChanges = 1,

    /// <summary>Filling the form, and signing.</summary>
    FormFilling = 2,

    /// <summary>Filling the form, signing, and notes.</summary>
    FormFillingAndNotes = 3,
}
