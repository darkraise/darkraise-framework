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
}
