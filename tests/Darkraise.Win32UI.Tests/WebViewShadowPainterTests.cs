using System.Numerics;
using Darkraise.Css;
using Darkraise.Imaging.Testing;
using Darkraise.Layout.Painting;
using Darkraise.Layout.Text;
using Darkraise.Text.Fonts;
using Darkraise.Web;
using Darkraise.Win32UI.Controls.Web;
using Darkraise.Win32UI.Graphics;
using static Darkraise.Win32UI.Tests.WebViewPainting;
using Color = Darkraise.Win32UI.Graphics.Color;
using CornerRadius = Darkraise.Layout.Painting.CornerRadius;

namespace Darkraise.Win32UI.Tests;

public sealed class WebViewShadowPainterTests
{
    private static BoxShadowItem Shadow(float x, float y, float blur, float spread, bool inset, float radius = 4)
    {
        var corner = new CornerRadius(radius, radius);
        return new BoxShadowItem(
            null,
            new DisplayRect(100, 100, 150, 130),
            new BoxRadii(corner, corner, corner, corner),
            x,
            y,
            blur,
            spread,
            Rgb(0, 0, 0, 0.5f),
            inset
        );
    }

    private static (float Left, float Top, float Right, float Bottom) Around(RecordingDrawingContext context) =>
        (
            context.Images.Min(part => part.DestX),
            context.Images.Min(part => part.DestY),
            context.Images.Max(part => part.DestX + part.DestW),
            context.Images.Max(part => part.DestY + part.DestH)
        );

    [Fact]
    public void A_blurred_shadow_is_drawn_from_its_raster_as_far_as_the_blur_reaches()
    {
        RecordingDrawingContext context = PaintItems(null, Shadow(2, 3, 6, 1, inset: false));

        Assert.Empty(context.Shadows);
        // Three standard deviations of half the blur, the spread and the offset.
        Assert.Equal((100f + 2 - 1 - 9, 100f + 3 - 1 - 9, 250f + 2 + 1 + 9, 230f + 3 + 1 + 9), Around(context));
        // The middle of the box shows no shadow.
        Assert.DoesNotContain(
            context.Images,
            part => part.DestX < 175 && part.DestX + part.DestW > 175 && part.DestY < 165 && part.DestY + part.DestH > 165
        );
        Assert.All(context.Images, part => Assert.Equal(BitmapInterpolation.Linear, part.Interpolation));
        Assert.Empty(context.PathClips);
    }

    [Fact]
    public void An_inset_shadow_is_drawn_inside_its_box()
    {
        RecordingDrawingContext context = PaintItems(null, Shadow(0, 2, 6, 0, inset: true));

        Assert.Equal((100f, 100f, 250f, 230f), Around(context));
    }

    [Fact]
    public void Boxes_of_any_size_share_the_corners_of_their_shadow_and_a_turned_one_is_a_single_part()
    {
        BoxShadowItem small = Shadow(0, 4, 8, 0, inset: false);
        var large = new BoxShadowItem(null, new DisplayRect(50, 60, 300, 200), small.Radii, 0, 4, 8, 0, small.Color, false);

        RecordingDrawingContext flat = PaintItems(null, small, large);
        RecordingDrawingContext turned = PaintItems(
            null,
            new PushTransformItem(null, Matrix3x2.CreateRotation(0.1f)),
            small,
            PopItem.Instance
        );

        Assert.Equal(16, flat.Images.Count);
        Assert.Equal(8, flat.Images.Select(part => part.Pixels).Distinct(ReferenceEqualityComparer.Instance).Count());
        Assert.Equal((150 + 24, 130 + 24), Assert.Single(turned.Images.Select(part => (part.PixelWidth, part.PixelHeight))));
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(1.25f, 0)]
    [InlineData(2, 0.1f)]
    public void A_shadow_spread_over_the_whole_page_is_cut_out_where_its_box_is(float scale, float turn)
    {
        RecordingDrawingContext context = PaintItems(
            new WebPaintOptions { DeviceScale = scale },
            new PushTransformItem(null, Matrix3x2.CreateRotation(turn)),
            Shadow(0, 0, 10, 9999, inset: false, radius: 8),
            PopItem.Instance
        );

        // The box's own outline, which begins after its round corner: a raster made smaller would blur it.
        Assert.Contains((108f, 100f), Assert.Single(context.ClipPathPoints));
        RecordingDrawingContext.RecordedImage veil = Assert.Single(
            context.Images,
            part => part.DestX < 0 && part.DestY < 0 && part.DestX + part.DestW > 400 && part.DestY + part.DestH > 300
        );
        Assert.NotNull(veil.ActiveClip);
        // Half of 255 at its middle, where the box is: it falls between two bytes.
        Assert.InRange((int)veil.Pixels![4 * (veil.PixelHeight / 2 * veil.PixelWidth + veil.PixelWidth / 2) + 3], 127, 128);
        Assert.Equal(0, context.ClipDepth);
    }

