using Darkraise.Text.Html.Core;
using Darkraise.Text.Html.Extensions;
using Darkraise.Text.Html.Parsing;
using Darkraise.Text.Html.XPath;

namespace Darkraise.Tests.Text.Html;

public class XPathAttributeTests
{
    private static readonly XPathEvaluator Evaluator = XPathEvaluator.Default;

    private readonly HtmlDocument _doc;
    private readonly HtmlElement _div;
    private readonly HtmlElement _a1;
    private readonly HtmlElement _a2;
    private readonly HtmlElement _b;
    private readonly HtmlElement _c;

    public XPathAttributeTests()
    {
        _doc = HtmlParser.Parse("<div><a href='1'><b></b></a><c></c><a href='2'></a></div>");
        _div = Element(_doc, "div");
        _a1 = Elements(_doc, "a")[0];
        _a2 = Elements(_doc, "a")[1];
        _b = Element(_doc, "b");
        _c = Element(_doc, "c");
    }

    [Fact]
    public void Attribute_predicates_and_strings_keep_their_results()
    {
        AssertNodes(_doc.SelectNodes("//a[@href='1']"), _a1);
        AssertNodes(_doc.SelectNodes("//a[contains(@href, '2')]"), _a2);
        AssertNodes(_doc.SelectNodes("//a[@href]"), _a1, _a2);
        AssertNodes(_doc.SelectNodes("//a[not(@title)]"), _a1, _a2);
        Assert.Equal("1", Evaluator.EvaluateString("@href", _a1));
        Assert.Equal("1", Evaluator.EvaluateString("string(//a/@href)", _doc));
        Assert.Equal(2, Evaluator.EvaluateNumber("count(//@href)", _doc));
    }

    [Fact]
    public void Comparisons_with_a_missing_attribute_are_false()
    {
        Assert.Empty(_doc.SelectNodes("//a[@title='']"));
        Assert.Empty(_doc.SelectNodes("//a[@title!='x']"));

        var href = Assert.IsAssignableFrom<IReadOnlyList<HtmlNode>>(Evaluator.Evaluate("@href", _a1));
        AssertNodes(href, _a1.GetAttributeNode("href")!);

        AssertNodes(_doc.SelectNodes("//div[a/@href != '1']"), _div);
        AssertNodes(_doc.SelectNodes("//a[@href != '1']"), _a2);
        AssertNodes(_doc.SelectNodes("//a[@href = '1']"), _a1);
    }

    [Fact]
    public void An_attribute_with_an_empty_value_exists()
    {
        var doc = HtmlParser.Parse("<input disabled><input>");
        var inputs = Elements(doc, "input");

        AssertNodes(doc.SelectNodes("//input[@disabled]"), inputs[0]);
        AssertNodes(doc.SelectNodes("//input[not(@disabled)]"), inputs[1]);
    }

    [Fact]
    public void A_boolean_is_compared_with_whether_the_attribute_exists()
    {
        var doc = HtmlParser.Parse("<input disabled><input>");
        var inputs = Elements(doc, "input");

        AssertNodes(doc.SelectNodes("//input[@disabled = true()]"), inputs[0]);
        AssertNodes(doc.SelectNodes("//input[true() = @disabled]"), inputs[0]);
        AssertNodes(doc.SelectNodes("//input[@disabled != false()]"), inputs[0]);
        AssertNodes(doc.SelectNodes("//input[@disabled = false()]"), inputs[1]);
        AssertNodes(doc.SelectNodes("//input[false() = @disabled]"), inputs[1]);
        AssertNodes(doc.SelectNodes("//input[@disabled != true()]"), inputs[1]);
    }

