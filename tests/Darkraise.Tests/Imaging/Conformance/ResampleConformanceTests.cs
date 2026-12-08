using Darkraise.Imaging.Resampling;
using Darkraise.Imaging.Testing;
using Xunit;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;

namespace Darkraise.Imaging.Tests.Conformance;

[Trait("Category", "Conformance")]
public sealed class ResampleConformanceTests
{
    private static readonly Lazy<ResampleCorpus> Corpus = new(ResampleCorpus.Load);

    public static IEnumerable<TheoryDataRow<string>> ComparedCases()
    {
        var excluded = Corpus.Value.Excluded.Select(e => e.Id).ToHashSet(StringComparer.Ordinal);
        return Corpus.Value.Cases.Where(c => !excluded.Contains(c.Id)).Select(c => new TheoryDataRow<string>(c.Id));
    }

    [Theory]
    [MemberData(nameof(ComparedCases))]
    public void Every_compared_case_matches_the_reference(string id)
    {
        ResampleCase row = Corpus.Value.Cases.Single(c => c.Id == id);
        switch (Corpus.Value.Availability(row))
        {
            case ConformanceVerdict.Skip skip:
                Assert.Skip(skip.Reason);
                break;
            case ConformanceVerdict.Fail fail:
                Assert.Fail(fail.Message);
                break;
        }

        using PixelBuffer source = ResampleCorpus.ReadSamples(row);
        using PixelBuffer expected = ResampleCorpus.ReadExpected(row);
        using PixelBuffer resized = Resampler.Resize(
            source,
            row.TargetSize,
            new ResampleOptions { Filter = row.Filter, LinearLight = row.LinearLight },
            TestContext.Current.CancellationToken
        );

        double error = ResampleCorpus.MaxError(resized, expected);
        double tolerance = Corpus.Value.Tolerance(source.Format);
        Assert.True(error <= tolerance, $"{id}: the largest difference is {error:G6}, the tolerance {tolerance:G6}");
    }
}
