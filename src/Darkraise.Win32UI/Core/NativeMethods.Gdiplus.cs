using System.Runtime.InteropServices;

namespace Darkraise.Win32UI.Core;

// GDI+ flat API (gdiplus.dll) — used only to decode image files to premultiplied BGRA8 for
// thumbnails. LibraryImport (source-generated, AOT-clean) per the house style. All functions
// return a GpStatus int (0 = Ok).
internal static partial class NativeMethods
{
    [LibraryImport("gdiplus.dll")]
    internal static partial int GdiplusStartup(out IntPtr token, ref GdiplusStartupInput input, IntPtr output);

    [LibraryImport("gdiplus.dll", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial int GdipLoadImageFromFile(string filename, out IntPtr image);

    // Wraps a byte buffer in an IStream so GDI+ can decode from memory. The stream COPIES the buffer,
    // so the caller only has to keep it pinned for the duration of this call. Returns NULL on failure;
    // otherwise the caller owns one reference and must Marshal.Release it.
    [LibraryImport("shlwapi.dll")]
    internal static partial IntPtr SHCreateMemStream(IntPtr pInit, uint cbInit);

    // Takes the raw IStream* from SHCreateMemStream — no COM wrapper. GDI+ may hold its own reference
    // for lazy decoding, so release the stream only after the GpImage has been disposed.
    [LibraryImport("gdiplus.dll")]
    internal static partial int GdipLoadImageFromStream(IntPtr stream, out IntPtr image);

    [LibraryImport("gdiplus.dll")]
    internal static partial int GdipGetImageWidth(IntPtr image, out uint width);

    [LibraryImport("gdiplus.dll")]
    internal static partial int GdipGetImageHeight(IntPtr image, out uint height);

    [LibraryImport("gdiplus.dll")]
    internal static partial int GdipCreateBitmapFromScan0(
        int width,
        int height,
        int stride,
        int format,
        IntPtr scan0,
        out IntPtr bitmap
    );

    [LibraryImport("gdiplus.dll")]
    internal static partial int GdipGetImageGraphicsContext(IntPtr image, out IntPtr graphics);

    [LibraryImport("gdiplus.dll")]
    internal static partial int GdipSetInterpolationMode(IntPtr graphics, int interpolationMode);

    [LibraryImport("gdiplus.dll")]
    internal static partial int GdipSetPixelOffsetMode(IntPtr graphics, int pixelOffsetMode);

    [LibraryImport("gdiplus.dll")]
    internal static partial int GdipDrawImageRectI(IntPtr graphics, IntPtr image, int x, int y, int width, int height);

    [LibraryImport("gdiplus.dll")]
    internal static partial int GdipBitmapLockBits(
        IntPtr bitmap,
        ref GdiRect rect,
        uint flags,
        int format,
        ref GdiBitmapData lockedBitmapData
    );

    [LibraryImport("gdiplus.dll")]
    internal static partial int GdipBitmapUnlockBits(IntPtr bitmap, ref GdiBitmapData lockedBitmapData);

    [LibraryImport("gdiplus.dll")]
    internal static partial int GdipDeleteGraphics(IntPtr graphics);

    [LibraryImport("gdiplus.dll")]
    internal static partial int GdipDisposeImage(IntPtr image);
}
