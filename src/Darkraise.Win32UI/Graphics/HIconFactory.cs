namespace Darkraise.Win32UI.Graphics;

using System.Runtime.InteropServices;
using Darkraise.Win32UI.Core;

/// <summary>
/// Builds a Win32 HICON from a premultiplied-BGRA buffer (e.g. from <see cref="ImageDecoder"/> or
/// <see cref="ControlRasterizer"/>). Windows icon color bitmaps use STRAIGHT alpha, so the premultiplied
/// input is un-premultiplied into the color DIB. Pure GDI — no Direct2D. Caller owns the returned HICON
/// and must <c>DestroyIcon</c> it.
/// </summary>
internal static class HIconFactory
{
    internal static IntPtr CreateHIcon(byte[] bgraPremultiplied, int w, int h)
    {
        if (w <= 0 || h <= 0 || bgraPremultiplied.Length < w * h * 4)
            return IntPtr.Zero;

        IntPtr screenDc = NativeMethods.GetDC(IntPtr.Zero);
        IntPtr memDc = NativeMethods.CreateCompatibleDC(screenDc);
        IntPtr colorDib = IntPtr.Zero;
        IntPtr mask = IntPtr.Zero;
        try
        {
            var bmi = new BITMAPINFOHEADER
            {
                biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
                biWidth = w,
                biHeight = -h, // top-down
                biPlanes = 1,
                biBitCount = 32,
                biCompression = 0, // BI_RGB
            };
            colorDib = NativeMethods.CreateDIBSection(memDc, in bmi, 0, out var bits, IntPtr.Zero, 0);
            if (colorDib == IntPtr.Zero)
                return IntPtr.Zero;

            // Un-premultiply into the color DIB (straight alpha for the icon).
            var straight = new byte[w * h * 4];
            for (int i = 0; i < w * h; i++)
            {
                int o = i * 4;
                byte b = bgraPremultiplied[o],
                    g = bgraPremultiplied[o + 1],
                    r = bgraPremultiplied[o + 2],
                    a = bgraPremultiplied[o + 3];
                if (a is > 0 and < 255)
                {
                    b = (byte)Math.Min(255, b * 255 / a);
                    g = (byte)Math.Min(255, g * 255 / a);
                    r = (byte)Math.Min(255, r * 255 / a);
                }
                straight[o] = b;
                straight[o + 1] = g;
                straight[o + 2] = r;
                straight[o + 3] = a;
            }
            Marshal.Copy(straight, 0, bits, straight.Length);

            // 1bpp all-zero AND mask (alpha in the color bitmap carries transparency).
            int maskStride = ((w + 15) / 16) * 2; // WORD-aligned scanlines
            var maskBits = new byte[maskStride * h]; // zero-initialized
            unsafe
            {
                fixed (byte* mp = maskBits)
                    mask = NativeMethods.CreateBitmap(w, h, 1, 1, (IntPtr)mp);
            }
            if (mask == IntPtr.Zero)
                return IntPtr.Zero;

            var ii = new ICONINFO
            {
                fIcon = 1,
                xHotspot = 0,
                yHotspot = 0,
                hbmMask = mask,
                hbmColor = colorDib,
            };
            return NativeMethods.CreateIconIndirect(ref ii);
        }
        finally
        {
            if (mask != IntPtr.Zero)
                NativeMethods.DeleteObject(mask);
            if (colorDib != IntPtr.Zero)
                NativeMethods.DeleteObject(colorDib);
            NativeMethods.DeleteDC(memDc);
            NativeMethods.ReleaseDC(IntPtr.Zero, screenDc);
        }
    }
}
