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
