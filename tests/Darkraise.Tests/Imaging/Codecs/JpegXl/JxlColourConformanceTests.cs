using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.JpegXl;

// The colour rows (phase 8): every signalled encoding in modular and XYB form, PQ and HLG at 10 to 16 bits, and the
// YCbCr pixels of the recompressed JPEGs, decoded within their limits.
[Trait("Category", "Conformance")]
public sealed class JxlColourConformanceTests
{
    public static TheoryData<string, string> Rows() => JxlConformance.Rows("colour");

    [Theory]
    [MemberData(nameof(Rows))]
    public void Decodes_as_djxl_does(string corpusName, string id) => JxlConformance.Check(corpusName, id);
}