    [Fact]
    public void Attribute_steps_return_the_attribute_nodes()
    {
        var h1 = _a1.GetAttributeNode("href")!;
        var h2 = _a2.GetAttributeNode("href")!;

        AssertNodes(_doc.SelectNodes("//a/@href"), h1, h2);

        var doc = HtmlParser.Parse("<p id=\"i\" class=\"c\" data-x=\"1\"></p><q z=\"1\" a=\"2\"></q>");
        var p = Element(doc, "p");
        var q = Element(doc, "q");
        Assert.Equal(3, p.Attributes.Count());
        AssertNodes(doc.SelectNodes("//@*"), [.. p.Attributes, .. q.Attributes]);

        AssertNodes(_doc.SelectNodes("//a/@href/.."), _a1, _a2);
        AssertNodes(_doc.SelectNodes("//a/attribute::node()"), h1, h2);
        AssertNodes(_doc.SelectNodes("//a/@HREF"), h1, h2);
        Assert.Empty(_doc.SelectNodes("//a/@href/text()"));
        Assert.Empty(_doc.SelectNodes("//div/@*"));
    }

    [Fact]
    public void Names_and_string_functions_see_attributes()
    {
        Assert.Equal("href", Evaluator.EvaluateString("name(//a/@href)", _doc));
        Assert.Equal("href", Evaluator.EvaluateString("local-name(//a/@href)", _doc));
        AssertNodes(
            _doc.SelectNodes("//@*[starts-with(name(), 'hr')]"),
            _a1.GetAttributeNode("href")!,
            _a2.GetAttributeNode("href")!
        );
    }

    [Fact]
    public void Axes_from_an_attribute()
    {
        var h = _a1.GetAttributeNode("href")!;

        AssertNodes(h.SelectNodes("self::node()"), h);
        Assert.Empty(h.SelectNodes("self::*"));
        Assert.DoesNotContain(h.SelectNodes("ancestor-or-self::*[self::node() = '1' and not(self::a)]"), n => n is HtmlAttribute);
        AssertNodes(h.SelectNodes("parent::*"), _a1);

        var ancestors = h.SelectNodes("ancestor::*");
        HtmlNode[] expectedAncestors = [_doc.DocumentElement!, _doc.Body!, _div, _a1];
        Assert.Equal(expectedAncestors.Length, ancestors.Count);
        foreach (var expected in expectedAncestors)
        {
            Assert.Contains(ancestors, n => ReferenceEquals(n, expected));
        }

        AssertNodes(ancestors, expectedAncestors);
        Assert.Same(h, h.SelectNodes("ancestor-or-self::node()")[^1]);

        Assert.Empty(h.SelectNodes("child::node()"));
        Assert.Empty(h.SelectNodes("descendant::node()"));
        Assert.Empty(h.SelectNodes("following-sibling::node()"));
        Assert.Empty(h.SelectNodes("preceding-sibling::node()"));

        AssertNodes(h.SelectNodes("following::*[1]"), _b);

        var following = h.SelectNodes("following::*");
        Assert.Contains(following, n => ReferenceEquals(n, _b));
        Assert.Contains(following, n => ReferenceEquals(n, _c));
        Assert.Contains(following, n => ReferenceEquals(n, _a2));
        Assert.DoesNotContain(following, n => n is HtmlAttribute);

        var preceding = h.SelectNodes("preceding::*");
        Assert.DoesNotContain(preceding, n => n is HtmlElement { LocalName: "a" or "html" or "body" or "div" });
    }

    [Fact]
    public void Absolute_paths_and_id_from_an_attribute()
    {
        var doc = HtmlParser.Parse("<div id=\"x\"><a href=\"1\"></a></div>");
        var a = Element(doc, "a");
        var h = a.GetAttributeNode("href")!;

        var fromAttribute = h.SelectNodes("/html/body");
        AssertNodes(fromAttribute, [.. a.SelectNodes("/html/body")]);
        AssertNodes(fromAttribute, doc.Body!);
        AssertNodes(h.SelectNodes("id('x')"), Element(doc, "div"));

        foreach (var node in doc.SelectNodes("//@*[starts-with(name(), 'hr')]"))
        {
            node.Remove();
        }

        Assert.False(a.HasAttribute("href"));
    }

    private static HtmlElement Element(HtmlDocument doc, string name) => Elements(doc, name)[0];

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
