namespace Darkraise.Pdf;

/// <summary>
/// What the author of an encrypted file allows someone who opens it with the user's password. The file only asks for it:
/// a program that shows PDF files honours it, and nothing here enforces it.
/// </summary>
[Flags]
public enum PdfPermissions
{
    /// <summary>Nothing but to look at it.</summary>
    None = 0,

    /// <summary>Print it, in low quality unless <see cref="PrintInHighQuality"/> is allowed too.</summary>
    Print = 1 << 2,

    /// <summary>Change it in ways the other permissions do not name.</summary>
    Modify = 1 << 3,

    /// <summary>Copy its text and pictures.</summary>
    Copy = 1 << 4,

    /// <summary>Add and change annotations, and fill in its form.</summary>
    Annotate = 1 << 5,

    /// <summary>Fill in its form, even without <see cref="Annotate"/>.</summary>
    FillForms = 1 << 8,

    /// <summary>Read its text for people who cannot see it.</summary>
    ReadAloud = 1 << 9,

    /// <summary>Insert, rotate and delete pages, even without <see cref="Modify"/>.</summary>
    Assemble = 1 << 10,

    /// <summary>Print it as well as the printer can.</summary>
    PrintInHighQuality = 1 << 11,

    /// <summary>Everything, as for the owner and for a file that is not encrypted.</summary>
    All = Print | Modify | Copy | Annotate | FillForms | ReadAloud | Assemble | PrintInHighQuality,
}
