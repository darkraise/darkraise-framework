using System.Globalization;
using Darkraise.Documents.Office.Packaging;
using Darkraise.Imaging;
using Darkraise.IO;

namespace Darkraise.Documents.Office.Spreadsheet;

/// <summary>Reads the part of a sheet, from its start each time.</summary>
internal sealed class SheetReader(WorkbookContext context, string path)
{
    // The most characters that the shared formulas of one row may make.
    private const int MaxShifted = 1 << 25;

    private int _shifted;

    /// <summary>Reads the rows one by one, without keeping them.</summary>
    internal IEnumerable<SheetRow> ReadRows()
    {
        using PartReader? xml = context.Package.OpenXml(path, isAsked: true);
        if (xml is null)
            yield break;
        var shared = new Dictionary<string, (CellAddress Address, string Formula)>();
        int depth = xml.Depth;
        while (xml.NextChild(depth))
        {
            if (xml.Name != "sheetData")
                continue;
            int inner = xml.Depth;
            int row = 0;
            while (xml.NextChild(inner))
            {
                if (xml.Name != "row")
                    continue;
                row = xml.GetNumber("r") ?? row + 1;
                if (row is < 1 or > CellAddress.MaxRow)
                    continue;
                bool isHidden = xml.GetSwitch("hidden", false);
                yield return new SheetRow(row, ReadCells(xml, row, shared), isHidden);
            }
        }
    }

    private List<SheetCell> ReadCells(PartReader xml, int row, Dictionary<string, (CellAddress, string)> shared)
    {
        var cells = new List<SheetCell>();
        _shifted = 0;
        int column = 0;
        int depth = xml.Depth;
        while (xml.NextChild(depth))
        {
            if (xml.Name != "c")
                continue;
            column = CellAddress.TryParse(xml.Get("r"), out CellAddress told) ? told.Column : column + 1;
            if (column > CellAddress.MaxColumn)
                continue;
            SheetCell cell = ReadCell(xml, new CellAddress(row, column), shared);
            if (cell.IsEmpty)
                continue;
            if (cells.Count == CellAddress.MaxColumn)
                throw new MalformedFileException($"Row {row} of a sheet names cells more than once.");
            cells.Add(cell);
        }

        return cells;
    }

