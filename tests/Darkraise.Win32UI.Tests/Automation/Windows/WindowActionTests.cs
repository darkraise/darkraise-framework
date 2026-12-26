using Darkraise.Win32UI.Automation.Os;
using Darkraise.Win32UI.Automation.Types;
using Darkraise.Win32UI.Automation.Windows;
using Darkraise.Win32UI.Core;

namespace Darkraise.Win32UI.Tests.Automation.Windows;

[Collection(AutomationWindowsCollectionDefinition.Name)]
public sealed class WindowActionTests : IDisposable
{
    readonly string _prefix = "DrWindowActionTest-" + Guid.NewGuid().ToString("N");
    readonly PumpedTestWindow _window;

    public WindowActionTests() => _window = new PumpedTestWindow(_prefix + "-live");

    public void Dispose() => _window.Dispose();

    WindowHandle Live => new(_window.Handle);

    [Fact]
    public void Move_LiveWindow_ReturnsTrueAndMoves()
    {
        Assert.True(Live.Move(120, 130));
        var rect = Live.Rect;
        Assert.Equal((120, 130), (rect.Left, rect.Top));
    }

    [Fact]
    public void Resize_LiveWindow_ReturnsTrueAndResizes()
    {
        Assert.True(Live.Resize(240, 160));
        var rect = Live.Rect;
        Assert.Equal((240, 160), (rect.Width, rect.Height));
    }

    [Fact]
    public void MoveResize_LiveWindow_ReturnsTrueAndAppliesBoth()
    {
        Assert.True(Live.MoveResize(150, 160, 260, 170));
        Assert.Equal(new AutoRect(150, 160, 410, 330), Live.Rect);
    }

    [Fact]
    public void MoveResizeRect_LiveWindow_ReturnsTrueAndAppliesIt()
    {
        Assert.True(Live.MoveResize(new AutoRect(10, 20, 250, 200)));
        Assert.Equal(new AutoRect(10, 20, 250, 200), Live.Rect);
    }

    [Fact]
    public void SetAlwaysOnTop_OnAWindowNeverPlacedBefore_TakesEffectAtOnce()
    {
        Live.SetAlwaysOnTop(true);
        Assert.True(Live.IsTopMost);
        Live.SetAlwaysOnTop(false);
        Assert.False(Live.IsTopMost);
        Live.SetAlwaysOnTop(true);
        Assert.True(Live.IsTopMost);
    }

    [Fact]
    public void Close_LiveWindow_ReturnsTrueAndTheWindowCloses()
    {
        Assert.True(Live.Close());
        Assert.True(Live.WaitForClosed(5));
    }

    [Fact]
    public void Actions_DestroyedWindow_ReturnFalse()
    {
        var closed = new PumpedTestWindow(_prefix + "-destroyed");
        var handle = new WindowHandle(closed.Handle);
        closed.Dispose();
        Assert.True(handle.WaitForClosed(5));

        Assert.False(handle.Move(10, 10));
        Assert.False(handle.Resize(200, 200));
        Assert.False(handle.MoveResize(10, 10, 200, 200));
        Assert.False(handle.MoveResize(new AutoRect(10, 10, 210, 210)));
        Assert.False(handle.Close());
        Assert.False(handle.IsElevated);
    }

    [Fact]
    public void Actions_NullWindow_ReturnFalse()
    {
        var handle = WindowHandle.Null;

        Assert.False(handle.Move(10, 10));
        Assert.False(handle.Resize(200, 200));
        Assert.False(handle.MoveResize(10, 10, 200, 200));
        Assert.False(handle.Close());
        Assert.False(handle.IsElevated);
    }

    [Fact]
    public void IsElevated_OwnWindow_MatchesThisProcess()
    {
        Assert.Equal(UacInfo.IsElevated, Live.IsElevated);
    }

    [Fact]
    public void MinimizeAndRestoreNoActivate_LeaveTheForegroundAlone()
    {
        // The test window is a no-activate tool window, so showing it without activation leaves the foreground alone.
        NativeMethods.ShowWindow(_window.Handle, NativeConstants.SW_SHOWNOACTIVATE);
        var before = NativeMethods.GetForegroundWindow();

        Live.MinimizeNoActivate();
        var minimized = Live.IsMinimized;
        var between = NativeMethods.GetForegroundWindow();
        Live.RestoreNoActivate();
        var after = NativeMethods.GetForegroundWindow();

        Assert.True(minimized);
        Assert.False(Live.IsMinimized);
        Assert.Equal(before, between);
        Assert.Equal(before, after);
        Assert.NotEqual(_window.Handle, after);
    }
}
