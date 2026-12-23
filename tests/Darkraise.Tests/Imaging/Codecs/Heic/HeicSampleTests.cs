using System.Security.Cryptography;
using Darkraise.AotTests.Modules;
using Darkraise.Imaging.Tests.Codecs.Heic.Encoding;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Heic;

// The files HeicChecks decodes and the planes and slices HeicEncodeChecks holds in the NativeAOT app are the heic and
// heic-encode corpora's, byte for byte.
public sealed class HeicSampleTests
{
    [Theory]
    [InlineData("alpha-grid")]
    [InlineData("alpha-depth")]
    [InlineData("single-10bit")]
    public void The_embedded_sample_is_the_corpus_file(string caseId)
    {
        byte[] sample = caseId switch
        {
            "alpha-grid" => HeicSamples.AlphaGrid,
            "alpha-depth" => HeicSamples.AlphaDepth,
            _ => HeicSamples.Single10,
        };

        Assert.Equal(HeicCorpus.File(HeicCorpus.Row(caseId)), sample);
    }

    public static TheoryData<string> Slices() => new(HeicEncodeChecks.Slices.Select(slice => slice.Case));

    [Theory]
    [MemberData(nameof(Slices))]
    public void The_embedded_picture_is_the_corpus_case(string caseId)
    {
        HeicSlice slice = HeicEncodeChecks.Slices.Single(s => s.Case == caseId);
        HeicEncodeCase row = HeicEncodeCorpus.Case(caseId);

        Assert.Equal(
            (row.CodedWidth, row.CodedHeight, row.HasChroma, row.Settings),
            (slice.Width, slice.Height, slice.HasChroma, slice.Settings)
        );
        Assert.Equal(File.ReadAllBytes(HeicEncodeCorpus.PathOf(row.Planes)), slice.Planes());
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(HeicEncodeCorpus.Slice(row))), slice.Sha256);
    }
}
