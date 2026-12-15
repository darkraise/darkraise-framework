using Darkraise.AotTests.Modules;
using Xunit;
using static Darkraise.Tests.Fonts.Type1Builder;

namespace Darkraise.Tests.Fonts;

/// <summary>The fonts the NativeAOT checks embed are the corpus's, and one this project's builder writes.</summary>
public sealed class FontSampleTests
{
    [Theory]
    [Trait("Category", "Conformance")]
    [InlineData("small-sans-ttf")]
    [InlineData("small-jp-cid")]
    [InlineData("synth-avar2")]
    [InlineData("synth-cff2-vsindex")]
    [InlineData("small-sans-woff")]
    [InlineData("small-sans-woff2")]
    public void The_embedded_sample_is_the_corpus_file(string id)
    {
        FontCorpusCase row = FontCorpus.Case(id);
        FontCorpus.Require(row);

        byte[] sample = id switch
        {
            "small-sans-ttf" => FontSamples.TrueType,
            "small-jp-cid" => FontSamples.VerticalCff,
            "synth-cff2-vsindex" => FontSamples.Cff2,
            "small-sans-woff" => FontSamples.Woff,
            "small-sans-woff2" => FontSamples.Woff2,
            _ => FontSamples.Variable,
        };

        Assert.Equal(FontCorpus.Read(row.File), sample);
    }

    // The corpus's smallest Type1 font is 77 KB.
    [Fact]
    public void The_embedded_Type1_sample_is_the_builders()
    {
        byte[] built = new Type1Builder
        {
            Dictionary = "/FontName /Hand-Bold def /FamilyName (Hand Sans) def /Weight (Bold) def /FontBBox {0 0 500 900} def",
            Trailer = "",
            Subroutines = [(0, Code("100 vlineto return"))],
            Glyphs =
            [
                (".notdef", Code("0 250 hsbw endchar")),
                ("acute", Code("30 333 hsbw 0 500 rmoveto 50 10 20 30 hvcurveto closepath endchar")),
                ("A", Code("20 1201 2 div hsbw 0 hmoveto 0 callsubr 300 hlineto closepath endchar")),
                ("Aacute", Code("20 600 hsbw 30 130 180 65 194 seac")),
            ],
        }.BuildSegmented();

        Assert.True(built.AsSpan().SequenceEqual(FontSamples.Type1), Convert.ToBase64String(built));
    }
}
