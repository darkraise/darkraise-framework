namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

/// <summary>
/// §M #1/#2: clips must follow the requested SHAPE. Verified against real rasterized pixels from a
/// software D2D render target — a recorded-call assertion could not tell a geometry layer from the
/// bounding-box degradation these tests pin.
/// </summary>
[Collection("ThemeManager")]
public class D2DClipGeometryTests
{
    private const int Size = 64;
    private static readonly Color Fill = new(255, 0, 0);

    public D2DClipGeometryTests() => ThemeManager.Initialize();

    // #2: a non-uniform CornerRadius previously degraded to a square SetClip, so the rounded-off
    // corner still painted.
    [Fact]
    public void SetClipRoundedRect_NonUniformRadius_ClipsTheRoundedCorner()
    {
        var surface = D2DOffscreenHarness.Render(
            Size,
            ctx =>
            {
                ctx.SetClipRoundedRect(0, 0, Size, Size, new CornerRadius(24f, 0f, 0f, 0f));
                ctx.FillRectangle(0, 0, Size, Size, Fill);
                ctx.ResetClip();
            }
        );

        Assert.True(surface.IsTransparent(1, 1), "top-left is rounded by 24px, so (1,1) must be clipped away");
        Assert.False(surface.IsTransparent(Size - 2, 1), "top-right radius is 0, so (62,1) must still paint");
        Assert.False(surface.IsTransparent(Size / 2, Size / 2), "the centre must paint");
    }

    // The uniform case already pushed a real geometry layer; pin it so the shared path keeps working.
    [Fact]
    public void SetClipRoundedRect_UniformRadius_ClipsEveryCorner()
    {
        var surface = D2DOffscreenHarness.Render(
            Size,
            ctx =>
            {
                ctx.SetClipRoundedRect(0, 0, Size, Size, new CornerRadius(24f));
                ctx.FillRectangle(0, 0, Size, Size, Fill);
                ctx.ResetClip();
            }
        );

        Assert.True(surface.IsTransparent(1, 1));
        Assert.True(surface.IsTransparent(Size - 2, 1));
        Assert.True(surface.IsTransparent(1, Size - 2));
        Assert.True(surface.IsTransparent(Size - 2, Size - 2));
        Assert.False(surface.IsTransparent(Size / 2, Size / 2));
    }

    // #2 (fills): FillRoundedRectGradient took per-corner radii but painted every corner at
    // radius.TopLeft, so square corners came out rounded.
    [Fact]
    public void FillRoundedRectGradient_HonoursPerCornerRadii()
    {
        var gradient = new LinearGradient(
            (0f, 0f),
            (0f, 1f),
            new GradientStop[] { new(0f, new Color(255, 0, 0)), new(1f, new Color(0, 0, 255)) }
        );

        var surface = D2DOffscreenHarness.Render(
            Size,
            ctx => ctx.FillRoundedRectGradient(0, 0, Size, Size, new CornerRadius(24f, 0f, 0f, 0f), gradient)
        );

        Assert.True(surface.IsTransparent(1, 1), "top-left radius is 24, so (1,1) must be rounded away");
        Assert.False(surface.IsTransparent(Size - 2, 1), "top-right radius is 0, so (62,1) must stay square and paint");
        Assert.False(surface.IsTransparent(Size / 2, Size / 2), "the centre must paint");
    }

    // #1: SetClipPath degraded to the geometry's axis-aligned bounding box, so everything painted.
    [Fact]
    public void SetClipPath_ClipsToTheGeometry_NotItsBoundingBox()
    {
        var surface = D2DOffscreenHarness.Render(
            Size,
            ctx =>
            {
                using var path = ctx.CreatePath();
                path.AddEllipse(0, 0, Size, Size);
                ctx.SetClipPath(path);
                ctx.FillRectangle(0, 0, Size, Size, Fill);
                ctx.ResetClip();
            }
        );

        // The ellipse spans the full surface, so its bounding box IS the surface: only the corners
        // outside the ellipse can distinguish a geometry clip from the bbox degradation.
        Assert.True(surface.IsTransparent(1, 1), "(1,1) lies outside the inscribed ellipse");
        Assert.True(surface.IsTransparent(Size - 2, Size - 2), "(62,62) lies outside the inscribed ellipse");
        Assert.False(surface.IsTransparent(Size / 2, Size / 2), "the ellipse centre must paint");
    }
}
