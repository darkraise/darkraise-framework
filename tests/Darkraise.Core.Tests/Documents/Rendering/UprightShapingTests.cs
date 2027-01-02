using Darkraise.Documents.Rendering;
using Darkraise.Layout.Text;
using Darkraise.Text.FontCollections;
using Darkraise.Text.Fonts;
using Darkraise.Text.Shaping;

namespace Darkraise.Tests.Documents.Rendering;

/// <summary>Runs of letters that stand upright, one below the other.</summary>
public sealed class UprightShapingTests
{
    private const string Cases = "tests/assets/verification/conformance/";

    // Of a few Japanese letters it has the vertical metrics, and the vertical form of the full stop.
    private const string Japanese = Cases + "fonts/cases/cff/darkraise-test-jp-regular.otf";

    // Without vertical metrics; with letters, digits and brackets of Latin.
    private const string Latin = Cases + "shaping/cases/text-rendering-tests/FDArrayTest257.otf";

    private static (ShapedTextMeasurer Measurer, FontHandle Font) Load(string path, float size)
    {
        FontCollection fonts = new FontCollectionBuilder().AddFile(RepositoryFiles.Path(path)).Build();
        var measurer = new ShapedTextMeasurer(fonts);
        return (measurer, measurer.ResolveFont(new FontQuery([fonts.Fonts[0].Family], size, 400, FontSlant.Normal)));
    }

    private static float[] Advances(ShapedTextMeasurer measurer, FontHandle font, string text, TextRunContext? context)
    {
        var carets = new float[text.Length + 1];
        measurer.MeasureRun(font, text, context, carets, out _);
        return [.. carets.Zip(carets.Skip(1), (from, to) => to - from)];
    }

    [Fact]
    public void A_font_says_how_high_its_letters_are()
    {
        const string text = "\u3042\u65E5\u3002\u30A2";
        (ShapedTextMeasurer measurer, FontHandle font) = Load(Japanese, 40);

        float[] advances = Advances(measurer, font, text, TextRunContext.Upright);
        ShapedTextMeasurer.PlacedRun[] placed = [.. measurer.Place(font, text, TextRunContext.Upright, advances)];

        ShapedGlyph[] glyphs = [.. placed.SelectMany(run => run.Run.Glyphs.ToArray())];
        ShapedGlyph[] shaped = TextShaper
            .Shape(placed[0].Run.Font, text, 0, text.Length, new ShapingOptions { Direction = ShapingDirection.TopToBottom })
            .Glyphs.ToArray();
        double scale = 40 / placed[0].Font.UnitsPerEm;
        Assert.Equal([0, 1, 2, 3], glyphs.Select(glyph => glyph.Cluster));
        Assert.Equal(shaped.Select(glyph => (float)(-glyph.YAdvance * scale)), advances);
        Assert.Equal(
            shaped.Select(glyph => (glyph.GlyphId, glyph.XOffset, glyph.YOffset)),
            glyphs.Select(glyph => (glyph.GlyphId, glyph.XOffset, glyph.YOffset))
        );
        // The runs follow each other without a gap.
        double y = 0;
        foreach (ShapedTextMeasurer.PlacedRun run in placed)
        {
            Assert.Equal(ShapingDirection.TopToBottom, run.Run.Direction);
            Assert.Equal(y, run.X, 0.001);
            y += run.Run.Glyphs.ToArray().Sum(glyph => -glyph.YAdvance) * scale;
        }
    }

    // Chrome 150 breaks the lines of a column that is 28em high behind 28 letters; 14pt is no whole number of 1/64 px.
    [Fact]
    public void A_column_of_as_many_ems_holds_as_many_letters()
    {
        (ShapedTextMeasurer measurer, FontHandle font) = Load(Japanese, 14 * 4 / 3f);

        float[] advances = Advances(measurer, font, new string('\u3042', 28), TextRunContext.Upright);

        Assert.Equal(28 * 18.66f, advances.Sum(), 0.001f);
    }

    [Fact]
    public void A_full_stop_has_its_form_for_vertical_text()
    {
        (ShapedTextMeasurer measurer, FontHandle font) = Load(Japanese, 40);

        ushort across = measurer.Place(font, "\u3002", null, [40])[0].Run.Glyphs.Span[0].GlyphId;
        ushort down = measurer.Place(font, "\u3002", TextRunContext.Upright, [40])[0].Run.Glyphs.Span[0].GlyphId;

        Assert.NotEqual(across, down);
    }

    // Hiragana, the characters of Han and a full stop: a letter shaped by another script's rules is in the same run for all that.
    [Fact]
    public void Letters_of_one_font_are_one_run()
    {
        const string text = "\u3042\u65E5\u30A2\u3002\u3042";
        (ShapedTextMeasurer measurer, FontHandle font) = Load(Japanese, 40);

        GlyphRun run = Assert.Single(measurer.Place(font, text, TextRunContext.Upright, [40, 40, 47, 40, 40])).Run;

        Assert.Equal((0, text.Length), (run.Start, run.Length));
        Assert.Equal([0, 1, 2, 3, 4], run.Glyphs.ToArray().Select(glyph => glyph.Cluster));
        float unit = run.Font.Face.UnitsPerEm / 40f;
        Assert.Equal([40, 40, 47, 40, 40], run.Glyphs.ToArray().Select(glyph => MathF.Round(-glyph.YAdvance / unit)));
    }

