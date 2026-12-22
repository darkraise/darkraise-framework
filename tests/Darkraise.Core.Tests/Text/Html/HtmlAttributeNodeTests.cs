using Darkraise.Text.Html;
using Darkraise.Text.Html.Core;
using Darkraise.Text.Html.Extensions;
using Darkraise.Text.Html.Parsing;
using Darkraise.Text.Html.Serialization;

namespace Darkraise.Tests.Text.Html;

public class HtmlAttributeNodeTests
{
    [Fact]
    public void An_attribute_is_a_node_with_its_value()
    {
        var doc = HtmlParser.Parse("<a href=\"x?a=1&amp;b=2\" title=\"\">l</a>");
        var a = doc.DocumentElement!.DescendantElements().First(e => e.LocalName == "a");
        var attr = a.GetAttributeNode("href")!;

        HtmlNode node = attr;
        Assert.Equal(HtmlNodeType.Attribute, node.NodeType);
        Assert.Equal(6, (int)node.NodeType);
        Assert.Equal("href", node.NodeName);
        Assert.Equal("x?a=1&b=2", node.NodeValue);
        Assert.Equal("x?a=1&b=2", node.InnerText);
        Assert.Equal("x?a=1&amp;b=2", node.InnerHtml);
        Assert.Equal("href=\"x?a=1&amp;b=2\"", node.OuterHtml);
        Assert.Equal("href=\"x?a=1&amp;b=2\"", node.ToString());
        Assert.Null(node.ParentNode);
        Assert.Null(node.FirstChild);
        Assert.Null(node.NextSibling);
        Assert.Null(node.PreviousSibling);
        Assert.Empty(node.ChildNodes);
        Assert.Empty(node.Ancestors());

        node.NodeValue = null;
        Assert.Equal(string.Empty, attr.Value);

        Assert.Equal("title=\"\"", a.GetAttributeNode("title")!.OuterHtml);
    }

    [Fact]
    public void An_attribute_knows_its_document()
    {
        var doc = HtmlParser.Parse("<p id=\"t\">x</p>");
        var p = doc.DocumentElement!.DescendantElements().First(e => e.LocalName == "p");
        var attr = p.GetAttributeNode("id")!;

        Assert.Same(doc, attr.OwnerDocument);
        Assert.Null(new HtmlAttribute("x").OwnerDocument);

        var second = HtmlParser.Parse("<html><body></body></html>");
        p.Remove();
        second.Body!.AppendChild(p);

        Assert.Same(second, attr.OwnerDocument);
    }

    [Fact]
    public void Clone_returns_a_detached_attribute()
    {
        var doc = HtmlParser.Parse("<p id=\"t\">x</p>");
        var attr = doc.DocumentElement!.DescendantElements().First(e => e.LocalName == "p").GetAttributeNode("id")!;

        var clone = Assert.IsType<HtmlAttribute>(attr.Clone());

        Assert.Equal("id", clone.Name);
        Assert.Equal("t", clone.Value);
        Assert.Null(clone.OwnerElement);
        Assert.NotSame(attr, clone);
    }

    [Fact]
    public void An_attribute_is_never_a_child()
    {
        var doc = HtmlParser.Parse("<p class=\"c\">text</p>");
        var element = doc.DocumentElement!.DescendantElements().First(e => e.LocalName == "p");
        var attr = element.GetAttributeNode("class")!;

        Assert.Throws<HtmlDomException>(() => attr.AppendChild(new HtmlTextNode("x")));
        Assert.Throws<HtmlDomException>(() => element.AppendChild(attr));
        Assert.Throws<HtmlDomException>(() => element.InsertBefore(attr, element.FirstChild));
        Assert.Throws<HtmlDomException>(() => element.InsertBefore(attr, null));
        Assert.Throws<HtmlDomException>(() => element.ReplaceChild(attr, element.FirstChild!));

        Assert.Same(attr, element.GetAttributeNode("class"));
        Assert.Equal(1, element.ChildCount);
        Assert.IsType<HtmlTextNode>(element.FirstChild);

        var root = doc.DocumentElement!;
        Assert.DoesNotContain(root.ChildNodes, n => n is HtmlAttribute);
        Assert.DoesNotContain(root.Descendants(), n => n is HtmlAttribute);
        Assert.DoesNotContain(root.SelectNodes("child::node()"), n => n is HtmlAttribute);
        Assert.DoesNotContain(root.SelectNodes("descendant::node()"), n => n is HtmlAttribute);
    }

    [Fact]
    public void Remove_takes_an_attribute_off_its_element()
    {
        var doc = HtmlParser.Parse("<p onclick=\"x()\">t</p>");
        var element = doc.DocumentElement!.DescendantElements().First(e => e.LocalName == "p");
        var attr = element.GetAttributeNode("onclick")!;

        attr.Remove();

        Assert.False(element.HasAttribute("onclick"));
        Assert.Null(attr.OwnerElement);

        attr.Remove();
        Assert.Null(attr.OwnerElement);
    }

    [Fact]
    public void Attributes_keep_the_order_they_were_added_in()
    {
        var element = new HtmlElement("div");
        foreach (var name in new[] { "a", "b", "c" })
        {
            element.SetAttribute(name, "");
        }

        element.RemoveAttribute("a");
        element.SetAttribute("d", "");
        element.SetAttribute("b", "1");
        element.SetAttribute("a", "");

        Assert.Equal(["b", "c", "d", "a"], element.Attributes.Select(attribute => attribute.Name));
    }

    [Fact]
    public void The_writer_writes_an_attribute_node()
    {
        var href = new HtmlAttribute("href", "x?a=1&b=2");
        var quoted = new HtmlAttribute("v", "it's \"q\"");
        var single = new HtmlWriterOptions { AttributeQuoteChar = '\'' };

        Assert.Equal("href=\"x?a=1&amp;b=2\"", HtmlWriter.Write(href));
        Assert.Equal("href='x?a=1&amp;b=2'", HtmlWriter.Write(href, single));
        Assert.Equal("v=\"it's &quot;q&quot;\"", HtmlWriter.Write(quoted));
        Assert.Equal("v='it&#39;s \"q\"'", HtmlWriter.Write(quoted, single));
    }
}
