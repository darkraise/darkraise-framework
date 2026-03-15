using System.Windows.Media.Imaging;
using Darkraise.Automation.Screen;
using Darkraise.Automation.Types;
using Darkraise.Automation.Windows;

namespace Darkraise.AutomationHelper.Services;

public interface ICaptureService
{
    ImageData CaptureScreen(AutoRect rect);
    ImageData CaptureFullScreen();
    ImageData CaptureWindow(WindowHandle window);
    uint GetPixel(int x, int y);
    BitmapSource ImageDataToBitmapSource(ImageData imageData);
}
