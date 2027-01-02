using System.Diagnostics;
using Darkraise.Documents.Office;
using Darkraise.Documents.Office.Spreadsheet;
using Darkraise.Imaging;
using Darkraise.IO;

namespace Darkraise.Tests.Documents.Office;

public sealed class WorkbookTests
{
    private static Workbook Open(string content, params (string, string)[] others) =>
        Workbook.Open(OfficeArchive.Source(OfficeArchive.MakeSheet(content, others)));

    [Fact]
    public void A_workbook_comes_back_as_it_was_saved()
    {
        using var workbook = new Workbook { Properties = new OfficeProperties { Title = "Prices" } };
        Worksheet sheet = workbook.AddSheet("One & two");
        sheet["A1"].Value = "Name";
        sheet["A1"].IsBold = true;
        sheet["B1"].Value = 1234.5;
        sheet["B1"].Format = "#,##0.00";
        sheet["C1"].Value = new DateOnly(2026, 12, 27);
        sheet["D1"].Value = new DateTime(2026, 12, 27, 13, 5, 9);
        sheet["E1"].Value = TimeSpan.FromHours(30.5);
        sheet["F1"].Value = true;
        sheet["G1"].Value = new CellError("#N/A");
        sheet["H1"].Formula = "SUM(B1:B1)";
        sheet["H1"].Value = 1234.5;
        sheet[1048576, 16384].Value = " end\r\n_x0041_\u0001";
        sheet.MergedRanges.Add(CellRange.Parse("A2:C3"));
        sheet.Links.Add(new SheetLink(CellRange.Parse("A1"), "https://example.com/a b"));
        sheet.Links.Add(new SheetLink(CellRange.Parse("B1"), "#Hidden!A1"));
        sheet.Notes.Add(new SheetNote(CellAddress.Parse("B1"), "Checked", "Me"));
        sheet.ColumnWidths[2] = 18.5;
        workbook.AddSheet("Hidden").Visibility = SheetVisibility.Hidden;
        workbook.Names.Add(new WorkbookName("Total", "'One & two'!$B$1"));
        workbook.Names.Add(new WorkbookName("Local", "1+1", "Hidden"));

        byte[] file = OfficeArchive.Save(workbook.Save);
        Assert.Equal(file, OfficeArchive.Save(workbook.Save));
        using Workbook read = Workbook.Open(OfficeArchive.Source(file));

        Assert.Equal("Prices", read.Properties.Title);
        Assert.Equal(["One & two", "Hidden"], read.Sheets.Select(one => one.Name));
        Assert.Equal(SheetVisibility.Hidden, read.Sheets[1].Visibility);
        Assert.Equal(workbook.Names, read.Names);
        Worksheet back = read.Sheets[0];
        SheetRow[] rows = [.. back.ReadRows()];
        Assert.Equal([1, 1048576], rows.Select(row => row.Index));
        Assert.Equal(
            ["Name", "1,234.50", "2026-12-27", "2026-12-27 13:05:09", "30:30:00", "TRUE", "#N/A", "1234.5"],
            rows[0].Cells.Select(cell => cell.Text)
        );
        Assert.True(rows[0].Cells[0].IsBold);
        Assert.Equal(new DateTime(2026, 12, 27, 13, 5, 9), rows[0].Cells[3].Date);
        Assert.Equal("SUM(B1:B1)", rows[0].Cells[7].Formula);
        Assert.Equal((" end\r\n_x0041_\u0001", "XFD1048576"), (rows[1].Cells[0].Value, rows[1].Cells[0].Address.ToString()));
        Assert.Equal(["A2:C3"], back.MergedRanges.Select(range => range.ToString()));
        Assert.Equal(["https://example.com/a%20b", "#Hidden!A1"], back.Links.Select(link => link.Address));
        Assert.Equal([new SheetNote(new CellAddress(1, 2), "Checked", "Me")], back.Notes);
        Assert.Equal(18.5, back.ColumnWidths[2]);
        // The same when all cells are in memory.
        Assert.Equal(1234.5, back["B1"].Value);
        Assert.Equal(2, back.ReadRows().Count());
    }

