namespace Darkraise.Win32UI.Tests;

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

    private static ImageView Mapped(float zoom)
    {
        var view = new ImageView
        {
            Width = 200,
            Height = 200,
            SizeMode = ImageSizeMode.None,
        };
        view.SetImage(new byte[100 * 50 * 4], 100, 50);
        view.Zoom = zoom;
        return view;
    }

    private static void Paint(ImageView view) =>
        D2DOffscreenHarness.Render(256, ctx => view.OnPaintContent(ctx, new Rectangle(0, 0, 200, 200)));

    [Fact]
    public void BeforeTheFirstPaint_NothingMaps()
    {
        using var view = Mapped(2f);
        Assert.False(view.TryViewToImage(100f, 100f, out _, out _));
        Assert.Equal(RectangleF.Empty, view.ImageToView(new RectangleF(0f, 0f, 1f, 1f)));
    }

    [Fact]
    public void AfterClearImage_NothingMaps()
    {
        using var view = Mapped(2f);
        Paint(view);
        view.ClearImage();
        Assert.False(view.TryViewToImage(100f, 100f, out _, out _));
        Assert.Equal(RectangleF.Empty, view.ImageToView(new RectangleF(0f, 0f, 1f, 1f)));
    }

    [Fact]
    public void TryViewToImage_AtZoomTwo_MapsTheCentre()
    {
        using var view = Mapped(2f);
        Paint(view);
        Assert.True(view.TryViewToImage(100f, 100f, out float px, out float py));
        Assert.Equal(50f, px, 3);
        Assert.Equal(25f, py, 3);
        Assert.False(view.TryViewToImage(100f, 40f, out _, out _));
    }

    [Theory]
    [InlineData(1f)]
    [InlineData(2f)]
    [InlineData(8f)]
    public void ImageToView_And_TryViewToImage_AreInverse(float zoom)
    {
        using var view = Mapped(zoom);
        view.PanBy(7f, -3f);
        Paint(view);
        var cell = view.ImageToView(new RectangleF(10f, 20f, 1f, 1f));
        Assert.True(view.TryViewToImage(cell.X + cell.Width / 2f, cell.Y + cell.Height / 2f, out float px, out float py));
        Assert.Equal(10.5f, px, 3);
        Assert.Equal(20.5f, py, 3);
    }

    [Fact]
    public void TheMapping_FollowsThePaint_NotTheLiveZoom()
    {
        using var view = Mapped(2f);
        Paint(view);
        var painted = view.ImageToView(new RectangleF(0f, 0f, 1f, 1f));
        view.Zoom = 8f;
        Assert.Equal(painted, view.ImageToView(new RectangleF(0f, 0f, 1f, 1f)));
        Paint(view);
        Assert.NotEqual(painted, view.ImageToView(new RectangleF(0f, 0f, 1f, 1f)));
    }

    [Fact]
    public void PanBy_ShiftsTheMapping_OnceRepainted()
    {
        using var view = Mapped(4f);
        Paint(view);
        var before = view.ImageToView(new RectangleF(0f, 0f, 1f, 1f));
        view.PanBy(10f, -5f);
        Paint(view);
        var after = view.ImageToView(new RectangleF(0f, 0f, 1f, 1f));
        Assert.Equal(before.X + 10f, after.X, 3);
        Assert.Equal(before.Y - 5f, after.Y, 3);
    }

    [Theory]
    [InlineData(1f)]
    [InlineData(2f)]
    [InlineData(8f)]
    public void ViewToImage_AtUiScaleOnePointFive_WithAPan_InvertsTheDrawRect(float zoom)
    {
        var rect = ImageView.ComputeDrawRect(ImageSizeMode.None, 100, 50, 0f, 0f, 300f, 300f, zoom, 13f, -7f, 1.5f, 0f, 0f);
        float cellW = rect.Width / 100f;
        float cellH = rect.Height / 50f;
        var (x, y) = ImageView.ViewToImage(rect, 100, 50, rect.X + (10.5f * cellW), rect.Y + (20.5f * cellH));
        Assert.Equal(10.5f, x, 2);
        Assert.Equal(20.5f, y, 2);
    }

    [Theory]
    [InlineData(true, 30f, 40f)]
    [InlineData(false, 0f, 0f)]
    public void LeftDrag_PansOnlyWhenLeftDragPans(bool leftDragPans, float expectedX, float expectedY)
    {
        using var view = Mapped(4f);
        view.LeftDragPans = leftDragPans;
        view.OnMouseDown(MouseButton.Left, 50, 50);
        view.OnMouseMove(80, 90);
        view.OnMouseUp(MouseButton.Left, 80, 90);
        var (x, y) = view.TestGetPanOffset();
        Assert.Equal(expectedX, x, 3);
        Assert.Equal(expectedY, y, 3);
    }

    [Fact]
    public void LosingTheCapture_EndsALeftDragPan()
    {
        using var view = Mapped(4f);
        view.OnMouseDown(MouseButton.Left, 50, 50);
        view.OnMouseCaptureLost();
        view.OnMouseMove(80, 90);
        Assert.Equal((0f, 0f), view.TestGetPanOffset());
    }
}
