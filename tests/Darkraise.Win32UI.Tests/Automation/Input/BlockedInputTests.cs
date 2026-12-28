using System.ComponentModel;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using Darkraise.Win32UI.Automation;
using Darkraise.Win32UI.Automation.Input;
using Darkraise.Win32UI.Automation.Triggers;
using Darkraise.Win32UI.Core;

namespace Darkraise.Win32UI.Tests.Automation.Input;

// Input that Windows does not take. No test here reaches the user's desktop: the recorder answers every call, and the
// real sink is called only on a desktop of its own.
[Collection("InputSink")]
public sealed class BlockedInputTests : IDisposable
{
    const int AccessDenied = NativeMethods.ERROR_ACCESS_DENIED;

    readonly RecordingInputSink _sink = new();
    readonly List<(string Source, Exception Error)> _faults = [];
    readonly Action<string, Exception>? _previousHandler = AutomationFaults.Handler;

    public BlockedInputTests()
    {
        AutomationFaults.Handler = (source, error) => _faults.Add((source, error));
        AutomationSettings.ThrowOnBlockedInput = true;
    }

    public void Dispose()
    {
        AutomationSettings.ThrowOnBlockedInput = false;
        AutomationFaults.Handler = _previousHandler;
        _sink.Dispose();
    }

    /// <summary>Makes Windows take nothing of the calls at these indexes, or of any call when none is given.</summary>
    void Block(params int[] calls) =>
        _sink.Answers = i => calls.Length == 0 || calls.Contains(i) ? new InputAnswer(0, AccessDenied) : null;

    [Fact]
    public void ByDefault_BlockedInputIsLostSilently()
    {
        Block();
        AutomationSettings.ThrowOnBlockedInput = false;

        Mouse.Click(1, 2);
        Mouse.Wheel(1);
        Keyboard.SendKeys("Ctrl+A \"b\"");
        TriggerEnvironment.Default.Replay(new KeyboardHookData(KeyCode.X, 0, false, false));

        Assert.Equal(
            [
                "cursor 1,2",
                "left down",
                "left up",
                "mouse 0x800 120",
                "Control down",
                "A down",
                "A up",
                "Control up",
                "'b' down",
                "'b' up",
                "X down",
            ],
            _sink.Events
        );
        Assert.Empty(_faults);
    }

    [Theory]
    [InlineData("move", 1)]
    [InlineData("button down", 1)]
    [InlineData("button up", 1)]
    [InlineData("wheel", 1)]
    [InlineData("sideways wheel", 1)]
    [InlineData("key down", 1)]
    [InlineData("key up", 1)]
    [InlineData("character", 2)]
    [InlineData("character of two code units", 4)]
    public void ABlockedCall_ThrowsWithTheCountsAndTheError(string call, int events)
    {
        Block();
        Action send = call switch
        {
            "move" => () => Mouse.Move(1, 2),
            "button down" => Mouse.LeftDown,
            "button up" => Mouse.RightUp,
            "wheel" => () => Mouse.Wheel(1),
            "sideways wheel" => () => Mouse.HWheel(1),
            "key down" => () => Keyboard.KeyDown(KeyCode.A),
            "key up" => () => Keyboard.KeyUp(KeyCode.A),
            "character" => () => Keyboard.SendText("ab"),
            _ => () => Keyboard.SendText("😀b"),
        };

        var blocked = Assert.Throws<InputBlockedException>(send);

        Assert.Equal((events, 0, AccessDenied), (blocked.EventCount, blocked.EventsTaken, blocked.NativeErrorCode));
        Assert.Equal(events, _sink.Events.Count);
    }

    [Fact]
    public void APartOfTheEventsTaken_IsSaid()
    {
        _sink.Answers = _ => new InputAnswer(1, 0);

        var blocked = Assert.Throws<InputBlockedException>(() => Keyboard.SendText("a"));

        Assert.Equal((2, 1, 0), (blocked.EventCount, blocked.EventsTaken, blocked.NativeErrorCode));
    }

    [Theory]
    [InlineData("ab", 1, 1)]
    [InlineData("😀b", 1, 2)]
    [InlineData("😀b", 2, 2)]
    [InlineData("😀b", 3, 1)]
    public void ACharacterTakenInPart_IsReleased(string text, int taken, int releases)
    {
        _sink.Answers = i => i == 0 ? new InputAnswer(taken, AccessDenied) : null;

        var blocked = Assert.Throws<InputBlockedException>(() => Keyboard.SendText(text));

        Assert.Equal((taken, AccessDenied), (blocked.EventsTaken, blocked.NativeErrorCode));
        // The releases Windows did not take are the last events of the character.
        Assert.Equal(_sink.Events.Take(blocked.EventCount).TakeLast(releases), _sink.Events.Skip(blocked.EventCount));
        Assert.All(_sink.Events.TakeLast(releases), release => Assert.EndsWith(" up", release));
    }

