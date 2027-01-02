using System.Buffers;
using System.Globalization;
using Darkraise.Documents.Office.Packaging;

namespace Darkraise.Documents.Office.Spreadsheet;

/// <summary>Writes a new Excel file.</summary>
internal sealed class WorkbookWriter
{
    private const string Main = "xl/workbook.xml";
    private const string MediaType = "application/vnd.openxmlformats-officedocument.spreadsheetml.";
    private const int MaxText = 32767;

    // The first number of a format that is not built in.
    private const int FirstFormat = 164;

    private static readonly SearchValues<char> s_refused = SearchValues.Create("[]:*?/\\");

    private readonly PackageWriter _package;
    private readonly Dictionary<string, int> _strings = new(StringComparer.Ordinal);
    private readonly List<string> _texts = [];
    private readonly Dictionary<(string Format, bool IsBold), int> _looks = new() { [("General", false)] = 0 };
    private long _uses;
    private readonly bool _uses1904;
    private bool _needsResults;

    private WorkbookWriter(PackageWriter package, bool uses1904)
    {
        _package = package;
        _uses1904 = uses1904;
    }

    internal static void Write(Workbook workbook, Stream stream, CancellationToken cancellationToken)
    {
        Check(workbook);
        using var package = new PackageWriter(stream, cancellationToken);
        new WorkbookWriter(package, workbook.Uses1904Dates).Write(workbook);
        package.Finish(workbook.Properties);
    }

    private static void Check(Workbook workbook)
    {
        if (!workbook.Sheets.Any(sheet => sheet.Visibility is SheetVisibility.Visible))
            throw new InvalidOperationException("A workbook needs a sheet that is shown.");
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (Worksheet sheet in workbook.Sheets)
        {
            if (
                sheet.Name.Length is 0 or > 31
                || sheet.Name.AsSpan().ContainsAny(s_refused)
                || sheet.Name[0] == '\''
                || sheet.Name[^1] == '\''
            )
                throw new InvalidOperationException($"\"{sheet.Name}\" cannot be the name of a sheet.");
            if (!names.Add(sheet.Name))
                throw new InvalidOperationException($"Two sheets have the name \"{sheet.Name}\".");
            foreach ((int column, double width) in sheet.ColumnWidths)
            {
                if (column is < 1 or > CellAddress.MaxColumn || !(width is >= 0 and <= 255))
                    throw new InvalidOperationException($"\"{sheet.Name}\" has a column {column} of the width {width}.");
            }

            CheckMerged(sheet);
            foreach (SheetLink link in sheet.Links)
            {
                if (!link.Range.IsValid)
                    throw new InvalidOperationException($"A link of \"{sheet.Name}\" to \"{link.Address}\" is on no cell.");
            }

            foreach (SheetNote note in sheet.Notes)
            {
                if (!note.Cell.IsValid)
                    throw new InvalidOperationException($"The note \"{note.Text}\" of \"{sheet.Name}\" is on no cell.");
            }
        }

        var known = new HashSet<(string, string)>();
        foreach (WorkbookName name in workbook.Names)
        {
            if (!IsName(name.Name) || !known.Add((name.Name.ToUpperInvariant(), name.Sheet?.ToUpperInvariant() ?? "")))
                throw new InvalidOperationException($"\"{name.Name}\" cannot be a name, or there are two of it.");
        }
    }

    // From the top down, with the ranges that reach the row by their first columns: two neighbours of them may not touch.
    private static void CheckMerged(Worksheet sheet)
    {
        var open = new SortedList<int, CellRange>();
        var ends = new PriorityQueue<int, int>();
        foreach (CellRange range in sheet.MergedRanges.OrderBy(range => range.First.Row))
        {
            while (ends.TryPeek(out int column, out int last) && last < range.First.Row)
            {
                ends.Dequeue();
                open.Remove(column);
            }

            int at = Place(open.Keys, range.First.Column);
            if (
                !range.IsValid
                || (at > 0 && open.Values[at - 1].Last.Column >= range.First.Column)
                || (at < open.Count && open.Keys[at] <= range.Last.Column)
            )
                throw new InvalidOperationException($"The merged cells {range} of \"{sheet.Name}\" meet others.");
            open.Add(range.First.Column, range);
            ends.Enqueue(range.First.Column, range.Last.Row);
        }

        static int Place(IList<int> columns, int column)
        {
            int low = 0,
                high = columns.Count;
            while (low < high)
            {
                int middle = (low + high) / 2;
                if (columns[middle] < column)
                    low = middle + 1;
                else
                    high = middle;
            }

            return low;
        }
    }

