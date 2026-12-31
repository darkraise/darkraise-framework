namespace Darkraise.Documents.Office.Spreadsheet;

/// <summary>A note on a cell.</summary>
/// <param name="Cell">The cell.</param>
/// <param name="Text">What it says.</param>
/// <param name="Author">Who wrote it.</param>
public sealed record SheetNote(CellAddress Cell, string Text, string Author = "");
