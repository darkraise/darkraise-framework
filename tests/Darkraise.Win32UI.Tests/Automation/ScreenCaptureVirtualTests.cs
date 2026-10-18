using System.Runtime.InteropServices;
using Darkraise.Win32UI.Automation.Interop;
using Darkraise.Win32UI.Automation.Screen;
using Darkraise.Win32UI.Automation.Types;

namespace Darkraise.Win32UI.Tests.Automation;

public class ScreenCaptureVirtualTests
{
    const uint WHITENESS = 0x00FF0062;

    [Fact]
    public void VirtualScreenRect_IsTheVirtualScreenMetrics_AndHoldsThePrimaryScreen()
    {
        var rect = ScreenCapture.VirtualScreenRect;
        Assert.Equal(NativeMethods.GetSystemMetrics(NativeConstants.SM_XVIRTUALSCREEN), rect.Left);
        Assert.Equal(NativeMethods.GetSystemMetrics(NativeConstants.SM_YVIRTUALSCREEN), rect.Top);
        Assert.Equal(NativeMethods.GetSystemMetrics(NativeConstants.SM_CXVIRTUALSCREEN), rect.Width);
        Assert.Equal(NativeMethods.GetSystemMetrics(NativeConstants.SM_CYVIRTUALSCREEN), rect.Height);
        var primaryWidth = NativeMethods.GetSystemMetrics(NativeConstants.SM_CXSCREEN);
        var primaryHeight = NativeMethods.GetSystemMetrics(NativeConstants.SM_CYSCREEN);
        Assert.True(
            rect.Left <= 0 && rect.Top <= 0 && rect.Right >= primaryWidth && rect.Bottom >= primaryHeight,
            $"{rect} does not hold the {primaryWidth}x{primaryHeight} primary screen"
        );
    }

    [Fact]
    public void CaptureVirtualScreen_IsTheSizeOfTheVirtualScreen()
    {
        var rect = ScreenCapture.VirtualScreenRect;
        var image = ScreenCapture.CaptureVirtualScreen();
        Assert.Equal(rect.Width, image.Width);
        Assert.Equal(rect.Height, image.Height);
    }

    [Fact]
    public void CaptureVirtualScreen_CopiesFromTheRectsOriginIntoTheImage()
    {
        var rect = AutoRect.FromXYWH(-37, -11, 20, 10);
        (int X, int Y, int Width, int Height)? copied = null;
        var image = ScreenCapture.CaptureVirtualScreen(
            rect,
            (hdcDest, x, y, cx, cy, hdcSrc, x1, y1, rop) =>
            {
                copied = (x1, y1, cx, cy);
                return PatBlt(hdcDest, x, y, cx, cy, WHITENESS);
            }
        );
        Assert.Equal((-37, -11, 20, 10), copied);
        Assert.Equal(20, image.Width);
        Assert.Equal(10, image.Height);
        Assert.All(image.Pixels, pixel => Assert.Equal(0xFFFFFFFFu, pixel));
    }

    [Fact]
    public void CaptureVirtualScreen_WhenTheCopyFails_Throws()
    {
        var error = Assert.Throws<InvalidOperationException>(() =>
            ScreenCapture.CaptureVirtualScreen(AutoRect.FromXYWH(0, 0, 8, 8), (_, _, _, _, _, _, _, _, _) => false)
        );
        Assert.Contains("BitBlt", error.Message, StringComparison.Ordinal);
    }

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool PatBlt(nint hdc, int x, int y, int width, int height, uint rop);
}
