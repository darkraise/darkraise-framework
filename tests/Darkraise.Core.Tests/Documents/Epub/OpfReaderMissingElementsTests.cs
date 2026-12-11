using System.Xml.Linq;
using Darkraise.Documents.Epub.Format.Readers;

namespace Darkraise.Tests.Documents.Epub;

public class OpfReaderMissingElementsTests
{
    [Fact]
    public void Read_PackageWithoutMetadataManifestOrSpine_ReturnsEmptyCollections()
    {
        var xml = XDocument.Parse("<package version=\"3.0\" xmlns=\"http://www.idpf.org/2007/opf\"/>");

        var opf = OpfReader.Read(xml);

        Assert.Empty(opf.Metadata.Creators);
        Assert.Empty(opf.Metadata.Titles);
        Assert.Empty(opf.Manifest.Items);
        Assert.Empty(opf.Spine.ItemRefs);
    }
}
