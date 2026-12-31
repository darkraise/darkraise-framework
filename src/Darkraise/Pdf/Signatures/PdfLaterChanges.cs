namespace Darkraise.Pdf.Signatures;

/// <summary>What was changed in a document after it was signed.</summary>
[Flags]
public enum PdfLaterChanges
{
    /// <summary>Nothing that is shown.</summary>
    None = 0,

    /// <summary>It was signed again, or got a time stamp.</summary>
    Signatures = 1,

    /// <summary>Its form was filled, or got other fields.</summary>
    Form = 1 << 1,

    /// <summary>Notes, links or the like were added, changed or taken away.</summary>
    Notes = 1 << 2,

    /// <summary>Anything else, such as its pages.</summary>
    Contents = 1 << 3,

    /// <summary>What was there before cannot be found out.</summary>
    Unknown = 1 << 4,
}
