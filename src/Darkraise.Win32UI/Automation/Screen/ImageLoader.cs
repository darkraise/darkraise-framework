using System.Runtime.InteropServices;
using Darkraise.Win32UI.Core;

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
            var input = GdiplusStartupInput.Default;
            _ = NativeMethods.GdiplusStartup(out _gdipToken, ref input, IntPtr.Zero);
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
            var widthStatus = NativeMethods.GdipGetImageWidth(bitmap, out var imageWidth);
            var heightStatus = NativeMethods.GdipGetImageHeight(bitmap, out var imageHeight);
            if (widthStatus != 0 || heightStatus != 0)
                throw new InvalidOperationException(
                    $"Failed to read image size: {filePath} (status {(widthStatus != 0 ? widthStatus : heightStatus)})"
                );

            var width = (int)imageWidth;
            var height = (int)imageHeight;
            var rect = new GdiRect
            {
                X = 0,
                Y = 0,
                Width = width,
                Height = height,
            };
            var bitmapData = new GdiBitmapData();
            // PixelFormat32bppARGB = 0x26200A
            status = NativeMethods.GdipBitmapLockBits(bitmap, ref rect, 1, 0x26200A, ref bitmapData);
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
                _ = NativeMethods.GdipBitmapUnlockBits(bitmap, ref bitmapData);
            }
        }
        finally
        {
            _ = NativeMethods.GdipDisposeImage(bitmap);
        }
    }

    #region GDI+ P/Invoke

    [DllImport("gdiplus.dll", CharSet = CharSet.Unicode)]
    private static extern int GdipCreateBitmapFromFile(string filename, ref nint bitmap);

    #endregion
}
