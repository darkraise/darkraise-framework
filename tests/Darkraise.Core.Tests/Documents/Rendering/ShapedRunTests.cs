using Darkraise.Documents.Rendering;
using Darkraise.Layout.Text;
using Darkraise.Text.FontCollections;
using Darkraise.Text.Fonts;

namespace Darkraise.Tests.Documents.Rendering;

/// <summary>Runs of one direction, cut out of their paragraph.</summary>
public sealed class ShapedRunTests
{
    private const string Cases = "tests/assets/verification/conformance/shaping/cases/";

    // Letters, digits and brackets of Latin, Hebrew and Arabic.
    private const string Mixed = Cases + "text-rendering-tests/FDArrayTest257.otf";

    // Of Arabic it has sheen and sukun, whose forms are chosen by joining alone.
    private const string Joining = Cases + "text-rendering-tests/TestGPOSFour.ttf";

    private static readonly TextRunContext Backwards = new() { IsRightToLeft = true };

    private readonly record struct Glyph(int Id, int Cluster, float X, float Advance);

    private static (ShapedTextMeasurer Measurer, FontHandle Font) Load(string path)
    {
        FontCollection fonts = new FontCollectionBuilder().AddFile(RepositoryFiles.Path(path)).Build();
        var measurer = new ShapedTextMeasurer(fonts);
        return (measurer, measurer.ResolveFont(new FontQuery([fonts.Fonts[0].Family], 100, 400, FontSlant.Normal)));
    }

    private static float[] Carets(string path, string text, TextRunContext? context)
    {
        (ShapedTextMeasurer measurer, FontHandle font) = Load(path);
        var carets = new float[text.Length + 1];
        measurer.MeasureRun(font, text, context, carets, out _);
        return carets;
    }

    private static List<Glyph> Set(string path, string text, TextRunContext? context, float spacing = 0)
    {
        (ShapedTextMeasurer measurer, FontHandle font) = Load(path);
        float[] carets = Carets(path, text, context);
        float[] advances = [.. carets.Zip(carets.Skip(1), (from, to) => to - from + spacing)];
        var glyphs = new List<Glyph>();
        foreach (ShapedTextMeasurer.PlacedRun placed in measurer.Place(font, text, context, advances))
        {
            float scale = (float)(placed.Size / placed.Font.UnitsPerEm);
            float x = (float)placed.X;
            foreach (var glyph in placed.Run.Glyphs.Span)
            {
                glyphs.Add(
                    new Glyph(
                        (int)glyph.GlyphId,
                        glyph.Cluster,
                        MathF.Round(x + glyph.XOffset * scale, 2),
                        MathF.Round(glyph.XAdvance * scale, 2)
                    )
                );
                x += glyph.XAdvance * scale;
            }
        }
        return glyphs;
    }

    [Fact]
    public void A_bracket_alone_is_mirrored()
    {
        Assert.Equal(Set(Mixed, ")", null)[0].Id, Set(Mixed, "(", Backwards)[0].Id);
        Assert.NotEqual(Set(Mixed, "(", null)[0].Id, Set(Mixed, "(", Backwards)[0].Id);
    }

    [Theory]
    [InlineData("123")]
    [InlineData("abc")]
    [InlineData("\u05D0\u05D1 1a!")]
    public void Everything_runs_from_right_to_left(string text)
    {
        List<Glyph> glyphs = Set(Mixed, text, Backwards);

        Assert.Equal(Enumerable.Range(0, text.Length).Reverse(), glyphs.Select(glyph => glyph.Cluster));
        Assert.Equal(0, glyphs[0].X);
    }

    [Fact]
    public void A_run_from_left_to_right_keeps_its_letters_in_order_whatever_they_are()
    {
        List<Glyph> glyphs = Set(Mixed, "\u05D0\u05D1", new TextRunContext());

        Assert.Equal([0, 1], glyphs.Select(glyph => glyph.Cluster));
    }

    [Fact]
    public void Offsets_grow_from_where_the_run_begins()
    {
        float[] alone = [.. "ab(".Select(c => Carets(Mixed, c.ToString(), Backwards)[1])];

        float[] carets = Carets(Mixed, "ab(", Backwards);

        Assert.Equal(0, carets[0]);
        Assert.Equal(alone[0], carets[1], 0.01f);
        Assert.Equal(alone[0] + alone[1], carets[2], 0.01f);
        Assert.Equal(alone.Sum(), carets[3], 0.01f);
    }

    [Fact]
    public void Letter_spacing_is_left_of_a_letter_read_leftwards()
    {
        List<Glyph> close = Set(Mixed, "ab", Backwards);
        List<Glyph> spaced = Set(Mixed, "ab", Backwards, spacing: 5);

        Assert.Equal(close[0].X + 5, spaced[0].X, 0.02f);
        Assert.Equal(close[1].X + 10, spaced[1].X, 0.02f);
        Assert.Equal(close[1].Advance + 5, spaced[1].Advance, 0.02f);
    }

    [Fact]
    public void Lines_a_shaper_ends_follow_each_other_leftwards()
    {
        List<Glyph> glyphs = Set(Mixed, "ab\u2028cd", Backwards);

        Assert.Equal([4, 3, 1, 0], glyphs.Where(glyph => glyph.Cluster != 2).Select(glyph => glyph.Cluster));
    }

    // Sheen in each place of a word, for which the font has a glyph each, and with a mark.
    [Theory]
    [InlineData("\u0634\u0634\u0634", 1)]
    [InlineData("\u0634\u0634\u0634", 2)]
    [InlineData("\u0634\u0652\u0634", 2)]
    public void Arabic_cut_in_two_has_the_glyphs_and_the_width_of_the_whole(string text, int cut)
    {
        List<Glyph> whole = Set(Joining, text, Backwards);
        TextRunContext first = TextRunContext.Of(text, 0, cut, isRightToLeft: true)!;
        TextRunContext second = TextRunContext.Of(text, cut, text.Length - cut, isRightToLeft: true)!;

        List<Glyph> parts = [.. Set(Joining, text[cut..], second), .. Set(Joining, text[..cut], first)];

        Assert.Equal(whole.Select(glyph => glyph.Id), parts.Select(glyph => glyph.Id));
        Assert.Equal(
            Carets(Joining, text, Backwards)[^1],
            Carets(Joining, text[..cut], first)[^1] + Carets(Joining, text[cut..], second)[^1],
            0.05f
        );
        Assert.NotEqual(
            whole.Select(glyph => glyph.Id),
            [.. Set(Joining, text[cut..], Backwards).Concat(Set(Joining, text[..cut], Backwards)).Select(glyph => glyph.Id)]
        );
    }

    [Theory]
    [InlineData("Office, (1) \"Wave\"")]
    [InlineData("a\tb\nc")]
    public void Latin_text_is_the_same_with_an_empty_context(string text)
    {
        Assert.Equal(Carets(Mixed, text, null), Carets(Mixed, text, new TextRunContext()));
        Assert.Equal(Set(Mixed, text, null), Set(Mixed, text, new TextRunContext()));
    }
}
