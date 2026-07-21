namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Graphics.Direct2D;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class RetainedBitmapDrawTests
{
    public RetainedBitmapDrawTests() => ThemeManager.Initialize();

    // 2x2: TL red, TR green, BL blue, BR white (premultiplied BGRA rows).
    private static readonly byte[] Checker2x2Pixels = { 0, 0, 255, 255, 0, 255, 0, 255, 255, 0, 0, 255, 255, 255, 255, 255 };

    private static RetainedBitmap CreateChecker(Direct2DDrawingContext ctx)
    {
        RetainedBitmap bmp = ctx.CreateRetainedBitmap(2, 2);
        bmp.CopyFromMemory(Checker2x2Pixels, 2 * 4, 0, 0, 2, 2);
        return bmp;
    }

    private static D2DOffscreenHarness.Surface RenderChecker(BitmapInterpolation interpolation)
    {
        using var manager = new D2DRenderTargetManager(IntPtr.Zero);
        return D2DOffscreenHarness.Render(
            16,
            ctx =>
            {
                using RetainedBitmap bmp = CreateChecker(ctx);
                // 2x2 source stretched 8x into a 16x16 destination.
                ctx.DrawRetainedBitmap(bmp, dx: 0, dy: 0, dw: 16, dh: 16, sx: 0, sy: 0, sw: 2, sh: 2, interpolation);
            },
            manager
        );
    }

    [Fact]
    public void NearestNeighbor_8x_ProducesExactColorBlocks()
    {
        D2DOffscreenHarness.Surface surface = RenderChecker(BitmapInterpolation.NearestNeighbor);

        // Each source texel becomes an 8x8 block; sample the center of each quadrant.
        AssertPixel(surface, x: 4, y: 4, b: 0, g: 0, r: 255); // TL red
        AssertPixel(surface, x: 12, y: 4, b: 0, g: 255, r: 0); // TR green
        AssertPixel(surface, x: 4, y: 12, b: 255, g: 0, r: 0); // BL blue
        AssertPixel(surface, x: 12, y: 12, b: 255, g: 255, r: 255); // BR white
    }

    // Vacuity guard: proves the interpolation parameter actually reaches the D2D renderer instead of
    // being silently ignored (e.g. always linear). If DrawRetainedBitmap hard-coded linear sampling,
    // this test would fail identically to how the discrimination-proof run in the report describes.
    [Fact]
    public void NearestNeighbor_DiffersFromLinear_OverIdenticalGeometry()
    {
        D2DOffscreenHarness.Surface nearest = RenderChecker(BitmapInterpolation.NearestNeighbor);
        D2DOffscreenHarness.Surface linear = RenderChecker(BitmapInterpolation.Linear);

        Assert.False(nearest.Bgra.AsSpan().SequenceEqual(linear.Bgra));

        // The nearest render has a hard seam: (7,4) and (8,4) straddle the TL/TR boundary and must be
        // the exact, unblended source colors. The linear render must blend across that same seam, so at
        // least one of the two pixels differs from its nearest-neighbor counterpart.
        var nearestLeft = nearest.At(7, 4);
        var nearestRight = nearest.At(8, 4);
        var linearLeft = linear.At(7, 4);
        var linearRight = linear.At(8, 4);
        Assert.True(nearestLeft != linearLeft || nearestRight != linearRight);
    }

    // The source sub-rect must actually select which texels are sampled. Blit ONLY the TR texel (green) of
    // the 2x2 checker, stretched to fill 16x16: the whole surface must be green. Teeth: a draw that ignored
    // the source rect (blitting the full 2x2) would show all four checker colors instead of uniform green.
    [Fact]
    public void SourceSubRect_SelectsOnlyThatTexel()
    {
        using var manager = new D2DRenderTargetManager(IntPtr.Zero);
        D2DOffscreenHarness.Surface surface = D2DOffscreenHarness.Render(
            16,
            ctx =>
            {
                using RetainedBitmap bmp = CreateChecker(ctx);
                ctx.DrawRetainedBitmap(
                    bmp,
                    dx: 0,
                    dy: 0,
                    dw: 16,
                    dh: 16,
                    sx: 1,
                    sy: 0,
                    sw: 1,
                    sh: 1,
                    BitmapInterpolation.NearestNeighbor
                );
            },
            manager
        );

        AssertPixel(surface, x: 2, y: 2, b: 0, g: 255, r: 0); // uniformly the TR texel's green,
        AssertPixel(surface, x: 13, y: 2, b: 0, g: 255, r: 0); // across every quadrant of the
        AssertPixel(surface, x: 2, y: 13, b: 0, g: 255, r: 0); // destination — nothing from the
        AssertPixel(surface, x: 13, y: 13, b: 0, g: 255, r: 0); // other three source texels.
    }

    // A source rect that runs past the bitmap bounds is rejected (Direct2DDrawingContext source-bounds guard).
    [Fact]
    public void SourceRect_ExceedingBounds_Throws()
    {
        using var manager = new D2DRenderTargetManager(IntPtr.Zero);
        D2DOffscreenHarness.Render(
            16,
            ctx =>
            {
                using RetainedBitmap bmp = CreateChecker(ctx); // 2x2
                Assert.Throws<ArgumentOutOfRangeException>(() =>
                    ctx.DrawRetainedBitmap(
                        bmp,
                        dx: 0,
                        dy: 0,
                        dw: 16,
                        dh: 16,
                        sx: 1,
                        sy: 0,
                        sw: 2, // sx + sw = 3 > bitmap width 2
                        sh: 2,
                        BitmapInterpolation.NearestNeighbor
                    )
                );
            },
            manager
        );
    }

    private static void AssertPixel(D2DOffscreenHarness.Surface surface, int x, int y, byte b, byte g, byte r)
    {
        var (pb, pg, pr, _) = surface.At(x, y);
        Assert.Equal(b, pb);
        Assert.Equal(g, pg);
        Assert.Equal(r, pr);
    }
}
