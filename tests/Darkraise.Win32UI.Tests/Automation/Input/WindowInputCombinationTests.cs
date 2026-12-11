using Darkraise.Win32UI.Automation;
using Darkraise.Win32UI.Automation.Input;
using Darkraise.Win32UI.Automation.Types;
using Darkraise.Win32UI.Automation.Windows;
using Darkraise.Win32UI.Core;

namespace Darkraise.Win32UI.Tests.Automation.Input;

[Collection("InputSink")]
public sealed class WindowInputCombinationTests : IDisposable
{
    const nint Top = 0x100;
    const nint Edit = 0x200;
    const byte Down = 0x80;

    readonly RecordingWindowInputSink _sink = new();
    readonly WindowHandle _window = new(Top);
    readonly byte[] _saved = new byte[256];

    public WindowInputCombinationTests()
    {
        _sink.Add(Top, 0, new AutoRect(0, 0, 200, 100));
        _sink.Add(Edit, Top, new AutoRect(10, 10, 100, 30));
        _sink.Focus = Edit;
        _saved['A'] = 0x01;
        _sink.KeyState = _saved;
    }

    public void Dispose() => _sink.Dispose();

    [Fact]
    public void CtrlCombination_HoldsTheModifierThroughTwoRoundTrips()
    {
        var receiver = WindowInput.SendKeys(_window, "Ctrl+S");

        Assert.Equal(new WindowHandle(Edit), receiver);
        Assert.Equal(
            [
                ("Attach", Top, 0u, (nint)1),
                ("GetKeyState", 0, 0u, 0),
                ("SetKeyState", 0, 0u, 0),
                ("Post", Edit, NativeConstants.WM_KEYDOWN, (nint)KeyCode.S),
                ("Wait", 0, 0u, 0),
                ("RoundTrip", Edit, 0u, 0),
                ("RoundTrip", Edit, 0u, 0),
                ("Post", Edit, NativeConstants.WM_KEYUP, (nint)KeyCode.S),
                ("SetKeyState", 0, 0u, 0),
                ("Attach", Top, 0u, 0),
            ],
            _sink.Calls.Select(c => (c.Member, c.Hwnd, c.Message, c.WParam))
        );
        Assert.Equal(Math.Max(AutomationSettings.Keyboard.KeySpeed, 40), _sink.Calls[4].Ms);
        Assert.Equal(2000, _sink.Calls[5].Ms);
        Assert.InRange(_sink.Calls[6].Ms, 1, 2000);

        var marked = _sink.WrittenStates[0];
        Assert.Equal(Down, marked[(int)KeyCode.Control] & Down);
        Assert.Equal(0x01, marked['A']);
        Assert.Equal(_saved, _sink.WrittenStates[1]);

        var keyUp = _sink.Calls[7];
        Assert.Equal((long)_sink.Calls[3].LParam | 0xC0000000L, (long)keyUp.LParam);
        Assert.Equal(0, Bits(_sink.Calls[3].LParam, 29, 1));
    }

    [Fact]
    public void ShiftCombination_MarksShift()
    {
        WindowInput.SendKeys(_window, "Shift+Tab");

        var marked = _sink.WrittenStates[0];
        Assert.Equal(Down, marked[(int)KeyCode.Shift] & Down);
        Assert.Equal(0, marked[(int)KeyCode.Control] & Down);
        Assert.Equal(
            [(NativeConstants.WM_KEYDOWN, (nint)KeyCode.Tab), (NativeConstants.WM_KEYUP, (nint)KeyCode.Tab)],
            _sink.Posts.Select(p => (p.Message, p.WParam))
        );
    }

    [Fact]
    public void AltCombination_PostsSystemKeysWithTheContextBit()
    {
        WindowInput.SendKeys(_window, "Alt+F");

        var posts = _sink.Posts.ToList();
        Assert.Equal(
            [(NativeConstants.WM_SYSKEYDOWN, (nint)KeyCode.F), (NativeConstants.WM_SYSKEYUP, (nint)KeyCode.F)],
            posts.Select(p => (p.Message, p.WParam))
        );
        Assert.All(posts, p => Assert.Equal(1, Bits(p.LParam, 29, 1)));
        Assert.Equal(Down, _sink.WrittenStates[0][(int)KeyCode.Alt] & Down);
    }

