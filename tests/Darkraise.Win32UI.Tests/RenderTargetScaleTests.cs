namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Graphics.Direct2D;

public class RenderTargetScaleTests
{
    [Fact]
    public void RenderDpi_FollowsTheScaleSource()
    {
        float scale = 1.44f;
        var manager = new D2DRenderTargetManager(IntPtr.Zero, () => scale);

        Assert.Equal(138.24f, manager.RenderDpi(), 2);

        scale = 2f;
        Assert.Equal(192f, manager.RenderDpi(), 2);
    }

    [Fact]
    public void RenderDpi_WithoutASource_FallsBackTo96ForNoHandle()
    {
        var manager = new D2DRenderTargetManager(IntPtr.Zero);

        Assert.Equal(96f, manager.RenderDpi());
    }
}
