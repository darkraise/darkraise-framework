namespace Darkraise.Documents.Office.Spreadsheet;

/// <summary>What a cell holds when its formula has no result, for example <c>#DIV/0!</c>.</summary>
/// <param name="Code">The error as it is shown.</param>
public sealed record CellError(string Code)
{
    /// <summary>The error as it is shown.</summary>
    /// <returns>The code.</returns>
    public override string ToString() => Code;
}
