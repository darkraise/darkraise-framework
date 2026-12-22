using System.Text;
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

    [Theory]
    [InlineData("utf-8", false)]
    [InlineData("utf-8", true)]
    [InlineData("utf-16", false)]
    [InlineData("utf-16", true)]
    [InlineData("utf-16BE", false)]
    [InlineData("utf-32", false)]
    public async Task A_byte_order_mark_is_not_part_of_the_text(string name, bool explicitEncoding)
    {
        const string markup = "<!DOCTYPE html><html><head><title>é</title></head><body><p>x</p></body></html>";
        Encoding encoding = Encoding.GetEncoding(name);
        byte[] bytes = [.. encoding.GetPreamble(), .. encoding.GetBytes(markup)];
        Encoding? given = explicitEncoding ? encoding : null;

        foreach (
            HtmlDocument document in (HtmlDocument[])
                [
                    HtmlParser.Parse(new MemoryStream(bytes), given),
                    await HtmlParser.ParseAsync(new MemoryStream(bytes), given),
                    HtmlParser.Parse("\uFEFF" + markup),
                ]
        )
        {
            Assert.Equal("é", Assert.Single(document.Head!.Children).InnerText);
            Assert.Equal("<p>x</p>", document.Body!.InnerHtml);
            Assert.Equal(HtmlNodeType.DocumentType, document.FirstChild!.NodeType);
        }
    }
}
