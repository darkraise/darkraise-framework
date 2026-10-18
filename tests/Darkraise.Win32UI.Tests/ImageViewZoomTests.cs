namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class ImageViewZoomTests
{
    public ImageViewZoomTests() => ThemeManager.Initialize();

    [Theory]
    [InlineData(ImageSizeMode.None, 0, 0)]
    [InlineData(ImageSizeMode.Fit, 0, 0)]
    [InlineData(ImageSizeMode.Fill, 0, 0)]
    [InlineData(ImageSizeMode.None, 40, 20)]
    [InlineData(ImageSizeMode.Fit, 40, 20)]
    [InlineData(ImageSizeMode.Fill, 40, 20)]
    public void WheelZoom_PreservesImagePoint_UnderOffsetWindowPoint(ImageSizeMode mode, int padLeft, int padTop)
    {
        using var parent = new Panel { X = 100, Y = 60 };
        using var view = new ImageView
        {
            X = 17,
            Y = 11,
            Width = 200,
            Height = 120,
            SizeMode = mode,
            Padding = new Padding(padLeft, padTop, 0, 0),
        };
        parent.Add(view);
        view.SetImage(new byte[400 * 300 * 4], 400, 300);
        var before = ImagePoint(view, 41, 32);
        view.ZoomByAtWindowPoint(1.5f, 158, 103);
        var after = ImagePoint(view, 41, 32);
        Assert.Equal(before.X, after.X, 0.0001f);
        Assert.Equal(before.Y, after.Y, 0.0001f);
        view.ZoomByAtWindowPoint(1f / 1.5f, 158, 103);
        var restored = ImagePoint(view, 41, 32);
        Assert.Equal(before.X, restored.X, 0.0001f);
        Assert.Equal(before.Y, restored.Y, 0.0001f);
    }

    [Fact]
    public void ClampedZoom_DoesNotDrift_AndFitRecenters()
    {
        using var view = new ImageView { Width = 200, Height = 120 };
        view.SetImage(new byte[400 * 300 * 4], 400, 300);
        view.ZoomByAtWindowPoint(100f, 30, 20);
        Assert.Equal(16f, view.Zoom);
        var pan = view.TestGetPanOffset();
        view.ZoomByAtWindowPoint(2f, 30, 20);
        Assert.Equal(pan, view.TestGetPanOffset());
        view.ZoomByAtWindowPoint(0.0001f, 30, 20);
        Assert.Equal(0.1f, view.Zoom);
        Assert.Equal((0f, 0f), view.TestGetPanOffset());
    }

    [Fact]
    public void AnImageThatOverflowsOnlyThePaddedBox_StillPans()
    {
        // 180x100 at native size fits the 200x120 control but not its 160x80 content box.
        using var view = new ImageView
        {
            Width = 200,
            Height = 120,
            SizeMode = ImageSizeMode.None,
            Padding = new Padding(20),
        };
        view.SetImage(new byte[180 * 100 * 4], 180, 100);

        Assert.True(view.CanPan);
        view.OnMouseDown(MouseButton.Left, 100, 60);
        view.OnMouseMove(90, 55);
        view.OnMouseUp(MouseButton.Left, 90, 55);
        Assert.Equal((-10f, -5f), view.TestGetPanOffset());
    }

    private static (float X, float Y) ImagePoint(ImageView view, float x, float y)
    {
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(view, ctx, view.Width, view.Height);
        var blit = Assert.Single(ctx.Images);
        return ((x - blit.DestX) / blit.DestW, (y - blit.DestY) / blit.DestH);
    }
}
