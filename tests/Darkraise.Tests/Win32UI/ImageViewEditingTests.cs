namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class ImageViewEditingTests
{
    public ImageViewEditingTests() => ThemeManager.Initialize();

    private static byte[] White(int w, int h)
    {
        var px = new byte[w * h * 4];
        Array.Fill(px, (byte)255);
        return px;
    }

    [Theory]
    [InlineData(ImageSampling.Smooth, 800f, 100, 1f, null)]
    [InlineData(ImageSampling.Nearest, 50f, 100, 1f, BitmapInterpolation.NearestNeighbor)]
    [InlineData(ImageSampling.Auto, 200f, 100, 1f, BitmapInterpolation.NearestNeighbor)]
    [InlineData(ImageSampling.Auto, 100f, 100, 1f, BitmapInterpolation.Linear)]
    [InlineData(ImageSampling.Auto, 50f, 100, 1f, BitmapInterpolation.Linear)]
    [InlineData(ImageSampling.Auto, 80f, 100, 1.5f, BitmapInterpolation.NearestNeighbor)]
    public void ResolveInterpolation_FollowsPhysicalPixelsPerImagePixel(
        ImageSampling sampling,
        float drawWidth,
        int imageWidth,
        float uiScale,
        BitmapInterpolation? expected
    )
    {
        Assert.Equal(expected, ImageView.ResolveInterpolation(sampling, drawWidth, imageWidth, uiScale));
    }

    [Fact]
    public void UpdatePixels_RefreshesTheRegion_WithoutReupload()
    {
        int uploads = -1;
        int refreshes = -1;
        using var view = new ImageView { SizeMode = ImageSizeMode.None };
        var px = White(8, 8);
        view.SetImage(px, 8, 8);

        var surface = D2DOffscreenHarness.Render(
            32,
            ctx =>
            {
                view.OnPaintContent(ctx, new Rectangle(0, 0, 16, 16));
                px[0] = 0;
                px[1] = 0;
                px[2] = 0;
                view.UpdatePixels(0, 0, 1, 1);
                view.UpdatePixels(1, 1, 1, 1);
                view.OnPaintContent(ctx, new Rectangle(0, 0, 16, 16));
                uploads = ctx.ImageUploadsForTest;
                refreshes = ctx.ImageRegionRefreshesForTest;
            }
        );

        Assert.Equal(1, uploads);
        Assert.Equal(1, refreshes);
        Assert.Equal(((byte)0, (byte)0, (byte)0, (byte)255), surface.At(4, 4));
        Assert.Equal(((byte)255, (byte)255, (byte)255, (byte)255), surface.At(6, 6));
    }

    [Fact]
    public void UpdatePixels_InAlphaView_RefreshesTheAlphaBuffer()
    {
        using var view = new ImageView { SizeMode = ImageSizeMode.None, AlphaOnly = true };
        var px = White(8, 8);
        view.SetImage(px, 8, 8);

        var surface = D2DOffscreenHarness.Render(
            32,
            ctx =>
            {
                view.OnPaintContent(ctx, new Rectangle(0, 0, 16, 16));
                px[3] = 0;
                view.UpdatePixels(0, 0, 1, 1);
                view.OnPaintContent(ctx, new Rectangle(0, 0, 16, 16));
            }
        );

        Assert.Equal(((byte)0, (byte)0, (byte)0, (byte)255), surface.At(4, 4));
        Assert.Equal(((byte)255, (byte)255, (byte)255, (byte)255), surface.At(5, 5));
    }
}
