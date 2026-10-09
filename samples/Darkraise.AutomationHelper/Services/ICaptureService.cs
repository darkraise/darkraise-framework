using System.Windows.Media.Imaging;
using Darkraise.Win32UI.Automation.Screen;
using Darkraise.Win32UI.Automation.Types;
using Darkraise.Win32UI.Automation.Windows;

namespace Darkraise.AutomationHelper.Services;

public interface ICaptureService
{
    ImageData CaptureScreen(AutoRect rect);
    ImageData CaptureFullScreen();
    ImageData CaptureWindow(WindowHandle window);
    uint GetPixel(int x, int y);
    BitmapSource ImageDataToBitmapSource(ImageData imageData);
}
