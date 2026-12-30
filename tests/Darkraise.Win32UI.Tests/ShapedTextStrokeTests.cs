using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Graphics.Direct2D;

namespace Darkraise.Win32UI.Tests;

// Which characters of an emboldened text are stroked: those DirectWrite gave a simulated bold, not the ones a real bold
// face or a colour font draws.
public sealed class ShapedTextStrokeTests
{
    [Fact]
    public void Only_simulated_bold_outlines_are_stroked()
    {
        GlyphRunData[] runs =
        [
            Run(0, emboldened: false, color: false),
            Run(1, emboldened: true, color: false),
            Run(2, emboldened: true, color: true),
        ];
        using var text = new ShapedText(
            runs,
            GlyphPlacement.Build(runs, [new(0, 1, 10), new(1, 1, 10), new(2, 1, 10)], 3),
            8,
            2,
            30
        );

        Assert.Equal([false, true, false], Enumerable.Range(0, 3).Select(text.StrokesAt));
    }

    // A fallback can give one character a simulated bold beside a real bold face that lacks it, where the regular face
    // has both in one run.
    [Fact]
    public void The_regular_text_is_batched_apart_where_stroking_starts()
    {
        GlyphRunData[] runs = [Run(0, emboldened: false, color: false), Run(1, emboldened: true, color: false)];
        GlyphRunData[] regular =
        [
            new()
            {
                EmSize = 16,
                X = 0,
                Y = 8,
                BidiLevel = 0,
                TextStart = 0,
                Indices = [1, 2],
                ClusterMap = [0, 1],
                Advances = [10, 10],
                Offsets = new DWRITE_GLYPH_OFFSET[2],
            },
        ];
        TextCluster[] clusters = [new(0, 1, 10), new(1, 1, 10)];
        using var text = new ShapedText(runs, GlyphPlacement.Build(runs, clusters, 2), 8, 2, 20)
        {
            ShapeRegular = () => new ShapedText(regular, GlyphPlacement.Build(regular, clusters, 2), 8, 2, 20),
        };

        Assert.Single(text.Regular!.DrawBatches);
        Assert.Equal([0, 1], text.RegularBatches.Select(b => text.Regular.Placements[b.PlacementIndex].TextStart));
        Assert.All(text.RegularBatches, b => Assert.Equal(1, b.GlyphCount));
    }

    // A terminal's cell is filled by its glyph; a web page's letter spacing leaves a gap after it.
    [Theory]
    [InlineData(false, 1.5f)]
    [InlineData(true, 1f)]
    public void A_glyph_fills_a_wider_advance_unless_it_keeps_its_shape(bool keepsShape, float scale)
    {
        GlyphRunData[] runs = [Run(0, emboldened: false, color: false), Run(1, emboldened: false, color: false)];
        TextCluster[] clusters = [new(0, 1, 15) { KeepsShape = keepsShape }, new(1, 1, 15) { KeepsShape = keepsShape }];

        GlyphPlacement[] placements = GlyphPlacement.Build(runs, clusters, 2);

        Assert.All(placements, placement => Assert.Equal(scale, placement.ScaleX));
        Assert.Equal([0f, 15f], placements.Select(placement => placement.DestinationX));
    }

    // A terminal gives no width to a cell it hides; a web page's character can take none and still show, as with a negative
    // letter spacing.
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void A_character_without_an_advance_is_hidden_unless_it_keeps_its_shape(bool keepsShape, bool hidden)
    {
        GlyphRunData[] runs = [Run(0, emboldened: false, color: false), Run(1, emboldened: false, color: false)];
        TextCluster[] clusters = [new(0, 1, 0) { KeepsShape = keepsShape }, new(1, 1, 10) { KeepsShape = keepsShape }];

        GlyphPlacement[] placements = GlyphPlacement.Build(runs, clusters, 2);

        Assert.Equal([hidden, false], placements.Select(placement => placement.IsHidden));
        Assert.Equal(2, GlyphDrawBatch.Build(runs, placements).Length);
    }

    // Light text is drawn twice over its edges, a simulated bold is stroked over its fill, and an emoji font has layers.
    [Theory]
    [InlineData(0, 128, false, false, false)]
    [InlineData(255, 128, false, false, true)]
    [InlineData(0, 128, true, false, true)]
    [InlineData(0, 128, false, true, true)]
    [InlineData(255, 255, true, true, false)]
    [InlineData(255, 0, true, true, false)]
    public void A_translucent_text_painted_in_layers_takes_its_opacity_as_a_whole(
        byte shade,
        byte alpha,
        bool color,
        bool emboldened,
        bool grouped
    )
    {
        GlyphRunData[] runs = [Run(0, emboldened, color)];
        using var text = new ShapedText(runs, GlyphPlacement.Build(runs, [new(0, 1, 10)], 1), 8, 2, 10)
        {
            ShapeRegular = emboldened ? () => throw new NotSupportedException() : null,
        };

        Assert.Equal(grouped, text.IsGrouped(new Color(shade, shade, shade, alpha)));
    }

    // Two letters of 10 on a line of 8 above and 2 below the baseline, with half that line on every side, and a mark set 30
    // above and 6 before its letter.
    [Fact]
    public void A_texts_ink_follows_its_marks_and_leaves_half_a_line_around_it()
    {
        GlyphRunData[] runs = [Run(0, emboldened: false, color: false), Run(1, emboldened: false, color: false)];
        TextCluster[] clusters = [new(0, 1, 10), new(1, 1, 10)];
        using var plain = new ShapedText(runs, GlyphPlacement.Build(runs, clusters, 2), 8, 2, 20);
        Assert.Equal((-5f, -13f, 25f, 7f), plain.Ink);

        runs[1].Offsets[0] = new DWRITE_GLYPH_OFFSET { AdvanceOffset = -6, AscenderOffset = 30 };
        using var marked = new ShapedText(runs, GlyphPlacement.Build(runs, clusters, 2), 8, 2, 20);
        Assert.Equal((-11f, -43f, 31f, 7f), marked.Ink);
    }

    private static GlyphRunData Run(int at, bool emboldened, bool color) =>
        new()
        {
            IsEmboldened = emboldened,
            HasColorGlyphs = color,
            EmSize = 16,
            X = at * 10,
            Y = 8,
            BidiLevel = 0,
            TextStart = at,
            Indices = [1],
            ClusterMap = [0],
            Advances = [10],
            Offsets = new DWRITE_GLYPH_OFFSET[1],
        };
}
