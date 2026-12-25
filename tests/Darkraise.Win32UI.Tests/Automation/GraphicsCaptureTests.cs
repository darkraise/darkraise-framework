using Darkraise.Win32UI.Automation.Screen;
using Darkraise.Win32UI.Automation.Types;
using Darkraise.Win32UI.Automation.Windows;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Tests.Automation.Support;
using Darkraise.Win32UI.Tests.Automation.Windows;

namespace Darkraise.Win32UI.Tests.Automation;

/// <summary>
/// What Windows Graphics Capture answers for windows that do not show. A test may not show a window, so pictures of one are
/// checked where the framework is used.
/// </summary>
[Collection(AutomationWindowsCollectionDefinition.Name)]
public sealed class GraphicsCaptureTests : IDisposable
{
    const int InvalidArgument = unchecked((int)0x8007_0057);

    readonly PumpedTestWindow _window = new("GraphicsCaptureTests", childExStyle: 0, dpiAware: true);
    readonly GraphicsCaptureSystem _system = new();

    public void Dispose() => _window.Dispose();

    [Fact]
    public void AHiddenWindow_GivesNoPicture() =>
        Assert.Same(
            ImageData.Empty,
            ScreenCapture.CaptureWindow(new WindowHandle(_window.Handle), null, CaptureOptions.GraphicsCapture)
        );

    [Fact]
    public void AClosedWindow_GivesNoPicture()
    {
        var window = new WindowHandle(_window.Handle);
        _window.Dispose();

        Assert.Same(ImageData.Empty, ScreenCapture.CaptureWindow(window, null, CaptureOptions.GraphicsCapture));
    }

    [Fact]
    public void Windows_RefusesToCaptureAHiddenWindow()
    {
        // Any other code would mean that the call never reached Windows Graphics Capture.
        var refused = Assert.Throws<CaptureFailedException>(() => _system.CreateItem(_window.Handle));

        Assert.Equal(InvalidArgument, refused.ErrorCode);
    }

    [Fact]
    public void TopLevel_TellsAWindowByItsOwner_AndAChildByItsTopLevelWindow()
    {
        var thread = NativeMethods.GetWindowThreadProcessId(_window.Handle, out var process);

        var window = _system.TopLevel(_window.Handle);

        Assert.Equal(new CaptureKey(_window.Handle, process, thread), window);
        Assert.Equal((uint)Environment.ProcessId, window.ProcessId);
        Assert.Equal(window, _system.TopLevel(_window.ChildHandle));
    }

    [Fact]
    public void TopLevel_OfAClosedWindow_IsNone()
    {
        _window.Dispose();

        Assert.Equal(default, _system.TopLevel(_window.Handle));
        Assert.Equal(default, _system.TopLevel(0));
    }

    [Fact]
    public void IsShown_IsFalseForAHiddenWindow() => Assert.False(_system.IsShown(_window.Handle));

    [Fact]
    public void BoundsOf_GivesTheWindowsRectangles_AndTheClientAreaOfTheChild()
    {
        var (window, child) = PerMonitorV2.Run(() =>
        {
            Assert.True(new WindowHandle(_window.ChildHandle).MoveResize(20, 40, 60, 20));
            return (_system.BoundsOf(_window.Handle, _window.Handle), _system.BoundsOf(_window.Handle, _window.ChildHandle));
        });

        // A borderless window shows whole, and all of it is client area.
        var whole = AutoRect.FromXYWH(0, 0, 100, 100);
        Assert.Equal(new WindowBounds(whole, whole, Border: (0, 0, new WindowHandle(_window.Handle).Style)), window);
        Assert.Equal(window with { Client = AutoRect.FromXYWH(20, 40, 60, 20) }, child);
    }

    [Fact]
    public void BoundsOf_AFramedWindow_TellsItsStyleAndInvisibleBorders()
    {
        const uint WS_OVERLAPPEDWINDOW = 0x00CF0000;
        var framed = new WindowHandle(_window.Handle);
        framed.SetStyle(WS_OVERLAPPEDWINDOW);

        var (bounds, outer) = PerMonitorV2.Run(() => (_system.BoundsOf(_window.Handle, _window.Handle), framed.Rect));

        Assert.Equal(framed.Style, bounds.Border.Style);
        // Windows has the borders on both sides and below, but not above the title bar.
        Assert.InRange(bounds.Border.Left, 1, 50);
        Assert.Equal(0, bounds.Border.Top);
        Assert.Equal((outer.Left + bounds.Border.Left, outer.Top), (bounds.Frame.Left, bounds.Frame.Top));
    }

    [Fact]
    public void BoundsOf_AWindowLaidOutRightToLeft_HasItsClientAreaInsideIt()
    {
        const uint WS_EX_LAYOUTRTL = 0x00400000;
        using var mirrored = new PumpedTestWindow(
            "GraphicsCaptureTests mirrored",
            WS_EX_LAYOUTRTL,
            childExStyle: 0,
            dpiAware: true
        );
        Assert.True(new WindowHandle(mirrored.Handle).IsLaidOutRightToLeft);

        var (window, child) = PerMonitorV2.Run(() =>
        {
            // Measured from the right edge of its parent, so 30 pixels are left of the child.
            Assert.True(new WindowHandle(mirrored.ChildHandle).MoveResize(10, 40, 60, 20));
            return (_system.BoundsOf(mirrored.Handle, mirrored.Handle), _system.BoundsOf(mirrored.Handle, mirrored.ChildHandle));
        });

        Assert.Equal(window.Frame, window.Client);
        Assert.Equal(AutoRect.FromXYWH(30, 40, 60, 20), child.Client);
    }
}
