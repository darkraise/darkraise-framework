using Darkraise.Win32UI.Automation.Screen;

namespace Darkraise.Win32UI.Tests.Automation;

[Collection("RealMouse")]
public sealed class ScreenCaptureDesktopTests
{
    [Fact]
    public void CaptureVirtualScreen_IsTheSizeOfTheVirtualScreen()
    {
        var rect = ScreenCapture.VirtualScreenRect;
        var image = ScreenCapture.CaptureVirtualScreen();
        Assert.Equal(rect.Width, image.Width);
        Assert.Equal(rect.Height, image.Height);
    }
}
