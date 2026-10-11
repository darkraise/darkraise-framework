using System.Runtime.InteropServices;
using Darkraise.Win32UI.Automation.Interop;

namespace Darkraise.Win32UI.Automation.Screen;

public static class ImageLoader
{
    private static nint _gdipToken;
    private static readonly object _gdipLock = new();

    private static void EnsureGdipInitialized()
    {
        if (Volatile.Read(ref _gdipToken) != 0)
            return;
        lock (_gdipLock)
        {
            if (_gdipToken != 0)
                return;
            var input = new GdiplusStartupInput { GdiplusVersion = 1 };
            _ = GdiplusStartup(out _gdipToken, ref input, IntPtr.Zero);
        }
    }

    public static ImageData LoadFromFile(string filePath)
    {
        if (!File.Exists(filePath))
            throw new FileNotFoundException($"Image file not found: {filePath}", filePath);

        EnsureGdipInitialized();

        nint bitmap = 0;
        var status = GdipCreateBitmapFromFile(filePath, ref bitmap);
        if (status != 0 || bitmap == 0)
            throw new InvalidOperationException($"Failed to load image: {filePath} (status {status})");

        try
        {
            var widthStatus = GdipGetImageWidth(bitmap, out var width);
            var heightStatus = GdipGetImageHeight(bitmap, out var height);
            if (widthStatus != 0 || heightStatus != 0)
                throw new InvalidOperationException(
                    $"Failed to read image size: {filePath} (status {(widthStatus != 0 ? widthStatus : heightStatus)})"
                );

            var rect = new GdipRect
            {
                X = 0,
                Y = 0,
                Width = width,
                Height = height,
            };
            var bitmapData = new BitmapData();
            // PixelFormat32bppARGB = 0x26200A
            status = GdipBitmapLockBits(bitmap, ref rect, 1, 0x26200A, ref bitmapData);
            if (status != 0)
                throw new InvalidOperationException($"Failed to lock bitmap bits (status {status})");

            try
            {
                var pixels = new uint[width * height];
                for (int y = 0; y < height; y++)
                {
                    var rowPtr = bitmapData.Scan0 + y * bitmapData.Stride;
                    Marshal.Copy(rowPtr, (int[])(object)pixels, y * width, width);
                }

                // GDI+ returns ARGB (0xAARRGGBB) which matches our format
                return new ImageData(pixels, width, height);
            }
            finally
            {
                _ = GdipBitmapUnlockBits(bitmap, ref bitmapData);
            }
        }
        finally
        {
            _ = GdipDisposeImage(bitmap);
        }
    }

    #region GDI+ P/Invoke

    [StructLayout(LayoutKind.Sequential)]
    private struct GdiplusStartupInput
    {
        public int GdiplusVersion;
        public nint DebugEventCallback;
        public int SuppressBackgroundThread;
        public int SuppressExternalCodecs;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct GdipRect
    {
        public int X,
            Y,
            Width,
            Height;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapData
    {
        public int Width;
        public int Height;
        public int Stride;
        public int PixelFormat;
        public nint Scan0;
        public nint Reserved;
    }

    [DllImport("gdiplus.dll", CharSet = CharSet.Unicode)]
    private static extern int GdiplusStartup(out nint token, ref GdiplusStartupInput input, nint output);

    [DllImport("gdiplus.dll", CharSet = CharSet.Unicode)]
    private static extern int GdipCreateBitmapFromFile(string filename, ref nint bitmap);

    [DllImport("gdiplus.dll")]
    private static extern int GdipGetImageWidth(nint image, out int width);

    [DllImport("gdiplus.dll")]
    private static extern int GdipGetImageHeight(nint image, out int height);

    [DllImport("gdiplus.dll")]
    private static extern int GdipBitmapLockBits(
        nint bitmap,
        ref GdipRect rect,
        int flags,
        int format,
        ref BitmapData bitmapData
    );

    [DllImport("gdiplus.dll")]
    private static extern int GdipBitmapUnlockBits(nint bitmap, ref BitmapData bitmapData);

    [DllImport("gdiplus.dll")]
    private static extern int GdipDisposeImage(nint image);

    #endregion
}
