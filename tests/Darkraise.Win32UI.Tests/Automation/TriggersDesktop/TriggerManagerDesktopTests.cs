using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using Darkraise.Win32UI.Automation.Input;
using Darkraise.Win32UI.Automation.Screen;
using Darkraise.Win32UI.Automation.Triggers;
using Darkraise.Win32UI.Automation.Types;
using Darkraise.Win32UI.Automation.Windows;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Tests.Automation.Support;
using static Darkraise.Win32UI.Tests.Automation.Triggers.TriggerTesting;

namespace Darkraise.Win32UI.Tests.Automation.TriggersDesktop;

// Presses a key and moves the cursor: an owner-gated run.
[Collection("RealMouse")]
public sealed class TriggerManagerDesktopTests
{
    static CancellationToken Token => TestContext.Current.CancellationToken;

    [RealInputFact]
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

    [RealInputFact]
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

    // The hook swallows A and the dead key once the manager has seen them, so nothing reaches the foreground window; the
    // autotext trigger makes the hook resolve each key, as it does in every application while one exists.
    [RealInputFact]
    public void TheTypedCharacter_FollowsShiftAndCapsLock_OnTheHookThread()
    {
        using var typed = new BlockingCollection<(KeyCode Key, char? Char)>();
        var deadKey = FindDeadKey();
        var environment = new TriggerEnvironment
        {
            TypedChar = data =>
            {
                var resolved = TriggerEnvironment.Default.TypedChar(data);
                typed.Add((data.Key, resolved));
                return resolved;
            },
            KeyboardHook = callback =>
                TriggerEnvironment.Default.KeyboardHook(data => callback(data) || data.Key == KeyCode.A || data.Key == deadKey),
        };
        using var manager = new TriggerManager(new TriggerOptions(), environment);
        manager.RunAsync();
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

    // The owner's layouts have no dead key, so US-International is loaded into this process for the window's thread,
    // and unloaded afterwards unless it was loaded already; the user's input language list is not changed.
    [RealInputFact]
    public void ADeadKey_ReachesTheApplicationWhole_WhileAnAutotextTriggerExists()
    {
        var loaded = KeyboardLayouts();
        var international = LoadKeyboardLayoutW(UsInternational, 0);
        Assert.NotEqual(0, international);
        try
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
            using var window = new TypingTestWindow();
            using var manager = new TriggerManager(new TriggerOptions(), environment);
            manager.RunAsync();
            manager.AddAutotext("zq!", () => { });
            Until(() => manager.IsWaiting, "the wait");
            Mouse.Click(new WindowHandle(window.Edit).Rect.Center, Token);
            Until(() => WindowHandle.Active.Handle == window.Handle, "the window to take the foreground");
            // Taking the foreground gives the window the desktop's input language, so the layout is asked for after it.
            var owners = window.Layout;
            window.RequestLayout(international);
            try
            {
                Until(() => window.Layout == international, "the window's thread to type with US-International");
                Keyboard.Press(KeyCode.OemQuotes, Token);
                Keyboard.Press(KeyCode.E, Token);
                Until(() => window.Text.Length > 0, "the typed text");
                // A doubled or split accent arrives with the e; give any second character time to land.
                Thread.Sleep(200);
            }
            finally
            {
                // Windows gives the layout of the window in front to every other program, so it has to be taken back here.
                window.RequestLayout(owners);
                Until(() => window.Layout == owners, "the owner's layout to come back");
            }

            var resolved = string.Join(", ", typed.Select(entry => $"{entry.Key} {entry.Char?.ToString() ?? "nothing"}"));
            TestContext.Current.TestOutputHelper?.WriteLine(
                $"dead-key: the window got '{window.Text}'; the hook resolved {resolved}; hook layout {GetKeyboardLayout(0):X}"
            );
            Assert.Equal("é", window.Text);
        }
        finally
        {
            if (!loaded.Contains(international))
                UnloadKeyboardLayout(international);
        }
    }

    const string UsInternational = "00020409";

    static nint[] KeyboardLayouts()
    {
        var layouts = new nint[GetKeyboardLayoutList(0, null)];
        _ = GetKeyboardLayoutList(layouts.Length, layouts);
        return layouts;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern nint LoadKeyboardLayoutW(string layout, uint flags);

    [DllImport("user32.dll")]
    static extern bool UnloadKeyboardLayout(nint layout);

    [DllImport("user32.dll")]
    static extern int GetKeyboardLayoutList(int count, nint[]? layouts);

    [DllImport("user32.dll")]
    static extern nint GetKeyboardLayout(uint threadId);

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
