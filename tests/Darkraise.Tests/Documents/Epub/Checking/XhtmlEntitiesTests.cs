using System.Net;
using System.Net.Sockets;
using System.Xml;
using Darkraise.Documents.Epub.Checking;

namespace Darkraise.Tests.Documents.Epub.Checking;

public sealed class XhtmlEntitiesTests
{
    [Fact]
    public void Xhtml11WithNbsp_Parses()
    {
        const string xhtml = """
            <?xml version="1.0" encoding="UTF-8"?>
            <!DOCTYPE html PUBLIC "-//W3C//DTD XHTML 1.1//EN" "http://www.w3.org/TR/xhtml11/DTD/xhtml11.dtd">
            <html xmlns="http://www.w3.org/1999/xhtml"><body><p>a&nbsp;b</p></body></html>
            """;

        var document = new XmlDocument { XmlResolver = null };
        using (var reader = XmlReader.Create(new StringReader(xhtml), XhtmlEntities.CreateReaderSettings(new EpubCheckOptions())))
        {
            document.Load(reader);
        }

        Assert.Equal("a\u00A0b", document.DocumentElement!.InnerText);
    }

    [Theory]
    [InlineData("-//W3C//DTD XHTML 1.0 Strict//EN", "http://www.w3.org/TR/xhtml1/DTD/xhtml1-strict.dtd")]
    [InlineData("-//W3C//DTD XHTML 1.0 Transitional//EN", "http://www.w3.org/TR/xhtml1/DTD/xhtml1-transitional.dtd")]
    [InlineData("-//W3C//DTD XHTML 1.0 Frameset//EN", "http://www.w3.org/TR/xhtml1/DTD/xhtml1-frameset.dtd")]
    public void Xhtml10Doctypes_ResolveTheEntitySets(string publicId, string systemId)
    {
        var xhtml = $"""
            <!DOCTYPE html PUBLIC "{publicId}" "{systemId}">
            <html xmlns="http://www.w3.org/1999/xhtml"><body><p>&eacute;&hellip;&euro;</p></body></html>
            """;

        Assert.Equal("é…€", Parse(xhtml));
    }

    [Theory]
    [InlineData("http://example.com/x.dtd")]
    [InlineData("file:///C:/Windows/win.ini")]
    public void UnknownUri_Refused(string uri)
    {
        var resolver = XhtmlEntities.CreateXmlResolver();

        Assert.Throws<XmlException>(() => resolver.GetEntity(new Uri(uri), null, typeof(Stream)));
        Assert.Throws<XmlException>(() => Parse($"""<!DOCTYPE html SYSTEM "{uri}"><html>&nbsp;</html>"""));
    }

    [Fact]
    public void LocalTargets_NeverOpened()
    {
        var dtd = Path.Combine(Path.GetTempPath(), $"darkraise-entities-{Guid.NewGuid():N}.dtd");
        File.WriteAllText(dtd, """<!ENTITY spy "read">""");
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;

            // Either target, if opened, would define &spy; and the parse would succeed.
            Assert.Throws<XmlException>(() => Parse($"""<!DOCTYPE r SYSTEM "{new Uri(dtd).AbsoluteUri}"><r>&spy;</r>"""));
            Assert.Throws<XmlException>(() => Parse($"""<!DOCTYPE r SYSTEM "http://127.0.0.1:{port}/x.dtd"><r>&spy;</r>"""));
            Assert.False(listener.Pending());
        }
        finally
        {
            listener.Stop();
            File.Delete(dtd);
        }
    }

    [Fact]
    public void EntityExpansion_Capped()
    {
        var xml = $"""<!DOCTYPE r [<!ENTITY big "{new string('x', 100_001)}">]><r>&big;</r>""";

        Assert.Throws<XmlException>(() => Parse(xml));
    }

    private static string Parse(string xml)
    {
        using var reader = XmlReader.Create(new StringReader(xml), XhtmlEntities.CreateReaderSettings(new EpubCheckOptions()));
        var text = string.Empty;
        while (reader.Read())
        {
            if (reader.NodeType == XmlNodeType.Text)
            {
                text += reader.Value;
            }
        }

        return text;
    }
}
