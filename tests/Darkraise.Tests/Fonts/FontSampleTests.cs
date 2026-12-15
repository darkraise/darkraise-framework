using Darkraise.AotTests.Modules;
using Xunit;

namespace Darkraise.Tests.Fonts;

/// <summary>The fonts the NativeAOT checks embed are the corpus's.</summary>
[Trait("Category", "Conformance")]
public sealed class FontSampleTests
{
    [Theory]
    [InlineData("small-sans-ttf")]
    [InlineData("small-jp-cid")]
    public void The_embedded_sample_is_the_corpus_file(string id)
    {
        FontCorpusCase row = FontCorpus.Case(id);
        FontCorpus.Require(row);

        byte[] sample = id == "small-sans-ttf" ? FontSamples.TrueType : FontSamples.VerticalCff;

        Assert.Equal(FontCorpus.Read(row.File), sample);
    }
}
