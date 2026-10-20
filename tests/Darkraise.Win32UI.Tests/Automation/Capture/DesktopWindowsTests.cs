using Darkraise.Win32UI.Automation.Capture;
using Darkraise.Win32UI.Automation.Interop;
using Darkraise.Win32UI.Automation.Windows;
using Darkraise.Win32UI.Tests.Automation.Windows;

namespace Darkraise.Win32UI.Tests.Automation.Capture;

[Collection(AutomationWindowsCollectionDefinition.Name)]
public sealed class DesktopWindowsTests
{
    [Fact]
    public void ALayeredWindow_IsClickThroughWhenTransparentToTheMouseOrAtZeroAlpha()
    {
        using var window = new PumpedTestWindow("DrDesktopWindowsTest-" + Guid.NewGuid().ToString("N"));
        var handle = new WindowHandle(window.Handle);
        var windows = DesktopWindows.Instance;
        Assert.False(windows.IsClickThrough(window.Handle));

        handle.SetTransparency(128);
        Assert.False(windows.IsClickThrough(window.Handle));
        handle.SetTransparency(0);
        Assert.True(windows.IsClickThrough(window.Handle));

        handle.SetTransparency(255);
        handle.SetExStyle(NativeConstants.WS_EX_TRANSPARENT);
        Assert.True(windows.IsClickThrough(window.Handle));
    }

    [Fact]
    public void ATransparentWindowThatIsNotLayered_IsNotClickThrough()
    {
        using var window = new PumpedTestWindow("DrDesktopWindowsTest-" + Guid.NewGuid().ToString("N"));
        new WindowHandle(window.Handle).SetExStyle(NativeConstants.WS_EX_TRANSPARENT);
        Assert.False(DesktopWindows.Instance.IsClickThrough(window.Handle));
    }
}
