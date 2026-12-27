using System.Globalization;

namespace Darkraise.Documents.Office.Spreadsheet;

/// <summary>The place of a cell, for example <c>B3</c>: row 3, column 2.</summary>
/// <param name="Row">The row, from 1.</param>
/// <param name="Column">The column, from 1.</param>
public readonly record struct CellAddress(int Row, int Column)
{
    /// <summary>The rows that a sheet may have.</summary>
    public const int MaxRow = 1 << 20;

    /// <summary>The columns that a sheet may have.</summary>
    public const int MaxColumn = 1 << 14;

    internal bool IsValid => Row is >= 1 and <= MaxRow && Column is >= 1 and <= MaxColumn;

    /// <summary>Reads an address such as <c>B3</c> or <c>$B$3</c>.</summary>
    /// <param name="text">The text.</param>
    /// <param name="address">The address.</param>
    /// <returns>Whether it is one of a sheet.</returns>
    public static bool TryParse(ReadOnlySpan<char> text, out CellAddress address)
    {
        address = default;
        int at = 0,
            column = 0;
        if (at < text.Length && text[at] == '$')
            at++;
        for (; at < text.Length && char.IsAsciiLetter(text[at]); at++)
        {
            column = column * 26 + (text[at] & 0x1F);
            if (column > MaxColumn)
                return false;
        }

        if (at < text.Length && text[at] == '$')
            at++;
        if (!int.TryParse(text[at..], NumberStyles.None, CultureInfo.InvariantCulture, out int row))
            return false;
        address = new CellAddress(row, column);
        return address.IsValid;
    }

    /// <summary>Reads an address such as <c>B3</c>.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The address.</returns>
    /// <exception cref="FormatException">It is no address of a cell.</exception>
    public static CellAddress Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return TryParse(text, out CellAddress address) ? address : throw new FormatException($"{text} is no address of a cell.");
    }

    /// <summary>The letters of a column: 1 is A, 27 is AA.</summary>
    internal static string NameOf(int column)
    {
        string name = "";
        for (; column > 0; column = (column - 1) / 26)
            name = (char)('A' + (column - 1) % 26) + name;
        return name;
    }

    /// <summary>The address as it is written, for example <c>B3</c>.</summary>
    /// <returns>The text.</returns>
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{NameOf(Column)}{Row}");
}
