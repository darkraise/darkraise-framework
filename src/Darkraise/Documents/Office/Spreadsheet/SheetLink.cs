namespace Darkraise.Documents.Office.Spreadsheet;

/// <summary>A link on cells.</summary>
/// <param name="Range">The cells.</param>
/// <param name="Address">Where it leads: an address, or <c>#</c> with a place in the workbook, such as <c>#Sheet2!A1</c>.</param>
public sealed record SheetLink(CellRange Range, string Address);
