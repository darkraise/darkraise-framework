using System.Diagnostics;
using Darkraise.Win32UI.Automation;
using Darkraise.Win32UI.Automation.Input;
using Darkraise.Win32UI.Automation.Types;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Tests.Automation.Support;

namespace Darkraise.Win32UI.Tests.Automation.Input;

// InputSink.Current is process-wide: anything else injecting input while a recorder is installed would be
// recorded, or would reach the real desktop mid-test.
[CollectionDefinition("InputSink", DisableParallelization = true)]
public sealed class InputSinkCollectionDefinition;

/// <summary>
/// Replaces <see cref="InputSink.Current"/> and records every event as text, for example <c>"Control down"</c>,
/// <c>"'h' up"</c>, <c>"left down"</c> or <c>"cursor 10,20"</c>. Construction also zeroes every keyboard and mouse
/// delay; <see cref="Dispose"/> restores the previous sink and options. Use only from tests in the
/// <c>"InputSink"</c> collection.
/// </summary>
internal sealed class RecordingInputSink : InputSink, IDisposable
{
    readonly InputSink _previousSink;
    readonly KeyboardOptions _previousKeyboard;
    readonly MouseOptions _previousMouse;

    public RecordingInputSink()
    {
        _previousSink = InputSink.Current;
        _previousKeyboard = AutomationSettings.Keyboard;
        _previousMouse = AutomationSettings.Mouse;
        AutomationSettings.Keyboard = new KeyboardOptions
        {
            KeySpeed = 0,
            TextSpeed = 0,
            TextSendMethod = TextSendMethod.SendInput,
        };
        AutomationSettings.Mouse = new MouseOptions
        {
            ClickSpeed = 0,
            ClickHoldTime = 0,
            MoveSpeed = 0,
        };
        InputSink.Current = this;
    }

    public List<string> Events { get; } = [];

    /// <summary>The keyboard events as they were sent, for what <see cref="Events"/> leaves out: scan code and flags.</summary>
    public List<KEYBDINPUT> Keys { get; } = [];

    /// <summary>The cursor position the recorder reports; starts at (0, 0).</summary>
    public AutoPoint Cursor { get; private set; }

    /// <summary>Runs after each recorded event with the number of events recorded so far.</summary>
    public Action<int>? AfterEvent { get; set; }

    /// <summary>The keys and mouse buttons the recorder reports as held, by virtual-key code.</summary>
    public HashSet<KeyCode> Down { get; } = [];

    /// <summary>What Windows answers each call, by its index among all calls; null, the default, takes every event.</summary>
    public Func<int, InputAnswer?> Answers { get; set; } = _ => null;

    int _calls;

    public override bool IsKeyDown(int virtualKey) => Down.Contains((KeyCode)virtualKey);

    protected override InputAnswer SendInputCore(INPUT[] inputs)
    {
        foreach (var input in inputs)
        {
            if (input.Type == NativeConstants.INPUT_KEYBOARD)
                Keys.Add(input.Union.Keyboard);
            Record(Describe(input));
        }
        return Answers(_calls++) ?? new InputAnswer(inputs.Length, 0);
    }

    protected override InputAnswer SetCursorPosCore(int x, int y)
    {
        Cursor = new AutoPoint(x, y);
        Record($"cursor {x},{y}");
        return Answers(_calls++) ?? new InputAnswer(1, 0);
    }

    public override AutoPoint GetCursorPos() => Cursor;

    public void Dispose()
    {
        InputSink.Current = _previousSink;
        AutomationSettings.Keyboard = _previousKeyboard;
        AutomationSettings.Mouse = _previousMouse;
    }

    void Record(string inputEvent)
    {
        Events.Add(inputEvent);
        AfterEvent?.Invoke(Events.Count);
    }