    [Fact]
    public void Cells_are_read_with_their_looks_and_texts()
    {
        using Workbook workbook = Open(
            "<sheetData><row r=\"2\" hidden=\"1\"><c r=\"B2\" s=\"1\"><v>45000</v></c><c t=\"s\"><v>1</v></c>"
                + "<c r=\"E2\" t=\"inlineStr\"><is><t>in</t></is></c><c r=\"F2\" s=\"2\"/></row>"
                + "<row><c t=\"str\"><f>A1&amp;\"x\"</f><v>x</v></c><c t=\"d\"><v>2023-03-15T12:00:00Z</v></c></row></sheetData>",
            (
                "xl/sharedStrings.xml",
                $"<sst {OfficeArchive.Sheet}><si><t>zero</t></si><si><r><t>a_x000D_</t></r><r><rPr><b/></rPr><t> b</t></r>"
                    + "<rPh sb=\"0\" eb=\"1\"><t>sound</t></rPh></si></sst>"
            ),
            (
                "xl/styles.xml",
                $"<styleSheet {OfficeArchive.Sheet}><numFmts><numFmt numFmtId=\"164\" formatCode=\"yyyy/mm\"/></numFmts>"
                    + "<fonts><font/><font><b/></font></fonts><cellXfs><xf/><xf numFmtId=\"164\" fontId=\"1\"/>"
                    + "<xf numFmtId=\"9\"/></cellXfs></styleSheet>"
            )
        );

        SheetRow[] rows = [.. workbook.Sheets[0].ReadRows()];
        Assert.True(rows[0].IsHidden);
        Assert.Equal(
            [("B2", "2023/03"), ("C2", "a\r b"), ("E2", "in")],
            rows[0].Cells.Select(cell => (cell.Address.ToString(), cell.Text))
        );
        Assert.True(rows[0].Cells[0].IsBold);
        Assert.Equal(3, rows[1].Index);
        Assert.Equal(("A1&\"x\"", "x"), (rows[1].Cells[0].Formula, rows[1].Cells[0].Value));
        Assert.Equal(45000.5, rows[1].Cells[1].Value);
        Assert.Equal(
            "\n\t2023/03\ta  b\t\tin\nx\t2023-03-15\n".Replace("a  b", "a  b"),
            workbook.Sheets[0].GetText().Replace(" 12:00:00", "")
        );
    }

    [Theory]
    [InlineData("A1+$B$2", "C3+$B$2")]
    [InlineData("A$1&$A1", "C$1&$A3")]
    [InlineData("SUM(A:B,1:2,$A:C)", "SUM(C:D,3:4,$A:E)")]
    [InlineData("LOG10(A1)+Sheet1!A1+'A1'!A1", "LOG10(C3)+Sheet1!C3+'A1'!C3")]
    [InlineData("\"A1\"&T[A1]&A1.B&1", "\"A1\"&T[A1]&A1.B&1")]
    [InlineData("XFD1", "#REF!")]
    public void A_shared_formula_moves_with_its_cell(string formula, string moved)
    {
        string first = formula.Replace("&", "&amp;", StringComparison.Ordinal);
        using Workbook workbook = Open(
            $"<sheetData><row r=\"1\"><c r=\"A1\"><f t=\"shared\" si=\"4294967295\" ref=\"A1:C3\">{first}</f></c></row>"
                + "<row r=\"3\"><c r=\"C3\"><f t=\"shared\" si=\"4294967295\"/><v>1</v></c></row></sheetData>"
        );

        Assert.Equal([formula, moved], workbook.Sheets[0].ReadRows().Select(row => row.Cells[0].Formula));
    }

    [Theory]
    [InlineData("A1", 1, 1)]
    [InlineData("$aa$10", 10, 27)]
    [InlineData("XFD1048576", 1048576, 16384)]
    [InlineData("XFE1", 0, 0)]
    [InlineData("A0", 0, 0)]
    [InlineData("A1048577", 0, 0)]
    [InlineData("1", 0, 0)]
    [InlineData("AAAAAAAAAAAAAAAA1", 0, 0)]
    public void An_address_is_one_of_a_sheet(string text, int row, int column)
    {
        Assert.Equal(row > 0, CellAddress.TryParse(text, out CellAddress address));
        Assert.Equal((row, column), row > 0 ? (address.Row, address.Column) : default);
    }

