namespace Darkraise.Documents.Office;

/// <summary>What an Office file holds.</summary>
public enum OfficeKind
{
    /// <summary>Something else, for example a drawing of Visio.</summary>
    Other,

    /// <summary>A text (Word).</summary>
    Document,

    /// <summary>Tables (Excel).</summary>
    Workbook,

    /// <summary>Slides (PowerPoint).</summary>
    Presentation,
}