    [Fact]
    public void CtrlAltCombination_PostsPlainKeysWithTheContextBit()
    {
        WindowInput.SendKeys(_window, "Ctrl+Alt+F");

        var posts = _sink.Posts.ToList();
        Assert.Equal(
            [(NativeConstants.WM_KEYDOWN, (nint)KeyCode.F), (NativeConstants.WM_KEYUP, (nint)KeyCode.F)],
            posts.Select(p => (p.Message, p.WParam))
        );
        Assert.All(posts, p => Assert.Equal(1, Bits(p.LParam, 29, 1)));
        var marked = _sink.WrittenStates[0];
        Assert.Equal(Down, marked[(int)KeyCode.Control] & Down);
        Assert.Equal(Down, marked[(int)KeyCode.Alt] & Down);
    }

    [Theory]
    [InlineData("restore")]
    [InlineData("detach")]
    public void CleanupFailureAfterTheKeys_ThrowsKeysNotTaken(string failing)
    {
        if (failing == "restore")
            _sink.SetKeyStateResults[1] = false;
        else
            _sink.DetachResult = false;

        var refused = Assert.Throws<WindowInputException>(() => WindowInput.SendKeys(_window, "Ctrl+S"));

        Assert.Equal(WindowInputFailure.KeysNotTaken, refused.Reason);
        Assert.Equal([NativeConstants.WM_KEYDOWN, NativeConstants.WM_KEYUP], _sink.Posts.Select(p => p.Message));
        Assert.Equal([("SetKeyState", (nint)0), ("Attach", 0)], _sink.Calls.TakeLast(2).Select(c => (c.Member, c.WParam)));
    }

    [Theory]
    [InlineData("Win+R")]
    [InlineData("Enter Win+R")]
    public void WinCombination_ThrowsBeforeAnything(string expression)
    {
        Assert.Throws<NotSupportedException>(() => WindowInput.SendKeys(_window, expression));

        Assert.Empty(_sink.Calls);
    }

    [Theory]
    [InlineData("Win+R", true)]
    [InlineData("Enter Win+R", true)]
    [InlineData("Ctrl+S", false)]
    [InlineData("\"Win\"", false)]
    public void UsesWinKey_IsSideEffectFree(string expression, bool expected)
    {
        Assert.Equal(expected, KeyExpressions.UsesWinKey(expression));
        Assert.Empty(_sink.Calls);

        Assert.ThrowsAny<ArgumentException>(() => KeyExpressions.UsesWinKey("{Nope"));
        Assert.Empty(_sink.Calls);
    }

    [Theory]
    [InlineData("attach")]
    [InlineData("read")]
    [InlineData("write")]
    public void AttachOrKeyStateFailure_ThrowsKeysNotTaken(string failing)
    {
        switch (failing)
        {
            case "attach":
                _sink.AttachResult = false;
                break;
            case "read":
                _sink.KeyState = null;
                break;
            default:
                _sink.SetKeyStateResult = false;
                break;
        }

        var refused = Assert.Throws<WindowInputException>(() => WindowInput.SendKeys(_window, "Ctrl+S"));

        Assert.Equal(WindowInputFailure.KeysNotTaken, refused.Reason);
        Assert.Empty(_sink.Posts);
        var detached = _sink.Calls.Any(c => c.Member == "Attach" && c.WParam == 0);
        Assert.Equal(failing != "attach", detached);
        if (detached)
            Assert.Equal("Attach", _sink.Calls[^1].Member);
    }

