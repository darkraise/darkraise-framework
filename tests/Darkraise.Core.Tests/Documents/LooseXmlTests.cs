using System.Xml.Linq;
using Darkraise.Documents;

namespace Darkraise.Tests.Documents;

public sealed class LooseXmlTests
{
    [Theory]
    [InlineData("<a xmlns=\"b\u001ec\" xmlns:d=\"e\u0001\"><d:f d:g=\"h\u0002\"/></a>")]
    [InlineData("<a xmlns=\"http://www.w3.org/2000/xmlns/\"/>")]
    [InlineData("<a \u0001:href b\u0002=\"c\"/>")]
    [InlineData("<a xMlns=\"http://example.com/\"/>")]
    [InlineData("<a xmlns:b=\"\" b:xmlns=\"http://example.com/\"/>")]
    [InlineData("<a xmlns:b=\"http://www.w3.org/2000/xmlns/\" b:c=\"\"><b:d/></a>")]
    [InlineData(
        "<a xmlns=\"http://www.w3.org/XML/1998/namespace\"><b xmlns:c=\"http://www.w3.org/XML/1998/namespace\" c:d=\"\"/></a>"
    )]
    public void What_is_read_can_be_written_whatever_its_names_are(string text)
    {
        foreach (bool isHtml in (bool[])[false, true])
        {
            XElement? root = LooseXml.Read(text, "", isHtml, out _, TestContext.Current.CancellationToken);

            XElement again = XElement.Parse(root!.ToString());

            Assert.Equal("a", again.Name.LocalName);
        }
    }

    [Theory]
    [InlineData("<a><b/><c xmlns='d'><e/></c><f:g xmlns:f='h'/></a>")]
    [InlineData("<a><b><c xmlns='d'><e/></c></b><f:g xmlns:f='h'/>")]
    public void An_element_that_names_no_namespace_gets_the_one_that_is_given(string text)
    {
        XElement root = LooseXml.Read(text, "x", isHtml: false, out _, TestContext.Current.CancellationToken)!;

        Assert.Equal(["{x}a", "{x}b", "{d}c", "{d}e", "{h}g"], root.DescendantsAndSelf().Select(one => one.Name.ToString()));
    }
}
