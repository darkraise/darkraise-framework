using System.Collections.Concurrent;
using Darkraise.Win32UI.Automation.Input;
using Darkraise.Win32UI.Automation.Screen;
using Darkraise.Win32UI.Automation.Triggers;
using Darkraise.Win32UI.Automation.Types;
using Darkraise.Win32UI.Core;
using static Darkraise.Win32UI.Tests.Automation.Triggers.TriggerTesting;

namespace Darkraise.Win32UI.Tests.Automation.TriggersDesktop;

// Presses a key and moves the cursor: an owner-gated run.
[Collection("RealMouse")]
public sealed class TriggerManagerDesktopTests
{
    static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void AHotkey_IsHeardWhileTheLoopWaits()
    {
        using var fired = new ManualResetEventSlim();
        using var manager = new TriggerManager();
        manager.RunAsync();
        manager.AddHotkey(KeyCode.F24, ModifierKeys.None, fired.Set);
        Until(() => manager.IsWaiting, "the wait");

        Keyboard.Press(KeyCode.F24, Token);

        Assert.True(fired.Wait(TimeSpan.FromSeconds(5), Token), "the hotkey never fired");
    }

    [Fact]
    public void AnEdgeTrigger_FiresAfterItsDwell_WhileTheLoopWaits()
    {
        var monitors = ScreenInfo.All.Select(screen => screen.Rect).ToList();
        AutoPoint? target = null;
        foreach (var rect in monitors)
        {
            var point = new AutoPoint(rect.Center.X, rect.Top);
            if (TriggerManager.ZoneAt(point, monitors) == ScreenEdge.Top)
            {
                target = point;
                break;
            }
        }
        Assert.SkipWhen(target is null, "No monitor has a top edge of its own.");

        var home = Mouse.Position;
        using var fired = new ManualResetEventSlim();
        using var manager = new TriggerManager();
        manager.RunAsync();
        var trigger = MouseTrigger.OnEdge(ScreenEdge.Top, fired.Set);
        trigger.Dwell = TimeSpan.FromMilliseconds(300);
        manager.AddMouse(trigger);
        try
        {
            Until(() => manager.IsWaiting, "the wait");
            Mouse.Move(target!.Value, Token);
            InjectMove(1, 0);
            Assert.True(fired.Wait(TimeSpan.FromSeconds(5), Token), "the edge trigger never fired");
        }
        finally
        {
            Mouse.Move(home, Token);
        }
    }

    // Hotkeys swallow every key the experiment presses, so nothing reaches the foreground window; the autotext trigger
    // makes the hook resolve each key, as it does in every application while one exists.
    [Fact]
    public void TheTypedCharacter_FollowsShiftAndCapsLock_OnTheHookThread()
    {
        using var typed = new BlockingCollection<(KeyCode Key, char? Char)>();
        var environment = new TriggerEnvironment
        {
            TypedChar = data =>
            {
                var resolved = TriggerEnvironment.Default.TypedChar(data);
                typed.Add((data.Key, resolved));
                return resolved;
            },
        };
        var deadKey = FindDeadKey();
        using var manager = new TriggerManager(new TriggerOptions(), environment);
        manager.RunAsync();
        manager.AddHotkey(KeyCode.A, ModifierKeys.None, () => { });
        manager.AddHotkey(KeyCode.A, ModifierKeys.Shift, () => { });
        if (deadKey is { } dead)
            manager.AddHotkey(dead, ModifierKeys.None, () => { });
        manager.AddAutotext("Zq!", () => { }, AutotextOptions.MatchCase);
        Until(() => manager.IsWaiting, "the wait");

        char? Next(KeyCode key)
        {
            while (typed.TryTake(out var entry, 5000, Token))
            {
                if (entry.Key == key)
                    return entry.Char;
            }
            Assert.Fail($"no {key} key was resolved");
            return null;
        }

        char Letter(KeyCode key) => Next(key) ?? throw new Xunit.Sdk.XunitException($"the {key} key resolved to no character");

        Keyboard.Press(KeyCode.A, Token);
        var plain = Letter(KeyCode.A);
        Keyboard.SendKeyCombo(ModifierKeys.Shift, KeyCode.A, Token);
        var shifted = Letter(KeyCode.A);
        Assert.True(char.IsUpper(plain) != char.IsUpper(shifted), $"Shift was not seen: {plain} then {shifted}");

        if (deadKey is { } accent)
        {
            Keyboard.Press(accent, Token);
            var deadChar = Next(accent);
            Keyboard.Press(KeyCode.A, Token);
            var afterDead = Next(KeyCode.A);
            TestContext.Current.TestOutputHelper?.WriteLine(
                $"typed-char: dead key {accent} resolved to {deadChar?.ToString() ?? "nothing"}, then A to {afterDead?.ToString() ?? "nothing"}"
            );
            Assert.Null(deadChar);
            Assert.Equal(plain, afterDead);
        }
        else
        {
            TestContext.Current.TestOutputHelper?.WriteLine("typed-char: the active layout has no dead key");
        }

        // Pressed twice in all, so the owner's CapsLock ends as it was.
        Keyboard.Press(KeyCode.CapsLock, Token);
        try
        {
            Keyboard.Press(KeyCode.A, Token);
            var caps = Letter(KeyCode.A);
            Assert.True(char.IsUpper(plain) != char.IsUpper(caps), $"CapsLock was not seen: {plain} then {caps}");
        }
        finally
        {
            Keyboard.Press(KeyCode.CapsLock, Token);
        }
    }

    // MapVirtualKey sets the top bit of the character a dead key (an accent waiting for its letter) gives.
    static KeyCode? FindDeadKey()
    {
        for (uint key = 0x30; key <= 0xFE; key++)
        {
            if ((NativeMethods.MapVirtualKeyW(key, 2) & 0x80000000) != 0)
                return (KeyCode)key;
        }
        return null;
    }

    // SetCursorPos, which Mouse.Move uses, raises no low-level mouse hook event; injected input does.
    static void InjectMove(int dx, int dy) =>
        InputSink.Current.SendInput([
            new INPUT
            {
                Type = NativeConstants.INPUT_MOUSE,
                Union = new INPUTUNION
                {
                    Mouse = new MOUSEINPUT
                    {
                        Dx = dx,
                        Dy = dy,
                        Flags = NativeConstants.MOUSEEVENTF_MOVE,
                    },
                },
            },
        ]);
}
