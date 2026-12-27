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
                TypedChar = TypedLetter,
                Erase = _ => { },
                Replay = _ => { },
            }
        );

    static char? TypedLetter(KeyboardHookData data) =>
        data.Key is >= KeyCode.A and <= KeyCode.Z ? char.ToLowerInvariant((char)data.Key) : null;

    static void Type(TriggerManager manager, params KeyCode[] keys)
    {
        foreach (var key in keys)
            Assert.False(manager.OnKeyboardEvent(KeyDown(key)));
    }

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
    public void AScopedAutotext_ExpandsOnlyWhileItsWindowIsForeground()
    {
        using var manager = NewManager();
        manager.AddAutotext(new AutotextTrigger("btw", () => { }) { Scope = DesktopScope() });

        Type(manager, KeyCode.B, KeyCode.T, KeyCode.W, KeyCode.Space);
        Assert.Equal(0, manager.DrainActionsForTest());

        manager.OnForegroundChanged(Desktop);
        Type(manager, KeyCode.B, KeyCode.T, KeyCode.W);
        Assert.True(manager.OnKeyboardEvent(KeyDown(KeyCode.Space)));
        Assert.Equal(1, manager.DrainActionsForTest());
        Assert.Equal(0, _foregroundReads);
    }

    [Fact]
    public void AnAutotextOutOfItsScope_LeavesTheTextToAnother()
    {
        using var manager = NewManager();
        var expanded = "";
        manager.AddAutotext(new AutotextTrigger("btw", () => expanded += "scoped") { Scope = DesktopScope() });
        manager.AddAutotext("btw", () => expanded += "everywhere");

        Type(manager, KeyCode.B, KeyCode.T, KeyCode.W);
        Assert.True(manager.OnKeyboardEvent(KeyDown(KeyCode.Space)));
        manager.DrainActionsForTest();

        Assert.Equal("everywhere", expanded);
    }

    // Expanding it there would erase as many characters of the second window as the text has.
    [Fact]
    public void TextTypedInOneWindow_IsNoAutotextInTheNext()
    {
        using var manager = NewManager();
        manager.AddAutotext("btw", () => { });
        Type(manager, KeyCode.B, KeyCode.T, KeyCode.W);

        manager.OnForegroundChanged(Desktop);

        Assert.False(manager.OnKeyboardEvent(KeyDown(KeyCode.Space)));
        Assert.Equal(0, manager.DrainActionsForTest());
    }

    // The keys pressed meanwhile, and another window's text, are unknown, so the expansion could erase something else.
    [Theory]
    [InlineData("stopped")]
    [InlineData("paused")]
    [InlineData("without an autotext")]
    [InlineData("without a hook")]
    public void TextTypedBeforeTheManagerSawNoKeys_IsNoAutotextAfterwards(string gap)
    {
        var hooks = new FakeHooks();
        using var manager = new TriggerManager(
            new TriggerOptions(),
            new TriggerEnvironment
            {
                KeyboardHook = hooks.Keyboard,
                MouseHook = hooks.Mouse,
                WinEventHook = hooks.WinEvent,
                Modifiers = () => ModifierKeys.None,
                Foreground = () => 0,
                TypedChar = TypedLetter,
                Erase = _ => { },
                Replay = _ => { },
            }
        );
        var trigger = manager.AddAutotext("btw", () => { });
        if (gap == "without an autotext")
            manager.AddHotkey(KeyCode.F13, ModifierKeys.None, () => { });
        manager.RunAsync();
        Type(manager, KeyCode.B, KeyCode.T, KeyCode.W);

        switch (gap)
        {
            case "stopped":
                manager.Stop();
                manager.RunAsync();
                break;
            case "paused":
                manager.Disabled = true;
                Type(manager, KeyCode.Back);
                manager.Disabled = false;
                break;
            default:
                manager.RemoveAutotext(trigger);
                Assert.Equal(gap == "without a hook" ? 0 : 1, hooks.Live("keyboard"));
                if (gap == "without an autotext")
                    Type(manager, KeyCode.Back);
                manager.AddAutotext(trigger);
                break;
        }

        Assert.False(manager.OnKeyboardEvent(KeyDown(KeyCode.Space)));
    }

    [Fact]
    public void AForegroundEventForTheSameWindow_KeepsTheTextTypedInIt()
    {
        using var manager = NewManager();
        manager.AddAutotext("btw", () => { });
        manager.OnForegroundChanged(Desktop);
        Type(manager, KeyCode.B, KeyCode.T, KeyCode.W);

        manager.OnForegroundChanged(Desktop);

        Assert.True(manager.OnKeyboardEvent(KeyDown(KeyCode.Space)));
    }

    [Fact]
    public void AScopedAutotextAddedWhileRunning_KnowsItsWindow_AndFollowsTheForeground()
    {
        var hooks = new FakeHooks();
        var foreground = Desktop;
        using var manager = new TriggerManager(
            new TriggerOptions(),
            new TriggerEnvironment
            {
                KeyboardHook = hooks.Keyboard,
                MouseHook = hooks.Mouse,
                WinEventHook = hooks.WinEvent,
                Modifiers = () => ModifierKeys.None,
                Foreground = () => Volatile.Read(ref foreground),
                TypedChar = TypedLetter,
                Erase = _ => { },
                Replay = _ => { },
            }
        );
        using var expanded = new ManualResetEventSlim();
        manager.RunAsync();
        manager.AddAutotext(new AutotextTrigger("btw", expanded.Set) { Scope = DesktopScope() });
        Assert.Equal(1, hooks.Live("winEvent"));

        Type(manager, KeyCode.B, KeyCode.T, KeyCode.W);
        Assert.True(manager.OnKeyboardEvent(KeyDown(KeyCode.Space)));

        Volatile.Write(ref foreground, 0);
        using var woke = new ManualResetEventSlim();
        manager.EnqueueForTest(woke.Set);
        Assert.True(woke.Wait(TimeSpan.FromSeconds(10)));
        Assert.True(expanded.Wait(TimeSpan.FromSeconds(10)), "the autotext never expanded");
        TriggerTesting.Until(() => !manager.OnKeyboardEvent(KeyDown(KeyCode.F13)), "the end of the hold");
        Type(manager, KeyCode.B, KeyCode.T, KeyCode.W, KeyCode.Space);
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