    static string Describe(INPUT input)
    {
        if (input.Type == NativeConstants.INPUT_KEYBOARD)
        {
            var key = input.Union.Keyboard;
            var state = (key.Flags & NativeConstants.KEYEVENTF_KEYUP) != 0 ? "up" : "down";
            return (key.Flags & NativeConstants.KEYEVENTF_UNICODE) != 0
                ? $"'{(char)key.Scan}' {state}"
                : $"{(KeyCode)key.Vk} {state}";
        }

        var mouse = input.Union.Mouse;
        return mouse.Flags switch
        {
            NativeConstants.MOUSEEVENTF_LEFTDOWN => "left down",
            NativeConstants.MOUSEEVENTF_LEFTUP => "left up",
            NativeConstants.MOUSEEVENTF_RIGHTDOWN => "right down",
            NativeConstants.MOUSEEVENTF_RIGHTUP => "right up",
            NativeConstants.MOUSEEVENTF_MIDDLEDOWN => "middle down",
            NativeConstants.MOUSEEVENTF_MIDDLEUP => "middle up",
            NativeConstants.MOUSEEVENTF_XDOWN => $"x{mouse.MouseData} down",
            NativeConstants.MOUSEEVENTF_XUP => $"x{mouse.MouseData} up",
            _ => $"mouse 0x{mouse.Flags:X} {mouse.MouseData}",
        };
    }
}

[Collection("InputSink")]
public class KeyboardSendTests
{
    [Fact]
    public void Send_Combo_PressesModifiersThenKeyAndReleasesInReverse()
    {
        using var sink = new RecordingInputSink();
        Keyboard.Send("Ctrl+Shift+A");
        Assert.Equal(new[] { "Control down", "Shift down", "A down", "A up", "Shift up", "Control up" }, sink.Events);
    }

    [Fact]
    public void Send_BangText_TypesEachCharacter()
    {
        using var sink = new RecordingInputSink();
        Keyboard.Send("!hi");
        Assert.Equal(new[] { "'h' down", "'h' up", "'i' down", "'i' up" }, sink.Events);
    }

    [Fact]
    public void Send_UnknownKey_ThrowsAndSendsNothing()
    {
        using var sink = new RecordingInputSink();
        Assert.Throws<ArgumentException>(() => Keyboard.Send("Ctrl+Bogus"));
        Assert.Empty(sink.Events);
    }

    [Fact]
    public void Send_Empty_SendsNothing()
    {
        using var sink = new RecordingInputSink();
        Keyboard.Send("");
        Assert.Empty(sink.Events);
    }

    [Fact]
    public void SendKeys_RunsEveryActionInOrder()
    {
        using var sink = new RecordingInputSink();
        Keyboard.SendKeys("Ctrl+A {Delete 2} \"hi\" Enter");
        Assert.Equal(
            new[]
            {
                "Control down",
                "A down",
                "A up",
                "Control up",
                "Delete down",
                "Delete up",
                "Delete down",
                "Delete up",
                "'h' down",
                "'h' up",
                "'i' down",
                "'i' up",
                "Enter down",
                "Enter up",
            },
            sink.Events
        );
    }

    [Fact]
    public void SendKeys_UnknownKeyAnywhere_SendsNothing()
    {
        using var sink = new RecordingInputSink();
        Assert.Throws<ArgumentException>(() => Keyboard.SendKeys("Ctrl+A {Bogus}"));
        Assert.Empty(sink.Events);
    }

    [Fact]
    public void SendText_TypesCharactersAsUnicode()
    {
        using var sink = new RecordingInputSink();
        Keyboard.SendText("ok");
        Assert.Equal(new[] { "'o' down", "'o' up", "'k' down", "'k' up" }, sink.Events);
    }

    [Fact]
    public void Press_SendsDownThenUp()
    {
        using var sink = new RecordingInputSink();
        Keyboard.Press(KeyCode.Tab);
        Assert.Equal(new[] { "Tab down", "Tab up" }, sink.Events);
    }
}

