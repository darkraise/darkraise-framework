using Darkraise.Win32UI.Automation;
using Darkraise.Win32UI.Automation.Input;
using Darkraise.Win32UI.Automation.Triggers;
using static Darkraise.Win32UI.Tests.Automation.Triggers.TriggerTesting;

namespace Darkraise.Win32UI.Tests.Automation.Triggers;

[Collection("TriggerManagerThread")]
public class TriggerManagerChangeTests
{
    readonly FakeHooks _hooks = new();

    TriggerManager NewManager(bool useThreadPool = true) =>
        new(new TriggerOptions { UseThreadPool = useThreadPool }, _hooks.ToEnvironment());

    static void Nothing() { }

    [Fact]
    public void ATriggerAddedBeforeTheLoop_IsHookedWhenRunAsyncReturns()
    {
        using var manager = NewManager();
        manager.AddHotkey(KeyCode.F13, ModifierKeys.None, Nothing);
        Assert.Equal(0, _hooks.LiveTotal);

        manager.RunAsync();

        Assert.Equal(1, _hooks.Live("keyboard"));
        Assert.Equal(1, _hooks.Live("winEvent"));
        Assert.Equal(0, _hooks.Live("mouse"));
    }

    [Fact]
    public void ATriggerAddedWhileRunning_IsHookedOnTheLoopThread_WhenAddReturns()
    {
        using var manager = NewManager();
        manager.RunAsync();
        Assert.Equal(0, _hooks.LiveTotal);

        manager.AddMouse(MouseTrigger.OnEdge(ScreenEdge.Top, Nothing));

        Assert.Equal(1, _hooks.Live("mouse"));
        Assert.True(manager.MouseHookInstalled);
        Assert.DoesNotContain(Environment.CurrentManagedThreadId, _hooks.InstallThreads);
    }

    [Fact]
    public void RemovingTheLastTriggerOfAKind_RemovesItsHook_WhenRemoveReturns()
    {
        using var manager = NewManager();
        manager.RunAsync();
        var first = manager.AddHotkey(KeyCode.F13, ModifierKeys.None, Nothing);
        var second = manager.AddHotkey(KeyCode.F14, ModifierKeys.None, Nothing);

        Assert.True(manager.RemoveHotkey(first));
        Assert.Equal(1, _hooks.Live("keyboard"));

        Assert.True(manager.RemoveHotkey(second));
        Assert.Equal(0, _hooks.LiveTotal);
        Assert.False(manager.KeyboardHookInstalled);
        Assert.False(manager.WinEventHookInstalled);
        Assert.False(manager.RemoveHotkey(second));
    }

    [Fact]
    public void AWindowTrigger_InstallsOnlyTheWinEventHook()
    {
        using var manager = NewManager();
        manager.RunAsync();

        var trigger = manager.AddWindow(WindowTriggerEvent.Active, _ => { }, className: "Notepad");

        Assert.Equal(1, _hooks.Live("winEvent"));
        Assert.Equal(1, _hooks.LiveTotal);
        Assert.True(manager.RemoveWindow(trigger));
        Assert.Equal(0, _hooks.LiveTotal);
    }

    [Fact]
    public void AHookThatFailsToInstall_MakesAddThrow_AndLeavesTheTriggerOut()
    {
        using var manager = NewManager();
        manager.RunAsync();
        _hooks.FailKind = "mouse";
        var trigger = MouseTrigger.OnEdge(ScreenEdge.Top, Nothing);

        Assert.Throws<AutomationException>(() => manager.AddMouse(trigger));

        Assert.False(manager.RemoveMouse(trigger));
        Assert.Equal(0, _hooks.LiveTotal);

        _hooks.FailKind = null;
        manager.AddMouse(trigger);
        Assert.Equal(1, _hooks.Live("mouse"));
    }

    [Fact]
    public void AHookThatFailsToInstallAtStart_MakesRunAsyncThrow_AndTheManagerCanStartAgain()
    {
        using var manager = NewManager();
        manager.AddHotkey(KeyCode.F13, ModifierKeys.None, Nothing);
        _hooks.FailKind = "keyboard";

        Assert.Throws<AutomationException>(manager.RunAsync);
        Assert.Equal(0, _hooks.LiveTotal);

        _hooks.FailKind = null;
        manager.RunAsync();
        Assert.Equal(1, _hooks.Live("keyboard"));
    }

    [Fact]
    public void AddFromAnActionOnTheLoopThread_DoesNotWaitForItself()
    {
        using var manager = NewManager(useThreadPool: false);
        using var done = new ManualResetEventSlim();
        manager.RunAsync();

        manager.EnqueueForTest(() =>
        {
            manager.AddHotkey(KeyCode.F13, ModifierKeys.None, Nothing);
            done.Set();
        });

        Assert.True(done.Wait(TimeSpan.FromSeconds(5)), "the add never returned");
        Assert.Equal(1, _hooks.Live("keyboard"));
    }

    [Fact]
    public void AChangeTheLoopDoesNotTake_TimesOut()
    {
        // Declared first so they are disposed last, after the manager has stopped its loop and the action.
        using var busy = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        using var manager = NewManager(useThreadPool: false);
        manager.ChangeTimeout = TimeSpan.FromMilliseconds(200);
        manager.RunAsync();
        manager.EnqueueForTest(() =>
        {
            busy.Set();
            release.Wait(TimeSpan.FromSeconds(10));
        });
        Assert.True(busy.Wait(TimeSpan.FromSeconds(5)), "the blocking action never ran");

        try
        {
            Assert.Throws<TimeoutException>(() => manager.AddHotkey(KeyCode.F13, ModifierKeys.None, Nothing));
        }
        finally
        {
            release.Set();
        }

        // Changes apply first in, first out, so once this returns the loop has dealt with the timed-out add.
        manager.RemoveHotkey(manager.AddHotkey(KeyCode.F14, ModifierKeys.None, Nothing));
        Assert.False(manager.KeyboardHookInstalled);
    }

    [Fact]
    public void ATriggerAddedAfterStop_OnlyJoinsTheList()
    {
        using var manager = NewManager();
        manager.RunAsync();
        manager.Stop();

        var trigger = manager.AddHotkey(KeyCode.F13, ModifierKeys.None, Nothing);

        Assert.Equal(0, _hooks.LiveTotal);
        Assert.True(manager.RemoveHotkey(trigger));
    }

    [Fact]
    public void TheRealKeyboardHook_IsInstalledAndRemovedAtRuntime()
    {
        using var manager = new TriggerManager();
        manager.RunAsync();
        Assert.False(manager.KeyboardHookInstalled);

        var trigger = manager.AddHotkey(KeyCode.F24, ModifierKeys.Ctrl | ModifierKeys.Shift | ModifierKeys.Alt, Nothing);
        Assert.True(manager.KeyboardHookInstalled);

        Assert.True(manager.RemoveHotkey(trigger));
        Assert.False(manager.KeyboardHookInstalled);
    }
}