    [Theory]
    [InlineData(1.25f)]
    [InlineData(1.5f)]
    public void The_parts_of_a_shadow_rasterized_smaller_end_on_device_pixels(float scale)
    {
        var corner = new CornerRadius(40, 40);
        var shadow = new BoxShadowItem(
            null,
            new DisplayRect(0, 0, 1000, 800),
            new BoxRadii(corner, corner, corner, corner),
            0,
            0,
            200,
            0,
            Rgb(0, 0, 0, 0.9f),
            true
        );

        RecordingDrawingContext context = PaintItems(new WebPaintOptions { DeviceScale = scale }, shadow);

        Assert.True(context.Images.Count > 1);
        foreach (RecordingDrawingContext.RecordedImage part in context.Images)
        foreach (float edge in (float[])[part.DestX, part.DestY, part.DestX + part.DestW, part.DestY + part.DestH])
            Near(MathF.Round(edge * scale), edge * scale);
        // The raster ends at the box's sides, not at its round corners.
        RecordingDrawingContext.RecordedRect clip = Assert.Single(context.RoundedClips);
        Assert.Equal((0f, 0f, 1000f, 800f, 40f), (clip.X, clip.Y, clip.W, clip.H, clip.Radius));
    }

    [Theory]
    [InlineData(6, 6, 0, false, "SetClipPath", "FillRoundedRect", 100f + 6, 150f, 104f)]
    [InlineData(5, 5, 5, false, "SetClipPath", "FillRoundedRect", 100f, 160f, 104f)]
    [InlineData(0, 0, 3, false, "", "FillPath", 97f, 156f, 104f)]
    [InlineData(4, 0, 0, true, "SetClipRoundedRect", "FillPath", 99f, 155f, 108f)]
    [InlineData(150, 0, 0, false, "", "FillRoundedRect", 250f, 150f, null)]
    public void A_shadow_without_a_blur_is_filled_beside_its_box(
        float x,
        float y,
        float spread,
        bool inset,
        string clip,
        string fill,
        float left,
        float width,
        float? hole
    )
    {
        RecordingDrawingContext context = PaintItems(null, Shadow(x, y, 0, spread, inset));

        Assert.Empty(context.Images);
        Assert.Equal(clip, string.Concat(context.PathClips.Concat(context.RoundedClips).Select(recorded => recorded.Op)));
        RecordingDrawingContext.RecordedRect shape = Assert.Single(context.Rects, r => r.Color.A == 128);
        Assert.Equal((fill, left, width), (shape.Op, shape.X, shape.W));
        // The hole is the box, or for an inset shadow the box moved; its outline begins after a corner of 4.
        IReadOnlyList<(float X, float Y)>[] paths = [.. context.PathPoints, .. context.ClipPathPoints];
        Assert.Equal(hole is null ? 0 : 1, paths.Length);
        Assert.All(paths, path => Assert.Contains((hole.GetValueOrDefault(), 100f), path));
    }
}
