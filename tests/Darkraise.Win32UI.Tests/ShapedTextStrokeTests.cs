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
