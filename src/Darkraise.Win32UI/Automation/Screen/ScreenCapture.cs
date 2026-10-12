using System.Runtime.InteropServices;
using Darkraise.Win32UI.Automation.Interop;
using Darkraise.Win32UI.Automation.Types;
using Darkraise.Win32UI.Automation.Windows;

namespace Darkraise.Win32UI.Automation.Screen;

/// <summary>
/// Static class for screen and window capture operations.
/// </summary>
public static class ScreenCapture
{
    /// <summary>
    /// Captures a region of the screen.
    /// </summary>
    /// <param name="rect">Screen region to capture.</param>
    /// <returns>Pixel data of the captured region.</returns>
    public static ImageData CaptureScreen(AutoRect rect)
    {
        var hdcScreen = NativeMethods.GetDC(0);
        try
        {
            return CaptureFromDC(hdcScreen, rect.Left, rect.Top, rect.Width, rect.Height);
        }
        finally
        {
            _ = NativeMethods.ReleaseDC(0, hdcScreen);
        }
    }

    /// <summary>
    /// Captures the entire primary screen.
    /// </summary>
    public static ImageData CaptureScreen()
    {
        var w = NativeMethods.GetSystemMetrics(NativeConstants.SM_CXSCREEN);
        var h = NativeMethods.GetSystemMetrics(NativeConstants.SM_CYSCREEN);
        return CaptureScreen(AutoRect.FromXYWH(0, 0, w, h));
    }

    /// <summary>
    /// Captures a window's client area.
    /// </summary>
    /// <param name="window">Window to capture.</param>
    /// <param name="rect">Optional sub-region within client area. Null = entire client.</param>
    /// <param name="options">Capture method.</param>
    public static ImageData CaptureWindow(
        WindowHandle window,
        AutoRect? rect = null,
        CaptureOptions options = CaptureOptions.Default
    )
    {
        var clientRect = window.ClientRect;
        var captureRect = rect ?? clientRect;

        return options switch
        {
            CaptureOptions.PrintWindow => CaptureViaPrintWindow(window, captureRect),
            CaptureOptions.WindowDC => CaptureViaWindowDC(window, captureRect),
            _ => CaptureViaScreenDC(window, captureRect),
        };
    }

    /// <summary>
    /// Gets a single pixel color from the screen.
    /// </summary>
    /// <returns>Color in 0xAARRGGBB format.</returns>
    public static uint GetPixel(int x, int y)
    {
        var hdc = NativeMethods.GetDC(0);
        try
        {
            var color = NativeMethods.GetPixel(hdc, x, y);
            // GDI returns 0x00BBGGRR, convert to 0xFFRRGGBB
            var r = color & 0xFF;
            var g = (color >> 8) & 0xFF;
            var b = (color >> 16) & 0xFF;
            return 0xFF000000 | (r << 16) | (g << 8) | b;
        }
        finally
        {
            _ = NativeMethods.ReleaseDC(0, hdc);
        }
    }

    /// <summary>
    /// Gets a single pixel from a window's client area.
    /// </summary>
    public static uint GetPixel(WindowHandle window, int x, int y)
    {
        var screen = window.ClientToScreen(new AutoPoint(x, y));
        return GetPixel(screen.X, screen.Y);
    }

    static ImageData CaptureViaScreenDC(WindowHandle window, AutoRect rect)
    {
        var clientScreen = window.ClientRectInScreen;
        var screenRect = new AutoRect(
            clientScreen.Left + rect.Left,
            clientScreen.Top + rect.Top,
            clientScreen.Left + rect.Right,
            clientScreen.Top + rect.Bottom
        );
        return CaptureScreen(screenRect);
    }

    static ImageData CaptureViaWindowDC(WindowHandle window, AutoRect rect)
    {
        var hdc = NativeMethods.GetDC(window.Handle);
        try
        {
            return CaptureFromDC(hdc, rect.Left, rect.Top, rect.Width, rect.Height);
        }
        finally
        {
            _ = NativeMethods.ReleaseDC(window.Handle, hdc);
        }
    }

