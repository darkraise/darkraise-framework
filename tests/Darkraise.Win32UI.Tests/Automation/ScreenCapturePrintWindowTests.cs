using Darkraise.Win32UI.Automation.Screen;
using Darkraise.Win32UI.Automation.Windows;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Tests.Automation.Windows;

namespace Darkraise.Win32UI.Tests.Automation;

[Collection(AutomationWindowsCollectionDefinition.Name)]
public sealed class ScreenCapturePrintWindowTests : IDisposable
{
    readonly PumpedTestWindow _window = new("ScreenCapturePrintWindowTests");

    public void Dispose() => _window.Dispose();

    WindowHandle Handle => new(_window.Handle);

    [Fact]
    public void PrintWindowFailure_ReturnsAnEmptyImage()
    {
        var gdi = new ScreenCapture.GdiCalls { PrintWindow = (_, _, _) => false, IsScaled = _ => false };

        var image = ScreenCapture.CaptureViaPrintWindow(Handle, Handle.ClientRect, gdi);

        Assert.Equal(0, image.Width);
        Assert.Equal(0, image.Height);
    }

    [Fact]
    public void PrintWindowSuccess_ReturnsTheClientSize()
    {
        // Only the scaled check is pinned, so the test does not depend on this machine's display scale.
        var gdi = new ScreenCapture.GdiCalls { IsScaled = _ => false };
        // PrintWindow refuses a hidden window. The test window is a no-activate tool window, so showing it without
        // activation leaves the foreground and the keyboard focus alone.
        NativeMethods.ShowWindow(_window.Handle, NativeConstants.SW_SHOWNOACTIVATE);
        var client = Handle.ClientRect;

        var image = ScreenCapture.CaptureViaPrintWindow(Handle, client, gdi);

        Assert.True(client.Width > 0 && client.Height > 0, $"client {client}");
        Assert.Equal(client.Width, image.Width);
        Assert.Equal(client.Height, image.Height);
    }

    [Fact]
    public void ScaledWindow_Throws()
    {
        var printed = false;
        var gdi = new ScreenCapture.GdiCalls { IsScaled = _ => true, PrintWindow = (_, _, _) => printed = true };

        var refused = Assert.Throws<InvalidOperationException>(() =>
            ScreenCapture.CaptureViaPrintWindow(Handle, Handle.ClientRect, gdi)
        );

        Assert.Equal("The window is scaled by Windows; its own picture cannot be taken.", refused.Message);
        Assert.False(printed);
    }
}