    // As Chrome 150 sets a font without vertical metrics.
    [Fact]
    public void Without_vertical_metrics_letters_are_as_far_apart_as_a_line_is_high()
    {
        (ShapedTextMeasurer measurer, FontHandle font) = Load(Latin, 23.4f);
        FontLineMetrics metrics = measurer.GetMetrics(font);
        float ascent = MathF.Round(metrics.Ascent);
        float height = ascent + MathF.Round(metrics.Descent);

        Assert.All(Advances(measurer, font, "ab1", TextRunContext.Upright), advance => Assert.Equal(height, advance, 0.001f));
        ShapedTextMeasurer.PlacedRun run = measurer.Place(font, "a", TextRunContext.Upright, [height])[0];
        Assert.Equal(MathF.Ceiling(height / 2) - ascent, run.Across, 0.001);
    }

    // As in Chrome 150, each letter's baseline is one ascent down its part of the column, so that a low one is not raised.
    [Fact]
    public void Without_vertical_metrics_letters_hang_from_one_ascent()
    {
        (ShapedTextMeasurer measurer, FontHandle font) = Load(Latin, 23.4f);
        float ascent = MathF.Round(measurer.GetMetrics(font).Ascent);
        const string text = "Ab1(";

        ShapedTextMeasurer.PlacedRun[] runs =
        [
            .. measurer.Place(font, text, TextRunContext.Upright, Advances(measurer, font, text, TextRunContext.Upright)),
        ];

        ShapedGlyph[] glyphs = [.. runs.SelectMany(run => run.Run.Glyphs.ToArray())];
        Assert.Equal(text.Length, glyphs.Length);
        Assert.All(glyphs, glyph => Assert.Equal(-ascent, glyph.YOffset * 23.4f / runs[0].Font.UnitsPerEm, 0.001f));
    }

    [Fact]
    public void Spacing_is_below_each_letter()
    {
        const string text = "\u3042\u30A2";
        (ShapedTextMeasurer measurer, FontHandle font) = Load(Japanese, 40);
        float[] advances = Advances(measurer, font, text, TextRunContext.Upright);
        float[] spaced = [.. advances.Select(advance => advance + 7)];

        ShapedGlyph[] near = [.. measurer.Place(font, text, TextRunContext.Upright, advances).SelectMany(Glyphs)];
        ShapedGlyph[] far = [.. measurer.Place(font, text, TextRunContext.Upright, spaced).SelectMany(Glyphs)];

        double unit = measurer.Place(font, text, TextRunContext.Upright, advances)[0].Font.UnitsPerEm / 40;
        Assert.Equal(near.Select(glyph => glyph.YOffset), far.Select(glyph => glyph.YOffset));
        Assert.All(near.Zip(far), pair => Assert.Equal(7 * unit, pair.First.YAdvance - pair.Second.YAdvance, 0.01));

        static ShapedGlyph[] Glyphs(ShapedTextMeasurer.PlacedRun run) => run.Run.Glyphs.ToArray();
    }

    // The outlines lie in the line as it is laid out, to the right: a letter's top is at its start, its left below the baseline.
    [Theory]
    [InlineData(Japanese, "\u65E5\u65E5")]
    [InlineData(Latin, "AA")]
    public void Outlines_stand_in_the_places_of_their_letters(string path, string text)
    {
        (ShapedTextMeasurer measurer, FontHandle font) = Load(path, 40);
        float[] advances = Advances(measurer, font, text, TextRunContext.Upright);
        var upright = new Bounds();
        var flat = new Bounds();

        Assert.True(measurer.TryWriteOutline(font, text, TextRunContext.Upright, advances, upright));
        measurer.TryWriteOutline(font, text[..1], null, [40], flat);

        double across = measurer.Place(font, text, TextRunContext.Upright, advances)[0].Across;
        Assert.InRange(upright.Left, 0, advances[0] / 2);
        Assert.InRange(upright.Right, advances[0] * 1.5, advances[0] * 2);
        Assert.InRange((upright.Top + upright.Bottom) / 2, across - 1, across + 1);
        Assert.Equal(flat.Right - flat.Left, upright.Bottom - upright.Top, 0.01);
        Assert.Equal(flat.Bottom - flat.Top, upright.Right - upright.Left - advances[0], 0.01);
    }

    private sealed class Bounds : IGlyphOutlineSink
    {
        internal float Left { get; private set; } = float.MaxValue;
        internal float Top { get; private set; } = float.MaxValue;
        internal float Right { get; private set; } = float.MinValue;
        internal float Bottom { get; private set; } = float.MinValue;

        public void MoveTo(float x, float y) => Add(x, y);

        public void LineTo(float x, float y) => Add(x, y);

        public void QuadraticTo(float controlX, float controlY, float x, float y) => Add(x, y);

        public void CubicTo(float control1X, float control1Y, float control2X, float control2Y, float x, float y) => Add(x, y);

        public void Close() { }

        private void Add(float x, float y)
        {
            (Left, Right) = (Math.Min(Left, x), Math.Max(Right, x));
            (Top, Bottom) = (Math.Min(Top, y), Math.Max(Bottom, y));
        }
    }
}
