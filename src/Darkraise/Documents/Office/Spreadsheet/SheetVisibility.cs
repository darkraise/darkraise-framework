namespace Darkraise.Documents.Office.Spreadsheet;

/// <summary>Whether a sheet is shown.</summary>
public enum SheetVisibility
{
    /// <summary>It is.</summary>
    Visible,

    /// <summary>It is not, but the reader can show it.</summary>
    Hidden,

    /// <summary>It is not, and only a program can show it.</summary>
    VeryHidden,
}
