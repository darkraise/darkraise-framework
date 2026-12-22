using System.Runtime.InteropServices;
using Darkraise.Win32UI.Automation.Types;
using Darkraise.Win32UI.Automation.Windows;
using Darkraise.Win32UI.Core;

namespace Darkraise.Win32UI.Automation.Screen;

/// <summary>
/// Static class for screen and window capture operations.
/// </summary>
public static class ScreenCapture
{
    /// <summary>Copies a rectangle between device contexts, with <c>BitBlt</c>'s signature.</summary>
    internal delegate bool BitBlit(nint hdcDest, int x, int y, int cx, int cy, nint hdcSrc, int x1, int y1, uint rop);

    /// <summary>Copies a bitmap's pixels out, with <c>GetDIBits</c>'s signature.</summary>
    internal delegate int DibBits(nint hdc, nint hbm, uint start, uint lines, nint bits, ref BITMAPINFO info, uint usage);

    /// <summary>The GDI calls a capture makes that can fail; a test replaces one to see its failure handled.</summary>
    internal sealed class GdiCalls
    {
        public static readonly GdiCalls Native = new();

        public Func<nint, nint> GetDC { get; init; } = NativeMethods.GetDC;

        public Func<nint, nint> CreateCompatibleDC { get; init; } = NativeMethods.CreateCompatibleDC;

        public Func<nint, int, int, nint> CreateCompatibleBitmap { get; init; } = NativeMethods.CreateCompatibleBitmap;

        public BitBlit BitBlt { get; init; } = NativeMethods.BitBlt;

        public DibBits GetDIBits { get; init; } = NativeMethods.GetDIBits;

        public Func<nint, nint, uint, bool> PrintWindow { get; init; } = NativeMethods.PrintWindow;

        public Func<WindowHandle, bool> IsScaled { get; init; } = window => window.IsDpiScaled;
    }

    /// <summary>
    /// Captures a region of the screen.
    /// </summary>
    /// <param name="rect">Screen region to capture.</param>
    /// <returns>Pixel data of the captured region.</returns>
    public static ImageData CaptureScreen(AutoRect rect) => CaptureScreen(rect, GdiCalls.Native);

    internal static ImageData CaptureScreen(AutoRect rect, GdiCalls gdi)
    {
        var hdcScreen = gdi.GetDC(0);
        try
        {
            return CaptureFromDC(hdcScreen, rect.Left, rect.Top, rect.Width, rect.Height, gdi, throwOnFailure: false);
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
    /// The virtual screen, the bounding rectangle of every monitor, in screen coordinates.
    /// </summary>
    public static AutoRect VirtualScreenRect =>
        AutoRect.FromXYWH(
            NativeMethods.GetSystemMetrics(NativeConstants.SM_XVIRTUALSCREEN),
            NativeMethods.GetSystemMetrics(NativeConstants.SM_YVIRTUALSCREEN),
            NativeMethods.GetSystemMetrics(NativeConstants.SM_CXVIRTUALSCREEN),
            NativeMethods.GetSystemMetrics(NativeConstants.SM_CYVIRTUALSCREEN)
        );

    /// <summary>
    /// Captures every monitor. Pixel (0, 0) of the image is the top-left corner of <see cref="VirtualScreenRect"/>.
    /// </summary>
    /// <exception cref="InvalidOperationException">The screen could not be copied.</exception>
    public static ImageData CaptureVirtualScreen() => CaptureVirtualScreen(VirtualScreenRect, GdiCalls.Native);

    /// <summary><see cref="CaptureVirtualScreen()"/> of <paramref name="rect"/>, copying with <paramref name="blit"/>.</summary>
    internal static ImageData CaptureVirtualScreen(AutoRect rect, BitBlit blit) =>
        CaptureVirtualScreen(rect, new GdiCalls { BitBlt = blit });

    /// <summary><see cref="CaptureVirtualScreen()"/> of <paramref name="rect"/>, through <paramref name="gdi"/>.</summary>
    internal static ImageData CaptureVirtualScreen(AutoRect rect, GdiCalls gdi)
    {
        var hdcScreen = gdi.GetDC(0);
        if (hdcScreen == 0)
            throw CaptureFailed("GetDC failed");
        try
        {
            return CaptureFromDC(hdcScreen, rect.Left, rect.Top, rect.Width, rect.Height, gdi, throwOnFailure: true);
        }
        finally
        {
            _ = NativeMethods.ReleaseDC(0, hdcScreen);
        }
    }

    /// <summary>
    /// Captures a window's client area.
    /// </summary>
    /// <param name="window">Window to capture.</param>
    /// <param name="rect">Optional sub-region within client area. Null = entire client.</param>
    /// <param name="options">Capture method.</param>
    /// <returns>
    /// The picture, or <see cref="ImageData.Empty"/> when it cannot be taken; with
    /// <see cref="CaptureOptions.PrintWindow"/>, also when the window refuses to print itself. With
    /// <see cref="CaptureOptions.GraphicsCapture"/>, also when the window is minimized or hidden, when Windows does not capture
    /// it, or when no picture came within two seconds, as of a window that hung before its first picture (four when Windows
    /// is slow to answer). A top-level window that is being resized is given in the size it had in the desktop's last picture
    /// of it, which is not always its present one, and with its old content stretched until it has drawn itself anew. A child
    /// window always has its present size, black where that picture does not reach. It is looked for where it lies now,
    /// measured from the top-level window's upper left corner, so one that moves with the right or lower edge can be cut
    /// out beside its place while that edge moves.
    /// </returns>
    /// <exception cref="InvalidOperationException">
    /// <paramref name="options"/> is <see cref="CaptureOptions.PrintWindow"/> or
    /// <see cref="CaptureOptions.GraphicsCapture"/> and Windows scales the window (<see cref="WindowHandle.IsDpiScaled"/>).
    /// </exception>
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
            CaptureOptions.PrintWindow => CaptureViaPrintWindow(window, captureRect, GdiCalls.Native),
            CaptureOptions.WindowDC => CaptureViaWindowDC(window, captureRect),
            CaptureOptions.GraphicsCapture => WindowCaptures.Shared.Take(window, rect),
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
            return CaptureFromDC(hdc, rect.Left, rect.Top, rect.Width, rect.Height, GdiCalls.Native, throwOnFailure: false);
        }
        finally
        {
            _ = NativeMethods.ReleaseDC(window.Handle, hdc);
        }
    }

