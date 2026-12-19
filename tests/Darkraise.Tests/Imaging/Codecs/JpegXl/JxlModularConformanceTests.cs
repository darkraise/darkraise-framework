using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.JpegXl;

// The modular rows (phase 5): lossless modular images through RCT, palette, delta palette and squeeze, float samples
// and extra channels, decoded exactly or within the suite's limits.
[Trait("Category", "Conformance")]
public sealed class JxlModularConformanceTests
{
    public static TheoryData<string, string> Rows() => JxlConformance.Rows("modular");

    [Theory]
    [MemberData(nameof(Rows))]
    public void Decodes_as_djxl_does(string corpusName, string id) => JxlConformance.Check(corpusName, id);
}
