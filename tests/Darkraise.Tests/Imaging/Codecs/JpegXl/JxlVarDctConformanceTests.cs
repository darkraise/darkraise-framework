using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.JpegXl;

// The VarDCT rows (phase 6): XYB VarDCT images without restoration filters, colour and gray, one group and several,
// decoded within the suite's limits.
[Trait("Category", "Conformance")]
public sealed class JxlVarDctConformanceTests
{
    public static TheoryData<string, string> Rows() => JxlConformance.Rows("vardct");

    [Theory]
    [MemberData(nameof(Rows))]
    public void Decodes_as_djxl_does(string corpusName, string id) => JxlConformance.Check(corpusName, id);
}
