namespace Darkraise.Tests.Win32UI;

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
}
