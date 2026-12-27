using System.Diagnostics;
using Darkraise.Documents.Office;
using Darkraise.Documents.Office.Spreadsheet;
using Darkraise.Imaging;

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

        Assert.Throws<ImageLimitExceededException>(() => workbook.Sheets[0].GetText());
        Assert.Equal(3000, workbook.Sheets[0].ReadRows().Count());
    }

    [Fact]
    public void Rows_are_read_without_keeping_them()
    {
        const int Rows = 200_000;
        using Workbook workbook = Open(
            "<sheetData>"
                + string.Concat(
                    Enumerable.Range(1, Rows).Select(row => $"<row r=\"{row}\"><c r=\"A{row}\"><v>{row}</v></c></row>")
                )
                + "</sheetData>"
        );
        long most = 0;
        long before = GC.GetTotalMemory(true);
        foreach (SheetRow row in workbook.Sheets[0].ReadRows())
        {
            if (row.Index % 50_000 == 0)
                most = Math.Max(most, GC.GetTotalMemory(true) - before);
        }

        Assert.InRange(most, long.MinValue, 4 << 20);
    }
}
