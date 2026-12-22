using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.JpegXl;

// The animation rows (phase 10): animations, layers coalesced through every blend mode, crops, the reference slots,
// alpha and spot colours, every displayed frame decoded within its limits.
[Trait("Category", "Conformance")]
public sealed class JxlAnimationConformanceTests
{
    public static TheoryData<string, string> Rows() => JxlConformance.Rows("animation");

    [Theory]
    [MemberData(nameof(Rows))]
    public void Decodes_as_djxl_does(string corpusName, string id) => JxlConformance.Check(corpusName, id);
}
