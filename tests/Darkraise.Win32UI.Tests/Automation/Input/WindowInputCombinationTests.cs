using System.Diagnostics;
using Darkraise.Win32UI.Automation;
using Darkraise.Win32UI.Automation.Input;
using Darkraise.Win32UI.Automation.Types;
using Darkraise.Win32UI.Automation.Windows;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Tests.Automation.Windows;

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
                ("ActiveWindowOf", 0, 0u, (nint)7),
                ("Attach", Top, 0u, (nint)1),
                ("GetKeyState", 0, 0u, 0),
                ("SetKeyState", 0, 0u, 0),
                ("Post", Edit, NativeConstants.WM_KEYDOWN, (nint)KeyCode.S),
                ("Wait", 0, 0u, 0),
                ("RoundTripSlice", Edit, 0u, 0),
                ("RoundTripSlice", Edit, 0u, 0),
                ("Post", Edit, NativeConstants.WM_KEYUP, (nint)KeyCode.S),
                ("GetKeyState", 0, 0u, 0),
                ("SetKeyState", 0, 0u, 0),
                ("Attach", Top, 0u, 0),
            ],
            _sink.Calls.Select(c => (c.Member, c.Hwnd, c.Message, c.WParam))
        );
        Assert.Equal(Math.Max(AutomationSettings.Keyboard.KeySpeed, 40), _sink.Calls[5].Ms);
        Assert.Equal(WindowInput.RoundTripSliceMilliseconds, _sink.Calls[6].Ms);
        Assert.Equal(WindowInput.RoundTripSliceMilliseconds, _sink.Calls[7].Ms);

        var marked = _sink.WrittenStates[0];
        Assert.Equal(Down, marked[(int)KeyCode.Control] & Down);
        Assert.Equal(0x01, marked['A']);
        Assert.Equal(_saved, _sink.WrittenStates[1]);

        var keyUp = _sink.Calls[8];
        Assert.Equal((long)_sink.Calls[4].LParam | 0xC0000000L, (long)keyUp.LParam);
        Assert.Equal(0, Bits(_sink.Calls[4].LParam, 29, 1));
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
    public void CleanupFailureAfterTheKeys_ThrowsKeyStateNotRestored(string failing)
    {
        if (failing == "restore")
            _sink.SetKeyStateResults[1] = false;
        else
            _sink.DetachResult = false;

        var refused = Assert.Throws<WindowInputException>(() => WindowInput.SendKeys(_window, "Ctrl+S"));

        Assert.Equal(WindowInputFailure.KeyStateNotRestored, refused.Reason);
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
        Assert.Equal(failing + 1, _sink.Calls.Count(c => c.Member == "RoundTripSlice"));
        Assert.Equal(
            [("Post", NativeConstants.WM_KEYUP), ("GetKeyState", 0u), ("SetKeyState", 0u), ("Attach", 0u)],
            _sink.Calls.TakeLast(4).Select(c => (c.Member, c.Message))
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
            _sink.CancelAfter(5, cancel);
            Assert.ThrowsAny<OperationCanceledException>(() => WindowInput.SendKeys(_window, "Ctrl+S", cancel.Token));
            Assert.Equal("Wait", _sink.Calls[5].Member);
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
        _sink.OnWait = () => _sink.Destroyed.UnionWith([Top, Edit]);

        var error = Assert.Throws<WindowInputException>(() => WindowInput.SendKeys(_window, "Ctrl+S"));

        Assert.Equal(WindowInputFailure.Destroyed, error.Reason);
        Assert.Equal([("SetKeyState", (nint)0), ("Attach", 0)], _sink.Calls.TakeLast(2).Select(c => (c.Member, c.WParam)));
        Assert.Equal(_saved, _sink.WrittenStates[^1]);
        Assert.Equal("unlock", _sink.KeyStateLocks[^1].Event);
    }

    [Fact]
    public void KeyStateLock_ExcludesAnotherSenderToAnyThread()
    {
        var sink = new WindowInputSink();
        var thread = (uint)Environment.ProcessId << 8;
        var first = sink.LockKeyState(thread, default);
        using var sameTaken = new ManualResetEventSlim();
        using var otherTaken = new ManualResetEventSlim();
        // Threads, not tasks: a lock is released by the thread that took it.
        var same = new Thread(() =>
        {
            using var second = sink.LockKeyState(thread, default);
            sameTaken.Set();
        });
        var other = new Thread(() =>
        {
            using var third = sink.LockKeyState(thread + 1, default);
            otherTaken.Set();
        });
        same.Start();
        other.Start();

        var takenWhileHeld = sameTaken.Wait(TimeSpan.FromMilliseconds(300)) || otherTaken.Wait(TimeSpan.FromMilliseconds(1));
        first.Dispose();

        Assert.False(takenWhileHeld);
        Assert.True(same.Join(TimeSpan.FromSeconds(5)));
        Assert.True(other.Join(TimeSpan.FromSeconds(5)));
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => sink.LockKeyState(thread, cancelled.Token));
    }

    [Fact]
    public void Combination_IsRefused_WhenTheTargetThreadsActiveWindowIsTheForeground()
    {
        _sink.ActiveWindow = 0x900;
        _sink.ForegroundWindowHandle = 0x900;

        var refused = Assert.Throws<WindowInputException>(() => WindowInput.SendKeys(_window, "Ctrl+S"));

        Assert.Equal(WindowInputFailure.SameThreadCombination, refused.Reason);
        Assert.Empty(_sink.Posts);
        Assert.DoesNotContain(_sink.Calls, c => c.Member == "Attach");
        Assert.Equal("unlock", _sink.KeyStateLocks[^1].Event);
    }

    [Fact]
    public void Combination_IsNotRefused_WhenThereIsNoForegroundWindow()
    {
        WindowInput.SendKeys(_window, "Ctrl+S");

        Assert.Contains(_sink.Calls, c => c.Member == "ActiveWindowOf" && c.WParam == 7);
        Assert.Equal([NativeConstants.WM_KEYDOWN, NativeConstants.WM_KEYUP], _sink.Posts.Select(p => p.Message));
    }

    [Fact]
    public void Combination_IsNotRefused_WhenTheActiveWindowIsNotTheForeground()
    {
        _sink.ActiveWindow = 0x900;
        _sink.ForegroundWindowHandle = 0x901;

        WindowInput.SendKeys(_window, "Ctrl+S");

        Assert.Equal([NativeConstants.WM_KEYDOWN, NativeConstants.WM_KEYUP], _sink.Posts.Select(p => p.Message));
    }

    [Fact]
    public void GuardRuns_AfterTheKeyStateLock()
    {
        WindowInput.SendKeys(_window, "Ctrl+S");

        var guard = _sink.Calls.FindIndex(c => c.Member == "ActiveWindowOf");
        var attach = _sink.Calls.FindIndex(c => c.Member == "Attach");
        Assert.Equal(("lock", 0), (_sink.KeyStateLocks[0].Event, _sink.KeyStateLocks[0].CallCount));
        Assert.InRange(guard, _sink.KeyStateLocks[0].CallCount, attach - 1);
    }

    [Fact]
    public void Restore_WritesBackOnlyTheMarkedModifiers()
    {
        var current = (byte[])_saved.Clone();
        current[(int)KeyCode.Control] = Down;
        current[(int)KeyCode.LControl] = Down;
        current[(int)KeyCode.CapsLock] = 0x01;
        current['A'] = 0x00;
        _sink.KeyStateReads[1] = current;

        WindowInput.SendKeys(_window, "Ctrl+S");

        var restored = _sink.WrittenStates[^1];
        Assert.Equal(0, restored[(int)KeyCode.Control]);
        Assert.Equal(0, restored[(int)KeyCode.LControl]);
        Assert.Equal(0x01, restored[(int)KeyCode.CapsLock]);
        Assert.Equal(0x00, restored['A']);
    }

    [Fact]
    public void TwoSenders_ToAttachedThreads_TakeTurns()
    {
        const nint Other = 0x300;
        _sink.Add(Other, 0, new AutoRect(300, 0, 500, 100));
        _sink.WindowThreads[Other] = 8;
        _sink.UseRealKeyStateLock = true;
        var first = Environment.CurrentManagedThreadId;
        using var firstHolds = new ManualResetEventSlim();
        _sink.OnWait = () =>
        {
            if (Environment.CurrentManagedThreadId != first || firstHolds.IsSet)
                return;
            firstHolds.Set();
            Thread.Sleep(300);
        };
        Exception? secondError = null;
        var second = new Thread(() =>
        {
            firstHolds.Wait(TimeSpan.FromSeconds(5));
            try
            {
                WindowInput.SendKeys(new WindowHandle(Other), "Ctrl+S");
            }
            catch (Exception error)
            {
                secondError = error;
            }
        });

        second.Start();
        WindowInput.SendKeys(_window, "Ctrl+S");
        Assert.True(second.Join(TimeSpan.FromSeconds(10)));

        Assert.Null(secondError);
        var calls = _sink.Calls.Select((c, i) => (c.Member, Thread: _sink.CallThreads[i])).ToList();
        var firstRestore = calls.FindLastIndex(c => c.Thread == first && c.Member == "SetKeyState");
        var secondSave = calls.FindIndex(c => c.Thread != first && c.Member == "GetKeyState");
        Assert.True(secondSave > firstRestore, $"second save at {secondSave}, first restore at {firstRestore}");
        Assert.Equal(_saved, _sink.WrittenStates[^1]);
    }

    [Fact]
    public void ActiveWindowOf_AThreadOfZero_IsNoWindow() => Assert.Equal(0, new WindowInputSink().ActiveWindowOf(0));

    [Fact]
    public void RoundTrip_ThrowsCanceled_WithinOneSlice()
    {
        using var cancel = new CancellationTokenSource();
        _sink.RoundTripSliceAnswers = i =>
        {
            if (i == 1)
                cancel.Cancel();
            return RoundTripAnswer.TimedOut;
        };

        Assert.ThrowsAny<OperationCanceledException>(() => _sink.RoundTrip(Edit, 2000, cancel.Token));

        // The slice that was running when the Stop came is the last one.
        Assert.Equal(2, Slices().Count());
        Assert.All(Slices(), s => Assert.InRange(s.Ms, 1, WindowInput.RoundTripSliceMilliseconds));
    }

    [Fact]
    public void RoundTrip_EndsAtOnce_OnAFailureThatIsNotATimeout()
    {
        _sink.RoundTripSliceAnswers = i => i == 0 ? RoundTripAnswer.Failed : RoundTripAnswer.TimedOut;

        Assert.False(_sink.RoundTrip(Edit, 2000, CancellationToken.None));

        Assert.Single(Slices());
    }

    [Fact]
    public void RoundTrip_TimedOutSlices_SpendTheBudget()
    {
        _sink.RoundTripSliceAnswers = _ => RoundTripAnswer.TimedOut;

        Assert.False(_sink.RoundTrip(Edit, 200, CancellationToken.None));

        Assert.Equal(200, Slices().Sum(s => s.Ms));
        Assert.All(Slices(), s => Assert.InRange(s.Ms, 1, WindowInput.RoundTripSliceMilliseconds));
    }

    [Fact]
    public void RoundTripSlice_OnADestroyedWindow_IsFailed()
    {
        nint handle;
        using (var window = new PumpedTestWindow(nameof(RoundTripSlice_OnADestroyedWindow_IsFailed)))
            handle = window.Handle;
        var clock = Stopwatch.StartNew();

        var answer = new WindowInputSink().RoundTripSlice(handle, 50);

        Assert.Equal(RoundTripAnswer.Failed, answer);
        Assert.True(clock.ElapsedMilliseconds < 50, $"{clock.ElapsedMilliseconds} ms");
    }

    [Fact]
    public void Detach_AfterTheWindowIsGone_UsesTheThreadRememberedAtTheAttach()
    {
        using var window = new PumpedTestWindow(nameof(Detach_AfterTheWindowIsGone_UsesTheThreadRememberedAtTheAttach));
        var sink = new WindowInputSink();
        Assert.True(sink.Attach(window.Handle, true));

        // Only the window goes: its thread keeps running its message loop until the test window is disposed.
        window.Close();
        Assert.True(new WindowHandle(window.Handle).WaitForClosed(5, TestContext.Current.CancellationToken));

        Assert.True(sink.Attach(window.Handle, false));
    }

    [Fact]
    public void RoundTrip_ToABusyWindow_IsAnsweredOnceTheWindowIsFree()
    {
        using var window = new PumpedTestWindow(nameof(RoundTrip_ToABusyWindow_IsAnsweredOnceTheWindowIsFree));
        using var busy = new ManualResetEventSlim();
        using var free = new ManualResetEventSlim();
        window.OnMessage = _ =>
        {
            busy.Set();
            return free.Wait(TimeSpan.FromSeconds(10));
        };
        NativeMethods.PostMessage(window.Handle, NativeConstants.WM_NULL, 0, 0);
        Assert.True(busy.Wait(TimeSpan.FromSeconds(10)));
        // Busy for four slices, 200 ms, as in any message that takes a while.
        var answers = new List<RoundTripAnswer>();
        var sink = new WatchedSink(answer =>
        {
            answers.Add(answer);
            if (answers.Count == 4)
                free.Set();
        });

        Assert.True(sink.RoundTrip(window.Handle, 2000, CancellationToken.None));

        Assert.All(answers.Take(4), answer => Assert.Equal(RoundTripAnswer.TimedOut, answer));
        Assert.Equal(RoundTripAnswer.Answered, answers[^1]);
    }

    [Fact]
    public void SecondRoundTripFails_RestoresAndDetaches()
    {
        _sink.RoundTripSliceAnswers = i => i == 1 ? RoundTripAnswer.Failed : null;

        var refused = Assert.Throws<WindowInputException>(() => WindowInput.SendKeys(_window, "Ctrl+S"));

        Assert.Equal(WindowInputFailure.KeysNotTaken, refused.Reason);
        Assert.Equal(2, Slices().Count());
        Assert.Equal(_saved, _sink.WrittenStates[^1]);
        var attaches = _sink.Calls.Where(c => c.Member == "Attach").ToList();
        Assert.Equal([(Top, (nint)1), (Top, (nint)0)], attaches.Select(c => (c.Hwnd, c.WParam)));
        Assert.Equal("Attach", _sink.Calls[^1].Member);
    }

    [Fact]
    public void SharedBudgetRunsOut_RestoresAndDetaches()
    {
        _sink.RoundTripSliceAnswers = _ => RoundTripAnswer.TimedOut;

        var refused = Assert.Throws<WindowInputException>(() => WindowInput.SendKeys(_window, "Ctrl+S"));

        Assert.Equal(WindowInputFailure.KeysNotTaken, refused.Reason);
        Assert.Equal(2000, Slices().Sum(s => s.Ms));
        Assert.Equal(_saved, _sink.WrittenStates[^1]);
        Assert.Equal([("Attach", (nint)0)], _sink.Calls.TakeLast(1).Select(c => (c.Member, c.WParam)));
    }

    [Fact]
    public void StopDuringHold_StillWaitsForTheKey_ThenRestores()
    {
        using var cancel = new CancellationTokenSource();
        _sink.CancelAfter(5, cancel);
        _sink.RoundTripAnswersAfterCancel(TimeSpan.FromMilliseconds(300));
        var clock = Stopwatch.StartNew();

        var stopped = Assert.ThrowsAny<OperationCanceledException>(() => WindowInput.SendKeys(_window, "Ctrl+S", cancel.Token));

        Assert.Equal("Wait", _sink.Calls[5].Member);
        Assert.True(clock.ElapsedMilliseconds >= 300, $"restored after {clock.ElapsedMilliseconds} ms");
        var lastSlice = _sink.Calls.FindLastIndex(c => c.Member == "RoundTripSlice");
        var restore = _sink.Calls.FindLastIndex(c => c.Member == "SetKeyState");
        Assert.True(lastSlice < restore, $"slice at {lastSlice}, restore at {restore}");
        Assert.False(stopped.Data.Contains(WindowInput.KeysNotTakenData));
        Assert.Equal(_saved, _sink.WrittenStates[^1]);
        Assert.Equal(("Attach", (nint)0), (_sink.Calls[^1].Member, _sink.Calls[^1].WParam));
    }

    [Fact]
    public void StopDuringHold_WaitsForBothRoundTrips_BeforeItRestores()
    {
        using var cancel = new CancellationTokenSource();
        _sink.CancelAfter(5, cancel);
        // A busy window answers the first trip before it has read the posted key, and the second after handling it.
        _sink.RoundTripSliceAnswers = i => i is 0 or 7 ? RoundTripAnswer.Answered : RoundTripAnswer.TimedOut;

        var stopped = Assert.ThrowsAny<OperationCanceledException>(() => WindowInput.SendKeys(_window, "Ctrl+S", cancel.Token));

        Assert.Equal("Wait", _sink.Calls[5].Member);
        Assert.Equal(8, Slices().Count());
        var secondAnswer = _sink.Calls.FindLastIndex(c => c.Member == "RoundTripSlice");
        var restore = _sink.Calls.FindLastIndex(c => c.Member == "SetKeyState");
        Assert.True(secondAnswer < restore, $"second answer at {secondAnswer}, restore at {restore}");
        Assert.False(stopped.Data.Contains(WindowInput.KeysNotTakenData));
        Assert.Equal(_saved, _sink.WrittenStates[^1]);
        Assert.Equal(("Attach", (nint)0), (_sink.Calls[^1].Member, _sink.Calls[^1].WParam));
    }

    [Fact]
    public void StopWait_IsSharedByBothRoundTrips()
    {
        using var cancel = new CancellationTokenSource();
        _sink.CancelAfter(5, cancel);
        _sink.RoundTripSliceAnswers = i => i == 5 ? RoundTripAnswer.Answered : RoundTripAnswer.TimedOut;

        var stopped = Assert.ThrowsAny<OperationCanceledException>(() => WindowInput.SendKeys(_window, "Ctrl+S", cancel.Token));

        Assert.Equal(true, stopped.Data[WindowInput.KeysNotTakenData]);
        // The first trip's five timed-out slices leave the second half of the wait at most.
        Assert.InRange(Slices().Skip(6).Sum(s => s.Ms), 1, WindowInput.StopWaitMilliseconds / 2);
        Assert.Equal(_saved, _sink.WrittenStates[^1]);
    }

    [Fact]
    public void StopWaitRunsOut_MarksKeysNotTaken()
    {
        using var cancel = new CancellationTokenSource();
        _sink.CancelAfter(5, cancel);
        _sink.RoundTripAnswersAfterCancel(Timeout.InfiniteTimeSpan);

        var stopped = Assert.ThrowsAny<OperationCanceledException>(() => WindowInput.SendKeys(_window, "Ctrl+S", cancel.Token));

        Assert.Equal(WindowInput.StopWaitMilliseconds, Slices().Sum(s => s.Ms));
        Assert.Equal(true, stopped.Data[WindowInput.KeysNotTakenData]);
        Assert.Equal(_saved, _sink.WrittenStates[^1]);
        Assert.Equal(("Attach", (nint)0), (_sink.Calls[^1].Member, _sink.Calls[^1].WParam));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void KeysThatCloseTheWindow_ThrowDestroyed(int failing)
    {
        _sink.OnWait = () => _sink.Destroyed.UnionWith([Top, Edit]);
        _sink.RoundTripResults[failing] = false;

        var refused = Assert.Throws<WindowInputException>(() => WindowInput.SendKeys(_window, "Ctrl+Q"));

        Assert.Equal(WindowInputFailure.Destroyed, refused.Reason);
        Assert.Equal(_saved, _sink.WrittenStates[^1]);
        Assert.Equal(("Attach", (nint)0), (_sink.Calls[^1].Member, _sink.Calls[^1].WParam));
    }

    // Ctrl+W on a tab: a control that is gone can receive nothing more, so no key arrives late without its modifier.
    [Theory]
    [InlineData("Ctrl+W", 0)]
    [InlineData("Ctrl+W", 1)]
    [InlineData("Ctrl+W", 2)]
    [InlineData("Enter", 2)]
    [InlineData("{Enter 1}", 2)]
    [InlineData("\"q\"", 0)]
    public void KeysThatCloseOnlyTheFocusedControl_AreTaken(string expression, int answered)
    {
        _sink.OnWait = () => _sink.Destroyed.Add(Edit);
        _sink.RoundTripSliceAnswers = i =>
        {
            if (i < answered)
                return RoundTripAnswer.Answered;
            _sink.Destroyed.Add(Edit);
            return i == answered ? RoundTripAnswer.Failed : RoundTripAnswer.Answered;
        };

        WindowInput.SendKeys(_window, expression);

        if (expression == "Ctrl+W")
            Assert.Equal(_saved, _sink.WrittenStates[^1]);
    }

    [Theory]
    [InlineData("Ctrl+W Ctrl+W")]
    [InlineData("Ctrl+W Enter")]
    [InlineData("Enter Enter")]
    [InlineData("{Enter 2}")]
    [InlineData("\"qq\"")]
    public void KeysAfterTheFocusedControlHasClosed_ThrowControlGone(string expression)
    {
        _sink.OnWait = () => _sink.Destroyed.Add(Edit);

        var refused = Assert.Throws<WindowInputException>(() => WindowInput.SendKeys(_window, expression));

        Assert.Equal(WindowInputFailure.ControlGone, refused.Reason);
        Assert.False(refused.Data.Contains(WindowInput.KeyStateNotRestoredData));
    }

    [Fact]
    public void StopDuringHold_OfKeysThatClosedOnlyTheFocusedControl_IsNotMarked()
    {
        using var cancel = new CancellationTokenSource();
        _sink.CancelAfter(5, cancel);
        _sink.OnWait = () => _sink.Destroyed.Add(Edit);
        _sink.RoundTripResults[0] = false;

        var stopped = Assert.ThrowsAny<OperationCanceledException>(() => WindowInput.SendKeys(_window, "Ctrl+W", cancel.Token));

        Assert.False(stopped.Data.Contains(WindowInput.KeysNotTakenData));
        Assert.Equal(_saved, _sink.WrittenStates[^1]);
    }

    [Theory]
    [InlineData("Ctrl+W", false)]
    [InlineData("Ctrl+W", true)]
    [InlineData("Enter", false)]
    public void KeysThatCloseOnlyTheFocusedControlOfARealWindow_AreTaken(string expression, bool stopped)
    {
        using var window = new PumpedTestWindow(
            nameof(KeysThatCloseOnlyTheFocusedControlOfARealWindow_AreTaken),
            childExStyle: 0
        );
        using var cancel = new CancellationTokenSource();
        WindowInputSink.Current = new WatchedSink(_ => { }) { Focus = window.ChildHandle };
        window.OnMessage = message =>
        {
            if (message != NativeConstants.WM_KEYDOWN)
                return true;
            NativeMethods.DestroyWindow(window.ChildHandle);
            if (stopped)
                cancel.Cancel();
            return true;
        };

        var error = Record.Exception(() => WindowInput.SendKeys(new WindowHandle(window.Handle), expression, cancel.Token));

        if (!stopped)
        {
            Assert.Null(error);
            return;
        }
        Assert.False(Assert.IsAssignableFrom<OperationCanceledException>(error).Data.Contains(WindowInput.KeysNotTakenData));
    }

    [Fact]
    public void StopDuringHold_OfKeysThatClosedTheWindow_IsNotMarked()
    {
        using var cancel = new CancellationTokenSource();
        _sink.CancelAfter(5, cancel);
        _sink.OnWait = () => _sink.Destroyed.UnionWith([Top, Edit]);
        _sink.RoundTripResults[0] = false;

        var stopped = Assert.ThrowsAny<OperationCanceledException>(() => WindowInput.SendKeys(_window, "Ctrl+Q", cancel.Token));

        Assert.False(stopped.Data.Contains(WindowInput.KeysNotTakenData));
        Assert.Equal(_saved, _sink.WrittenStates[^1]);
    }

    // Windows destroys the control with the focus before the window around it, so for a moment only the window is left.
    void CloseTheControlAndThenTheWindow() =>
        _sink.RoundTripSliceAnswers = i =>
        {
            _sink.Destroyed.Add(i == 0 ? Edit : Top);
            return RoundTripAnswer.Failed;
        };

    [Fact]
    public void KeysThatCloseTheWindow_FoundWhileItIsStillClosing_ThrowDestroyed()
    {
        CloseTheControlAndThenTheWindow();

        var refused = Assert.Throws<WindowInputException>(() => WindowInput.SendKeys(_window, "Ctrl+Q"));

        Assert.Equal(WindowInputFailure.Destroyed, refused.Reason);
        Assert.Equal([Edit, Top], Slices().Select(s => s.Hwnd));
        Assert.Equal(_saved, _sink.WrittenStates[^1]);
    }

    [Fact]
    public void StopDuringHold_FoundWhileTheWindowIsStillClosing_IsNotMarked()
    {
        using var cancel = new CancellationTokenSource();
        _sink.CancelAfter(5, cancel);
        CloseTheControlAndThenTheWindow();

        var stopped = Assert.ThrowsAny<OperationCanceledException>(() => WindowInput.SendKeys(_window, "Ctrl+Q", cancel.Token));

        Assert.False(stopped.Data.Contains(WindowInput.KeysNotTakenData));
        Assert.Equal(_saved, _sink.WrittenStates[^1]);
    }

    [Fact]
    public void TextThatClosesTheWindow_FoundWhileItIsStillClosing_ThrowsDestroyed()
    {
        CloseTheControlAndThenTheWindow();

        var refused = Assert.Throws<WindowInputException>(() => WindowInput.SendText(_window, "q"));

        Assert.Equal(WindowInputFailure.Destroyed, refused.Reason);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void KeysToAControl_ThatCloseItsWindowAfterTheHold_AreNotReportedAsNotTaken(bool stopped)
    {
        using var window = new PumpedTestWindow(
            nameof(KeysToAControl_ThatCloseItsWindowAfterTheHold_AreNotReportedAsNotTaken),
            childExStyle: 0
        );
        using var cancel = new CancellationTokenSource();
        using var asked = new ManualResetEventSlim();
        WindowInputSink.Current = new WatchedSink(_ => asked.Set()) { Focus = window.ChildHandle };
        window.OnMessage = message =>
        {
            if (message != NativeConstants.WM_KEYDOWN)
                return true;
            if (stopped)
                cancel.Cancel();
            // Closes while the second slice after the hold waits for the control, so that slice ends with the control.
            asked.Wait(TimeSpan.FromSeconds(10));
            Thread.Sleep(20);
            return false;
        };

        var error = Assert.ThrowsAny<Exception>(() =>
            WindowInput.SendKeys(new WindowHandle(window.Handle), "Ctrl+Q", cancel.Token)
        );

        if (stopped)
            Assert.IsAssignableFrom<OperationCanceledException>(error);
        else
            Assert.Equal(WindowInputFailure.Destroyed, Assert.IsType<WindowInputException>(error).Reason);
        Assert.False(error.Data.Contains(WindowInput.KeysNotTakenData));
        Assert.False(error.Data.Contains(WindowInput.KeyStateNotRestoredData));
    }

    [Fact]
    public void Detach_FromAThreadThatHasEnded_IsDone()
    {
        var sink = new WindowInputSink();
        nint handle;
        using (var window = new PumpedTestWindow(nameof(Detach_FromAThreadThatHasEnded_IsDone)))
        {
            handle = window.Handle;
            Assert.True(sink.Attach(handle, true));
        }

        Assert.True(sink.Attach(handle, false));
    }

    [Fact]
    public void Detach_FromALivingThreadThatWasNeverAttached_IsReportedAsFailed()
    {
        using var window = new PumpedTestWindow(nameof(Detach_FromALivingThreadThatWasNeverAttached_IsReportedAsFailed));

        Assert.False(new WindowInputSink().Attach(window.Handle, false));
    }

    [Fact]
    public void KeysThatEndTheWindowsThread_ThrowDestroyed_WithNoModifierLeftMarked()
    {
        WindowInputSink.Current = new WindowInputSink();
        using var window = new PumpedTestWindow(nameof(KeysThatEndTheWindowsThread_ThrowDestroyed_WithNoModifierLeftMarked));
        window.OnMessage = message => message != NativeConstants.WM_KEYDOWN;

        var refused = Assert.Throws<WindowInputException>(() => WindowInput.SendKeys(new WindowHandle(window.Handle), "Ctrl+Q"));

        Assert.Equal(WindowInputFailure.Destroyed, refused.Reason);
        Assert.False(refused.Data.Contains(WindowInput.KeyStateNotRestoredData));
    }

    [Theory]
    [InlineData("restore")]
    [InlineData("detach")]
    public void RestoreFailsDuringAnotherError_MarksTheErrorInFlight(string failing)
    {
        _sink.RoundTripResults[1] = false;
        if (failing == "restore")
            _sink.SetKeyStateResults[1] = false;
        else
            _sink.DetachResult = false;

        var refused = Assert.Throws<WindowInputException>(() => WindowInput.SendKeys(_window, "Ctrl+S"));

        Assert.Equal(WindowInputFailure.KeysNotTaken, refused.Reason);
        Assert.Equal(true, refused.Data[WindowInput.KeyStateNotRestoredData]);
    }

    [Fact]
    public void RestoreFails_WithNothingInFlight_ThrowsKeyStateNotRestored()
    {
        _sink.SetKeyStateResults[1] = false;

        var refused = Assert.Throws<WindowInputException>(() => WindowInput.SendKeys(_window, "Ctrl+S"));

        Assert.Equal(WindowInputFailure.KeyStateNotRestored, refused.Reason);
        Assert.Equal([NativeConstants.WM_KEYDOWN, NativeConstants.WM_KEYUP], _sink.Posts.Select(p => p.Message));
    }

    /// <summary>The real sink, telling what each slice of a round trip answered.</summary>
    sealed class WatchedSink(Action<RoundTripAnswer> onSlice) : WindowInputSink
    {
        /// <summary>The control that has the focus, or 0 to read the real one.</summary>
        public nint Focus { get; init; }

        public override nint FocusWindow(nint top) => Focus != 0 ? Focus : base.FocusWindow(top);

        public override RoundTripAnswer RoundTripSlice(nint hwnd, int timeoutMs)
        {
            var answer = base.RoundTripSlice(hwnd, timeoutMs);
            onSlice(answer);
            return answer;
        }
    }

    IEnumerable<(string Member, nint Hwnd, uint Message, nint WParam, nint LParam, int Ms)> Slices() =>
        _sink.Calls.Where(c => c.Member == "RoundTripSlice");

    static long Bits(nint value, int shift, int width) => ((long)value >> shift) & ((1L << width) - 1);
}
