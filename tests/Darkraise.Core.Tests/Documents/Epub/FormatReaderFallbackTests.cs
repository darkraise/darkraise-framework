using System.Xml.Linq;
using Darkraise.Documents.Epub.Format.Readers;

namespace Darkraise.Tests.Documents.Epub;

public class FormatReaderFallbackTests
{
    [Fact]
    public void NcxReader_WithoutAHead_HasNoMeta() =>
        Assert.Empty(NcxReader.Read(XDocument.Parse("<ncx xmlns=\"http://www.daisy.org/z3986/2005/ncx/\"/>")).Meta);

    [Fact]
    public void NavReader_WithoutABody_HasNoNavs() =>
        Assert.Empty(NavReader.Read(XDocument.Parse("<html xmlns=\"http://www.w3.org/1999/xhtml\"/>")).Body.Navs);

    [Fact]
    public void OcfReader_WithoutRootfiles_HasNoRootFiles() =>
        Assert.Empty(
            OcfReader.Read(XDocument.Parse("<container xmlns=\"urn:oasis:names:tc:opendocument:xmlns:container\"/>")).RootFiles
        );
}