    [Fact]
    public void TheMessage_SaysTheCountsAndTheWindowsError()
    {
        Assert.Equal(
            $"Windows took 1 of 2 input events. Error 5: {new Win32Exception(5).Message}",
            new InputBlockedException(2, 1, 5).Message
        );
        Assert.Equal("Windows took 0 of 1 input events and gave no error code.", new InputBlockedException(1, 0, 0).Message);
    }

    [Fact]
    public void AClickWhoseMoveIsBlocked_PressesNothing()
    {
        Block(0);

        Assert.Throws<InputBlockedException>(() => Mouse.Click(1, 2));

        Assert.Equal(["cursor 1,2"], _sink.Events);
    }

    [Fact]
    public void ACombinationWhoseKeyIsBlocked_ReleasesItsModifiers()
    {
        Block(2);

        Assert.Throws<InputBlockedException>(() => Keyboard.Send("Ctrl+Shift+A"));

        Assert.Equal(["Control down", "Shift down", "A down", "Shift up", "Control up"], _sink.Events);
    }

    [Fact]
    public void ACombinationWithABlockedRelease_StillReleasesEveryOtherKey_AndThrows()
    {
        Block(3);

        Assert.Throws<InputBlockedException>(() => Keyboard.Send("Ctrl+Shift+A"));

        Assert.Equal(["Control down", "Shift down", "A down", "A up", "Shift up", "Control up"], _sink.Events);
    }

    [Theory]
    [InlineData("key", 1)]
    [InlineData("combination", 2)]
    [InlineData("click", 2)]
    [InlineData("drag", 3)]
    public void ABlockedRelease_Throws_ButNeverHidesAStop(string call, int release)
    {
        // A hold of 0 ms would not look at the token.
        AutomationSettings.Keyboard.KeySpeed = 1;
        AutomationSettings.Mouse.ClickHoldTime = 1;
        Block(release);
        Assert.Throws<InputBlockedException>(() => Send(call, CancellationToken.None));

        using var cancel = new CancellationTokenSource();
        var before = _sink.Events.Count;
        Block(before + release);
        // Stopped while the key or button is held: just before its release.
        _sink.AfterEvent = count =>
        {
            if (count == before + release)
                cancel.Cancel();
        };

        Assert.ThrowsAny<OperationCanceledException>(() => Send(call, cancel.Token));
        Assert.EndsWith(" up", _sink.Events[before + release]);
    }

    static void Send(string call, CancellationToken cancellationToken)
    {
        switch (call)
        {
            case "key":
                Keyboard.Press(KeyCode.Tab, cancellationToken);
                break;
            case "combination":
                Keyboard.Send("Ctrl+A", cancellationToken);
                break;
            case "click":
                Mouse.Click(1, 2, cancellationToken);
                break;
            default:
                Mouse.Drag(1, 2, 3, 4, cancellationToken: cancellationToken);
                break;
        }
    }

    [Fact]
    public void ReleaseAll_TriesEveryRelease_BeforeItThrows()
    {
        Block(0);
        _sink.Down.UnionWith([KeyCode.LShift, KeyCode.RControl, KeyCode.LButton]);

        Assert.Throws<InputBlockedException>(() => Keyboard.ReleaseAll());

        Assert.Equal(["LShift up", "RControl up", "left up"], _sink.Events);
    }

    [Fact]
    public void AutotextReplay_ReportsABlockedKey_AndNeverThrows()
    {
        Block();

        TriggerEnvironment.Default.Replay(new KeyboardHookData(KeyCode.X, 0, false, false));
        TriggerEnvironment.Default.Replay(new KeyboardHookData(KeyCode.X, 0, true, false));

        Assert.Equal(["X down", "X up"], _sink.Events);
        Assert.Equal(2, _faults.Count);
        Assert.All(_faults, fault => Assert.IsType<InputBlockedException>(fault.Error));
    }

    [Fact]
    public void ABlockedExpansion_IsReported_AndTheHeldKeysAreStillReplayed()
    {
        using var manager = new TriggerManager(
            new TriggerOptions(),
            new TriggerEnvironment
            {
                TypedChar = data => data.Key is >= KeyCode.A and <= KeyCode.Z ? char.ToLowerInvariant((char)data.Key) : null,
                Modifiers = () => ModifierKeys.None,
            }
        );
        manager.AddAutotext("ab", "expanded");
        foreach (var key in new[] { KeyCode.A, KeyCode.B, KeyCode.Space, KeyCode.X })
            manager.OnKeyboardEvent(new KeyboardHookData(key, 0, false, false));
        Block(0);

        manager.DrainActionsForTest();

        Assert.Equal(["Back down", "X down"], _sink.Events);
        var (source, error) = Assert.Single(_faults);
        Assert.Equal("Trigger action", source);
        Assert.IsType<InputBlockedException>(error);
    }

