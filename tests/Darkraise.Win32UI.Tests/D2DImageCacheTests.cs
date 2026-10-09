namespace Darkraise.Win32UI.Tests;

using System.Runtime.CompilerServices;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Graphics.Direct2D;
using Darkraise.Win32UI.Theming;

/// <summary>
/// §M #45: ImageView blits the same pixel buffer every frame while panning/zooming, so the Direct2D
/// backend must upload it once and reuse the bitmap. Asserted as upload COUNTS through a live D2D
/// context — a timing assertion would prove nothing.
/// </summary>
[Collection("ThemeManager")]
public class D2DImageCacheTests
{
    private const int Size = 32;

    public D2DImageCacheTests() => ThemeManager.Initialize();

    private static byte[] Pixels(int w, int h, byte value)
    {
        var px = new byte[w * h * 4];
        Array.Fill(px, value);
        return px;
    }

    [Fact]
    public void RepeatedDraws_OfSameBuffer_UploadOnce()
    {
        int uploads = -1;
        var image = Pixels(8, 8, 200);

        D2DOffscreenHarness.Render(
            Size,
            ctx =>
            {
                for (int i = 0; i < 5; i++)
                    ctx.DrawImageData(image, 8, 8, i, 0, 8, 8); // a pan re-blits the same buffer
                uploads = ctx.ImageUploadsForTest;
            }
        );

        Assert.Equal(1, uploads);
    }

    [Fact]
    public void DrawingADifferentBuffer_ReUploads()
    {
        int uploads = -1;
        var first = Pixels(8, 8, 200);
        var second = Pixels(8, 8, 100);

        D2DOffscreenHarness.Render(
            Size,
            ctx =>
            {
                ctx.DrawImageData(first, 8, 8, 0, 0, 8, 8);
                ctx.DrawImageData(second, 8, 8, 0, 0, 8, 8);
                ctx.DrawImageData(second, 8, 8, 0, 0, 8, 8);
                uploads = ctx.ImageUploadsForTest;
            }
        );

        Assert.Equal(2, uploads);
    }

    // One buffer can be re-described at a smaller size; the cached bitmap's dimensions are baked in,
    // so identity alone must not be treated as a hit.
    [Fact]
    public void SameBuffer_AtNewDimensions_ReUploads()
    {
        int uploads = -1;
        var image = Pixels(8, 8, 200);

        D2DOffscreenHarness.Render(
            Size,
            ctx =>
            {
                ctx.DrawImageData(image, 8, 8, 0, 0, 8, 8);
                ctx.DrawImageData(image, 4, 4, 0, 0, 4, 4);
                uploads = ctx.ImageUploadsForTest;
            }
        );

        Assert.Equal(2, uploads);
    }

    [Fact]
    public void CachedImage_StillRasterizes()
    {
        var image = Pixels(8, 8, 255); // opaque white

        var surface = D2DOffscreenHarness.Render(
            Size,
            ctx =>
            {
                ctx.DrawImageData(image, 8, 8, 0, 0, 8, 8);
                ctx.DrawImageData(image, 8, 8, 0, 0, 8, 8); // second blit comes from the cache
            }
        );

        Assert.False(surface.IsTransparent(4, 4), "the cached bitmap must still blit real pixels");
        Assert.True(surface.IsTransparent(20, 20), "outside the 8x8 destination must stay clear");
    }

    private static void Frame(
        D2DOffscreenHarness.RenderTargetScope scope,
        Direct2DDrawingContext ctx,
        Action<Direct2DDrawingContext> draw
    )
    {
        scope.RenderTarget.BeginDraw();
        ctx.BeginFrame();
        draw(ctx);
        Assert.Equal(0, scope.RenderTarget.EndDraw(out _, out _));
    }

    [Fact]
    public void DistinctBuffers_DrawnInTwoFrames_UploadOncePerBuffer()
    {
        using var scope = D2DOffscreenHarness.CreateStandaloneRenderTarget(Size);
        using var ctx = new Direct2DDrawingContext(scope.RenderTarget, null, null);
        var images = Enumerable.Range(0, 6).Select(i => Pixels(8, 8, (byte)(i * 30))).ToArray();

        for (int frame = 0; frame < 2; frame++)
            Frame(
                scope,
                ctx,
                c =>
                {
                    foreach (var image in images)
                        c.DrawImageData(image, 8, 8, 0, 0, 8, 8);
                }
            );

        Assert.Equal(6, ctx.ImageUploadsForTest);
        Assert.Equal(6, ctx.ImageCacheCountForTest);
        Assert.Equal(6 * 8 * 8 * 4, ctx.ImageCacheBytesForTest);
    }