    private static bool IsName(string name) =>
        name.Length is > 0 and <= 255
        && (char.IsLetter(name[0]) || name[0] is '_' or '\\' || name[0] > '\u007F')
        && name.All(letter => char.IsLetterOrDigit(letter) || letter is '_' or '.' or '\\' or '?' || letter > '\u007F')
        && !name.Equals("R", StringComparison.OrdinalIgnoreCase)
        && !name.Equals("C", StringComparison.OrdinalIgnoreCase)
        && !CellAddress.TryParse(name, out _);

    // Other workbooks and tables, whose parts a new file does not have, stand in brackets.
    private static bool IsAlone(string formula)
    {
        bool isText = false;
        foreach (char letter in formula)
        {
            if (letter == '"')
                isText = !isText;
            else if (letter == '[' && !isText)
                return false;
        }

        return true;
    }

    private void Write(Workbook workbook)
    {
        _package.Relate("", "officeDocument", Main);
        for (int i = 0; i < workbook.Sheets.Count; i++)
        {
            string path = $"xl/worksheets/sheet{i + 1}.xml";
            _package.Relate(Main, "worksheet", path);
            WriteSheet(workbook.Sheets[i], path, i + 1);
        }

        using (PartWriter xml = Open(Main, "workbook", "sheet.main"))
        {
            if (workbook.Uses1904Dates)
                xml.Start("workbookPr").Set("date1904", 1).End();
            xml.Start("bookViews").Start("workbookView");
            int shown = workbook.Sheets.TakeWhile(sheet => sheet.Visibility is not SheetVisibility.Visible).Count();
            if (shown > 0)
                xml.Set("activeTab", shown);
            xml.End().End();
            xml.Start("sheets");
            for (int i = 0; i < workbook.Sheets.Count; i++)
                xml.Start("sheet")
                    .Set("name", SheetStrings.Encode(workbook.Sheets[i].Name))
                    .Set("sheetId", i + 1)
                    .Set(
                        "state",
                        workbook.Sheets[i].Visibility switch
                        {
                            SheetVisibility.Hidden => "hidden",
                            SheetVisibility.VeryHidden => "veryHidden",
                            _ => null,
                        }
                    )
                    .Set("r:id", _package.Relate(Main, "worksheet", $"xl/worksheets/sheet{i + 1}.xml"))
                    .End();
            xml.End();
            WriteNames(xml, workbook);
            if (_needsResults)
                xml.Start("calcPr").Set("fullCalcOnLoad", 1).End();
        }

        _package.Relate(Main, "styles", "xl/styles.xml");
        WriteStyles();
        if (_texts.Count == 0)
            return;
        _package.Relate(Main, "sharedStrings", "xl/sharedStrings.xml");
        using PartWriter strings = Open("xl/sharedStrings.xml", "sst", "sharedStrings");
        strings.Set("count", _uses).Set("uniqueCount", _texts.Count);
        foreach (string text in _texts)
            strings.Start("si").Start("t").Set("xml:space", "preserve").Text(SheetStrings.Encode(text)).End().End();
    }

    private PartWriter Open(string path, string root, string type) =>
        _package.OpenXml(path, $"{MediaType}{type}+xml", root, OfficeNamespaces.Sheet, ("r", OfficeNamespaces.Relations));

    private static void WriteNames(PartWriter xml, Workbook workbook)
    {
        // Those of a sheet that is not there any more have no place.
        List<(WorkbookName Name, int Sheet)> names =
        [
            .. workbook
                .Names.Select(name =>
                    (name, name.Sheet is null ? -1 : workbook.Sheets.TakeWhile(sheet => sheet.Name != name.Sheet).Count())
                )
                .Where(one => one.Item2 < workbook.Sheets.Count && one.name.Formula.Length > 0 && IsAlone(one.name.Formula)),
        ];
        if (names.Count == 0)
            return;
        xml.Start("definedNames");
        foreach ((WorkbookName name, int sheet) in names)
        {
            xml.Start("definedName").Set("name", name.Name);
            if (sheet >= 0)
                xml.Set("localSheetId", sheet);
            xml.Text(SheetStrings.Encode(name.Formula)).End();
        }

        xml.End();
    }

