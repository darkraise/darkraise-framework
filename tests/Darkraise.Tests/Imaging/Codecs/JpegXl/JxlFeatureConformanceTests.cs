using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.JpegXl;

// The feature rows (phase 9): patches over a reference-only frame, noise and each upsampling factor,
// decoded within their limits.
[Trait("Category", "Conformance")]
public sealed class JxlFeatureConformanceTests
{
    public static TheoryData<string, string> Rows() => JxlConformance.Rows("features");

    [Theory]
    [MemberData(nameof(Rows))]
    public void Decodes_as_djxl_does(string corpusName, string id) => JxlConformance.Check(corpusName, id);
}
