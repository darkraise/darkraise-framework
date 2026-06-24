namespace Darkraise.Win32UI.Graphics;

using System.Runtime.InteropServices;
using Darkraise.Win32UI.Core;

/// <summary>
/// Decodes an image FILE to premultiplied BGRA8 (top-down, tightly packed) for
/// <see cref="Controls.ImageView"/>/<see cref="IDrawingContext.DrawImageData"/> — used for the
/// file-dialog thumbnail preview. Raw GDI+ (<c>gdiplus.dll</c>) flat P/Invoke, so no
/// System.Drawing / WIC dependency and it stays NativeAOT-compatible. Safe to call off the UI
/// thread; returns null on any failure (non-image / unreadable / decode error).
/// </summary>
internal static class ImageDecoder
{
    private const int PixelFormat32bppPARGB = 0xE200B; // premultiplied BGRA — NOT 0x26200A (that's non-premultiplied)
    private const int ImageLockModeRead = 1;
    private const int InterpolationHighQualityBicubic = 7;
    private const int PixelOffsetModeHalf = 4;

    private static IntPtr _gdipToken;
    private static readonly object _gdipLock = new();

    private static bool EnsureGdip()
    {
        if (Volatile.Read(ref _gdipToken) != IntPtr.Zero)
            return true;
        lock (_gdipLock)
        {
            if (_gdipToken != IntPtr.Zero)
                return true;
            var input = GdiplusStartupInput.Default;
            if (NativeMethods.GdiplusStartup(out var token, ref input, IntPtr.Zero) != 0 || token == IntPtr.Zero)
                return false;
            _gdipToken = token;
            return true;
        }
    }

    public static (byte[] Bgra, int Width, int Height)? Decode(string path, int maxDim)
    {
        if (maxDim <= 0 || string.IsNullOrEmpty(path) || !EnsureGdip())
            return null;

        IntPtr src = IntPtr.Zero,
            dst = IntPtr.Zero,
            gfx = IntPtr.Zero;
        try
        {
            if (NativeMethods.GdipLoadImageFromFile(path, out src) != 0 || src == IntPtr.Zero)
                return null;
            if (NativeMethods.GdipGetImageWidth(src, out uint uw) != 0 || NativeMethods.GdipGetImageHeight(src, out uint uh) != 0)
                return null;
            int w = (int)uw,
                h = (int)uh;
            if (w <= 0 || h <= 0)
                return null;

            // Downscale to fit maxDim; never upscale.
            double scale = Math.Min(1.0, (double)maxDim / Math.Max(w, h));
            int tw = Math.Max(1, (int)Math.Round(w * scale));
            int th = Math.Max(1, (int)Math.Round(h * scale));

            if (
                NativeMethods.GdipCreateBitmapFromScan0(tw, th, 0, PixelFormat32bppPARGB, IntPtr.Zero, out dst) != 0
                || dst == IntPtr.Zero
            )
                return null;
            if (NativeMethods.GdipGetImageGraphicsContext(dst, out gfx) != 0 || gfx == IntPtr.Zero)
                return null;
            NativeMethods.GdipSetInterpolationMode(gfx, InterpolationHighQualityBicubic);
            NativeMethods.GdipSetPixelOffsetMode(gfx, PixelOffsetModeHalf);
            if (NativeMethods.GdipDrawImageRectI(gfx, src, 0, 0, tw, th) != 0)
                return null;

            var rect = new GdiRect
            {
                X = 0,
                Y = 0,
                Width = tw,
                Height = th,
            };
            var data = new GdiBitmapData();
            if (NativeMethods.GdipBitmapLockBits(dst, ref rect, ImageLockModeRead, PixelFormat32bppPARGB, ref data) != 0)
                return null;
            try
            {
                // Copy row-by-row honoring the source stride into a tightly-packed (stride = tw*4) buffer.
                int rowBytes = tw * 4;
                var bgra = new byte[rowBytes * th];
                for (int y = 0; y < th; y++)
                    Marshal.Copy(data.Scan0 + y * data.Stride, bgra, y * rowBytes, rowBytes);
                return (bgra, tw, th);
            }
            finally
            {
                NativeMethods.GdipBitmapUnlockBits(dst, ref data);
            }
        }
        catch
        {
            return null;
        }
        finally
        {
            if (gfx != IntPtr.Zero)
                NativeMethods.GdipDeleteGraphics(gfx);
            if (dst != IntPtr.Zero)
                NativeMethods.GdipDisposeImage(dst);
            if (src != IntPtr.Zero)
                NativeMethods.GdipDisposeImage(src);
        }
    }
}