    static ImageData CaptureViaPrintWindow(WindowHandle window, AutoRect rect)
    {
        var clientRect = window.ClientRect;
        if (clientRect.Width <= 0 || clientRect.Height <= 0 || rect.Width <= 0 || rect.Height <= 0)
            return ImageData.Empty;

        var hdc = NativeMethods.GetDC(0);
        var hdcMem = NativeMethods.CreateCompatibleDC(hdc);
        if (hdcMem == 0)
        {
            _ = NativeMethods.ReleaseDC(0, hdc);
            return ImageData.Empty;
        }

        var hBitmap = NativeMethods.CreateCompatibleBitmap(hdc, clientRect.Width, clientRect.Height);
        if (hBitmap == 0)
        {
            NativeMethods.DeleteDC(hdcMem);
            _ = NativeMethods.ReleaseDC(0, hdc);
            return ImageData.Empty;
        }

        var hOld = NativeMethods.SelectObject(hdcMem, hBitmap);
        try
        {
            NativeMethods.PrintWindow(
                window.Handle,
                hdcMem,
                NativeConstants.PW_CLIENTONLY | NativeConstants.PW_RENDERFULLCONTENT
            );

            var bmi = new BITMAPINFO
            {
                BmiHeader = new BITMAPINFOHEADER
                {
                    BiSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
                    BiWidth = rect.Width,
                    BiHeight = -rect.Height, // top-down
                    BiPlanes = 1,
                    BiBitCount = 32,
                    BiCompression = NativeConstants.BI_RGB,
                },
            };

            var pixels = new uint[rect.Width * rect.Height];
            var pixelHandle = GCHandle.Alloc(pixels, GCHandleType.Pinned);
            var copiedLines = 0;
            try
            {
                // Create a sub-bitmap DC for the region
                var hdcSub = NativeMethods.CreateCompatibleDC(hdc);
                var hSubBmp = NativeMethods.CreateCompatibleBitmap(hdc, rect.Width, rect.Height);
                var hSubOld = NativeMethods.SelectObject(hdcSub, hSubBmp);
                try
                {
                    NativeMethods.BitBlt(
                        hdcSub,
                        0,
                        0,
                        rect.Width,
                        rect.Height,
                        hdcMem,
                        rect.Left,
                        rect.Top,
                        NativeConstants.SRCCOPY
                    );
                    copiedLines = NativeMethods.GetDIBits(
                        hdcSub,
                        hSubBmp,
                        0,
                        (uint)rect.Height,
                        pixelHandle.AddrOfPinnedObject(),
                        ref bmi,
                        NativeConstants.DIB_RGB_COLORS
                    );
                }
                finally
                {
                    NativeMethods.SelectObject(hdcSub, hSubOld);
                    NativeMethods.DeleteObject(hSubBmp);
                    NativeMethods.DeleteDC(hdcSub);
                }
            }
            finally
            {
                pixelHandle.Free();
            }

            if (copiedLines == 0)
                return ImageData.Empty;

            // Convert from BGRA to 0xAARRGGBB
            ConvertBgraToArgb(pixels);
            return new ImageData(pixels, rect.Width, rect.Height);
        }
        finally
        {
            NativeMethods.SelectObject(hdcMem, hOld);
            NativeMethods.DeleteObject(hBitmap);
            NativeMethods.DeleteDC(hdcMem);
            _ = NativeMethods.ReleaseDC(0, hdc);
        }
    }

    static ImageData CaptureFromDC(nint hdcSource, int x, int y, int width, int height)
    {
        if (width <= 0 || height <= 0)
            return ImageData.Empty;

        var hdcMem = NativeMethods.CreateCompatibleDC(hdcSource);
        if (hdcMem == 0)
            return ImageData.Empty;

        var hBitmap = NativeMethods.CreateCompatibleBitmap(hdcSource, width, height);
        if (hBitmap == 0)
        {
            NativeMethods.DeleteDC(hdcMem);
            return ImageData.Empty;
        }

        var hOld = NativeMethods.SelectObject(hdcMem, hBitmap);
        try
        {
            NativeMethods.BitBlt(hdcMem, 0, 0, width, height, hdcSource, x, y, NativeConstants.SRCCOPY);

            var bmi = new BITMAPINFO
            {
                BmiHeader = new BITMAPINFOHEADER
                {
                    BiSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
                    BiWidth = width,
                    BiHeight = -height, // top-down
                    BiPlanes = 1,
                    BiBitCount = 32,
                    BiCompression = NativeConstants.BI_RGB,
                },
            };

            var pixels = new uint[width * height];
            var handle = GCHandle.Alloc(pixels, GCHandleType.Pinned);
            var copiedLines = 0;
            try
            {
                copiedLines = NativeMethods.GetDIBits(
                    hdcMem,
                    hBitmap,
                    0,
                    (uint)height,
                    handle.AddrOfPinnedObject(),
                    ref bmi,
                    NativeConstants.DIB_RGB_COLORS
                );
            }
            finally
            {
                handle.Free();
            }

            if (copiedLines == 0)
                return ImageData.Empty;

            ConvertBgraToArgb(pixels);
            return new ImageData(pixels, width, height);
        }
        finally
        {
            NativeMethods.SelectObject(hdcMem, hOld);
            NativeMethods.DeleteObject(hBitmap);
            NativeMethods.DeleteDC(hdcMem);
        }
    }

    static void ConvertBgraToArgb(uint[] pixels)
    {
        for (int i = 0; i < pixels.Length; i++)
        {
            var bgra = pixels[i];
            var b = bgra & 0xFF;
            var g = (bgra >> 8) & 0xFF;
            var r = (bgra >> 16) & 0xFF;
            var a = (bgra >> 24) & 0xFF;
            if (a == 0)
                a = 0xFF; // GDI bitmaps have 0 alpha
            pixels[i] = (a << 24) | (r << 16) | (g << 8) | b;
        }
    }
}
