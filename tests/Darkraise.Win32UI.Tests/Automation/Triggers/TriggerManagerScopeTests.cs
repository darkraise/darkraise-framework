using Darkraise.Win32UI.Automation.Input;
using Darkraise.Win32UI.Automation.Triggers;
using Darkraise.Win32UI.Automation.Types;
using Darkraise.Win32UI.Core;

namespace Darkraise.Win32UI.Tests.Automation.Triggers;

// Drives the callbacks directly on the test thread, with no loop running.
[Collection("TriggerManagerThread")]
public class TriggerManagerScopeTests
{
    // The desktop window always exists, and its class is #32769.
    static readonly nint Desktop = NativeMethods.GetDesktopWindow();

    ModifierKeys _modifiers;
    int _foregroundReads;

    TriggerManager NewManager() =>
        new(
            new TriggerOptions(),
            new TriggerEnvironment
            {
                Modifiers = () => _modifiers,
                Foreground = () =>
                {
                    _foregroundReads++;
                    return 0;
                },
            }
        );

    static TriggerScope DesktopScope() => TriggerScope.Window(className: "#32769");

    static KeyboardHookData KeyDown(KeyCode key) => new(key, 0, false, false);

    static MouseHookData LeftDown() => new(new AutoPoint(5, 5), (uint)NativeConstants.WM_LBUTTONDOWN, 0, 0);

    [Fact]
    public void AScopedHotkey_FiresOnlyWhileItsWindowIsForeground_WithoutReadingTheForegroundInTheHook()
    {
        using var manager = NewManager();
        _modifiers = ModifierKeys.Ctrl;
        manager.AddHotkey(KeyCode.S, ModifierKeys.Ctrl, () => { }, DesktopScope());

        manager.OnForegroundChanged(Desktop);
        Assert.True(manager.OnKeyboardEvent(KeyDown(KeyCode.S)));
        Assert.Equal(1, manager.DrainActionsForTest());

        manager.OnForegroundChanged(0);
        Assert.False(manager.OnKeyboardEvent(KeyDown(KeyCode.S)));
        Assert.Equal(0, manager.DrainActionsForTest());

        Assert.Equal(0, _foregroundReads);
    }

    [Fact]
    public void AForegroundChangeWithNoWinEvent_IsSeenByTheNextWakeOfTheLoop()
    {
        var hooks = new FakeHooks();
        nint foreground = 0;
        using var manager = new TriggerManager(
            new TriggerOptions(),
            new TriggerEnvironment
            {
                KeyboardHook = hooks.Keyboard,
                MouseHook = hooks.Mouse,
                WinEventHook = hooks.WinEvent,
                Modifiers = () => ModifierKeys.Ctrl,
                Foreground = () => Volatile.Read(ref foreground),
            }
        );
        manager.RunAsync();
        manager.AddHotkey(KeyCode.S, ModifierKeys.Ctrl, () => { }, DesktopScope());
        Assert.False(manager.OnKeyboardEvent(KeyDown(KeyCode.S)));

        // Windows does not always raise EVENT_SYSTEM_FOREGROUND; the wake a key's own hook message causes stands in here.
        Volatile.Write(ref foreground, Desktop);
        var woke = new ManualResetEventSlim();
        manager.EnqueueForTest(woke.Set);
        Assert.True(woke.Wait(TimeSpan.FromSeconds(10)));

        Assert.True(manager.OnKeyboardEvent(KeyDown(KeyCode.S)));
    }

    [Fact]
    public void AHotkey_NeedsExactlyItsModifiers()
    {
        using var manager = NewManager();
        manager.AddHotkey(KeyCode.S, ModifierKeys.Ctrl, () => { });

        _modifiers = ModifierKeys.Ctrl | ModifierKeys.Shift;
        Assert.False(manager.OnKeyboardEvent(KeyDown(KeyCode.S)));

        _modifiers = ModifierKeys.Ctrl;
        Assert.True(manager.OnKeyboardEvent(KeyDown(KeyCode.S)));
        Assert.Equal(1, manager.DrainActionsForTest());
    }

    [Fact]
    public void AForegroundWinEvent_UpdatesTheScopeOfAClickTrigger()
    {
        using var manager = NewManager();
        var trigger = MouseTrigger.OnClick(MouseButton.Left, ModifierKeys.None, () => { });
        trigger.Scope = DesktopScope();
        manager.AddMouse(trigger);

        Assert.False(manager.OnMouseEvent(LeftDown()));

        manager.OnWinEvent(NativeConstants.EVENT_SYSTEM_FOREGROUND, Desktop, NativeConstants.OBJID_WINDOW, 0);
        Assert.True(manager.OnMouseEvent(LeftDown()));
        Assert.Equal(1, manager.DrainActionsForTest());
    }

    [Fact]
    public void AWinEventForAPartOfTheWindow_IsIgnored()
    {
        using var manager = NewManager();
        manager.AddWindow(WindowTriggerEvent.Active, _ => { }, className: "#32769");

        manager.OnWinEvent(NativeConstants.EVENT_SYSTEM_FOREGROUND, Desktop, NativeConstants.OBJID_CLIENT, 0);
        manager.OnWinEvent(NativeConstants.EVENT_SYSTEM_FOREGROUND, Desktop, NativeConstants.OBJID_WINDOW, 3);
        Assert.Equal(0, manager.DrainActionsForTest());

        manager.OnWinEvent(NativeConstants.EVENT_SYSTEM_FOREGROUND, Desktop, NativeConstants.OBJID_WINDOW, 0);
        Assert.Equal(1, manager.DrainActionsForTest());
    }
}
