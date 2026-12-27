namespace Darkraise.Pdf.Annotations;

/// <summary>What a note on a page is.</summary>
public enum PdfAnnotationKind
{
    /// <summary>None of the others.</summary>
    Other,

    /// <summary>A symbol whose text a program shows when it is clicked.</summary>
    Text,

    /// <summary>A link to a place or an address.</summary>
    Link,

    /// <summary>A text that lies on the page.</summary>
    FreeText,

    /// <summary>A line.</summary>
    Line,

    /// <summary>A rectangle.</summary>
    Square,

    /// <summary>An ellipse.</summary>
    Circle,

    /// <summary>A closed row of lines.</summary>
    Polygon,

    /// <summary>An open row of lines.</summary>
    PolyLine,

    /// <summary>A text that is marked with a colour.</summary>
    Highlight,

    /// <summary>A text that is underlined.</summary>
    Underline,

    /// <summary>A text that is underlined with a wave.</summary>
    Squiggly,

    /// <summary>A text that is struck out.</summary>
    StrikeOut,

    /// <summary>A place where text is missing.</summary>
    Caret,

    /// <summary>A stamp, which may show anything.</summary>
    Stamp,

    /// <summary>Strokes of a pen.</summary>
    Ink,

    /// <summary>A file that hangs on the page.</summary>
    FileAttachment,

    /// <summary>A part of the page that is to be blacked out, and is not yet.</summary>
    Redact,
}