    [Theory]
    [InlineData("Ctrl+S")]
    [InlineData("Enter Ctrl+S")]
    public void SameThreadForeground_ThrowsHavingAttachedToNothing(string expression)
    {
        _sink.ForegroundThreadId = _sink.TargetThread;

        var refused = Assert.Throws<WindowInputException>(() => WindowInput.SendKeys(_window, expression));

        Assert.Equal(WindowInputFailure.SameThreadCombination, refused.Reason);
        Assert.Empty(_sink.Calls);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void RoundTripTimeout_RestoresDetachesAndThrows(int failing)
    {
        _sink.RoundTripResults[failing] = false;

        var refused = Assert.Throws<WindowInputException>(() => WindowInput.SendKeys(_window, "Ctrl+S"));

        Assert.Equal(WindowInputFailure.KeysNotTaken, refused.Reason);
        Assert.Equal(failing + 1, _sink.Calls.Count(c => c.Member == "RoundTrip"));
        Assert.Equal(
            [("Post", NativeConstants.WM_KEYUP), ("SetKeyState", 0u), ("Attach", 0u)],
            _sink.Calls.TakeLast(3).Select(c => (c.Member, c.Message))
        );
        Assert.Equal(_saved, _sink.WrittenStates[^1]);
        Assert.Equal(0, _sink.Calls[^1].WParam);
    }

    [Theory]
    [InlineData("cancelled")]
    [InlineData("refused")]
    public void Cancelled_OrRefusedPost_StillRestoresAndDetaches(string how)
    {
        using var cancel = new CancellationTokenSource();
        if (how == "cancelled")
        {
            _sink.CancelAfter(4, cancel);
            Assert.ThrowsAny<OperationCanceledException>(() => WindowInput.SendKeys(_window, "Ctrl+S", cancel.Token));
            Assert.Equal("Wait", _sink.Calls[4].Member);
            Assert.Contains(_sink.Posts, p => p.Message == NativeConstants.WM_KEYUP);
        }
        else
        {
            _sink.PostResults[0] = NativeMethods.ERROR_ACCESS_DENIED;
            var refused = Assert.Throws<WindowInputException>(() => WindowInput.SendKeys(_window, "Ctrl+S"));
            Assert.Equal(WindowInputFailure.AccessDenied, refused.Reason);
            Assert.Single(_sink.Posts);
        }

        Assert.Equal([("SetKeyState", (nint)0), ("Attach", 0)], _sink.Calls.TakeLast(2).Select(c => (c.Member, c.WParam)));
        Assert.Equal(_saved, _sink.WrittenStates[^1]);
    }

    [Fact]
    public void Combination_HoldsTheTargetThreadsKeyStateLockFromBeforeAttachUntilAfterDetach()
    {
        WindowInput.SendKeys(_window, "Ctrl+S");

        Assert.Equal([("lock", 7u, 0), ("unlock", 7u, _sink.Calls.Count)], _sink.KeyStateLocks);
    }

    [Fact]
    public void Combination_KeyUpThatFails_ThrowsAfterRestoringAndDetaching()
    {
        _sink.PostResults[1] = NativeMethods.ERROR_INVALID_WINDOW_HANDLE;

        var error = Assert.Throws<WindowInputException>(() => WindowInput.SendKeys(_window, "Ctrl+S"));

        Assert.Equal(WindowInputFailure.Destroyed, error.Reason);
        Assert.Equal([("SetKeyState", (nint)0), ("Attach", 0)], _sink.Calls.TakeLast(2).Select(c => (c.Member, c.WParam)));
        Assert.Equal(_saved, _sink.WrittenStates[^1]);
        Assert.Equal("unlock", _sink.KeyStateLocks[^1].Event);
    }

    [Fact]
    public void KeyStateLock_ExcludesOnlyAnotherSenderToTheSameThread()
    {
        var sink = new WindowInputSink();
        var thread = (uint)Environment.ProcessId << 8;
        var first = sink.LockKeyState(thread, default);
        using var taken = new ManualResetEventSlim();
        // Threads, not tasks: a lock is released by the thread that took it.
        var same = new Thread(() =>
        {
            using var second = sink.LockKeyState(thread, default);
            taken.Set();
        });
        var other = new Thread(() => sink.LockKeyState(thread + 1, default).Dispose());
        same.Start();
        other.Start();

        var otherThreadTaken = other.Join(TimeSpan.FromSeconds(5));
        var takenWhileHeld = taken.Wait(TimeSpan.FromMilliseconds(300));
        first.Dispose();

        Assert.True(otherThreadTaken);
        Assert.False(takenWhileHeld);
        Assert.True(same.Join(TimeSpan.FromSeconds(5)));
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => sink.LockKeyState(thread, cancelled.Token));
    }

    static long Bits(nint value, int shift, int width) => ((long)value >> shift) & ((1L << width) - 1);
}
