using Darkraise.Win32UI.Automation.Screen;

namespace Darkraise.Win32UI.Tests.Automation;

[Collection("RealMouse")]
public sealed class ScreenCaptureDesktopTests
{
    // BitBlt from the screen fails while the session is locked or on the secure desktop, so this needs an unlocked,
    // attended session, as every RealMouse run has.
    [Fact]
    public void CaptureVirtualScreen_IsTheSizeOfTheVirtualScreen()
    {
        var rect = ScreenCapture.VirtualScreenRect;
        var image = ScreenCapture.CaptureVirtualScreen();
        Assert.Equal(rect.Width, image.Width);
        Assert.Equal(rect.Height, image.Height);
    }
}
