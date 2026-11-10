using Darkraise.Win32UI.Automation.Input;
using Darkraise.Win32UI.Automation.Triggers;
using Darkraise.Win32UI.Automation.Types;
using Darkraise.Win32UI.Core;
using static Darkraise.Win32UI.Tests.Automation.Triggers.TriggerTesting;

namespace Darkraise.Win32UI.Tests.Automation.Triggers;

[Collection("TriggerManagerThread")]
public class TriggerManagerMaintenanceTests
{
    static readonly AutoRect Screen = new(0, 0, 1920, 1080);

    readonly FakeHooks _hooks = new();
    readonly FakeClock _clock = new();
    int _monitorReads;

    TriggerManager NewManager(Func<Func<KeyboardHookData, bool>, IDisposable>? keyboard = null) =>
        new(
            new TriggerOptions(),
            new TriggerEnvironment
            {
                KeyboardHook = keyboard ?? (callback => _hooks.Keyboard(callback)),
                MouseHook = _hooks.Mouse,
                WinEventHook = _hooks.WinEvent,
                Modifiers = () => ModifierKeys.None,
                Milliseconds = () => _clock.Now,
                Monitors = () =>
                {
                    Interlocked.Increment(ref _monitorReads);
                    return [Screen];
                },
            }
        );

    static void Nothing() { }

    const int WM_POWERBROADCAST = 0x0218;
    const int PBT_APMSUSPEND = 0x0004;
    const int PBT_APMRESUMESUSPEND = 0x0007;
    const int PBT_APMPOWERSTATUSCHANGE = 0x000A;
    const int PBT_APMRESUMEAUTOMATIC = 0x0012;

    static void SendPowerBroadcast(TriggerManager manager, int powerEvent) =>
        NativeMethods.SendMessage(manager.DisplayWindow, WM_POWERBROADCAST, powerEvent, 0);

    [Fact]
    public void ADisplayChange_RefreshesTheMonitorList()
    {
        using var manager = NewManager();
        manager.RunAsync();
        Assert.NotEqual(0, manager.DisplayWindow);
        Assert.Equal(1, Volatile.Read(ref _monitorReads));

        NativeMethods.SendMessage(manager.DisplayWindow, (uint)NativeConstants.WM_DISPLAYCHANGE, 0, 0);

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

    [Theory]
    [InlineData(PBT_APMRESUMEAUTOMATIC)]
    [InlineData(PBT_APMRESUMESUSPEND)]
    public void AfterAResume_TheKeyboardHookFiresAgain(int resumeEvent)
    {
        var keyboard = new SleepingKeyboard();
        var fired = 0;
        using var manager = NewManager(keyboard.Install);
        manager.RunAsync();
        manager.AddHotkey(KeyCode.F13, ModifierKeys.None, () => Interlocked.Increment(ref fired));
        Assert.Equal(1, keyboard.Press(KeyCode.F13));
        manager.DrainActionsForTest();
        Until(() => Volatile.Read(ref fired) == 1, "the hotkey action before the sleep");

        keyboard.Sleep();
        SendPowerBroadcast(manager, PBT_APMSUSPEND);
        SendPowerBroadcast(manager, PBT_APMPOWERSTATUSCHANGE);
        Assert.Equal(0, keyboard.Press(KeyCode.F13));
        Assert.Equal(1, manager.HookInstallCount);

        SendPowerBroadcast(manager, resumeEvent);
        Assert.Equal(1, keyboard.Press(KeyCode.F13));
        manager.DrainActionsForTest();
        Until(() => Volatile.Read(ref fired) == 2, "the hotkey action after the resume");
        Assert.Equal(2, manager.HookInstallCount);
    }
}

internal sealed class SleepingKeyboard
{
    readonly object _lock = new();
    readonly List<Hook> _hooks = [];

    public IDisposable Install(Func<KeyboardHookData, bool> callback)
    {
        var hook = new Hook(callback);
        lock (_lock)
            _hooks.Add(hook);
        return hook;
    }

    public void Sleep()
    {
        lock (_lock)
        {
            foreach (var hook in _hooks)
                hook.Silenced = true;
        }
    }

    public int Press(KeyCode key)
    {
        Hook[] listening;
        lock (_lock)
            listening = [.. _hooks.Where(hook => hook is { Silenced: false, Disposed: false })];
        foreach (var hook in listening)
            hook.Callback(new KeyboardHookData(key, 0, false, false));
        return listening.Length;
    }

    sealed class Hook(Func<KeyboardHookData, bool> callback) : IDisposable
    {
        public Func<KeyboardHookData, bool> Callback { get; } = callback;
        public volatile bool Silenced;
        public volatile bool Disposed;

        public void Dispose() => Disposed = true;
    }
}
