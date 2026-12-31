namespace Darkraise.Documents.Office.Spreadsheet;

/// <summary>A row of a sheet with the cells that hold something, from left to right.</summary>
/// <param name="Index">Its number, from 1.</param>
/// <param name="Cells">The cells.</param>
/// <param name="IsHidden">Whether it is not shown.</param>
public sealed record SheetRow(int Index, IReadOnlyList<SheetCell> Cells, bool IsHidden = false);
