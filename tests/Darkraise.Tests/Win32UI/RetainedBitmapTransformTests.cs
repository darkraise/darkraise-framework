namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Graphics.Direct2D;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class RetainedBitmapTransformTests
{
    public RetainedBitmapTransformTests() => ThemeManager.Initialize();

    // 2x2: left column red, right column blue (premultiplied BGRA rows).
    private static readonly byte[] StripePixels = { 0, 0, 255, 255, 255, 0, 0, 255, 0, 0, 255, 255, 255, 0, 0, 255 };

    private static RetainedBitmap CreateStripe(Direct2DDrawingContext ctx)
    {
        RetainedBitmap bmp = ctx.CreateRetainedBitmap(2, 2);
        bmp.CopyFromMemory(StripePixels, 2 * 4, 0, 0, 2, 2);
        return bmp;
    }

    // Rotates the ambient transform 90 degrees about the tile center (16,16) before drawing, using the
    // framework's established pivot idiom (TransformPoint + Translate/Rotate/Translate), the same pattern
    // used by Animate.cs, IconPainter.cs, Slider.cs and Swap.cs.
    private static D2DOffscreenHarness.Surface RenderStripe(bool rotate)
    {
        using var manager = new D2DRenderTargetManager(IntPtr.Zero);
        return D2DOffscreenHarness.Render(
            32,
            ctx =>
            {
                using RetainedBitmap bmp = CreateStripe(ctx);
                if (rotate)
                {
                    var (wx, wy) = ctx.TransformPoint(16f, 16f);
                    ctx.Translate(-wx, -wy);
                    ctx.Rotate(90f);
                    ctx.Translate(wx, wy);
                }
                // 2x2 source stretched 16x into a 32x32 destination.
                ctx.DrawRetainedBitmap(
                    bmp,
                    dx: 0,
                    dy: 0,
                    dw: 32,
                    dh: 32,
                    sx: 0,
                    sy: 0,
                    sw: 2,
                    sh: 2,
                    BitmapInterpolation.NearestNeighbor
                );
            },
            manager
        );
    }

    [Fact]
    public void RotatedAmbientTransform_RotatesTheDrawnBitmap()
    {
        D2DOffscreenHarness.Surface surface = RenderStripe(rotate: true);

        // Left-red/right-blue source rotated +90 degrees about the tile center: the red column maps to
        // the top band, blue to the bottom (D28).
        AssertPixel(surface, x: 16, y: 4, b: 0, g: 0, r: 255); // top = red
        AssertPixel(surface, x: 16, y: 28, b: 255, g: 0, r: 0); // bottom = blue
    }

    // Vacuity guard: proves the rotation actually reaches the render target rather than DrawRetainedBitmap
    // issuing an untransformed blit. At world (8,24) and (24,8) the un-rotated and rotated renders land on
    // opposite sides of the bitmap's red/blue seam, so an un-rotated draw would produce the wrong color at
    // both points if the ambient transform were ignored.
    [Fact]
    public void RotatedAmbientTransform_DiffersFromIdentity_OverIdenticalGeometry()
    {
        D2DOffscreenHarness.Surface identity = RenderStripe(rotate: false);
        D2DOffscreenHarness.Surface rotated = RenderStripe(rotate: true);

        Assert.False(identity.Bgra.AsSpan().SequenceEqual(rotated.Bgra));

        AssertPixel(identity, x: 8, y: 24, b: 0, g: 0, r: 255); // identity: left half -> red
        AssertPixel(rotated, x: 8, y: 24, b: 255, g: 0, r: 0); // rotated: same point -> blue

        AssertPixel(identity, x: 24, y: 8, b: 255, g: 0, r: 0); // identity: right half -> blue
        AssertPixel(rotated, x: 24, y: 8, b: 0, g: 0, r: 255); // rotated: same point -> red
    }

    private static void AssertPixel(D2DOffscreenHarness.Surface surface, int x, int y, byte b, byte g, byte r)
    {
        var (pb, pg, pr, _) = surface.At(x, y);
        Assert.Equal(b, pb);
        Assert.Equal(g, pg);
        Assert.Equal(r, pr);
    }
}