    private void WriteSheet(Worksheet sheet, string path, int number)
    {
        using (PartWriter xml = Open(path, "worksheet", "worksheet"))
        {
            if (sheet.ColumnWidths.Count > 0)
            {
                xml.Start("cols");
                foreach ((int column, double width) in sheet.ColumnWidths)
                    xml.Start("col")
                        .Set("min", column)
                        .Set("max", column)
                        .Set("width", Number(width))
                        .Set("customWidth", 1)
                        .End();
                xml.End();
            }

            xml.Start("sheetData");
            foreach (SheetRow row in sheet.ReadRows())
            {
                xml.Start("row").Set("r", row.Index);
                if (row.IsHidden)
                    xml.Set("hidden", 1);
                foreach (SheetCell cell in row.Cells)
                    WriteCell(xml, cell);
                xml.End();
            }

            xml.End();
            List<CellRange> merged = [.. sheet.MergedRanges.Where(range => range.First != range.Last)];
            if (merged.Count > 0)
            {
                xml.Start("mergeCells").Set("count", merged.Count);
                foreach (CellRange range in merged)
                    xml.Start("mergeCell").Set("ref", range.ToString()).End();
                xml.End();
            }

            WriteLinks(xml, sheet, path);
            if (sheet.Notes.Count > 0)
                xml.Start("legacyDrawing").Set("r:id", _package.Relate(path, "vmlDrawing", DrawingPath(number))).End();
        }

        if (sheet.Notes.Count > 0)
            WriteNotes(sheet.Notes, path, number);
    }

    private static string DrawingPath(int number) => $"xl/drawings/vmlDrawing{number}.vml";

    private void WriteCell(PartWriter xml, SheetCell cell)
    {
        xml.Start("c").Set("r", cell.Address.ToString());
        if (LookOf(cell) is > 0 and var look)
            xml.Set("s", look);
        string? value = null,
            formula = cell.Formula is { Length: > 0 } written && IsAlone(written) ? SheetStrings.Encode(written) : null;
        switch (cell.Value)
        {
            case string text:
                if (text.Length > MaxText)
                    throw new InvalidOperationException($"The text of cell {cell.Address} has more than {MaxText} characters.");
                xml.Set("t", formula is null ? "s" : "str");
                value = formula is null ? StringOf(text).ToString(CultureInfo.InvariantCulture) : SheetStrings.Encode(text);
                break;
            case bool flag:
                xml.Set("t", "b");
                value = flag ? "1" : "0";
                break;
            case CellError error:
                xml.Set("t", "e");
                value = error.Code;
                break;
            case double number:
                value = Number(cell.Uses1904 == _uses1904 ? number : Converted(cell, number));
                break;
        }

        _needsResults |= formula is not null && value is null;
        if (formula is not null)
        {
            xml.Start("f");
            if (cell.ArrayRange is { } range && range.First == cell.Address)
                xml.Set("t", "array").Set("ref", range.ToString());
            xml.Text(formula).End();
        }

        xml.Element("v", value).End();
    }

    // A cell of a sheet that comes from a workbook with the other count of days.
    private double Converted(SheetCell cell, double value)
    {
        if (value < 1 || !cell.Look.IsDate || cell.Look.IsDuration)
            return value;
        double converted = SheetDate.Convert(value, _uses1904);
        return converted >= 0
            ? converted
            : throw new InvalidOperationException(
                $"The workbook counts from 1904, and the date of cell {cell.Address} is before."
            );
    }

    private static string Number(double value) => value.ToString("R", CultureInfo.InvariantCulture);

    private int StringOf(string text)
    {
        _uses++;
        if (!_strings.TryGetValue(text, out int index))
        {
            _strings[text] = index = _texts.Count;
            _texts.Add(text);
        }

        return index;
    }

    private int LookOf(SheetCell cell)
    {
        if (!_looks.TryGetValue((cell.Format, cell.IsBold), out int look))
            _looks[(cell.Format, cell.IsBold)] = look = _looks.Count;
        return look;
    }

    private void WriteLinks(PartWriter xml, Worksheet sheet, string path)
    {
        List<(SheetLink Link, string? Address)> links =
        [
            .. sheet
                .Links.Select(link => (link, link.Address.StartsWith('#') ? null : OfficeAddress.Clean(link.Address)))
                .Where(one => one.link.Address.StartsWith('#') || one.Item2 is not null),
        ];
        if (links.Count == 0)
            return;
        xml.Start("hyperlinks");
        foreach ((SheetLink link, string? address) in links)
        {
            xml.Start("hyperlink").Set("ref", link.Range.ToString());
            if (address is null)
                xml.Set("location", link.Address[1..]);
            else
                xml.Set("r:id", _package.Relate(path, "hyperlink", address, isExternal: true));
            xml.End();
        }

        xml.End();
    }

