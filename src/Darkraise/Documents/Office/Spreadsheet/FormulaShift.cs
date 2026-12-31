using System.Globalization;
using System.Text;

namespace Darkraise.Documents.Office.Spreadsheet;

/// <summary>Moves the addresses of a formula that several cells share.</summary>
internal static class FormulaShift
{
    /// <summary>The formula as the cell some rows and columns away has it. Addresses with <c>$</c> stay.</summary>
    internal static string Shift(string formula, int rows, int columns)
    {
        if (rows == 0 && columns == 0)
            return formula;
        var shifted = new StringBuilder();
        for (int at = 0; at < formula.Length; )
        {
            char letter = formula[at];
            int end = at + 1;
            if (letter is '"' or '\'')
            {
                // A text or the name of a sheet.
                end = formula.IndexOf(letter, end);
                end = end < 0 ? formula.Length : end + 1;
                shifted.Append(formula, at, end - at);
            }
            else if (letter == '[')
            {
                // A column of a table, or another workbook.
                end = formula.IndexOf(']', end);
                end = end < 0 ? formula.Length : end + 1;
                shifted.Append(formula, at, end - at);
            }
            else if (IsWord(letter))
            {
                while (end < formula.Length && IsWord(formula[end]))
                    end++;
                string word = formula[at..end];
                if (ReadLine(word) is { } line && IsRange(formula, at, end, line.IsRow))
                    shifted.Append(ShiftLine(line, line.IsRow ? rows : columns));
                // The names of functions and of sheets look like addresses too: LOG10(, A1!
                else if (end < formula.Length && formula[end] is '(' or '!')
                    shifted.Append(word);
                else
                    shifted.Append(ShiftCell(word, rows, columns));
            }
            else
                shifted.Append(letter);
            at = end;
        }

        return shifted.ToString();
    }

    private static bool IsWord(char letter) => char.IsLetterOrDigit(letter) || letter is '$' or '_' or '.' or '\\';

    // A whole row or column is told from a number or a name by the one on the other side of the colon: 1:3, A:$B
    private static bool IsRange(string formula, int start, int end, bool isRow)
    {
        if (end < formula.Length && formula[end] == ':')
        {
            int last = end + 1;
            while (last < formula.Length && IsWord(formula[last]))
                last++;
            return ReadLine(formula[(end + 1)..last])?.IsRow == isRow;
        }

        if (start == 0 || formula[start - 1] != ':')
            return false;
        int first = start - 1;
        while (first > 0 && IsWord(formula[first - 1]))
            first--;
        return ReadLine(formula[first..(start - 1)])?.IsRow == isRow;
    }

    private static (bool IsFixed, bool IsRow, int Index)? ReadLine(string word)
    {
        bool isFixed = word.StartsWith('$');
        string name = isFixed ? word[1..] : word;
        if (name.Length is 0 or > 7)
            return null;
        if (int.TryParse(name, NumberStyles.None, CultureInfo.InvariantCulture, out int row))
            return row is >= 1 and <= CellAddress.MaxRow ? (isFixed, true, row) : null;
        return name.Length <= 3 && CellAddress.TryParse(name + "1", out CellAddress cell) && cell.Row == 1
            ? (isFixed, false, cell.Column)
            : null;
    }

    private static string ShiftLine((bool IsFixed, bool IsRow, int Index) line, int by)
    {
        int index = line.IsFixed ? line.Index : line.Index + by;
        if (index < 1 || index > (line.IsRow ? CellAddress.MaxRow : CellAddress.MaxColumn))
            return "#REF!";
        return (line.IsFixed ? "$" : "")
            + (line.IsRow ? index.ToString(CultureInfo.InvariantCulture) : CellAddress.NameOf(index));
    }

    private static string ShiftCell(string word, int rows, int columns)
    {
        int at = 0;
        bool hasFixedColumn = word[at] == '$';
        at += hasFixedColumn ? 1 : 0;
        int letters = at;
        while (at < word.Length && char.IsAsciiLetter(word[at]))
            at++;
        bool hasFixedRow = at < word.Length && word[at] == '$';
        if (at == letters || !CellAddress.TryParse(word, out CellAddress address))
            return word;
        var moved = new CellAddress(
            hasFixedRow ? address.Row : address.Row + rows,
            hasFixedColumn ? address.Column : address.Column + columns
        );
        return moved.IsValid
            ? $"{(hasFixedColumn ? "$" : "")}{CellAddress.NameOf(moved.Column)}{(hasFixedRow ? "$" : "")}{moved.Row}"
            : "#REF!";
    }
}
