namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Graphics.Direct2D;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class RetainedBitmapCreateTests
{
    public RetainedBitmapCreateTests() => ThemeManager.Initialize();

    [Fact]
    public void ValidateDimensions_RejectsNonPositive()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => RetainedBitmap.ValidateDimensions(0, 10, 16384));
        Assert.Throws<ArgumentOutOfRangeException>(() => RetainedBitmap.ValidateDimensions(10, -1, 16384));
    }

    [Fact]
    public void ValidateDimensions_RejectsBeyondMax()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => RetainedBitmap.ValidateDimensions(20000, 10, 16384));
    }

    [Fact]
    public void ValidateDimensions_AcceptsMonitorSized()
    {
        RetainedBitmap.ValidateDimensions(3840, 2160, 16384); // no throw
    }

    // D2DRenderTargetManager only builds its render target from a real HWND (Create() calls
    // CreateHwndRenderTarget), and the suite's HwndGuard throws on any NativeWindow.CreateHandle — so a
    // manager can never reach a live RenderTarget inside this test project. This constructs the manager
    // with a null HWND and never calls Create(), then drives the actual allocation through the
    // HWND-free software DC render target D2DOffscreenHarness binds (passed to CreateRetainedBitmap
    // explicitly instead of read from the manager's own RenderTarget property). The manager still owns
    // the real registry/generation bookkeeping that is asserted below.
    [Fact]
    public void CreateRetainedBitmap_ProducesHandleWithDimensions()
    {
        using var manager = new D2DRenderTargetManager(IntPtr.Zero);
        Assert.Equal(0, manager.DeviceGeneration);
        Assert.Equal(0, manager.LiveRetainedBitmapCount);

        D2DOffscreenHarness.Render(
            128,
            ctx =>
            {
                using RetainedBitmap bmp = ctx.CreateRetainedBitmap(64, 32);

                Assert.Equal(64, bmp.Width);
                Assert.Equal(32, bmp.Height);
                Assert.False(bmp.IsContentLost);
                // Discrimination proof: a stubbed CreateRetainedBitmap returning IntPtr.Zero fails here.
                Assert.NotEqual(IntPtr.Zero, bmp.NativeBitmap);
                Assert.Equal(1, manager.LiveRetainedBitmapCount);
                Assert.Equal(manager.DeviceGeneration, bmp.DeviceGeneration);
            },
            manager
        );
    }
}
