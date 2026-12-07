using Darkraise.Text.Html.Core;
using Darkraise.Text.Html.Parsing;
using Darkraise.Text.Html.XPath;

namespace Darkraise.Tests.Text.Html;

public class XPathOrderTests
{
    private readonly HtmlDocument _doc;
    private readonly HtmlElement _html;
    private readonly HtmlElement _head;
    private readonly HtmlElement _body;
    private readonly HtmlElement _div;
    private readonly HtmlElement _a1;
    private readonly HtmlElement _a2;
    private readonly HtmlElement _b;
    private readonly HtmlElement _c;

    public XPathOrderTests()
    {
        _doc = HtmlParser.Parse("<div><a href='1'><b></b></a><c></c><a href='2'></a></div>");
        _html = _doc.DocumentElement!;
        _head = Elements(_doc, "head")[0];
        _body = _doc.Body!;
        _div = Elements(_doc, "div")[0];
        _a1 = Elements(_doc, "a")[0];
        _a2 = Elements(_doc, "a")[1];
        _b = Elements(_doc, "b")[0];
        _c = Elements(_doc, "c")[0];
    }

    [Fact]
    public void Reverse_axes_and_unions_are_in_document_order()
    {
        AssertNodes(_doc.SelectNodes("//c/ancestor-or-self::*"), _html, _body, _div, _c);
        AssertNodes(_doc.SelectNodes("//c | //a"), _a1, _c, _a2);
        AssertNodes(
            _doc.SelectNodes("//a | //a/@href | //b"),
            _a1,
            _a1.GetAttributeNode("href")!,
            _b,
            _a2,
            _a2.GetAttributeNode("href")!
        );
        AssertNodes(_doc.SelectNodes("//b/ancestor::* | //c/ancestor::*"), _html, _body, _div, _a1);
    }

    [Fact]
    public void Positions_count_along_the_axis()
    {
        AssertNodes(_doc.SelectNodes("//c/preceding::*[1]"), _b);
        AssertNodes(_doc.SelectNodes("//c/ancestor::*[1]"), _div);
        AssertNodes(_doc.SelectNodes("//c/preceding-sibling::*[1]"), _a1);
        AssertNodes(_doc.SelectNodes("(//c/ancestor::*)[1]"), _html);
        AssertNodes(_doc.SelectNodes("//c/preceding::*"), _head, _a1, _b);
    }

    [Fact]
    public void Nested_elements_of_one_name_are_in_document_order()
    {
        var doc = new HtmlDocument();
        var html = doc.AppendChild(doc.CreateElement("html"));
        var div = html.AppendChild(doc.CreateElement("div"));
        var a1 = (HtmlElement)div.AppendChild(doc.CreateElement("a"));
        a1.SetAttribute("id", "1");
        var a2 = (HtmlElement)a1.AppendChild(doc.CreateElement("a"));
        a2.SetAttribute("id", "2");
        var a3 = (HtmlElement)div.AppendChild(doc.CreateElement("a"));
        a3.SetAttribute("id", "3");

        var ids = doc.SelectNodes("//a").Select(n => ((HtmlElement)n).GetAttribute("id")).ToList();

        Assert.Equal(["1", "2", "3"], ids);
    }

    [Fact]
    public void The_first_node_of_a_set_is_the_first_in_document_order()
    {
        Assert.Equal("html", XPathEvaluator.Default.EvaluateString("name(ancestor::*)", _c));
        Assert.Equal("1", XPathEvaluator.Default.EvaluateString("string(//a/@href | //c/preceding::a/@href)", _doc));
    }

    [Fact]
    public void Sort_orders_nodes_of_two_trees()
    {
        var x = new HtmlElement("x");
        var y = (HtmlElement)x.AppendChild(new HtmlElement("y"));
        var href = _a1.GetAttributeNode("href")!;

        var sorted = new XPathDocumentOrder().Sort([_a2, href, y, x, _b, _a1, _a1]);

        AssertNodes(sorted, _a1, href, _b, _a2, x, y);
    }

    private static List<HtmlElement> Elements(HtmlDocument doc, string name) =>
        doc.DocumentElement!.DescendantElements().Where(e => e.LocalName == name).ToList();

    private static void AssertNodes(IReadOnlyList<HtmlNode> actual, params HtmlNode[] expected)
    {
        Assert.Equal(expected.Length, actual.Count);
        for (var i = 0; i < expected.Length; i++)
        {
            Assert.Same(expected[i], actual[i]);
        }
    }
}
