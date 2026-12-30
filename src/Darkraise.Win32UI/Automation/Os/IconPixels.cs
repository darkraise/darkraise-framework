using System.Runtime.InteropServices;
using Darkraise.Win32UI.Automation.Screen;
using Darkraise.Win32UI.Core;

namespace Darkraise.Win32UI.Automation.Os;

/// <summary>Copies the pixels out of a native icon.</summary>
internal static class IconPixels
{
    /// <summary>
    /// The icon's picture as premultiplied BGRA8, top-down and tightly packed, or null when <paramref name="hIcon"/> is
    /// not a live icon or its bitmaps cannot be read. The handle stays the caller's; everything made here is released
    /// on every path.
    /// </summary>
    internal static (byte[] Bgra, int Width, int Height)? Read(nint hIcon, ScreenCapture.GdiCalls? gdi = null)
    {
        gdi ??= ScreenCapture.GdiCalls.Native;
        if (hIcon == 0 || !NativeMethods.GetIconInfo(hIcon, out var info))
            return null;
        try
        {
            nint dc = gdi.GetDC(0);
            if (dc == 0)
                return null;
            try
            {
                return info.hbmColor != 0 ? Colour(gdi, dc, info) : Monochrome(gdi, dc, info);
            }
            finally
            {
                _ = NativeMethods.ReleaseDC(0, dc);
            }
        }
        finally
        {
            // GetIconInfo hands over copies of both bitmaps.
            if (info.hbmColor != 0)
                NativeMethods.DeleteObject(info.hbmColor);
            if (info.hbmMask != 0)
                NativeMethods.DeleteObject(info.hbmMask);
        }
    }

    private static (byte[] Bgra, int Width, int Height)? Colour(ScreenCapture.GdiCalls gdi, nint dc, in ICONINFO icon)
    {
        if (ReadBitmap(gdi, dc, icon.hbmColor) is not var (pixels, width, height))
            return null;
        bool hasAlpha = false;
        for (int i = 3; i < pixels.Length && !hasAlpha; i += 4)
            hasAlpha = pixels[i] != 0;
        if (hasAlpha)
        {
            for (int i = 0; i < pixels.Length; i += 4)
            {
                int alpha = pixels[i + 3];
                for (int c = i; c < i + 3; c++)
                    pixels[c] = (byte)((pixels[c] * alpha + 127) / 255);
            }
            return (pixels, width, height);
        }

        // No alpha at all means an icon from before alpha (or of fewer colours): its mask says what shows.
        if (
            ReadBitmap(gdi, dc, icon.hbmMask) is not var (mask, maskWidth, maskHeight)
            || maskWidth != width
            || maskHeight < height
        )
            return null;
        for (int i = 0; i < pixels.Length; i += 4)
            SetOpaque(pixels, i, mask[i] == 0);
        return (pixels, width, height);
    }

    // A black and white icon is one bitmap of double height: the AND mask, then the XOR mask under it.
    private static (byte[] Bgra, int Width, int Height)? Monochrome(ScreenCapture.GdiCalls gdi, nint dc, in ICONINFO icon)
    {
        if (ReadBitmap(gdi, dc, icon.hbmMask) is not var (masks, width, doubleHeight) || doubleHeight < 2)
            return null;
        int height = doubleHeight / 2;
        int size = width * height * 4;
        var pixels = masks[size..(size * 2)];
        for (int i = 0; i < size; i += 4)
            SetOpaque(pixels, i, masks[i] == 0);
        return (pixels, width, height);
    }

    // Outside the mask an XOR colour would invert the screen; an image cannot, so it is clear there.
    private static void SetOpaque(byte[] pixels, int at, bool opaque)
    {
        if (opaque)
            pixels[at + 3] = 255;
        else
            pixels.AsSpan(at, 4).Clear();
    }

    // Any bitmap as 32-bit BGRA, top-down; in a mask a clear bit reads as black and a set one as white.
    private static (byte[] Bgra, int Width, int Height)? ReadBitmap(ScreenCapture.GdiCalls gdi, nint dc, nint bitmap)
    {
        // A zero bit count asks for the bitmap's own header and nothing else.
        var info = new BITMAPINFO { BmiHeader = { biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>() } };
        if (bitmap == 0 || gdi.GetDIBits(dc, bitmap, 0, 0, 0, ref info, NativeConstants.DIB_RGB_COLORS) == 0)
            return null;
        int width = info.BmiHeader.biWidth;
        int height = Math.Abs(info.BmiHeader.biHeight);
        if (width <= 0 || height <= 0 || (long)width * height * 4 > Array.MaxLength)
            return null;

        info = new BITMAPINFO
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
        var pixels = new byte[width * height * 4];
        unsafe
        {
            fixed (byte* bits = pixels)
            {
                if (gdi.GetDIBits(dc, bitmap, 0, (uint)height, (nint)bits, ref info, NativeConstants.DIB_RGB_COLORS) != height)
                    return null;
            }
        }
        return (pixels, width, height);
    }
}
