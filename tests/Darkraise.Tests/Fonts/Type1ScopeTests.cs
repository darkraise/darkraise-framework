using System.Text;
using System.Text.Json;
using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.Text.Fonts;
using Xunit;
using static Darkraise.Tests.Fonts.Type1Builder;

namespace Darkraise.Tests.Fonts;

/// <summary>
/// Plain Type1 fonts are read and other PostScript fonts are refused as unsupported, not as damaged; the corpus's damaged
/// Type1 fonts fail as their cases say.
/// </summary>
public sealed class Type1ScopeTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [Trait("Category", "Conformance")]
    [InlineData("malformed-type1-cid-keyed")]
    [InlineData("malformed-type1-eexec-truncated")]
    [InlineData("malformed-type1-multiple-master")]
    [InlineData("malformed-type1-nested-seac")]
    public void Every_malformed_case_keeps_its_contract(string id)
    {
        FontCorpusCase row = FontCorpus.Case(id);
        FontCorpus.Require(row);
        JsonElement expect = row.Expect!.Value;
        var sink = new OutlineRecorder();
        FontFile? font = null;

        Exception? raised = Record.Exception(() => font = FontCorpus.LoadFont(row, Token));
        if (expect.GetProperty("stage").GetString() == "glyph")
        {
            Assert.Null(raised);
            int glyph = expect.GetProperty("glyph").GetInt32();
            raised = Record.Exception(() => font!.Faces[0].DefaultInstance.GetOutline((ushort)glyph, sink, Token));
            Assert.Contains($"Glyph {glyph} ", raised?.Message, StringComparison.Ordinal);
        }

        Assert.Equal(expect.GetProperty("exception").GetString(), raised?.GetType().Name);
        Assert.Empty(sink.Steps);
    }

    [Fact]
    public void The_list_holds_every_malformed_Type1_case()
    {
        Assert.Equal(4, FontCorpus.Cases.Count(row => row.Id.StartsWith("malformed-type1-", StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData("/WeightVector [0.5 0.5] def")]
    [InlineData("/FontInfo 5 dict dup begin /BlendDesignPositions [[0] [1]] def end def")]
    [InlineData("/Blend 3 dict dup begin /FontBBox {{0 0} {0 0} {9 9} {9 9}} def end def")]
    [InlineData("/CIDFontName /Hand def")]
    [InlineData("/CIDFontType 0 def")]
    [InlineData("/FontType 3 def")]
    [InlineData("/FontType 42 def")]
    public void Other_kinds_of_PostScript_fonts_are_unsupported(string entry)
    {
        byte[] font = new Type1Builder { Dictionary = entry, Glyphs = [(".notdef", Code("0 250 hsbw endchar"))] }.Build();
        using IByteSource source = ByteSource.FromMemory(font);

        Assert.Throws<UnsupportedFormatException>(() => FontFile.Load(font, cancellationToken: Token));
        Assert.Throws<UnsupportedFormatException>(() => FontFile.ReadInfo(source, new FontLoadOptions(), Token));
    }

    [Theory]
    [InlineData("%!PS-AdobeFont-1.0: Hand", true)]
    [InlineData("%!FontType1-1.0: Hand", true)]
    [InlineData("%!PS-Adobe-3.0 Resource-CIDFont", false)]
    [InlineData("%!PS-TrueTypeFont", false)]
    [InlineData("%!PS", false)]
    public void The_first_line_tells_a_Type1_font(string header, bool isRead)
    {
        byte[] font = new Type1Builder { Header = header, Glyphs = [(".notdef", Code("0 250 hsbw endchar"))] }.Build();

        Exception? raised = Record.Exception(() => FontFile.Load(font, cancellationToken: Token));

        Assert.Equal(isRead ? null : typeof(UnsupportedFormatException), raised?.GetType());
    }

    [Fact]
    public void The_format_option_does_not_take_Type1()
    {
        Assert.Throws<ArgumentException>(() => new FontLoadOptions { Format = FontFormat.Type1 });
        Assert.Throws<UnsupportedFormatException>(() =>
            FontFile.Load(Encoding.ASCII.GetBytes("%!PS-AdobeFont-1.0"), new FontLoadOptions { Format = FontFormat.Cff }, Token)
        );
    }
}
