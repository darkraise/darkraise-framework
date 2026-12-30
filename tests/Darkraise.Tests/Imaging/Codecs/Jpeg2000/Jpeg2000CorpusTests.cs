using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Jpeg2000;

// What conformance/jpeg2000 has to exercise. A group names it in the manifest; jpeg2000_generate.py sets them.
// ConformanceTests decodes the rows.
public sealed class Jpeg2000CorpusTests
{
    public static TheoryData<string, int> Floors =>
        new()
        {
            { "reversible", 20 },
            { "irreversible", 20 },
            { "htj2k", 20 },
            { "depth", 20 },
            { "signed", 6 },
            { "levels", 6 },
            { "layers", 6 },
            { "progression", 10 },
            { "poc", 1 },
            { "precincts", 5 },
            { "code-blocks", 4 },
            { "code-block-style", 16 },
            { "quantization", 1 },
            { "roi", 2 },
            { "tiles", 16 },
            { "tile-parts", 3 },
            { "origin", 3 },
            { "small", 12 },
            { "subsampling", 14 },
            { "components", 3 },
            { "rct", 3 },
            { "ict", 3 },
            { "jp2", 28 },
            { "boxes", 4 },
            { "channels", 3 },
            { "palette", 4 },
            { "alpha", 6 },
            { "sycc", 8 },
            { "esycc", 1 },
            { "cmyk", 3 },
            { "lab", 2 },
            { "icc", 3 },
            { "markers", 2 },
            { "damage", 14 },
            { "refusal", 12 },
        };

    private static ConformanceManifest Load(string set) =>
        ConformanceManifest.Load(VerificationAssets.Path(Path.Combine("conformance", set, "manifest.json")));

    [Theory]
    [MemberData(nameof(Floors))]
    public void The_corpus_has_files_of_every_kind(string group, int atLeast)
    {
        ConformanceCase[] cases = [.. Load("jpeg2000").Cases.Where(row => row.Groups!.Contains(group))];

        Assert.True(cases.Length >= atLeast, $"{group}: {cases.Length}");
        Assert.All(cases, row => Assert.Equal(row.Groups!.Contains("refusal") ? "refuse" : "decode", row.Outcome));
    }

    [Fact]
    public void The_standards_codestreams_and_the_high_throughput_files_are_in_the_nightly_set()
    {
        ConformanceManifest nightly = Load("jpeg2000-t803");

        Assert.Equal(57, nightly.Cases.Count(row => row.Groups!.Contains("t803")));
        Assert.Equal(4, nightly.Cases.Count(row => row.Groups!.Contains("htj2k")));
        Assert.All(nightly.Cases, row => Assert.Equal("decode", row.Outcome));
    }
}
