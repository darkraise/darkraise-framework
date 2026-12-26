using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.JpegXl;

// The filter rows (phase 7): Gaborish and the edge-preserving filter, progressive passes and LF frames, decoded within
// the suite's limits.
[Trait("Category", "Conformance")]
public sealed class JxlFilterConformanceTests
{
    public static TheoryData<string, string> Rows() => JxlConformance.Rows("filters");

    [Theory]
    [MemberData(nameof(Rows))]
    public void Decodes_as_djxl_does(string corpusName, string id) => JxlConformance.Check(corpusName, id);
}
