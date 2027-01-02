using Darkraise.Documents.Rendering;
using Darkraise.Graphics;
using Darkraise.Graphics.Text;
using Darkraise.Imaging;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Layout.Painting;
using Darkraise.Layout.Text;
using Darkraise.Text.FontCollections;
using Darkraise.Text.Fonts;
using Darkraise.Web;
using Darkraise.Web.Fonts;

namespace Darkraise.Tests.Documents.Rendering;

/// <summary>What the painter of pages makes of display items, down to its surface.</summary>
public sealed class PagePainterTests
{
    private sealed class RecordingSurface : PageSurface
    {
        internal List<int> Glyphs { get; } = [];

        internal List<RectD> Fills { get; } = [];

        internal override void Fill(GraphicsPath path, Paint paint, FillRule rule = FillRule.NonZero) =>
            Fills.Add(path.GetControlBounds());

        internal override void DrawText(string text, PlacedRun run, PointD origin, Paint? paint)
        {
            foreach (var glyph in run.Run.Glyphs.Span)
                Glyphs.Add((int)glyph.GlyphId);
        }

        internal override void Save() { }

        internal override void Restore() { }

        internal override void Transform(Matrix3x2D matrix) { }

        internal override void Clip(GraphicsPath path, FillRule rule = FillRule.NonZero) { }

        internal override void Stroke(GraphicsPath path, Stroke stroke, Paint paint) { }

        internal override void DrawImage(WebImageFrame frame, string? location, RectD place, ImageSampling sampling) { }

        internal override void BeginGroup(double opacity, PaintBlend blend) { }

        internal override void EndGroup() { }
    }

    private static RecordingSurface Painted(string text, TextRunContext? context)
    {
        FontCollection fonts = new FontCollectionBuilder()
            .AddFile(
                RepositoryFiles.Path(
                    "tests/assets/verification/conformance/shaping/cases/text-rendering-tests/FDArrayTest257.otf"
                )
            )
            .Build();
        var measurer = new ShapedTextMeasurer(fonts);
        FontHandle font = measurer.ResolveFont(new FontQuery([fonts.Fonts[0].Family], 50, 400, FontSlant.Normal));
        float[] carets = new float[text.Length + 1];
        measurer.MeasureRun(font, text, context, carets, out _);
        float[] advances = [.. carets.Zip(carets.Skip(1), (from, to) => to - from)];
        var black = new DisplayColor(0, 0, 0, 1);
        var run = new TextRunItem(null, text, font, 10, 60, advances, black)
        {
            Context = context,
            Shadows = [new TextShadow(0, 0, 0, black)],
        };
        var surface = new RecordingSurface();
        PagePainter.Paint(
            new PageItems([run], [0, 100], isPaper: true, _ => 50, TestContext.Current.CancellationToken),
            0,
            new DisplayRect(0, 0, 200, 100),
            isPaper: true,
            surface,
            measurer,
            null,
            1,
            TestContext.Current.CancellationToken
        );
        return surface;
    }

    [Fact]
    public void A_run_is_drawn_and_casts_its_shadow_in_its_direction()
    {
        RecordingSurface leftwards = Painted("(a", new TextRunContext { IsRightToLeft = true });
        RecordingSurface seen = Painted("a)", null);

        Assert.Equal(2, seen.Glyphs.Count);
        Assert.Equal(seen.Glyphs, leftwards.Glyphs);
        Assert.Single(seen.Fills);
        Assert.Equal(seen.Fills, leftwards.Fills);
    }
}
