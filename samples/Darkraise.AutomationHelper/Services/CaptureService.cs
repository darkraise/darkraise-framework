using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Darkraise.Win32UI.Automation.Screen;
using Darkraise.Win32UI.Automation.Types;
using Darkraise.Win32UI.Automation.Windows;

namespace Darkraise.AutomationHelper.Services;

public class CaptureService : ICaptureService
{
    public ImageData CaptureScreen(AutoRect rect) => ScreenCapture.CaptureScreen(rect);

    public ImageData CaptureFullScreen() => ScreenCapture.CaptureScreen();

    public ImageData CaptureWindow(WindowHandle window) => ScreenCapture.CaptureWindow(window);

    public uint GetPixel(int x, int y) => ScreenCapture.GetPixel(x, y);

    public BitmapSource ImageDataToBitmapSource(ImageData imageData)
    {
        if (imageData.Width <= 0 || imageData.Height <= 0)
            return BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgra32, null, new byte[4], 4);

        var pixels = imageData.Pixels;
        var byteArray = new byte[pixels.Length * 4];

        for (int i = 0; i < pixels.Length; i++)
        {
            var argb = pixels[i];
            var a = (byte)(argb >> 24);
            var r = (byte)(argb >> 16);
            var g = (byte)(argb >> 8);
            var b = (byte)argb;

            var idx = i * 4;
            byteArray[idx] = b; // B
            byteArray[idx + 1] = g; // G
            byteArray[idx + 2] = r; // R
            byteArray[idx + 3] = a; // A
        }

        var bitmap = BitmapSource.Create(
            imageData.Width,
            imageData.Height,
            96,
            96,
            PixelFormats.Bgra32,
            null,
            byteArray,
            imageData.Width * 4
        );

        bitmap.Freeze();
        return bitmap;
    }
}