    [Theory]
    [InlineData("copy")]
    [InlineData("cut")]
    [InlineData("paste")]
    public void ABlockedCopyOrPaste_PutsTheClipboardBack(string call)
    {
        Block();
        var kept = "kept " + Guid.NewGuid();
        Assert.True(Clipboard.TrySetText(kept));

        Assert.Throws<InputBlockedException>(() =>
        {
            if (call == "paste")
                Clipboard.Paste("pasted");
            else
                Clipboard.Copy(cut: call == "cut");
        });

        ClipboardCopyTests.AssertComesBack(kept);
    }

    [Theory]
    [InlineData(0x100, AccessDenied, AccessDenied)]
    [InlineData(0, 0, NativeMethods.ERROR_INVALID_WINDOW_HANDLE)]
    public void ACharacterMessageNobodyTakes_Throws(int foreground, int postError, int error)
    {
        using var windows = new RecordingWindowInputSink { ForegroundWindowHandle = foreground };
        windows.PostResults[0] = postError;
        AutomationSettings.Keyboard.TextSendMethod = TextSendMethod.WmChar;

        var blocked = Assert.Throws<InputBlockedException>(() => Keyboard.SendText("ab"));

        Assert.Equal((1, 0, error), (blocked.EventCount, blocked.EventsTaken, blocked.NativeErrorCode));
        Assert.Single(windows.Posts);
    }

    [Theory]
    [InlineData(0x200, 0x200)]
    [InlineData(0, 0x100)]
    public void CharacterMessages_GoToTheForegroundWindowsFocus(int focus, int receiver)
    {
        using var windows = new RecordingWindowInputSink { ForegroundWindowHandle = 0x100, Focus = focus };
        AutomationSettings.Keyboard.TextSendMethod = TextSendMethod.WmChar;

        Keyboard.SendText("ab");

        Assert.Equal(
            [((nint)receiver, NativeConstants.WM_CHAR, (nint)'a'), ((nint)receiver, NativeConstants.WM_CHAR, (nint)'b')],
            windows.Posts.Select(p => (p.Hwnd, p.Message, p.WParam))
        );
    }

    [Fact]
    public void Reset_LeavesTheSetting()
    {
        AutomationSettings.Reset();

        Assert.True(AutomationSettings.ThrowOnBlockedInput);
    }

    [Fact]
    public void WindowsBlocksTheRealSink_OnADesktopThatGetsNoInput()
    {
        var sink = new InputSink();
        var cursor = sink.GetCursorPos();
        // A release of an unassigned key and a move to where the cursor is would change nothing even if they arrived.
        var release = new INPUT
        {
            Type = NativeConstants.INPUT_KEYBOARD,
            Union = new INPUTUNION
            {
                Keyboard = new KEYBDINPUT { Vk = 0xE8, Flags = NativeConstants.KEYEVENTF_KEYUP },
            },
        };

        OnADesktopOfItsOwn(() =>
        {
            var blocked = Assert.Throws<InputBlockedException>(() => sink.SendInput([release, release]));
            Assert.Equal((2, 0, AccessDenied), (blocked.EventCount, blocked.EventsTaken, blocked.NativeErrorCode));

            // Windows gives no error code here, so an old one must not pass for it.
            Marshal.SetLastPInvokeError(AccessDenied);
            var unmoved = Assert.Throws<InputBlockedException>(() => sink.SetCursorPos(cursor.X, cursor.Y));
            Assert.Equal((1, 0, 0), (unmoved.EventCount, unmoved.EventsTaken, unmoved.NativeErrorCode));

            AutomationSettings.ThrowOnBlockedInput = false;
            sink.SendInput([release]);
            sink.SetCursorPos(cursor.X, cursor.Y);
        });
    }

    /// <summary>
    /// Runs <paramref name="action"/> on a thread whose desktop is not the one that gets input: where every thread of the
    /// session stands while the workstation is locked. The desktop is never shown and has no window.
    /// </summary>
    static void OnADesktopOfItsOwn(Action action)
    {
        const uint GenericAll = 0x10000000;
        var desktop = CreateDesktopW($"Darkraise.Tests.{Environment.ProcessId}", 0, 0, 0, GenericAll, 0);
        Assert.True(desktop != 0, $"no desktop, error {Marshal.GetLastPInvokeError()}");
        try
        {
            Exception? failure = null;
            var thread = new Thread(() =>
            {
                try
                {
                    Assert.True(SetThreadDesktop(desktop), $"not on the desktop, error {Marshal.GetLastPInvokeError()}");
                    action();
                }
                catch (Exception error)
                {
                    failure = error;
                }
            });
            thread.Start();
            thread.Join();
            if (failure is not null)
                ExceptionDispatchInfo.Throw(failure);
        }
        finally
        {
            CloseDesktop(desktop);
        }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern nint CreateDesktopW(string name, nint device, nint mode, uint flags, uint access, nint attributes);

    [DllImport("user32.dll", SetLastError = true)]
    static extern bool SetThreadDesktop(nint desktop);

    [DllImport("user32.dll")]
    static extern bool CloseDesktop(nint desktop);
}
