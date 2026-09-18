namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class OffscreenRendererTests
{
    public OffscreenRendererTests() => ThemeManager.Initialize();

    private sealed class ImageControl(byte[] pixels) : Control
    {
        protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea) =>
            ctx.DrawImageData(pixels, 8, 8, 0, 0, 8, 8);
    }

    private static byte[] Pixels(byte value)
    {
        var px = new byte[8 * 8 * 4];
        Array.Fill(px, value);
        return px;
    }

    [Fact]
    public void RepeatedRenders_ReuseTheContextsImageCache()
    {
        using var renderer = new OffscreenRenderer(16, 16);
        var control = new ImageControl(Pixels(200)) { Width = 16, Height = 16 };

        renderer.Render(control);
        renderer.Render(control);

        Assert.Equal(1, renderer.ImageUploads);
        Assert.Equal(8 * 8 * 4, renderer.ImageBytesDrawnLastRender);
        Assert.Equal(8 * 8 * 4, renderer.ImageCacheBytes);
        Assert.True(renderer.LastRenderMilliseconds >= 0);
    }

    [Fact]
    public void Constructor_RejectsAnEmptySurface() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new OffscreenRenderer(0, 16));
}
