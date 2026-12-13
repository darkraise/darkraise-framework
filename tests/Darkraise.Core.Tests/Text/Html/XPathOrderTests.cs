using Darkraise.Text.Html.Core;
using Darkraise.Text.Html.Parsing;
using Darkraise.Text.Html.XPath;
using Darkraise.Text.Html.XPath.Expressions;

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
        Assert.Equal("1", XPathEvaluator.Default.EvaluateString("string(//a[@href='2']/@href | //a[@href='1']/@href)", _doc));
        Assert.Equal(1, XPathEvaluator.Default.EvaluateNumber("number(//a[@href='2']/@href | //a[@href='1']/@href)", _doc));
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

    [Fact]
    public void Positional_predicates_after_a_double_slash_count_per_parent()
    {
        var doc = HtmlParser.Parse("<ul><li><a></a></li><li></li><li><a></a><a></a></li></ul><ul><li></li><li><a></a></li></ul>");
        var li = Elements(doc, "li");

        (string Predicate, HtmlNode[] Expected)[] cases =
        [
            ("[1]", [li[0], li[3]]),
            ("[last()]", [li[2], li[4]]),
            ("[position() = 2]", [li[1], li[4]]),
            ("[count(a)]", [li[0]]),
            ("[a]", [li[0], li[2], li[4]]),
            ("[not(a)]", [li[1], li[3]]),
        ];

        foreach (var (predicate, expected) in cases)
        {
            AssertNodes(doc.SelectNodes("//li" + predicate), expected);
            AssertNodes(doc.SelectNodes("/descendant-or-self::node()/child::li" + predicate), expected);
        }
    }

    [Fact]
    public void The_shortcut_is_taken_only_for_position_free_predicates()
    {
        string[] joined =
        [
            "//div",
            "//div[@id]",
            "//div[@id='x' and not(a)]",
            "//div[contains(@class, 'c')]",
            "//div[a | b]",
            "//div[(a)]",
        ];
        string[] kept =
        [
            "//div[1]",
            "//div[last()]",
            "//div[position() = 2]",
            "//div[count(a)]",
            "//div[@n + 1]",
            "//div[-1]",
            "//div[string-length(@id)]",
            "//div[a[position() = 1]]",
            "//div[(a)[1]]",
            "//a/@href",
        ];

        foreach (var xpath in joined)
        {
            Assert.Equal(1, EvaluationStepCount(xpath));
        }

        foreach (var xpath in kept)
        {
            Assert.Equal(2, EvaluationStepCount(xpath));
        }
    }

    [Fact]
    public void A_per_row_query_numbers_only_that_row()
    {
        var doc = LinkTable();
        var row = Elements(doc, "tr")[499];
        var order = new XPathDocumentOrder();

        var result = Evaluate("td/a", row, order);

        AssertNodes(result, [.. row.DescendantElements().Where(e => e.LocalName == "a")]);
        Assert.InRange(order.NumberedNodes, 0, 5);
    }

    [Fact]
    public void A_document_query_numbers_each_node_at_most_once()
    {
        var doc = LinkTable();
        var order = new XPathDocumentOrder();

        var result = Evaluate("//tr/td/a", doc, order);

        Assert.Equal(2000, result.Count);
        AssertNodes(result, [.. Elements(doc, "a")]);
        Assert.InRange(order.NumberedNodes, 0, CountNodes(doc));
    }

    [Fact]
    public void A_deep_chain_costs_linear_work()
    {
        const int depth = 20_000;
        var doc = new HtmlDocument();
        var divs = new HtmlElement[depth];
        divs[depth - 1] = doc.CreateElement("div");
        for (var i = depth - 2; i >= 0; i--)
        {
            divs[i] = doc.CreateElement("div");
            divs[i].AppendChild(divs[i + 1]);
        }

        doc.AppendChild(divs[0]);
        var order = new XPathDocumentOrder();

        var result = Evaluate("//div/div", doc, order);

        AssertNodes(result, divs[1..]);
        Assert.InRange(order.NumberedNodes + order.AncestorSteps, 0, 4 * (depth + 1));
    }

    [Fact]
    public void A_predicate_query_numbers_each_node_at_most_twice()
    {
        var doc = LinkTable();
        var order = new XPathDocumentOrder();

        var result = Evaluate("//tr[td/a]/td", doc, order);

        Assert.Equal(2000, result.Count);
        AssertNodes(result, [.. Elements(doc, "td")]);
        Assert.InRange(order.NumberedNodes, 0, 2 * CountNodes(doc));
    }

    private static HtmlDocument LinkTable() =>
        HtmlParser.Parse(
            "<table>" + string.Concat(Enumerable.Repeat("<tr><td><a></a></td><td><a></a></td></tr>", 1000)) + "</table>"
        );

    private static IReadOnlyList<HtmlNode> Evaluate(string xpath, HtmlNode node, XPathDocumentOrder order) =>
        (IReadOnlyList<HtmlNode>)XPathParser.Parse(xpath).Evaluate(new XPathEvaluationContext(node, 1, 1, null, order));

    private static int CountNodes(HtmlNode root)
    {
        var count = 0;
        var stack = new Stack<HtmlNode>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var node = stack.Pop();
            count++;
            if (node is HtmlElement element)
            {
                count += element.Attributes.Count();
            }

            for (var child = node.FirstChild; child is not null; child = child.NextSibling)
            {
                stack.Push(child);
            }
        }

        return count;
    }

    private static int EvaluationStepCount(string xpath) =>
        Assert.IsType<LocationPath>(XPathParser.Parse(xpath)).EvaluationStepCount;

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
