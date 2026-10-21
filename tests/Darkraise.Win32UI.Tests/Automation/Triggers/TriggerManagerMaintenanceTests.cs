using Darkraise.Win32UI.Automation.Input;
using Darkraise.Win32UI.Automation.Interop;
using Darkraise.Win32UI.Automation.Triggers;
using Darkraise.Win32UI.Automation.Types;
using static Darkraise.Win32UI.Tests.Automation.Triggers.TriggerTesting;

namespace Darkraise.Win32UI.Tests.Automation.Triggers;

[Collection("TriggerManagerThread")]
public class TriggerManagerMaintenanceTests
{
    static readonly AutoRect Screen = new(0, 0, 1920, 1080);

    readonly FakeHooks _hooks = new();
    readonly FakeClock _clock = new();
    int _monitorReads;

    TriggerManager NewManager() =>
        new(
            new TriggerOptions(),
            new TriggerEnvironment
            {
                KeyboardHook = _hooks.Keyboard,
                MouseHook = _hooks.Mouse,
                WinEventHook = _hooks.WinEvent,
                Milliseconds = () => _clock.Now,
                Monitors = () =>
                {
                    Interlocked.Increment(ref _monitorReads);
                    return [Screen];
                },
            }
        );

    static void Nothing() { }

    [Fact]
    public void ADisplayChange_RefreshesTheMonitorList()
    {
        using var manager = NewManager();
        manager.RunAsync();
        Assert.NotEqual(0, manager.DisplayWindow);
        Assert.Equal(1, Volatile.Read(ref _monitorReads));

        NativeMethods.SendMessageW(manager.DisplayWindow, (uint)NativeConstants.WM_DISPLAYCHANGE, 0, 0);

        Assert.Equal(2, Volatile.Read(ref _monitorReads));
    }

    [Fact]
    public void TheDisplayWindow_IsDestroyedWhenTheLoopEnds()
    {
        var manager = NewManager();
        manager.RunAsync();
        var window = manager.DisplayWindow;
        Assert.True(NativeMethods.IsWindow(window));

        manager.Dispose();

        Assert.False(NativeMethods.IsWindow(window));
    }

    [Fact]
    public void TheLowLevelHooks_AreInstalledAfreshEachInterval()
    {
        using var manager = NewManager();
        manager.HookReinstallInterval = TimeSpan.FromSeconds(1);
        manager.RunAsync();
        manager.AddHotkey(KeyCode.F13, ModifierKeys.None, Nothing);
        Assert.Equal(1, manager.HookInstallCount);

        _clock.Now = 1000;
        manager.EnqueueForTest(Nothing);

        Until(() => manager.HookInstallCount == 2, "the renewed hook");
        Assert.Equal(2, _hooks.Attempts("keyboard"));
        Assert.Equal(1, _hooks.Live("keyboard"));
    }

    [Fact]
    public void ARenewalThatFails_KeepsTheHookItHad()
    {
        using var manager = NewManager();
        manager.HookReinstallInterval = TimeSpan.FromSeconds(1);
        manager.RunAsync();
        manager.AddHotkey(KeyCode.F13, ModifierKeys.None, Nothing);
        _hooks.FailKind = "keyboard";

        _clock.Now = 1000;
        manager.EnqueueForTest(Nothing);

        Until(() => _hooks.Attempts("keyboard") == 2, "the failed renewal");
        Assert.Equal(1, manager.HookInstallCount);
        Assert.Equal(1, _hooks.Live("keyboard"));
        Assert.True(manager.KeyboardHookInstalled);
    }
}
