using Darkraise.Text.Html.Core;
using Darkraise.Text.Html.Parsing;

namespace Darkraise.Tests.Text.Html;

// The trees are Chrome's.
public sealed class HtmlDocumentStartTests
{
    [Theory]
    [InlineData("<!-- c -->\n<!DOCTYPE html>\n<!-- d -->\n<html lang=en>\n<head><title>t</title></head><body class=k>x")]
    [InlineData(" <!-- c --><!DOCTYPE html><!-- d --><html lang=en><head><title>t</title><body class=k>x")]
    public void A_comment_before_the_html_element_is_the_documents(string markup)
    {
        HtmlDocument document = HtmlParser.Parse(markup);

        Assert.Equal(
            [HtmlNodeType.Comment, HtmlNodeType.DocumentType, HtmlNodeType.Comment, HtmlNodeType.Element],
            document.ChildNodes.Select(node => node.NodeType)
        );
        Assert.Equal("en", document.DocumentElement!.GetAttribute("lang"));
        Assert.Equal("title", Assert.Single(document.Head!.Children).LocalName);
        Assert.Equal("k", document.Body!.GetAttribute("class"));
        Assert.Equal("x", document.Body.InnerHtml);
    }

    [Fact]
    public void A_second_head_is_ignored()
    {
        HtmlDocument document = HtmlParser.Parse("<head><title>a</title><head></head><head id=z><meta></head><p>b");

        Assert.Equal("<title>a</title><meta>", document.Head!.InnerHtml);
        Assert.Equal("<p>b</p>", document.Body!.InnerHtml);
    }

    [Fact]
    public void A_no_break_space_is_text_and_not_white_space()
    {
        Assert.Equal("\u00A0<table><tbody><tr></tr></tbody></table>", TextOf("<table>\u00A0<tr>"));
        Assert.Equal("\u00A0", TextOf("<head></head>\u00A0<body>"));

        static string TextOf(string markup) => HtmlParser.Parse(markup).Body!.InnerHtml.Replace("&nbsp;", "\u00A0");
    }
}