    private SheetCell ReadCell(
        PartReader xml,
        CellAddress address,
        Dictionary<string, (CellAddress Address, string Formula)> shared
    )
    {
        (NumberFormat format, bool isBold) = context.Styles.LookOf(xml.GetNumber("s"));
        var cell = new SheetCell(address) { Uses1904 = context.Uses1904, IsBold = isBold };
        string type = xml.Get("t") ?? "n";
        string? value = null;
        int depth = xml.Depth;
        while (xml.NextChild(depth))
        {
            switch (xml.Name)
            {
                case "v":
                    value = xml.ReadText();
                    break;
                case "is":
                    value = SheetStrings.ReadText(xml);
                    break;
                case "f":
                    if (xml.Get("t") == "array" && CellRange.TryParse(xml.Get("ref"), out CellRange range))
                        cell.ArrayRange = range;
                    cell.Formula = ReadFormula(xml, address, shared);
                    break;
            }
        }

        cell.SetFormat(format);
        if (value is null)
        {
            cell.IsStreamed = true;
            return cell;
        }

        switch (type)
        {
            case "s":
                if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int index) && index >= 0)
                    cell.Value = context.StringAt(index);
                break;
            case "str":
                cell.Value = SheetStrings.Decode(value);
                break;
            case "inlineStr":
                cell.Value = value;
                break;
            case "b":
                cell.Value = value.Trim() is "1" || value.Trim().Equals("true", StringComparison.OrdinalIgnoreCase);
                break;
            case "e":
                cell.Value = new CellError(value);
                break;
            case "d":
                if (
                    DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out DateTime time)
                    && time.Year >= (context.Uses1904 ? 1904 : 1900)
                )
                    cell.Value = time;
                break;
            default:
                if (
                    double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double number)
                    && double.IsFinite(number)
                )
                    cell.Value = number;
                break;
        }

        cell.IsStreamed = true;
        return cell;
    }

    private string? ReadFormula(
        PartReader xml,
        CellAddress address,
        Dictionary<string, (CellAddress Address, string Formula)> shared
    )
    {
        string? group = xml.Get("t") == "shared" ? xml.Get("si") : null;
        string text = SheetStrings.Decode(xml.ReadText());
        if (group is null)
            return text.Length > 0 ? text : null;
        if (text.Length > 0)
        {
            shared[group] = (address, text);
            return text;
        }

        // Excel takes 8,192 characters; a longer one would be written again for each cell.
        if (!shared.TryGetValue(group, out var first) || first.Formula.Length > 8192)
            return null;
        if ((_shifted += first.Formula.Length) > MaxShifted)
            throw new LimitExceededException($"The formulas of row {address.Row} are too long.");
        return FormulaShift.Shift(first.Formula, address.Row - first.Address.Row, address.Column - first.Address.Column);
    }

    /// <summary>Reads what a sheet has beside its cells.</summary>
    internal void ReadExtras(Worksheet sheet)
    {
        OfficePackage package = context.Package;
        Dictionary<string, Relationship> relationships = package.RelationshipsById(path);
        using (PartReader? xml = package.OpenXml(path))
        {
            if (xml is null)
                return;
            int depth = xml.Depth;
            while (xml.NextChild(depth))
            {
                string name = xml.Name;
                if (name is not ("cols" or "mergeCells" or "hyperlinks"))
                    continue;
                int inner = xml.Depth;
                while (xml.NextChild(inner))
                {
                    package.Count();
                    if (name == "cols")
                        ReadColumn(xml, sheet, package);
                    else if (!CellRange.TryParse(xml.Get("ref"), out CellRange range))
                        continue;
                    else if (name == "mergeCells")
                        sheet.MergedRanges.Add(range);
                    else if (ReadLink(xml, relationships) is { Length: > 0 } link)
                        sheet.Links.Add(new SheetLink(range, link));
                }
            }
        }

        if (relationships.Values.FirstOrDefault(one => one.Type == "comments" && !one.IsExternal) is { } notes)
            ReadNotes(package, notes.Target, sheet);
    }

    private static void ReadColumn(PartReader xml, Worksheet sheet, OfficePackage package)
    {
        if (
            xml.GetNumber("min") is not { } first
            || xml.GetNumber("max") is not { } last
            || !double.TryParse(xml.Get("width"), NumberStyles.Float, CultureInfo.InvariantCulture, out double width)
            || !(width is >= 0 and <= 255)
        )
            return;
        // A width up to the last column is that of the columns nobody uses.
        if (last >= CellAddress.MaxColumn)
            last = first;
        first = Math.Max(first, 1);
        package.Count(Math.Max(last - first, 0));
        for (int column = first; column <= last; column++)
            sheet.ColumnWidths[column] = width;
    }

    private string? ReadLink(PartReader xml, Dictionary<string, Relationship> relationships) =>
        context.Package.AddressAt(
            xml.GetRelation("id") is { } id ? relationships.GetValueOrDefault(id)?.Target : null,
            xml.Get("location")
        );

    private static void ReadNotes(OfficePackage package, string notes, Worksheet sheet)
    {
        using PartReader? xml = package.OpenXml(notes);
        if (xml is null)
            return;
        var authors = new List<string>();
        int depth = xml.Depth;
        while (xml.NextChild(depth))
        {
            string name = xml.Name;
            int inner = xml.Depth;
            while (xml.NextChild(inner))
            {
                package.Count();
                if (name == "authors")
                    authors.Add(xml.ReadText());
                else if (name == "commentList" && CellAddress.TryParse(xml.Get("ref"), out CellAddress address))
                {
                    int author = xml.GetNumber("authorId") ?? -1;
                    string text = "";
                    int note = xml.Depth;
                    while (xml.NextChild(note))
                    {
                        if (xml.Name == "text")
                            text = SheetStrings.ReadText(xml);
                    }

                    sheet.Notes.Add(new SheetNote(address, text, author >= 0 && author < authors.Count ? authors[author] : ""));
                }
            }
        }
    }
}
