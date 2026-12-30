namespace Darkraise.Documents.Office.Spreadsheet;

/// <summary>A name for cells or a formula.</summary>
/// <param name="Name">The name.</param>
/// <param name="Formula">What it stands for, for example <c>Sheet1!$A$1:$B$4</c>.</param>
/// <param name="Sheet">The name of the sheet it is known in; null for the whole workbook.</param>
public sealed record WorkbookName(string Name, string Formula, string? Sheet = null);
