using System.Runtime.Versioning;
using Darkraise.Automation.Triggers;

namespace Darkraise.Tests.Automation;

[SupportedOSPlatform("windows")]
public class WinEventHookTests
{
    [Fact]
    public void WinEvents_ForegroundConstant()
    {
        Assert.Equal(3u, WinEvents.Foreground); // EVENT_SYSTEM_FOREGROUND = 3
    }

    [Fact]
    public void WinEvents_ObjectCreate()
    {
        Assert.Equal(0x8000u, WinEvents.ObjectCreate);
    }

    [Fact]
    public void WinEvents_ObjectDestroy()
    {
        Assert.Equal(0x8001u, WinEvents.ObjectDestroy);
    }

    [Fact]
    public void WinEvents_ObjectShow()
    {
        Assert.Equal(0x8002u, WinEvents.ObjectShow);
    }

    [Fact]
    public void WinEvents_ObjectHide()
    {
        Assert.Equal(0x8003u, WinEvents.ObjectHide);
    }

    [Fact]
    public void WinEvents_NameChange()
    {
        Assert.Equal(0x800Cu, WinEvents.NameChange);
    }

    [Fact]
    public void WinEvents_MinimizeStart()
    {
        Assert.Equal(0x0016u, WinEvents.MinimizeStart);
    }

    [Fact]
    public void WinEvents_MinimizeEnd()
    {
        Assert.Equal(0x0017u, WinEvents.MinimizeEnd);
    }

    [Fact]
    public void WinEventArgs_RecordProperties()
    {
        var args = new WinEventArgs(3, (nint)0x12345, 0, 0, 100, 5000);
        Assert.Equal(3u, args.EventType);
        Assert.Equal((nint)0x12345, args.Hwnd);
        Assert.Equal(0, args.ObjectId);
        Assert.Equal(0, args.ChildId);
        Assert.Equal(100u, args.ThreadId);
        Assert.Equal(5000u, args.Time);
    }

    [Fact]
    public void WinEventArgs_Equality()
    {
        var a = new WinEventArgs(3, (nint)100, 0, 0, 1, 2);
        var b = new WinEventArgs(3, (nint)100, 0, 0, 1, 2);
        Assert.Equal(a, b);
    }

    [Fact]
    public void WinEventArgs_Inequality()
    {
        var a = new WinEventArgs(3, (nint)100, 0, 0, 1, 2);
        var b = new WinEventArgs(4, (nint)100, 0, 0, 1, 2);
        Assert.NotEqual(a, b);
    }

    [Fact]
    public void Hook_ThrowsOnNullCallback()
    {
        Assert.Throws<ArgumentNullException>(
            () => WinEventHook.Hook(0, 0, null!));
    }

    [Fact]
    public void Hook_Dispose_DoesNotThrow()
    {
        using var hook = WinEventHook.Hook(
            WinEvents.Foreground, WinEvents.Foreground, _ => { });
        hook.Dispose();
    }

    [Fact]
    public void Hook_DisposeMultiple_DoesNotThrow()
    {
        var hook = WinEventHook.Hook(
            WinEvents.Foreground, WinEvents.Foreground, _ => { });
        hook.Dispose();
        hook.Dispose(); // should not throw
    }

    [Fact]
    public void HookForeground_CreatesHook()
    {
        using var hook = WinEventHook.HookForeground(_ => { });
        // If we get here without exception, the hook was created successfully
    }

    [Fact]
    public void HookNameChange_CreatesHook()
    {
        using var hook = WinEventHook.HookNameChange(_ => { });
    }
}
