namespace Darkraise.Tests.Win32UI;

public class Direct2DPixelScaleTests
{
    /// <summary>
    /// <see cref="Darkraise.Win32UI.Graphics.Direct2D.Direct2DDrawingContext.PixelScale"/> is the only
    /// production implementation of <c>IDrawingContext.PixelScale</c>; everything else (dot-tile
    /// rasterization in <c>NodeGraph.Background</c>) is verified only against
    /// <see cref="RecordingDrawingContext"/>'s settable field. This exercises the real render target.
    /// </summary>
    [Theory]
    [InlineData(96f, 1f)]
    [InlineData(144f, 1.5f)]
    [InlineData(192f, 2f)]
    public void PixelScale_ReflectsTheRenderTargetDpi(float dpi, float expected)
    {
        float scale = 0f;

        D2DOffscreenHarness.Render(64, ctx => scale = ctx.PixelScale, dpi: dpi);

        Assert.Equal(expected, scale, 3);
    }
}