[Collection("InputSink")]
public class KeyboardCancellationTests
{
    [Fact]
    public void Send_PreCancelled_SendsNothing()
    {
        using var sink = new RecordingInputSink();
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => Keyboard.Send("Ctrl+A", cts.Token));
        Assert.Empty(sink.Events);
    }

    [Fact]
    public void SendText_CancelledBetweenCharacters_StopsBeforeTheNextOne()
    {
        using var sink = new RecordingInputSink();
        using var cts = new CancellationTokenSource();
        sink.AfterEvent = count =>
        {
            if (count == 2)
                cts.Cancel();
        };
        Assert.ThrowsAny<OperationCanceledException>(() => Keyboard.SendText("abc", cts.Token));
        Assert.Equal(new[] { "'a' down", "'a' up" }, sink.Events);
    }

    [Fact]
    public void SendKeyCombo_CancelledAfterAModifier_ReleasesIt()
    {
        using var sink = new RecordingInputSink();
        using var cts = new CancellationTokenSource();
        sink.AfterEvent = count =>
        {
            if (count == 1)
                cts.Cancel();
        };
        Assert.ThrowsAny<OperationCanceledException>(() => Keyboard.Send("Ctrl+Shift+A", cts.Token));
        Assert.Equal(new[] { "Control down", "Control up" }, sink.Events);
    }

    [Fact]
    public void SendKeys_CancelledDuringARepeat_ReleasesTheKeyAndStops()
    {
        using var sink = new RecordingInputSink();
        using var cts = new CancellationTokenSource();
        sink.AfterEvent = count =>
        {
            if (count == 5)
                cts.Cancel();
        };
        Assert.ThrowsAny<OperationCanceledException>(() => Keyboard.SendKeys("Ctrl+A {Tab 3}", cts.Token));
        Assert.Equal(new[] { "Control down", "A down", "A up", "Control up", "Tab down", "Tab up" }, sink.Events);
    }

    [Fact]
    public void Press_CancelledWhileHeld_ReleasesPromptly()
    {
        using var sink = new RecordingInputSink();
        AutomationSettings.Keyboard.KeySpeed = 30_000;
        using var cancel = new TimedCancellation(200);
        var watch = Stopwatch.StartNew();
        Assert.ThrowsAny<OperationCanceledException>(() => Keyboard.Press(KeyCode.Shift, cancel.Token));
        Assert.True(watch.ElapsedMilliseconds < 5000, $"took {watch.ElapsedMilliseconds} ms");
        Assert.Equal(new[] { "Shift down", "Shift up" }, sink.Events);
    }

    [Fact]
    public void SendKeyCombo_CancelledWhileHeld_ReleasesEveryKeyPromptly()
    {
        using var sink = new RecordingInputSink();
        AutomationSettings.Keyboard.KeySpeed = 30_000;
        using var cancel = new TimedCancellation(200);
        var watch = Stopwatch.StartNew();
        Assert.ThrowsAny<OperationCanceledException>(() => Keyboard.Send("Ctrl+A", cancel.Token));
        Assert.True(watch.ElapsedMilliseconds < 5000, $"took {watch.ElapsedMilliseconds} ms");
        Assert.Equal(new[] { "Control down", "A down", "A up", "Control up" }, sink.Events);
    }

    [Fact]
    public void SendText_CancelledDuringTheCharacterDelay_Stops()
    {
        using var sink = new RecordingInputSink();
        AutomationSettings.Keyboard.TextSpeed = 30_000;
        using var cancel = new TimedCancellation(200);
        var watch = Stopwatch.StartNew();
        Assert.ThrowsAny<OperationCanceledException>(() => Keyboard.SendText("abc", cancel.Token));
        Assert.True(watch.ElapsedMilliseconds < 5000, $"took {watch.ElapsedMilliseconds} ms");
        Assert.Equal(new[] { "'a' down", "'a' up" }, sink.Events);
    }
}

[Collection("InputSink")]
public class KeyboardReleaseAllTests
{
    [Fact]
    public void NothingHeld_SendsNothing()
    {
        using var sink = new RecordingInputSink();
        Assert.Equal(0, Keyboard.ReleaseAll());
        Assert.Empty(sink.Events);
    }

    [Fact]
    public void HeldModifiers_AreReleasedInAFixedOrder()
    {
        using var sink = new RecordingInputSink();
        sink.Down.UnionWith([KeyCode.RWin, KeyCode.LShift, KeyCode.RControl, KeyCode.LAlt]);
        Assert.Equal(4, Keyboard.ReleaseAll());
        Assert.Equal(new[] { "LShift up", "RControl up", "LAlt up", "RWin up" }, sink.Events);
    }

    [Fact]
    public void HeldMouseButtons_AreReleasedAfterTheModifiers()
    {
        using var sink = new RecordingInputSink();
        sink.Down.UnionWith([KeyCode.XButton2, KeyCode.LButton, KeyCode.MButton, KeyCode.RShift]);
        Assert.Equal(4, Keyboard.ReleaseAll());
        Assert.Equal(new[] { "RShift up", "left up", "middle up", "x2 up" }, sink.Events);
    }

    [Fact]
    public void OtherHeldKeys_AreLeftAlone()
    {
        using var sink = new RecordingInputSink();
        sink.Down.UnionWith([KeyCode.A, KeyCode.Shift, KeyCode.Control, KeyCode.Enter]);
        Assert.Equal(0, Keyboard.ReleaseAll());
        Assert.Empty(sink.Events);
    }
}
