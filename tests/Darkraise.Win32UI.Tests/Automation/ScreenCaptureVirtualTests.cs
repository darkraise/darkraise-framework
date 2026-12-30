using System.Runtime.InteropServices;
using Darkraise.Win32UI.Automation.Screen;
using Darkraise.Win32UI.Automation.Types;
using Darkraise.Win32UI.Automation.Windows;
using Darkraise.Win32UI.Core;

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
    public void CaptureVirtualScreen_CopiesFromTheRectsOriginIntoTheImage()
    {
        var rect = AutoRect.FromXYWH(-37, -11, 20, 10);
        (int DestX, int DestY, int X, int Y, int Width, int Height, uint Rop)? copied = null;
        var image = ScreenCapture.CaptureVirtualScreen(
            rect,
            (hdcDest, x, y, cx, cy, hdcSrc, x1, y1, rop) =>
            {
                copied = (x, y, x1, y1, cx, cy, rop);
                return PatBlt(hdcDest, x, y, cx, cy, WHITENESS);
            }
        );
        Assert.Equal((0, 0, -37, -11, 20, 10, NativeConstants.SRCCOPY), copied);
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

    [Fact]
    public void CaptureVirtualScreen_OfAnEmptyRegion_Throws()
    {
        var error = Assert.Throws<InvalidOperationException>(() =>
            ScreenCapture.CaptureVirtualScreen(AutoRect.FromXYWH(0, 0, 0, 8), ScreenCapture.GdiCalls.Native)
        );
        Assert.Contains("empty", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void CaptureScreen_OfAnEmptyRect_IsEmpty() =>
        Assert.Same(ImageData.Empty, ScreenCapture.CaptureScreen(AutoRect.Empty));

    public static TheoryData<string> FailingCalls() =>
        new() { "GetDC", "CreateCompatibleDC", "CreateCompatibleBitmap", "GetDIBits" };

    [Theory]
    [MemberData(nameof(FailingCalls))]
    public void CaptureVirtualScreen_WhenAGdiCallFails_ThrowsNamingIt(string call)
    {
        var gdi = new ScreenCapture.GdiCalls
        {
            GetDC = call == "GetDC" ? _ => 0 : NativeMethods.GetDC,
            CreateCompatibleDC = call == "CreateCompatibleDC" ? _ => 0 : NativeMethods.CreateCompatibleDC,
            CreateCompatibleBitmap = call == "CreateCompatibleBitmap" ? (_, _, _) => 0 : NativeMethods.CreateCompatibleBitmap,
            BitBlt = (hdcDest, x, y, cx, cy, _, _, _, _) => PatBlt(hdcDest, x, y, cx, cy, WHITENESS),
            GetDIBits =
                call == "GetDIBits"
                    ? (nint _, nint _, uint _, uint _, nint _, ref BITMAPINFO _, uint _) => 0
                    : NativeMethods.GetDIBits,
        };
        var error = Assert.Throws<InvalidOperationException>(() =>
            ScreenCapture.CaptureVirtualScreen(AutoRect.FromXYWH(0, 0, 8, 8), gdi)
        );
        Assert.Contains(call, error.Message, StringComparison.Ordinal);
    }

    // The fake PrintWindow draws nothing, so nothing is read from any window or the screen.
    [Fact]
    public void CaptureViaPrintWindow_WhenTheCopyOutFails_IsEmpty()
    {
        var gdi = new ScreenCapture.GdiCalls
        {
            IsScaled = _ => false,
            PrintWindow = (_, _, _) => true,
            BitBlt = (_, _, _, _, _, _, _, _, _) => false,
        };
        Assert.Same(
            ImageData.Empty,
            ScreenCapture.CaptureViaPrintWindow(WindowHandle.Desktop, AutoRect.FromXYWH(0, 0, 8, 8), gdi)
        );
    }

    [Fact]
    public void CaptureScreen_WhenTheCopyFails_ReturnsNoImage_NotABlankOne()
    {
        var gdi = new ScreenCapture.GdiCalls { BitBlt = (_, _, _, _, _, _, _, _, _) => false };

        var image = ScreenCapture.CaptureScreen(AutoRect.FromXYWH(0, 0, 8, 8), gdi);

        Assert.Equal((0, 0), (image.Width, image.Height));
    }

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool PatBlt(nint hdc, int x, int y, int width, int height, uint rop);
}