    [Fact]
    public void What_Excel_would_refuse_is_not_saved()
    {
        using var workbook = new Workbook();
        Assert.Throws<InvalidOperationException>(() => workbook.Save(new MemoryStream()));
        Worksheet sheet = workbook.AddSheet("One");
        Assert.Throws<ArgumentException>(() => sheet["A1"].Value = double.NaN);
        Assert.Throws<ArgumentException>(() => sheet["A1"].Value = new DateTime(1800, 1, 1));
        Assert.Throws<ArgumentException>(() => sheet["A1"].Value = new object());
        Assert.Throws<ArgumentOutOfRangeException>(() => sheet[0, 1]);
        sheet["A1"].Value = new string('a', 32768);
        Assert.Throws<InvalidOperationException>(() => workbook.Save(new MemoryStream()));
        sheet["A1"].Value = 1;
        workbook.AddSheet("ONE");
        Assert.Throws<InvalidOperationException>(() => workbook.Save(new MemoryStream()));
        workbook.Sheets[1].Name = "a/b";
        Assert.Throws<InvalidOperationException>(() => workbook.Save(new MemoryStream()));
    }

    [Fact]
    public void A_small_file_cannot_make_a_huge_text()
    {
        string cells = string.Concat(Enumerable.Range(1, 3000).Select(row => $"<row r=\"{row}\"><c t=\"s\"><v>0</v></c></row>"));
        using Workbook workbook = Open(
            $"<sheetData>{cells}</sheetData>",
            ("xl/sharedStrings.xml", $"<sst {OfficeArchive.Sheet}><si><t>{new string('a', 200_000)}</t></si></sst>")
        );

        Assert.Throws<LimitExceededException>(() => workbook.Sheets[0].GetText());
        Assert.Equal(3000, workbook.Sheets[0].ReadRows().Count());
    }

    private static byte[] Save(Workbook workbook) => OfficeArchive.Save(workbook.Save);

    private static Workbook Again(Workbook workbook) => Workbook.Open(OfficeArchive.Source(Save(workbook)));

    [Fact]
    public void Dates_follow_the_count_of_the_workbook_they_are_in()
    {
        byte[] old = OfficeArchive.Make([
            OfficeArchive.Types("xl/workbook.xml", "spreadsheetml.sheet.main"),
            OfficeArchive.Relate("", ("officeDocument", "xl/workbook.xml")),
            OfficeArchive.Relate("xl/workbook.xml", ("worksheet", "s.xml")),
            (
                "xl/workbook.xml",
                $"<workbook {OfficeArchive.Sheet}><workbookPr date1904=\"1\"/><sheets><sheet name=\"One\" sheetId=\"1\" r:id=\"r1\"/></sheets></workbook>"
            ),
            (
                "xl/s.xml",
                $"<worksheet {OfficeArchive.Sheet}><sheetData><row r=\"1\"><c r=\"A1\" t=\"d\"><v>1902-05-01</v></c><c r=\"B1\" t=\"d\"><v>2024-01-01</v></c></row></sheetData></worksheet>"
            ),
        ]);
        using Workbook workbook = Workbook.Open(OfficeArchive.Source(old));
        var day = new DateTime(2024, 1, 1);
        Assert.Equal(["B1"], workbook.Sheets[0].ReadRows().Single().Cells.Select(cell => cell.Address.ToString()));
        workbook.AddSheet("Two")["A1"].Value = day;
        var other = new Worksheet("Three");
        other["A1"].Value = day;
        other["A2"].Value = TimeSpan.FromHours(50);
        workbook.Sheets.Add(other);
        using Workbook again = Again(workbook);
        Assert.Equal(day, again.Sheets[0]["B1"].Date);
        Assert.Equal(day, again.Sheets[1]["A1"].Date);
        Assert.Equal(day, again.Sheets[2]["A1"].Date);
        Assert.Equal("50:00:00", again.Sheets[2]["A2"].Text);

        using var modern = new Workbook();
        modern.Sheets.Add(again.Sheets[0]);
        using Workbook moved = Again(modern);
        Assert.Equal(day, moved.Sheets[0]["B1"].Date);
        other["A1"].Value = new DateTime(1901, 1, 1);
        Assert.Throws<InvalidOperationException>(() => Save(workbook));
    }