    [Fact]
    public void OverBudget_EvictsTheLeastRecentlyDrawn_AndItReuploads()
    {
        using var scope = D2DOffscreenHarness.CreateStandaloneRenderTarget(Size);
        using var ctx = new Direct2DDrawingContext(scope.RenderTarget, null, null) { ImageCacheBudgetForTest = 2 * 8 * 8 * 4 };
        var a = Pixels(8, 8, 10);
        var b = Pixels(8, 8, 20);
        var c = Pixels(8, 8, 30);

        Frame(
            scope,
            ctx,
            x =>
            {
                x.DrawImageData(a, 8, 8, 0, 0, 8, 8);
                x.DrawImageData(b, 8, 8, 0, 0, 8, 8);
                x.DrawImageData(a, 8, 8, 0, 0, 8, 8); // a is now more recent than b
                x.DrawImageData(c, 8, 8, 0, 0, 8, 8); // over budget: b goes
            }
        );
        Assert.Equal(3, ctx.ImageUploadsForTest);
        Assert.Equal(2, ctx.ImageCacheCountForTest);

        Frame(scope, ctx, x => x.DrawImageData(a, 8, 8, 0, 0, 8, 8));
        Assert.Equal(3, ctx.ImageUploadsForTest); // a survived

        Frame(scope, ctx, x => x.DrawImageData(b, 8, 8, 0, 0, 8, 8));
        Assert.Equal(4, ctx.ImageUploadsForTest); // b was evicted, so it uploads again
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void DrawThrowaway(Direct2DDrawingContext ctx) => ctx.DrawImageData(Pixels(8, 8, 99), 8, 8, 0, 0, 8, 8);

    [Fact]
    public void ABufferItsOwnerDropped_IsSweptAtTheNextFrame()
    {
        using var scope = D2DOffscreenHarness.CreateStandaloneRenderTarget(Size);
        using var ctx = new Direct2DDrawingContext(scope.RenderTarget, null, null);

        Frame(scope, ctx, DrawThrowaway);
        Assert.Equal(1, ctx.ImageCacheCountForTest);

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        Frame(scope, ctx, _ => { });

        Assert.Equal(0, ctx.ImageCacheCountForTest);
        Assert.Equal(0, ctx.ImageCacheBytesForTest);
    }

    [Fact]
    public void Dispose_ReleasesEveryEntry()
    {
        using var scope = D2DOffscreenHarness.CreateStandaloneRenderTarget(Size);
        var ctx = new Direct2DDrawingContext(scope.RenderTarget, null, null);
        var a = Pixels(8, 8, 1);
        var b = Pixels(8, 8, 2);
        Frame(
            scope,
            ctx,
            x =>
            {
                x.DrawImageData(a, 8, 8, 0, 0, 8, 8);
                x.DrawImageData(b, 8, 8, 0, 0, 8, 8);
            }
        );

        ctx.Dispose();

        Assert.Equal(0, ctx.ImageCacheCountForTest);
        Assert.Equal(0, ctx.ImageCacheBytesForTest);
    }

    [Fact]
    public void RefreshImageData_CopiesTheRegionIntoTheCachedBitmap_WithoutReupload()
    {
        int uploads = -1;
        int refreshes = -1;
        var image = Pixels(8, 8, 255);

        var surface = D2DOffscreenHarness.Render(
            Size,
            ctx =>
            {
                ctx.DrawImageData(image, 8, 8, 0, 0, 8, 8);
                int i = (3 * 8 + 2) * 4;
                image[i] = 0;
                image[i + 1] = 0;
                image[i + 2] = 0;
                ctx.RefreshImageData(image, 8, 8, 2, 3, 1, 1);
                ctx.DrawImageData(image, 8, 8, 0, 0, 8, 8);
                uploads = ctx.ImageUploadsForTest;
                refreshes = ctx.ImageRegionRefreshesForTest;
            }
        );

        Assert.Equal(1, uploads);
        Assert.Equal(1, refreshes);
        Assert.Equal(((byte)0, (byte)0, (byte)0, (byte)255), surface.At(2, 3));
        Assert.Equal(((byte)255, (byte)255, (byte)255, (byte)255), surface.At(4, 4));
    }

    [Theory]
    [InlineData(1, int.MaxValue, 0, 1)]
    [InlineData(0, 1, 1, int.MaxValue)]
    public void RefreshImageData_ARegionWhoseEndOverflows_IsRefused(int x, int regionWidth, int y, int regionHeight)
    {
        int refreshes = -1;
        var image = Pixels(8, 8, 255);
        D2DOffscreenHarness.Render(
            Size,
            ctx =>
            {
                ctx.DrawImageData(image, 8, 8, 0, 0, 8, 8);
                ctx.RefreshImageData(image, 8, 8, x, y, regionWidth, regionHeight);
                refreshes = ctx.ImageRegionRefreshesForTest;
            }
        );
        Assert.Equal(0, refreshes);
    }

    [Fact]
    public void RefreshImageData_OnAnUncachedArray_DoesNothing()
    {
        int refreshes = -1;
        D2DOffscreenHarness.Render(
            Size,
            ctx =>
            {
                ctx.RefreshImageData(Pixels(8, 8, 1), 8, 8, 0, 0, 2, 2);
                refreshes = ctx.ImageRegionRefreshesForTest;
            }
        );
        Assert.Equal(0, refreshes);
    }

    [Fact]
    public void NearestNeighbour_KeepsHardPixelEdges_WhereLinearBlends()
    {
        static byte[] RedThenBlue() => [0, 0, 255, 255, 255, 0, 0, 255];

        var nearest = D2DOffscreenHarness.Render(
            Size,
            ctx => ctx.DrawImageData(RedThenBlue(), 2, 1, 0, 0, 32, 32, BitmapInterpolation.NearestNeighbor)
        );
        var linear = D2DOffscreenHarness.Render(
            Size,
            ctx => ctx.DrawImageData(RedThenBlue(), 2, 1, 0, 0, 32, 32, BitmapInterpolation.Linear)
        );

        Assert.Equal(((byte)0, (byte)0, (byte)255, (byte)255), nearest.At(15, 16));
        Assert.Equal(((byte)255, (byte)0, (byte)0, (byte)255), nearest.At(16, 16));
        Assert.NotEqual(((byte)0, (byte)0, (byte)255, (byte)255), linear.At(15, 16));
    }
}
