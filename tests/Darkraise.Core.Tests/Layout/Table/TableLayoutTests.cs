using System.Text;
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