    [Fact]
    public void The_last_moment_that_can_be_shown_is_a_date()
    {
        var cell = new SheetCell(new CellAddress(1, 1)) { Value = 2958465.9999999995, Format = "yyyy" };
        Assert.Equal(9999, cell.Date?.Year);
    }

    [Fact]
    public void A_formula_for_several_cells_stays_one_and_one_that_needs_other_parts_becomes_its_value()
    {
        using Workbook workbook = Open(
            "<sheetData><row r=\"1\"><c r=\"A1\"><f t=\"array\" ref=\"A1:A2\">B1:B2*2</f><v>4</v></c>"
                + "<c r=\"B1\"><f>[1]Sheet!A1</f><v>5</v></c><c r=\"C1\" t=\"str\"><f>\"[\"&amp;1</f><v>[1</v></c></row></sheetData>"
        );
        workbook.Names.Add(new WorkbookName("Far", "[1]Sheet!A1"));
        using Workbook again = Again(workbook);
        Worksheet sheet = again.Sheets[0];
        Assert.Equal(("B1:B2*2", "A1:A2"), (sheet["A1"].Formula, sheet["A1"].ArrayRange.ToString()));
        Assert.Null(sheet["B1"].Formula);
        Assert.Equal(5.0, sheet["B1"].Value);
        Assert.Equal("\"[\"&1", sheet["C1"].Formula);
        Assert.Empty(again.Names);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 0)]
    [InlineData(1048577, 1)]
    [InlineData(1, 16385)]
    public void Links_and_notes_that_are_on_no_cell_are_not_saved(int row, int column)
    {
        var nowhere = new CellAddress(row, column);
        CellAddress first = CellAddress.Parse("A1");
        using var workbook = new Workbook();
        Worksheet sheet = workbook.AddSheet("A");
        foreach (CellRange range in (CellRange[])[new(nowhere, nowhere), new(first, nowhere), new(nowhere, first)])
        {
            sheet.Links.Add(new SheetLink(range, "https://example.com"));
            Assert.Throws<InvalidOperationException>(() => Save(workbook));
            sheet.Links.Clear();
        }

        sheet.Notes.Add(new SheetNote(nowhere, "Note"));
        Assert.Throws<InvalidOperationException>(() => Save(workbook));
    }

    [Theory]
    [InlineData("A1:B2", "B2:C3")]
    [InlineData("C5:D9", "A1:C5")]
    [InlineData("A1:XFD1", "C1:C9")]
    [InlineData("A1:B2", "A1:B2")]
    public void Merged_cells_that_meet_are_not_saved(string first, string second)
    {
        using var workbook = new Workbook();
        Worksheet sheet = workbook.AddSheet("A");
        sheet.MergedRanges.Add(CellRange.Parse(first));
        Save(workbook);
        sheet.MergedRanges.Add(CellRange.Parse(second));
        Assert.Throws<InvalidOperationException>(() => Save(workbook));
    }

    [Fact]
    public void Merged_cells_beside_each_other_are_saved()
    {
        using var workbook = new Workbook();
        Worksheet sheet = workbook.AddSheet("A");
        foreach (string range in new[] { "A1:B2", "C1:D9", "A3:B4", "E1:E1", "A5:B5" })
            sheet.MergedRanges.Add(CellRange.Parse(range));
        using Workbook again = Again(workbook);
        Assert.Equal(["A1:B2", "C1:D9", "A3:B4", "A5:B5"], again.Sheets[0].MergedRanges.Select(range => range.ToString()));
    }

    [Theory]
    [InlineData("Tax Rate")]
    [InlineData("AB12")]
    [InlineData("r")]
    [InlineData("1st")]
    [InlineData("")]
    [InlineData("Known")]
    public void Names_that_Excel_would_refuse_are_not_saved(string name)
    {
        using var workbook = new Workbook();
        workbook.AddSheet("A");
        workbook.Names.Add(new WorkbookName("known", "A!$A$1"));
        workbook.Names.Add(new WorkbookName("Known", "A!$A$1", "A"));
        workbook.Names.Add(new WorkbookName("_xlnm.Print_Area", "A!$A$1"));
        Save(workbook);
        workbook.Names.Add(new WorkbookName(name, "A!$A$1"));
        Assert.Throws<InvalidOperationException>(() => Save(workbook));
    }

    [Theory]
    [InlineData(0, 10)]
    [InlineData(1, 256)]
    [InlineData(16385, 10)]
    public void Columns_that_Excel_would_refuse_are_not_saved(int column, double width)
    {
        using var workbook = new Workbook();
        workbook.AddSheet("A").ColumnWidths[column] = width;
        Assert.Throws<InvalidOperationException>(() => Save(workbook));
    }

    [Theory]
    [InlineData("other.xlsx#'My Sheet'!A1", "other.xlsx#'My%20Sheet'!A1")]
    [InlineData("a%20b.xlsx", "a%20b.xlsx")]
    [InlineData("100% é.xlsx?x=1&y", "100%25%20%C3%A9.xlsx?x=1&y")]
    public void Links_to_files_beside_the_workbook_stay_links(string address, string saved)
    {
        using var workbook = new Workbook();
        workbook.AddSheet("A").Links.Add(new SheetLink(CellRange.Parse("A1"), address));
        using Workbook again = Again(workbook);
        Assert.Equal(saved, again.Sheets[0].Links.Single().Address);
    }

    [Fact]
    public void Cells_of_a_row_that_is_read_cannot_be_changed_unseen()
    {
        using Workbook workbook = Open(
            "<sheetData><row r=\"1\"><c r=\"A1\"><v>1</v></c></row><row r=\"3\"><c r=\"A3\"><v>3</v></c></row></sheetData>"
        );
        Worksheet sheet = workbook.Sheets[0];
        Assert.Throws<InvalidOperationException>(() => sheet.ReadRows().First().Cells[0].Value = 2);
        sheet["A1"].Value = 2;
        foreach (SheetRow row in sheet.ReadRows())
            sheet[row.Index + 1, 1].Value = row.Index;
        Assert.Equal("2\n1\n3\n3\n", sheet.GetText());
    }

    [Fact]
    public void A_sheet_whose_links_cannot_be_read_says_so_each_time()
    {
        using Workbook workbook = Open("<sheetData/><mergeCells><mergeCell ref=\"A1:B2\"/></mergeCells><hyperlinks><x");
        Assert.Throws<MalformedFileException>(() => workbook.Sheets[0].Links.Count);
        Assert.Throws<MalformedFileException>(() => workbook.Sheets[0].MergedRanges.Count);
    }

    [Fact]
    public void Formats_and_repeated_cells_cost_little()
    {
        string format = "0" + new string(',', 1000);
        using Workbook workbook = Open(
            $"<sheetData>{string.Concat(Enumerable.Repeat("<row><c s=\"0\"><v>1</v></c></row>", 100_000))}</sheetData>",
            (
                "xl/styles.xml",
                $"<styleSheet {OfficeArchive.Sheet}><numFmts><numFmt numFmtId=\"200\" formatCode=\"{format}\"/></numFmts><cellXfs><xf numFmtId=\"200\"/></cellXfs></styleSheet>"
            )
        );
        Assert.Equal(100_000, workbook.Sheets[0].ReadRows().Count());

        using Workbook repeated = Open(
            $"<sheetData><row r=\"1\">{string.Concat(Enumerable.Repeat("<c r=\"B1\"><v>1</v></c>", 16385))}</row></sheetData>"
        );
        Assert.Throws<MalformedFileException>(() => repeated.Sheets[0].ReadRows().Count());

        using Workbook shared = Open(
            $"<sheetData><row r=\"1\"><c r=\"A1\"><f t=\"shared\" si=\"0\">\"{new string('a', 8000)}\"</f></c>"
                + $"{string.Concat(Enumerable.Repeat("<c><f t=\"shared\" si=\"0\"/></c>", 5000))}</row></sheetData>"
        );
        Assert.Throws<LimitExceededException>(() => shared.Sheets[0].ReadRows().Count());
    }
}
