using Darkraise.Text.Html.Core;
using Darkraise.Text.Html.Parsing;

namespace Darkraise.Tests.Text.Html;

public sealed class HtmlSourcePositionTests
{
    private const string Page = "<!DOCTYPE html>\n<p id=p>one\n  <b id=b>two</b><!--c-->\n</p>";

    [Fact]
    public void Elements_carry_the_line_and_column_of_their_start_tag()
    {
        var document = HtmlParser.Parse(Page);

        Assert.Equal(new HtmlSourcePosition(2, 1), document.GetElementById("p")!.SourcePosition);
        Assert.Equal(new HtmlSourcePosition(3, 3), document.GetElementById("b")!.SourcePosition);
    }

    [Fact]
    public void Text_comments_and_the_doctype_carry_where_they_start()
    {
        var document = HtmlParser.Parse(Page);
        var b = document.GetElementById("b")!;

        Assert.Equal(new HtmlSourcePosition(1, 1), document.DocumentType!.SourcePosition);
        Assert.Equal(new HtmlSourcePosition(2, 9), document.GetElementById("p")!.FirstChild!.SourcePosition);
        Assert.Equal(new HtmlSourcePosition(3, 11), b.FirstChild!.SourcePosition);
        Assert.Equal(new HtmlSourcePosition(3, 18), b.NextSibling!.SourcePosition);
    }

    [Fact]
    public void Implied_elements_and_nodes_made_in_code_have_no_position()
    {
        var document = HtmlParser.Parse("<p>x</p>");

        Assert.False(document.DocumentElement!.SourcePosition.IsKnown);
        Assert.False(document.Body!.SourcePosition.IsKnown);
        Assert.False(document.CreateElement("div").SourcePosition.IsKnown);
        Assert.True(document.Body.FirstElementChild!.SourcePosition.IsKnown);
    }
}
