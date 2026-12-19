using Darkraise.AotTests.Modules;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Heic;

// The files HeicChecks decodes in the NativeAOT app are the heic corpus's, byte for byte.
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
}
