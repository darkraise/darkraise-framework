using Darkraise.Text.Html.Core;
using Darkraise.Text.Html.Parsing;

namespace Darkraise.Tests.Text.Html;

// The trees are Chrome's. A token that closes a row or a cell that is not open once reprocessed itself without end,
// which overflowed the stack.
public sealed class HtmlTableRecoveryTests
{
    [Theory]
    [InlineData("<td>a</td><tr>b", "<td>a</td>b")]
    [InlineData("<td>a<tr><td>b", "<td>a</td><td>b</td>")]
    [InlineData("<td>a</table></tbody><td>b", "<td>a</td><td>b</td>")]
    public void A_template_of_cells_ignores_a_tag_that_would_close_a_row(string content, string expected)
    {
        HtmlDocument document = HtmlParser.Parse($"<template id=t>{content}</template>");

        Assert.Equal(expected, document.GetElementById("t")!.TemplateContent!.InnerHtml);
    }

    [Theory]
    [InlineData("<table><tr><td>a</tr>b<td>c</table>d", "b<table><tbody><tr><td>a</td></tr><tr><td>c</td></tr></tbody></table>d")]
    [InlineData(
        "<table><tr><td><div>a<tr><td>b</table>",
        "<table><tbody><tr><td><div>a</div></td></tr><tr><td>b</td></tr></tbody></table>"
    )]
    [InlineData("<table><td><div>a</table>b", "<table><tbody><tr><td><div>a</div></td></tr></tbody></table>b")]
    [InlineData("<table><tbody><tr><td><p>a</tbody>b</table>", "b<table><tbody><tr><td><p>a</p></td></tr></tbody></table>")]
    [InlineData("<table><tr><td>a</thead>b</table>", "<table><tbody><tr><td>ab</td></tr></tbody></table>")]
    public void A_table_tag_closes_the_open_cell_with_what_it_holds(string markup, string expected)
    {
        Assert.Equal(expected, HtmlParser.Parse(markup).Body!.InnerHtml);
    }

    [Theory]
    [InlineData("<td><table></table></table>x")]
    [InlineData("<td><table></table><tr>x")]
    [InlineData("<td><table></table></tr>x")]
    [InlineData("<th><table></table><tbody>x")]
    public void A_cell_outside_a_table_ends_and_the_text_after_it_stays_in_the_body(string markup)
    {
        Assert.Equal("x", HtmlParser.Parse(markup).Body!.InnerText.Trim());
    }

    [Theory]
    [InlineData("tr", "<td>a</td><tr><td>b")]
    [InlineData("tr", "<td>a</table><td>b")]
    [InlineData("td", "a<tr>b")]
    [InlineData("td", "a</table>b")]
    [InlineData("tbody", "<tr></table><tr></tbody><td>")]
    public void A_fragment_that_closes_its_context_ends(string context, string markup)
    {
        HtmlElement element = HtmlDocument.Parse($"<table><{context} id=c></table>").GetElementById("c")!;

        Assert.NotNull(HtmlParser.ParseFragmentInto(markup, element));
    }

    [Fact]
    public void Reopening_formatting_at_the_depth_cap_survives_the_list_being_cleared()
    {
        var options = new HtmlParserOptions { MaxDepth = 5, RethrowInternalErrors = true };

        HtmlDocument document = HtmlParser.Parse("<tbody><option><b><caption><svg>x", options);

        Assert.Equal("x", document.Body!.InnerText);
    }

    // At the cap the inner template's cells take outer markers with them, so </i> finds the outer <i>, which the table puts
    // out of scope although the inner one is open. Moving the table before itself then failed.
    [Fact]
    public void A_formatting_end_tag_leaves_an_outer_element_the_table_puts_out_of_scope()
    {
        var options = new HtmlParserOptions { MaxDepth = 12, RethrowInternalErrors = true };
        HtmlElement row = HtmlDocument.Parse("<table><tr id=r></table>").GetElementById("r")!;

        HtmlNode result = HtmlParser.ParseFragmentInto(
            "<i><template><u>1<tr><td>2<table>3<i><template><u>4<td>5<td>6</template><t></i>",
            row,
            options
        );

        Assert.NotNull(result);
    }

    [Fact]
    public void Every_table_tag_after_every_other_ends_at_the_depth_cap_too()
    {
        string[] tags = ["table", "caption", "colgroup", "col", "tbody", "thead", "tr", "td", "th", "template", "select", "div"];
        string[] tokens = [.. tags.Select(t => $"<{t}>"), .. tags.Select(t => $"</{t}>")];
        foreach (int depth in (int[])[512, 6, 5, 4])
        {
            var options = new HtmlParserOptions { MaxDepth = depth, RethrowInternalErrors = true };
            foreach (string first in tokens)
            foreach (string second in tokens)
            foreach (string third in tokens)
            {
                _ = HtmlParser.Parse($"<table>{first}{second}{third}x", options);
                _ = HtmlParser.Parse($"{first}{second}{third}</table>x", options);
            }
        }
    }
}
