using System.Xml.Linq;
using Darkraise.Text.Html.Core;
using Darkraise.Text.Html.Serialization;

namespace Darkraise.Tests.Text.Html;

public sealed class XhtmlSerializerTests
{
    private static readonly XNamespace Xhtml = "http://www.w3.org/1999/xhtml";
    private static readonly XNamespace Ops = "http://www.idpf.org/2007/ops";

    [Theory]
    [InlineData("<p>a<br>b", "<br />", "a|b")]
    [InlineData("<img src=x alt=y>", "<img src=\"x\" alt=\"y\" />", "")]
    [InlineData("<p>a & b < c</p>", "a &amp; b &lt; c", "a & b < c")]
    [InlineData("<p>&nbsp;&eacute;</p>", "&#160;&#233;", " é")]
    [InlineData("<ul><li>one<li>two</ul>", "<li>one</li><li>two</li>", "one|two")]
    public void OutputIsWellFormedXml(string html, string expectedFragment, string expectedText)
    {
        var xhtml = XhtmlSerializer.Serialize(HtmlDocument.Parse(html));

        var document = XDocument.Parse(xhtml);
        Assert.StartsWith("<?xml version=\"1.0\" encoding=\"utf-8\"?>", xhtml, StringComparison.Ordinal);
        Assert.Contains(expectedFragment, xhtml, StringComparison.Ordinal);
        Assert.DoesNotContain("'", xhtml, StringComparison.Ordinal);
        var body = document.Root!.Element(Xhtml + "body")!;
        var leaves = body.DescendantNodes().OfType<XText>().Select(text => text.Value);
        Assert.Equal(expectedText, string.Join("|", leaves));
    }

    [Fact]
    public void KeepsXhtmlNamespaceAndEpubType()
    {
        const string html = """
            <html xmlns="http://www.w3.org/1999/xhtml" xmlns:epub="http://www.idpf.org/2007/ops" xml:lang="en">
            <head><title>T</title></head>
            <body><section epub:type="chapter"><p>Text</p></section></body>
            </html>
            """;

        var xhtml = XhtmlSerializer.Serialize(HtmlDocument.Parse(html));

        var root = XDocument.Parse(xhtml).Root!;
        Assert.Equal(Xhtml + "html", root.Name);
        Assert.Contains("<html xmlns=\"http://www.w3.org/1999/xhtml\"", xhtml, StringComparison.Ordinal);
        Assert.Equal("en", (string?)root.Attribute(XNamespace.Xml + "lang"));
        var section = root.Descendants(Xhtml + "section").Single();
        Assert.Equal("chapter", (string?)section.Attribute(Ops + "type"));
        Assert.Contains("epub:type=\"chapter\"", xhtml, StringComparison.Ordinal);
        Assert.Contains("xmlns:epub=\"http://www.idpf.org/2007/ops\"", xhtml, StringComparison.Ordinal);
    }

    [Fact]
    public void EpubType_WithoutDeclaration_GetsTheOpsNamespace()
    {
        var xhtml = XhtmlSerializer.Serialize(HtmlDocument.Parse("<section epub:type=\"chapter\">x</section>"));

        var section = XDocument.Parse(xhtml).Descendants(Xhtml + "section").Single();
        Assert.Equal("chapter", (string?)section.Attribute(Ops + "type"));
    }

    [Fact]
    public void DeepNesting_ThrowsInsteadOfOverflowingTheStack()
    {
        var html = string.Concat(Enumerable.Repeat("<div>", 5000)) + "x";

        Assert.Throws<InvalidOperationException>(() => XhtmlSerializer.Serialize(HtmlDocument.Parse(html)));
    }

    [Theory]
    [InlineData("<!DOCTYPE html PUBLIC \"-//W3C//DTD XHTML 1.1//EN\" \"http://www.w3.org/TR/xhtml11/DTD/xhtml11.dtd\"><p>x</p>", "<!DOCTYPE html PUBLIC \"-//W3C//DTD XHTML 1.1//EN\" \"http://www.w3.org/TR/xhtml11/DTD/xhtml11.dtd\">")]
    [InlineData("<!DOCTYPE html SYSTEM 'a\" [<!ENTITY e \"boom\">]'><p>x</p>", "<!DOCTYPE html>")]
    [InlineData("<!DOCTYPE html><p>x</p>", "<!DOCTYPE html>")]
    public void Doctype_OnlyKnownIdentifiersAreCopied(string html, string expectedDoctype)
    {
        var xhtml = XhtmlSerializer.Serialize(HtmlDocument.Parse(html));

        Assert.Contains(expectedDoctype, xhtml, StringComparison.Ordinal);
        Assert.DoesNotContain("ENTITY", xhtml, StringComparison.Ordinal);
    }

    [Fact]
    public void CharactersOutsideXml_AreDroppedAndCounted()
    {
        var xhtml = XhtmlSerializer.Serialize(HtmlDocument.Parse("<p>a\u0001b\u000Bc</p>"), out var dropped);

        Assert.Equal(2, dropped);
        Assert.Equal("abc", XDocument.Parse(xhtml).Descendants(Xhtml + "p").Single().Value);
    }
}
