using System.Xml.Linq;
using Darkraise.Documents.Epub;
using Darkraise.Documents.Epub.Format.Readers;

namespace Darkraise.Tests.Documents.Epub;

public class OpfReaderVersionTests
{
    [Fact]
    public void Read_UnsupportedVersion_ThrowsEpubParseException()
    {
        var xml = XDocument.Parse("<package version=\"4.0\" xmlns=\"http://www.idpf.org/2007/opf\"/>");

        var ex = Assert.Throws<EpubParseException>(() => OpfReader.Read(xml));

        Assert.Equal("EPUB parsing error: Unsupported EPUB version: 4.0.", ex.Message);
    }
}
