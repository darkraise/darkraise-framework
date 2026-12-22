using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.JpegXl;

// The modular-core rows (phase 4): lossless modular images coded without transforms, decoded exactly.
[Trait("Category", "Conformance")]
public sealed class JxlModularCoreConformanceTests
{
    public static TheoryData<string, string> Rows() => JxlConformance.Rows("modular-core");

    [Theory]
    [MemberData(nameof(Rows))]
    public void Decodes_as_djxl_does(string corpusName, string id) => JxlConformance.Check(corpusName, id);
}
