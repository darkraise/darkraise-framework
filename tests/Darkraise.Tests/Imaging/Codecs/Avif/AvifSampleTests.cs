using Darkraise.AotTests.Modules;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Avif;

// The files AvifChecks decodes in the NativeAOT app are the avif-decode corpus's, byte for byte.
public sealed class AvifSampleTests
{
    [Theory]
    [InlineData("gen-grain-d10")]
    [InlineData("gen-delta-d10")]
    [InlineData("gen-superres-d12")]
    [InlineData("gen-grid-alpha")]
    [InlineData("gen-sequence-intra-alpha")]
    public void The_embedded_sample_is_the_corpus_file(string caseId)
    {
        byte[] sample = caseId switch
        {
            "gen-grain-d10" => AvifSamples.Grain10,
            "gen-delta-d10" => AvifSamples.Delta10,
            "gen-superres-d12" => AvifSamples.Superres12,
            "gen-grid-alpha" => AvifSamples.GridAlpha,
            _ => AvifSamples.SequenceAlpha,
        };

        using var corpus = AvifCorpus.Load("avif-decode");
        var row = corpus.Cases.Single(c => c.GetProperty("id").GetString() == caseId);
        byte[] file = File.ReadAllBytes(Path.Combine(corpus.Directory, row.GetProperty("file").GetString()!));
        if (file.AsSpan().StartsWith("version https://git-lfs"u8))
            Assert.Skip("the avif-decode cases are not fetched from Git LFS");
        Assert.Equal(file, sample);
    }
}
