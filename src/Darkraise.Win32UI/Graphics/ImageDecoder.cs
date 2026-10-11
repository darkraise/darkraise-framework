namespace Darkraise.Win32UI.Graphics;

using System.Runtime.InteropServices;
using Darkraise.Win32UI.Core;

/// <summary>
/// Decodes an image FILE or an in-memory image BUFFER to premultiplied BGRA8 (top-down, tightly
/// packed) for <see cref="Controls.ImageView"/>/<see cref="IDrawingContext.DrawImageData(byte[], int, int, float, float, float, float, float)"/> — used
/// for the file-dialog thumbnail preview and for images that arrive as bytes (embedded resource,
/// download, clipboard). Raw GDI+ (<c>gdiplus.dll</c>) flat P/Invoke, so no System.Drawing / WIC
/// dependency and it stays NativeAOT-compatible. Safe to call off the UI thread; returns null on any
/// failure (non-image / unreadable / decode error).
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

    /// <summary>Decodes an image file. Returns null if the file is missing, unreadable or not an image.</summary>
    public static (byte[] Bgra, int Width, int Height)? Decode(string path, int maxDim)
    {
        if (maxDim <= 0 || string.IsNullOrEmpty(path) || !EnsureGdip())
            return null;

        IntPtr src = IntPtr.Zero;
        try
        {
            if (NativeMethods.GdipLoadImageFromFile(path, out src) != 0 || src == IntPtr.Zero)
                return null;
            return Resample(src, maxDim);
        }
        catch
        {
            return null;
        }
        finally
        {
            if (src != IntPtr.Zero)
                _ = NativeMethods.GdipDisposeImage(src);
        }
    }

    /// <summary>
    /// Decodes an image held in memory (PNG/JPEG/BMP/GIF — whatever GDI+ has a codec for) through the
    /// identical resample and readback path as the file overload. Returns null if the bytes are not a
    /// decodable image.
    /// </summary>
    public static unsafe (byte[] Bgra, int Width, int Height)? Decode(ReadOnlySpan<byte> data, int maxDim)
    {
        if (maxDim <= 0 || data.IsEmpty || !EnsureGdip())
            return null;

        IntPtr stream;
        fixed (byte* p = data)
            stream = NativeMethods.SHCreateMemStream((IntPtr)p, (uint)data.Length);
        if (stream == IntPtr.Zero)
            return null;

        IntPtr src = IntPtr.Zero;
        try
        {
            if (NativeMethods.GdipLoadImageFromStream(stream, out src) != 0 || src == IntPtr.Zero)
                return null;
            return Resample(src, maxDim);
        }
        catch
        {
            return null;
        }
        finally
        {
            // Order matters: GDI+ can keep a reference to the stream for lazy decoding, so the image
            // must go first. Release runs on every path, success or failure, or the stream leaks.
            if (src != IntPtr.Zero)
                _ = NativeMethods.GdipDisposeImage(src);
            Marshal.Release(stream);
        }
    }

    /// <summary>
    /// Downscales an already-decoded premultiplied-BGRA buffer (top-down, tightly packed) to fit
    /// <paramref name="maxDim"/> through the identical GDI+ resample path the decode overloads use —
    /// for pixels that arrive pre-converted rather than in a container format (clipboard CF_DIB).
    /// Never upscales. Returns null on any failure.
    /// </summary>
    public static unsafe (byte[] Bgra, int Width, int Height)? Resample(byte[] bgra, int width, int height, int maxDim)
    {
        if (bgra is null || maxDim <= 0 || width <= 0 || height <= 0 || (long)bgra.Length < (long)width * height * 4)
            return null;
        if (!EnsureGdip())
            return null;

        fixed (byte* p = bgra)
        {
            IntPtr src = IntPtr.Zero;
            try
            {
                // Scan0-backed bitmaps reference the caller's memory rather than copying it, so the
                // buffer stays pinned until the GpBitmap is disposed.
                if (
                    NativeMethods.GdipCreateBitmapFromScan0(width, height, width * 4, PixelFormat32bppPARGB, (IntPtr)p, out src)
                        != 0
                    || src == IntPtr.Zero
                )
                    return null;
                return Resample(src, maxDim);
            }
            catch
            {
                return null;
            }
            finally
            {
                if (src != IntPtr.Zero)
                    _ = NativeMethods.GdipDisposeImage(src);
            }
        }
    }

    /// <summary>
    /// Shared tail of both overloads: measure, downscale to fit <paramref name="maxDim"/>, render into a
    /// premultiplied-BGRA bitmap and read it back tightly packed.
    /// </summary>
    private static (byte[] Bgra, int Width, int Height)? Resample(IntPtr src, int maxDim)
    {
        IntPtr dst = IntPtr.Zero,
            gfx = IntPtr.Zero;
        try
        {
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
            _ = NativeMethods.GdipSetInterpolationMode(gfx, InterpolationHighQualityBicubic);
            _ = NativeMethods.GdipSetPixelOffsetMode(gfx, PixelOffsetModeHalf);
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
                _ = NativeMethods.GdipDeleteGraphics(gfx);
            if (dst != IntPtr.Zero)
                _ = NativeMethods.GdipDisposeImage(dst);
        }
    }
}
