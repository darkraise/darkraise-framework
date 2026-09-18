namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class ImageViewNativeScaleTests
{
    public ImageViewNativeScaleTests() => ThemeManager.Initialize();

    private static ImageView.DrawRect Rect(
        ImageSizeMode mode,
        float scale,
        float origin = 0f,
        float panX = 0f,
        float panY = 0f
    ) => ImageView.ComputeDrawRect(mode, 400, 300, 0f, 0f, 800f, 600f, 1f, panX, panY, scale, origin, origin);

    [Theory]
    [InlineData(1.0f)]
    [InlineData(1.25f)]
    [InlineData(1.44f)]
    [InlineData(2.0f)]
    public void ActualSize_DividesTheImageByTheUiScale(float scale)
    {
        var r = Rect(ImageSizeMode.None, scale);

        Assert.Equal(400f / scale, r.Width, 3);
        Assert.Equal(300f / scale, r.Height, 3);
    }

    [Theory]
    [InlineData(1.25f)]
    [InlineData(1.44f)]
    public void ActualSize_SnapsTheOriginInDeviceSpace(float scale)
    {
        var r = Rect(ImageSizeMode.None, scale, origin: 13f, panX: 0.3f, panY: 0.7f);

        float deviceX = (13f + r.X) * scale;
        float deviceY = (13f + r.Y) * scale;
        Assert.Equal(MathF.Round(deviceX), deviceX, 3);
        Assert.Equal(MathF.Round(deviceY), deviceY, 3);
    }

    [Theory]
    [InlineData(ImageSizeMode.Fit)]
    [InlineData(ImageSizeMode.Fill)]
    [InlineData(ImageSizeMode.ScaleDown)]
    public void OtherModes_IgnoreTheUiScale(ImageSizeMode mode)
    {
        Assert.Equal(Rect(mode, 1f), Rect(mode, 1.44f, origin: 13f));
    }

    [Fact]
    public void ActualSizeAtScaleOne_IsNeitherScaledNorSnapped()
    {
        // Monitor 100% at zoom 0 must draw exactly what it drew before this change: a fractional pan
        // offset survives untouched.
        var r = Rect(ImageSizeMode.None, 1f, origin: 13f, panX: 0.3f, panY: 0.7f);

        Assert.Equal(400f, r.Width);
        Assert.Equal(300f, r.Height);
        Assert.Equal(200f + 0.3f, r.X, 4); // (800 - 400) / 2 + pan
        Assert.Equal(150f + 0.7f, r.Y, 4);
    }

    [Fact]
    public void UiScale_IsOneWithoutAWindow()
    {
        Assert.Equal(1f, new ImageView().UiScale);
    }

    [Fact]
    public void Paint_DrawsActualSizeAtTheWindowScale()
    {
        var window = new Window();
        window.SetScalesForTest(1.25f, 1f);
        var view = new ImageView
        {
            Width = 800,
            Height = 600,
            SizeMode = ImageSizeMode.None,
        };
        window.Add(view);
        view.SetImage(new byte[400 * 300 * 4], 400, 300);

        Assert.Equal(1.25f, view.UiScale);
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(view, ctx, 800, 600);
        var blit = Assert.Single(ctx.Images);
        Assert.Equal(320f, blit.DestW, 3);
        Assert.Equal(240f, blit.DestH, 3);
    }

    [Fact]
    public void CanPan_UsesTheCorrectedSize()
    {
        var window = new Window();
        var view = new ImageView
        {
            Width = 900,
            Height = 600,
            SizeMode = ImageSizeMode.None,
        };
        window.Add(view);
        view.SetImage(new byte[1000 * 500 * 4], 1000, 500);

        window.SetScalesForTest(1f, 1f);
        Assert.True(view.CanPan); // 1000 logical units overflow a 900-wide box

        window.SetScalesForTest(1.25f, 1f);
        Assert.False(view.CanPan); // 800 logical units fit
    }
}