    internal static ImageData CaptureViaPrintWindow(WindowHandle window, AutoRect rect, GdiCalls gdi)
    {
        // Windows stretches a scaled window's picture, so its pixels no longer match the window's coordinates.
        if (gdi.IsScaled(window))
            throw ScaledWindow();

        var clientRect = window.ClientRect;
        if (clientRect.Width <= 0 || clientRect.Height <= 0 || rect.Width <= 0 || rect.Height <= 0)
            return ImageData.Empty;

        var hdc = gdi.GetDC(0);
        var hdcMem = gdi.CreateCompatibleDC(hdc);
        if (hdcMem == 0)
        {
            _ = NativeMethods.ReleaseDC(0, hdc);
            return ImageData.Empty;
        }

        var hBitmap = gdi.CreateCompatibleBitmap(hdc, clientRect.Width, clientRect.Height);
        if (hBitmap == 0)
        {
            NativeMethods.DeleteDC(hdcMem);
            _ = NativeMethods.ReleaseDC(0, hdc);
            return ImageData.Empty;
        }

        var hOld = NativeMethods.SelectObject(hdcMem, hBitmap);
        try
        {
            // A failed PrintWindow leaves the bitmap unfilled, which is not the window's picture.
            if (!gdi.PrintWindow(window.Handle, hdcMem, NativeConstants.PW_CLIENTONLY | NativeConstants.PW_RENDERFULLCONTENT))
                return ImageData.Empty;

            var bmi = new BITMAPINFO
            {
                BmiHeader = new BITMAPINFOHEADER
                {
                    biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
                    biWidth = rect.Width,
                    biHeight = -rect.Height, // top-down
                    biPlanes = 1,
                    biBitCount = 32,
                    biCompression = NativeConstants.BI_RGB,
                },
            };

            var pixels = new uint[rect.Width * rect.Height];
            var pixelHandle = GCHandle.Alloc(pixels, GCHandleType.Pinned);
            var copiedLines = 0;
            try
            {
                // Create a sub-bitmap DC for the region
                var hdcSub = gdi.CreateCompatibleDC(hdc);
                var hSubBmp = gdi.CreateCompatibleBitmap(hdc, rect.Width, rect.Height);
                var hSubOld = NativeMethods.SelectObject(hdcSub, hSubBmp);
                try
                {
                    // A failed copy leaves the sub-bitmap unfilled, which is not the window's picture.
                    if (gdi.BitBlt(hdcSub, 0, 0, rect.Width, rect.Height, hdcMem, rect.Left, rect.Top, NativeConstants.SRCCOPY))
                        copiedLines = gdi.GetDIBits(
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

    internal static InvalidOperationException ScaledWindow() =>
        new("The window is scaled by Windows; its own picture cannot be taken.");

    static ImageData CaptureFromDC(nint hdcSource, int x, int y, int width, int height, GdiCalls gdi, bool throwOnFailure)
    {
        if (width <= 0 || height <= 0)
            return Failed(throwOnFailure, "the region is empty");

        var hdcMem = gdi.CreateCompatibleDC(hdcSource);
        if (hdcMem == 0)
            return Failed(throwOnFailure, "CreateCompatibleDC failed");

        var hBitmap = gdi.CreateCompatibleBitmap(hdcSource, width, height);
        if (hBitmap == 0)
        {
            NativeMethods.DeleteDC(hdcMem);
            return Failed(throwOnFailure, "CreateCompatibleBitmap failed");
        }

        var hOld = NativeMethods.SelectObject(hdcMem, hBitmap);
        try
        {
            if (!gdi.BitBlt(hdcMem, 0, 0, width, height, hdcSource, x, y, NativeConstants.SRCCOPY))
                return Failed(throwOnFailure, "BitBlt failed");

            var bmi = new BITMAPINFO
            {
                BmiHeader = new BITMAPINFOHEADER
                {
                    biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
                    biWidth = width,
                    biHeight = -height, // top-down
                    biPlanes = 1,
                    biBitCount = 32,
                    biCompression = NativeConstants.BI_RGB,
                },
            };

            var pixels = new uint[width * height];
            var handle = GCHandle.Alloc(pixels, GCHandleType.Pinned);
            var copiedLines = 0;
            try
            {
                copiedLines = gdi.GetDIBits(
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
                return Failed(throwOnFailure, "GetDIBits copied nothing");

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

    // The existing captures have always answered a failure with an empty image, and their callers rely on it; the
    // virtual-screen capture throws so that its caller can tell a failed capture from a real one.
    static ImageData Failed(bool throwOnFailure, string reason) => throwOnFailure ? throw CaptureFailed(reason) : ImageData.Empty;

    static InvalidOperationException CaptureFailed(string reason) => new($"The screen could not be captured: {reason}.");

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
