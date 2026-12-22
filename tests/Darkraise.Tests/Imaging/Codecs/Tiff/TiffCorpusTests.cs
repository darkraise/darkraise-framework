using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Tiff;

// Both TIFF sets through the default registry, as ConformanceTests runs them, so that the TIFF rows can be checked
// alone. The push run leaves the class out: ConformanceTests runs the same rows there.
[Trait("Category", "Corpus")]
public sealed class TiffCorpusTests
{
    private static readonly CodecRegistry Registry = CodecRegistry.CreateDefault();

    private static readonly Lazy<VerificationAssets> Assets = new(VerificationAssets.Locate);

    private static readonly ConformanceGates Gates = ConformanceGates.Parse(
        Environment.GetEnvironmentVariable("DARKRAISE_CONFORMANCE_GATES")
    );

    public static TheoryData<string, string> Rows() => TiffCorpus.Rows(_ => true);

    [Theory]
    [MemberData(nameof(Rows))]
    public void A_row_agrees_with_libtiff(string set, string id)
    {
        ConformanceVerdict verdict = ConformanceRunner.Evaluate(
            Registry,
            TiffCorpus.Case(set, id),
            VerificationAssets.Path(Path.Combine("conformance", set)),
            Assets.Value.Tolerances,
            Assets.Value.Register.ById($"conformance.{set}").Gate,
            Gates
        );
        switch (verdict)
        {
            case ConformanceVerdict.Skip skip:
                Assert.Skip(skip.Reason);
                break;
            case ConformanceVerdict.Fail fail:
                Assert.Fail(fail.Message);
                break;
        }
    }
}
