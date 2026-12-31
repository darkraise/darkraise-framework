using System.Globalization;
using System.Text;
using Darkraise.Css;
using Darkraise.Layout;
using Darkraise.Text.Html.Core;

namespace Darkraise.Tests.Layout.Table;

[Trait("Category", "Webview")]
public sealed class TableLayoutTests
{
    // An input button keeps its label as content, so it never gets table parts: it lays out as a block.
    [Theory]
    [InlineData("table")]
    [InlineData("inline-table")]
    public void A_button_input_displayed_as_a_table_lays_out(string display)
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            $"<body style='margin:0'><input id=b type=button value=Go style='display:{display}'><p id=after>x</p></body>"
        );
        Assert.NotNull(layout.BorderBox(document.GetElementById("b")!));
        Assert.NotNull(layout.BorderBox(document.GetElementById("after")!));
    }

    // One very wide row followed by many narrow ones: placing a row's cells costs its own cells, not the widest row.
    [Fact]
    public void A_wide_row_before_many_narrow_rows_finishes()
    {
        var html = new StringBuilder("<body style='margin:0'><table><tr>");
        for (int i = 0; i < 10_000; i++)
            html.Append("<td></td>");
        for (int i = 0; i < 40_000; i++)
            html.Append("<tr><td></td>");
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(html.Append("</table><p id=after>x</p>").ToString());
        Assert.NotNull(layout.BorderBox(document.GetElementById("after")!));
    }

    // Cells whose column spans overlap the row spans of earlier cells (HTML's table model error): their summed area
    // is capped, so the collapsed borders' slot map stays linear in the cells.
    [Fact]
    public void Overlapping_spans_finish_and_are_reported()
    {
        const int K = 1_400;
        var html = new StringBuilder("<body style='margin:0'><table style='border-collapse:collapse'><tr>");
        for (int j = 0; j < K; j++)
            html.Append("<td rowspan=").Append(K - j).Append("></td>");
        for (int i = 1; i <= K; i++)
            html.Append("<tr><td style='border:1px solid' colspan=1000 rowspan=0></td>");
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(html.Append("</table><p id=after>x</p>").ToString());
        Assert.NotNull(layout.BorderBox(document.GetElementById("after")!));
        Assert.Contains(layout.Issues, issue => issue.Kind == LayoutIssueKind.TableSpans);
    }

    // Phase 16's tables against Chrome 150's boxes.
    [Fact]
    public void Columns_no_cell_starts_in_match_Chrome()
    {
        List<string> differences = WebUnitLayout.Compare("units/table/columns", "light-1280");
        Assert.True(differences.Count == 0, WebUnitLayout.Report(differences));
    }

    [Fact]
    public void Fixed_tables_match_Chrome()
    {
        List<string> differences = WebUnitLayout.Compare("units/table/fixed", "light-1280");
        // A column has no box of its own here.
        differences.RemoveAll(difference => difference.Contains("/colgroup", StringComparison.Ordinal));
        Assert.True(differences.Count == 0, WebUnitLayout.Report(differences));
    }

    // Fifty bytes of a fixed table can name a thousand columns, which it does not merge.
    [Fact]
    public void Fixed_tables_of_wide_spans_stay_within_the_content_budget()
    {
        string row = "<table style='table-layout:fixed;width:9px'><tr><td colspan=1000>";
        (_, DocumentLayout layout) = WebUnitLayout.Load(string.Concat(Enumerable.Repeat(row + "</table>", 20_000)));
        Assert.Contains(layout.Issues, issue => issue.Kind == LayoutIssueKind.ContentSize);
    }

    // A row whose cells pass the column limit drops them in one pass: comparing every cell with every dropped one
    // would take minutes here.
    [Fact]
    public void Cells_past_the_column_limit_are_dropped()
    {
        (_, DocumentLayout layout) = WebUnitLayout.Load("<table><tr><td></table>");
        LayoutBox table = Boxes(layout.Root!).First(box => box.Part == TablePart.Table);
        LayoutBox row = Boxes(table).First(box => box.Part == TablePart.Row);
        ComputedStyle style = row.Children[0].Style;
        for (int i = 1; i < 300_000; i++)
            row.Children.Add(new LayoutBox(BoxKind.Block, style, null) { Part = TablePart.Cell });
        int dropped = 0;
        long spanned = 0;
        TableGrid grid = TableLayout.Build(table, (_, _) => dropped++, ref spanned);
        Assert.Equal((10_000, 290_000), (row.Children.Count, dropped));
        Assert.Equal(10_000, grid.ColumnCount);
    }

    // Ten spans of 1,000 columns in 177 bytes: a page of such tables must not hold 10,000 columns for each.
    [Fact]
    public void A_page_of_spanning_cells_keeps_a_column_for_each_cell()
    {
        string table = "<table><tr>" + string.Concat(Enumerable.Repeat("<td colspan=1000>", 10)) + "</table>";
        (_, DocumentLayout layout) = WebUnitLayout.Load(string.Concat(Enumerable.Repeat(table, 20)));
        TableGrid[] grids = [.. Boxes(layout.Root!).Select(box => box.Table).OfType<TableGrid>()];
        Assert.Equal((20, 200), (grids.Length, grids.Sum(grid => grid.Columns.Length)));
        Assert.Empty(layout.Issues);
    }

    // The slots spanning cells cover are capped over the document: seventeen tables of 1,000 by 1,000 pass 2^24.
    [Fact]
    public void Spans_are_capped_over_the_document()
    {
        string table = "<table><tr><td colspan=1000 rowspan=0>" + string.Concat(Enumerable.Repeat("<tr>", 999)) + "</table>";
        (_, DocumentLayout layout) = WebUnitLayout.Load(string.Concat(Enumerable.Repeat(table, 17)));
        LayoutIssue issue = Assert.Single(layout.Issues);
        Assert.Equal((LayoutIssueKind.TableSpans, 1), (issue.Kind, issue.Count));
    }

    // Chrome's rows, each as its top and height in the table: they fill a table that is higher than they are.
    [Theory]
    [InlineData("<table id=t style='height:120px'><tr><td class=a><tr><td class=b>", "0+40 40+80")]
    [InlineData(
        "<table id=t style='height:120px'><thead><tr><td class=a><tbody><tr><td class=a><tr><td class=b>"
            + "<tbody><tr><td class=a><tfoot><tr><td class=a>",
        "0+10 10+25 35+50 85+25 110+10"
    )]
    [InlineData("<table id=t style='height:120px'><thead><tr><td class=a><tfoot><tr><td class=b>", "0+40 40+80")]
    [InlineData(
        "<table id=t style='height:120px'><tr style='height:15px'><td class=a><tr><td class=a><tr><td class=b>",
        "0+15 15+35 50+70"
    )]
    [InlineData(
        "<table id=t style='height:120px'><tr style='height:15px'><td class=a><tr><td style='height:30px'>",
        "0+40 40+80"
    )]
    [InlineData("<table id=t style='height:120px'><tr style='height:15px'><td><tr><td><tr><td>", "0+15 15+52.5 67.5+52.5")]
    [InlineData(
        "<table id=t style='height:120px;border:3px solid;border-spacing:4px'><tr><td class=a><tr><td class=b><tr><td class=b>",
        "7+19.59375 30.59375+39.1875 73.78125+39.21875"
    )]
    [InlineData(
        "<table id=t style='min-height:120px'><caption style='height:20px'></caption><tr><td class=a><tr><td class=b>",
        "20+40 60+80"
    )]
    [InlineData(
        "<table id=t style='height:120px;max-height:50px'><tr><td class=a><tr><td class=b>",
        "0+16.65625 16.65625+33.34375"
    )]
    [InlineData(
        "<table id=t style='height:120px'><tr style='height:50%'><td class=a><tr><td class=b><tr><td class=b>",
        "0+60 60+30 90+30"
    )]
    [InlineData(
        "<table id=t style='height:120px'><tr><td class=a style='height:50%'><tr><td class=b><tr><td class=b style='height:60%'>",
        "0+48.875 48.875+20 68.875+51.125"
    )]
    [InlineData(
        "<div style='display:flex'><table id=t><caption style='height:20px'></caption><tr><td class=a><tr><td class=b></table>"
            + "<div style='height:110px'>",
        "20+30 50+60"
    )]
    [InlineData(
        "<div style='display:flex;flex-direction:column'><table id=t style='min-height:300px'>"
            + "<tr><td style='height:20px'>a<tr><td style='height:20px'>b",
        "0+150 150+150"
    )]
    [InlineData(
        "<div style='display:flex;flex-direction:column'><table id=t style='min-height:300px'><caption style='height:20px'></caption>"
            + "<tr><td style='height:20px'>a<tr><td style='height:20px'>b",
        "20+140 160+140"
    )]
    [InlineData(
        "<div style='display:grid;height:110px'><table id=t style='border:1px solid'><tr><td class=a><tr><td class=b>",
        "1+36 37+72"
    )]
    [InlineData("<table id=t style='height:20px'><tr><td class=a><tr><td class=b>", "0+10 10+20")]
    [InlineData("<table id=t style='height:120px'><thead><tr><td class=a></thead><tbody></tbody>", "0+10")]
    [InlineData(
        "<table id=t style='height:120px'><thead><tr><td class=a></thead><tbody></tbody><tfoot><tr><td class=a>",
        "0+10 110+10"
    )]
    [InlineData(
        "<table id=t style='height:120px;border-spacing:10px'><thead><tr><td class=a></thead><tbody></tbody>"
            + "<tfoot><tr><td class=a>",
        "10+10 90+10"
    )]
    [InlineData("<table id=t style='height:120px'><thead><tr><td class=a></thead><thead><tr><td class=b>", "0+10 10+110")]
    [InlineData(
        "<table id=t style='height:200px'><tr style='height:10px'><td rowspan=2 style='height:40px'><td>"
            + "<tr style='height:10px'><td><tbody><tr><td class=b>",
        "0+50 50+50 100+100"
    )]
    [InlineData(
        "<table id=t style='height:200px;border-spacing:10px'><tr style='height:10px'><td rowspan=2 style='height:40px'><td>"
            + "<tr style='height:10px'><td><tbody><tr><td class=b>",
        "10+46 66+46 122+68"
    )]
    [InlineData(
        "<table id=t style='height:50px'><tr style='height:10px'><td rowspan=2 style='height:40px'><td>"
            + "<tr style='height:10px'><td><tbody><tr><td class=b>",
        "0+20 20+20 40+25"
    )]
    [InlineData(
        "<table id=t style='height:200px'><thead><tr><td rowspan=2 style='height:40px'><td class=a><tr><td class=a></thead>"
            + "<tbody><tr><td class=b>",
        "0+20 20+20 40+180"
    )]
    public void Rows_fill_a_table_that_is_higher(string html, string rows)
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            "<style>table { border-spacing: 0 } td { padding: 0; font-size: 0; line-height: 0 }"
                + ".a::before, .b::before { content: ''; display: block; height: 10px } .b::before { height: 20px }</style>"
                + html
        );
        float top = layout.BorderBox(document.GetElementById("t")!)!.Value.Y;
        IEnumerable<string> boxes = document
            .GetElementsByTagName("tr")
            .Select(row => layout.BorderBox(row)!.Value)
            .Select(row => string.Create(CultureInfo.InvariantCulture, $"{row.Y - top}+{row.Height}"));
        Assert.Equal(rows, string.Join(' ', boxes));
    }

    // Chrome 150: rows without cells of their own take the height that is left, however the borders round.
    [Theory]
    [InlineData(1, 18, "<tr></tr>", 180)]
    [InlineData(1.25, 18, "<tr></tr>", 180.4f)]
    [InlineData(1.5, 18, "<tr></tr>", 180.67f)]
    [InlineData(1.5, 32, "<tr></tr><tr></tr>", 83.5f)]
    public void Empty_rows_below_a_spanning_cell_take_the_height(double ratio, int content, string rows, float expected)
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            "<style>table { border-collapse: collapse; height: 200px } td { border: 1px solid; padding: 0 }</style>"
                + $"<table><tr style='height:10px'><td rowspan=2><div style='height:{content}px'></div></td><td></td></tr>{rows}</table>",
            devicePixelRatio: ratio
        );
        Assert.All(
            document.GetElementsByTagName("tr").Skip(1),
            row => Assert.Equal(expected, layout.BorderBox(row)!.Value.Height, 0.05f)
        );
    }

    // Chrome 150's boxes of a table and of what follows it: a table is never lower than its rows, takes no more than its rows'
    // height for the least it needs in a column, and is not stretched between its insets.
    [Theory]
    [InlineData("", "max-height:50px;overflow:auto", "", 100, "0,0 30x100", "0,100")]
    [InlineData("", "height:120px;max-height:50px", "", 100, "0,0 30x100", "0,100")]
    [InlineData("", "height:120px;max-height:50px", "", 20, "0,0 30x50", "0,50")]
    [InlineData("", "height:120px;max-height:120px", "<caption style='height:20px'></caption>", 20, "0,0 30x140", "0,140")]
    [InlineData("display:flex;flex-direction:column", "max-height:50px", "", 100, "0,0 140x100", "0,100")]
    [InlineData("display:flex;flex-direction:column", "height:120px;flex:0 0 30px", "", 20, "0,0 140x30", "0,30")]
    [InlineData("display:flex;flex-direction:column;height:60px", "height:120px", "", 20, "0,0 140x55", "0,55")]
    [InlineData("display:flex;flex-direction:column;height:60px", "min-height:0", "", 100, "0,0 140x100", "0,100")]
    [InlineData("display:flex;height:90px", "max-height:60px", "", 20, "0,0 30x60", "30,0")]
    [InlineData("display:flex;height:90px", "", "", 100, "0,0 30x100", "30,0")]
    [InlineData("display:grid;grid-template-rows:40px", "", "", 100, "0,0 140x100", "0,40")]
    [InlineData("position:relative;height:90px", "position:absolute;inset:0", "", 20, "0,0 30x20", "0,0")]
    [InlineData("position:relative;height:90px", "position:absolute;inset:0;margin:auto", "", 20, "55,35 30x20", "0,0")]
    public void A_table_is_as_high_as_its_rows_at_least(
        string around,
        string style,
        string caption,
        int row,
        string table,
        string next
    )
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            $"<body style='margin:0'><div style='width:140px;{around}'><table id=t style='border-spacing:0;{style}'>{caption}"
                + $"<tr style='height:{row}px'><td style='padding:0;width:30px'></table>"
                + "<i id=n style='display:block;height:5px;flex-shrink:0'></i></div>"
        );
        LayoutRect box = layout.BorderBox(document.GetElementById("t")!)!.Value;
        LayoutRect after = layout.BorderBox(document.GetElementById("n")!)!.Value;
        Assert.Equal(table, string.Create(CultureInfo.InvariantCulture, $"{box.X},{box.Y} {box.Width}x{box.Height}"));
        Assert.Equal(next, string.Create(CultureInfo.InvariantCulture, $"{after.X},{after.Y}"));
    }

    // Chrome 150's boxes, x+width, of a table that asks for less than its 88 px of content, and of the box after it.
    [Theory]
    [InlineData("display:flex", "width:40px", "0+88 88+20")]
    [InlineData("display:flex", "width:40px;overflow:hidden", "0+88 88+20")]
    [InlineData("display:flex", "width:40px;flex:none", "0+88 88+20")]
    [InlineData("display:flex", "max-width:40px;min-width:0", "0+88 88+20")]
    [InlineData("display:flex", "width:40px;min-width:200px", "0+200 200+20")]
    [InlineData("display:flex;justify-content:center", "width:40px", "76+88 164+20")]
    [InlineData("display:flex;flex-direction:column;align-items:flex-end", "width:40px", "172+88 240+20")]
    [InlineData("display:grid;grid-template-columns:100px 50px;justify-items:end", "width:40px", "12+88 130+20")]
    [InlineData("position:relative", "position:absolute;right:0;width:40px", "172+88 0+20")]
    [InlineData("position:relative", "position:absolute;left:0;right:0;margin:auto;width:40px", "86+88 0+20")]
    [InlineData("", "margin:auto;width:40px", "86+88 0+20")]
    public void A_table_is_never_narrower_than_its_content(string container, string table, string boxes)
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            $"<!doctype html><body style='margin:0'><div style='width:260px;font:8px WebBox;{container}'>"
                + $"<table id=t style='border-spacing:0;white-space:nowrap;{table}'><td style='padding:0'>aaaa bbbb<td style='padding:0'>cc</table>"
                + "<div id=n style='width:20px'></div></div>"
        );

        string[] actual = [Box("t"), Box("n")];
        Assert.Equal(boxes, string.Join(' ', actual));

        string Box(string id)
        {
            LayoutRect box = layout.BorderBox(document.GetElementById(id)!)!.Value;
            return string.Create(CultureInfo.InvariantCulture, $"{box.X}+{box.Width}");
        }
    }

    // At 125 % the borders take three device pixels, which leaves the table 77 by 38: its parts are halves of those, as in Chrome,
    // though none is a whole number of 1/64 px.
    [Fact]
    public void Rows_and_columns_share_device_pixels()
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            "<style>table { border-spacing: 0; flex: 1 } td { padding: 0; font-size: 0; line-height: 0 }</style>"
                + "<div style='display:flex;box-sizing:border-box;width:64px;border-left:3px solid'>"
                + "<table><tr><td id=a><td><tr><td><td></table><div style='height:28px;border-top:3px solid'>",
            devicePixelRatio: 1.25
        );
        LayoutRect cell = layout.BorderBox(document.GetElementById("a")!)!.Value;
        Assert.Equal((38.5f / 1.25f, 19 / 1.25f), (cell.Width, cell.Height));
    }

    // Chrome's column widths under col and colgroup: they span, a col without a width takes its group's, a group that holds
    // no col is one itself, and a column with a width counts without a cell.
    [Theory]
    [InlineData("", "<col style='width:100px'><col width=50>", 100, 50, 16)]
    [InlineData("width:400px", "<col style='width:100px'><col style='width:30%'>", 100, 120, 180)]
    [InlineData("", "<col span=2 style='width:60px'><col style='min-width:80px'>", 60, 60, 80)]
    [InlineData("", "<colgroup span=2 style='width:60px'></colgroup><col width=30>", 60, 60, 30)]
    [InlineData("", "<colgroup width=70><col><col style='width:20px'></colgroup>", 70, 20, 16)]
    [InlineData("", "<colgroup span=2 style='width:60px'><col></colgroup>", 60, 16, 16)]
    [InlineData("width:200px", "<col span=4 style='width:50px'>", 50, 50, 50)]
    [InlineData("width:300px", "<col style='width:20%'><col style='width:30%'><col style='width:50px'>", 60, 90, 150)]
    public void Columns_take_the_widths_of_col_and_colgroup(string table, string columns, float first, float second, float third)
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            $"<style>td {{ padding: 0 }}</style><table style='border-spacing:0;{table}'>{columns}<tr><td id=a>a<td id=b>b<td id=c>c</table>"
        );
        float Width(string id) => layout.BorderBox(document.GetElementById(id)!)!.Value.Width;
        Assert.Equal((first, second, third), (Width("a"), Width("b"), Width("c")));
    }

    // A column no cell starts in is kept for its width alone, and what spanning columns keep counts as the page's content.
    [Fact]
    public void Spanning_columns_are_kept_for_their_widths_within_the_pages_content()
    {
        const string bare = "<table><col span=1000><tr><td></table>";
        const string wide = "<table style='width:9px'><col span=1000 style='width:1px'><tr><td></table>";
        (_, DocumentLayout layout) = WebUnitLayout.Load(bare + wide);
        LayoutBox[] tables =
        [
            .. Boxes(layout.Root!).Where(box => box.Table is not null).OrderBy(table => table.Table!.Columns.Length),
        ];
        Assert.Equal([1, 1000], tables.Select(table => table.Table!.Columns.Length));

        // The style of a table of a width serves as a column's.
        var column = new LayoutBox(BoxKind.Block, tables[1].Style, null) { Part = TablePart.Column };
        LayoutBox[] columns = [.. Enumerable.Repeat(column, LayoutLimits.MaxTableColumns + 1)];
        long spanned = 0;
        var budget = new LayoutBudget(meter: null, part: 100);
        TableGrid grid = TableLayout.Build(tables[0], (_, _) => { }, ref spanned, budget, [.. columns]);
        Assert.Equal(LayoutLimits.MaxTableColumns, grid.ColumnWidths.Count);
        while (!budget.IsContentCut)
            grid = TableLayout.Build(tables[0], (_, _) => { }, ref spanned, budget, [.. columns]);
        Assert.InRange(grid.ColumnWidths.Count, 0, LayoutLimits.MaxTableColumns - 1);
    }

    // Chrome's widths of two columns in a 300 px table: what is left goes to a fixed column before a percentage one, and
    // percentages end at 100.
    [Theory]
    [InlineData("100px", "30%", 210, 90)]
    [InlineData("60%", "60%", 180, 120)]
    public void Fixed_and_percentage_columns_share_a_table(string first, string second, float a, float b)
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            $"<style>td {{ padding: 0 }}</style><table style='border-spacing:0;width:300px'><td id=a style='width:{first}'>a<td id=b style='width:{second}'>b</table>"
        );
        float Width(string id) => layout.BorderBox(document.GetElementById(id)!)!.Value.Width;
        Assert.Equal((a, b), (Width("a"), Width("b")));
    }

    // Shrink-to-fit around a table of a percentage width is as wide as its columns' percentages ask: 64 px are 30%.
    [Theory]
    [InlineData("")]
    [InlineData("width:100%")]
    public void A_percentage_column_widens_what_shrinks_around_its_table(string width)
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            $"<style>td {{ padding: 0 }}</style><div id=x style='display:inline-block'><table style='border-spacing:0;{width}'><td style='width:30%'>word<td>two words</table></div>"
        );
        Assert.Equal(213.33f, layout.BorderBox(document.GetElementById("x")!)!.Value.Width, 0.05f);
    }

    // A collapsed table's border box is as wide as its container under each layout that sizes it.
    [Theory]
    [InlineData("display:flex", "")]
    [InlineData("display:flex;flex-direction:column", "")]
    [InlineData("display:grid", "")]
    [InlineData("position:relative", "position:absolute")]
    public void A_collapsed_table_of_full_width_fills_its_container(string container, string table)
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            $"<body style='margin:0'><div style='width:300px;{container}'><table id=t style='width:100%;border:6px solid;border-collapse:collapse;{table}'><td>a</table></div>"
        );
        LayoutRect rect = layout.BorderBox(document.GetElementById("t")!)!.Value;
        Assert.Equal((300f, 30f), (rect.Width, rect.Height));
    }

    private static IEnumerable<LayoutBox> Boxes(LayoutBox root)
    {
        var pending = new Stack<LayoutBox>([root]);
        while (pending.TryPop(out LayoutBox? box))
        {
            yield return box;
            foreach (LayoutBox child in box.Children)
                pending.Push(child);
        }
    }
}