    private void WriteNotes(IList<SheetNote> notes, string path, int number)
    {
        string target = $"xl/comments{number}.xml";
        _package.Relate(path, "comments", target);
        // The program refuses two on one cell.
        List<SheetNote> single = [.. notes.DistinctBy(note => note.Cell)];
        List<string> authors = [.. single.Select(note => note.Author).Distinct(StringComparer.Ordinal)];
        using (PartWriter xml = Open(target, "comments", "comments"))
        {
            xml.Start("authors");
            foreach (string author in authors)
                xml.Element("author", author);
            xml.End().Start("commentList");
            foreach (SheetNote note in single)
                xml.Start("comment")
                    .Set("ref", note.Cell.ToString())
                    .Set("authorId", authors.IndexOf(note.Author))
                    .Start("text")
                    .Start("t")
                    .Set("xml:space", "preserve")
                    .Text(SheetStrings.Encode(note.Text))
                    .End()
                    .End()
                    .End();
            xml.End();
        }

        // The boxes that Excel shows the notes in.
        using var drawing = new StreamWriter(
            _package.Open(DrawingPath(number), "application/vnd.openxmlformats-officedocument.vmlDrawing"),
            new System.Text.UTF8Encoding(false)
        );
        drawing.Write(
            "<xml xmlns:v=\"urn:schemas-microsoft-com:vml\" xmlns:o=\"urn:schemas-microsoft-com:office:office\" "
                + "xmlns:x=\"urn:schemas-microsoft-com:office:excel\"><v:shapetype id=\"_x0000_t202\" coordsize=\"21600,21600\" "
                + "o:spt=\"202\" path=\"m,l,21600r21600,l21600,xe\"/>"
        );
        for (int i = 0; i < single.Count; i++)
        {
            (int row, int column) = single[i].Cell;
            drawing.Write(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"<v:shape id=\"_x0000_s{number * 1024 + i + 1}\" type=\"#_x0000_t202\" style=\"position:absolute;visibility:hidden\" fillcolor=\"#ffffe1\" o:insetmode=\"auto\"><v:textbox/><x:ClientData ObjectType=\"Note\"><x:MoveWithCells/><x:SizeWithCells/><x:Anchor>{column},15,{Math.Max(row - 2, 0)},10,{column + 2},15,{row + 3},4</x:Anchor><x:AutoFill>False</x:AutoFill><x:Row>{row - 1}</x:Row><x:Column>{column - 1}</x:Column></x:ClientData></v:shape>"
                )
            );
        }

        drawing.Write("</xml>");
    }

    private void WriteStyles()
    {
        using PartWriter xml = Open("xl/styles.xml", "styleSheet", "styles");
        Dictionary<string, int> formats = [];
        foreach ((string format, _) in _looks.Keys)
        {
            if (format != "General")
                formats.TryAdd(format, FirstFormat + formats.Count);
        }

        if (formats.Count > 0)
        {
            xml.Start("numFmts").Set("count", formats.Count);
            foreach ((string format, int id) in formats)
                xml.Start("numFmt").Set("numFmtId", id).Set("formatCode", SheetStrings.Encode(format)).End();
            xml.End();
        }

        xml.Start("fonts").Set("count", 2);
        foreach (bool isBold in (ReadOnlySpan<bool>)[false, true])
        {
            xml.Start("font");
            if (isBold)
                xml.Value("b");
            xml.Value("sz", 11).Value("name", "Calibri").Value("family", 2).End();
        }

        xml.End().Start("fills").Set("count", 2);
        foreach (string pattern in (ReadOnlySpan<string>)["none", "gray125"])
            xml.Start("fill").Start("patternFill").Set("patternType", pattern).End().End();
        xml.End().Start("borders").Set("count", 1).Start("border").Value("left").Value("right").Value("top").Value("bottom");
        xml.Value("diagonal").End().End();
        xml.Start("cellStyleXfs")
            .Set("count", 1)
            .Start("xf")
            .Set("numFmtId", 0)
            .Set("fontId", 0)
            .Set("fillId", 0)
            .Set("borderId", 0);
        xml.End().End().Start("cellXfs").Set("count", _looks.Count);
        foreach ((string format, bool isBold) in _looks.Keys)
        {
            xml.Start("xf").Set("numFmtId", formats.GetValueOrDefault(format)).Set("fontId", isBold ? 1 : 0);
            xml.Set("fillId", 0).Set("borderId", 0).Set("xfId", 0);
            if (format != "General")
                xml.Set("applyNumberFormat", 1);
            if (isBold)
                xml.Set("applyFont", 1);
            xml.End();
        }

        xml.End().Start("cellStyles").Set("count", 1).Start("cellStyle").Set("name", "Normal").Set("xfId", 0).Set("builtinId", 0);
        xml.End().End();
    }
}
