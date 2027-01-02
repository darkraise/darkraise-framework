namespace Darkraise.Documents.Office.Spreadsheet;

/// <summary>A rectangle of cells, for example <c>A1:C4</c>.</summary>
/// <param name="First">The cell at the top left.</param>
/// <param name="Last">The cell at the bottom right.</param>
public readonly record struct CellRange(CellAddress First, CellAddress Last)
{
    internal bool IsValid => First.IsValid && Last.IsValid;

    /// <summary>Reads a range such as <c>A1:C4</c>, or the address of one cell.</summary>
    /// <param name="text">The text.</param>
    /// <param name="range">The range.</param>
    /// <returns>Whether it is one.</returns>
    public static bool TryParse(ReadOnlySpan<char> text, out CellRange range)
    {
        range = default;
        int colon = text.IndexOf(':');
        if (!CellAddress.TryParse(colon < 0 ? text : text[..colon], out CellAddress one))
            return false;
        CellAddress other = one;
        if (colon >= 0 && !CellAddress.TryParse(text[(colon + 1)..], out other))
            return false;
        range = new CellRange(
            new CellAddress(Math.Min(one.Row, other.Row), Math.Min(one.Column, other.Column)),
            new CellAddress(Math.Max(one.Row, other.Row), Math.Max(one.Column, other.Column))
        );
        return true;
    }

    /// <summary>Reads a range such as <c>A1:C4</c>, or the address of one cell.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The range.</returns>
    /// <exception cref="FormatException">It is none.</exception>
    public static CellRange Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return TryParse(text, out CellRange range) ? range : throw new FormatException($"{text} is no range of cells.");
    }

    /// <summary>Whether a cell is in it.</summary>
    /// <param name="cell">The cell.</param>
    public bool Contains(CellAddress cell) =>
        cell.Row >= First.Row && cell.Row <= Last.Row && cell.Column >= First.Column && cell.Column <= Last.Column;

    /// <summary>The range as it is written.</summary>
    /// <returns>The text.</returns>
    public override string ToString() => First == Last ? First.ToString() : $"{First}:{Last}";
}
