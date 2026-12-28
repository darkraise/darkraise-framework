using Darkraise.Win32UI.Automation;
using Darkraise.Win32UI.Automation.Input;
using Darkraise.Win32UI.Automation.Types;
using Darkraise.Win32UI.Core;

namespace Darkraise.Win32UI.Tests.Automation.Input;

/// <summary>
/// Replaces <see cref="WindowInputSink.Current"/> with a scripted window tree and records every post, wait, attach,
/// key-state read and write and round trip in one ordered list. <see cref="Dispose"/> restores the previous sink and
/// mouse and keyboard options. Use only from tests in the <c>"InputSink"</c> collection.
/// </summary>
internal sealed class RecordingWindowInputSink : WindowInputSink, IDisposable
{
    readonly WindowInputSink _previousSink;
    readonly MouseOptions _previousMouse;
    readonly KeyboardOptions _previousKeyboard;
    readonly List<Node> _nodes = [];
    int _posts;

    public RecordingWindowInputSink()
    {
        _previousSink = Current;
        _previousMouse = AutomationSettings.Mouse;
        _previousKeyboard = AutomationSettings.Keyboard;
        AutomationSettings.Mouse = new MouseOptions();
        AutomationSettings.Keyboard = new KeyboardOptions();
        Current = this;
    }

    public sealed record Node(nint Handle, nint Parent, AutoRect ClientOnScreen, uint ClassStyle, bool Visible, bool Enabled);

    public List<(string Member, nint Hwnd, uint Message, nint WParam, nint LParam, int Ms)> Calls { get; } = [];

    public IEnumerable<(string Member, nint Hwnd, uint Message, nint WParam, nint LParam, int Ms)> Posts =>
        Calls.Where(c => c.Member == nameof(Post));

    public HashSet<nint> Destroyed { get; } = [];
    public HashSet<nint> Minimized { get; } = [];
    public HashSet<nint> Hung { get; } = [];
    public HashSet<nint> Scaled { get; } = [];

    /// <summary>
    /// The Win32 error <see cref="Post"/> answers, by the index of the post among all posts. A post to a window in
    /// <see cref="Destroyed"/> answers the one of an invalid handle.
    /// </summary>
    public Dictionary<int, int> PostResults { get; } = [];

    public nint Focus { get; set; }

    /// <summary>The thread <see cref="ThreadOf"/> answers for every window.</summary>
    public uint TargetThread { get; set; } = 7;

    public uint ForegroundThreadId { get; set; } = 99;

    /// <summary>Overrides <see cref="TargetThread"/> for the windows it names.</summary>
    public Dictionary<nint, uint> WindowThreads { get; } = [];

    /// <summary>The window <see cref="ActiveWindowOf"/> answers for every thread.</summary>
    public nint ActiveWindow { get; set; }

    /// <summary>The window <see cref="ForegroundWindow"/> answers.</summary>
    public nint ForegroundWindowHandle { get; set; }

    /// <summary>Makes <see cref="LockKeyState"/> take the real session-wide lock, still recording its events.</summary>
    public bool UseRealKeyStateLock { get; set; }

    /// <summary>Runs on the calling thread after each <see cref="Wait"/> is recorded.</summary>
    public Action? OnWait { get; set; }

    /// <summary>The managed thread that made each entry of <see cref="Calls"/>, in the same order.</summary>
    public List<int> CallThreads { get; } = [];

    public bool AttachResult { get; set; } = true;

    public bool DetachResult { get; set; } = true;

    /// <summary>
    /// The state <see cref="GetKeyState"/> answers a copy of, replaced by each write that succeeds; null makes the read fail.
    /// </summary>
    public byte[]? KeyState { get; set; } = new byte[256];

    /// <summary>Overrides <see cref="KeyState"/> by the index of the read among all reads.</summary>
    public Dictionary<int, byte[]> KeyStateReads { get; } = [];

    int _keyStateReads;

    public bool SetKeyStateResult { get; set; } = true;

    /// <summary>Overrides <see cref="SetKeyStateResult"/> by the index of the write among all writes.</summary>
    public Dictionary<int, bool> SetKeyStateResults { get; } = [];

    /// <summary>A copy of every state passed to <see cref="SetKeyState"/>, in order.</summary>
    public List<byte[]> WrittenStates { get; } = [];

    /// <summary>
    /// Whether each round trip answers, by its index among all round trips: <c>false</c> makes its first slice answer
    /// <see cref="RoundTripAnswer.Failed"/>. A round trip ends on a slice that does not time out.
    /// </summary>
    public Dictionary<int, bool> RoundTripResults { get; } = [];

    /// <summary>
    /// What each <see cref="RoundTripSlice"/> answers, by its index among all slices; null falls back to
    /// <see cref="RoundTripResults"/>, then <see cref="RoundTripAnswer.Answered"/>. A timed-out slice waits its timeout.
    /// </summary>
    public Func<int, RoundTripAnswer?> RoundTripSliceAnswers { get; set; } = _ => null;

    /// <summary>
    /// Makes every slice time out until <paramref name="answerAt"/> has passed since the first slice after the
    /// <see cref="CancelAfter"/> source was cancelled, then answer; <see cref="Timeout.InfiniteTimeSpan"/> never answers.
    /// </summary>
    public void RoundTripAnswersAfterCancel(TimeSpan answerAt)
    {
        System.Diagnostics.Stopwatch? sinceCancel = null;
        RoundTripSliceAnswers = _ =>
        {
            if (_cancel?.Source.IsCancellationRequested != true)
                return RoundTripAnswer.TimedOut;
            sinceCancel ??= System.Diagnostics.Stopwatch.StartNew();
            return answerAt != Timeout.InfiniteTimeSpan && sinceCancel.Elapsed >= answerAt
                ? RoundTripAnswer.Answered
                : RoundTripAnswer.TimedOut;
        };
    }

    int _roundTrips;
    int _slices;
    bool _midRoundTrip;

    (int CallIndex, CancellationTokenSource Source)? _cancel;

    /// <summary>Cancels <paramref name="source"/> once the call at <paramref name="callIndex"/> has been recorded.</summary>
    public void CancelAfter(int callIndex, CancellationTokenSource source) => _cancel = (callIndex, source);

    public Node Add(
        nint handle,
        nint parent,
        AutoRect clientOnScreen,
        uint classStyle = 0,
        bool visible = true,
        bool enabled = true
    )
    {
        var node = new Node(handle, parent, clientOnScreen, classStyle, visible, enabled);
        _nodes.Add(node);
        return node;
    }

    public override int Post(nint hwnd, uint message, nint wParam, nint lParam)
    {
        lock (Calls)
        {
            Record(nameof(Post), hwnd, message, wParam, lParam, 0);
            return PostResults.GetValueOrDefault(
                _posts++,
                Destroyed.Contains(hwnd) ? NativeMethods.ERROR_INVALID_WINDOW_HANDLE : 0
            );
        }
    }

    public override nint ChildAt(nint parent, AutoPoint clientPoint)
    {
        var parentRect = Find(parent).ClientOnScreen;
        var x = parentRect.Left + clientPoint.X;
        var y = parentRect.Top + clientPoint.Y;
        if (!Contains(parentRect, x, y))
            return 0;
        var child = _nodes.FirstOrDefault(n => n.Parent == parent && n.Visible && n.Enabled && Contains(n.ClientOnScreen, x, y));
        return child?.Handle ?? parent;
    }

    public override uint ClassStyle(nint hwnd) => Find(hwnd).ClassStyle;

    public override bool Exists(nint hwnd) => _nodes.Any(n => n.Handle == hwnd) && !Destroyed.Contains(hwnd);

    public override bool IsMinimized(nint hwnd) => Minimized.Contains(hwnd);

    public override bool IsHung(nint hwnd) => Hung.Contains(hwnd);

    public override bool IsScaled(nint hwnd) => Scaled.Contains(hwnd);

    public override AutoRect ClientRectOnScreen(nint hwnd) => Find(hwnd).ClientOnScreen;

    public override nint FocusWindow(nint top) => Focus;

    public override nint Parent(nint hwnd) => _nodes.FirstOrDefault(n => n.Handle == hwnd)?.Parent ?? 0;

    public override bool Attach(nint top, bool attach)
    {
        Record(nameof(Attach), top, 0, attach ? 1 : 0, 0, 0);
        return attach ? AttachResult : DetachResult;
    }

    public override byte[]? GetKeyState()
    {
        lock (Calls)
        {
            Record(nameof(GetKeyState), 0, 0, 0, 0, 0);
            var state = KeyStateReads.GetValueOrDefault(_keyStateReads++) ?? KeyState;
            return state is null ? null : (byte[])state.Clone();
        }
    }

    public override bool SetKeyState(byte[] state)
    {
        lock (Calls)
        {
            Record(nameof(SetKeyState), 0, 0, 0, 0, 0);
            WrittenStates.Add((byte[])state.Clone());
            var written = SetKeyStateResults.GetValueOrDefault(WrittenStates.Count - 1, SetKeyStateResult);
            if (written)
                KeyState = WrittenStates[^1];
            return written;
        }
    }

    public override uint ForegroundThread() => ForegroundThreadId;

    public override uint ThreadOf(nint hwnd) => WindowThreads.GetValueOrDefault(hwnd, TargetThread);

    public override nint ActiveWindowOf(uint thread)
    {
        Record(nameof(ActiveWindowOf), 0, 0, (nint)thread, 0, 0);
        return ActiveWindow;
    }

    public override nint ForegroundWindow()
    {
        Record(nameof(ForegroundWindow), 0, 0, 0, 0, 0);
        return ForegroundWindowHandle;
    }

    public override RoundTripAnswer RoundTripSlice(nint hwnd, int timeoutMs)
    {
        RoundTripAnswer answer;
        lock (Calls)
        {
            var scripted = RoundTripSliceAnswers(_slices++);
            var failsHere = !_midRoundTrip && !RoundTripResults.GetValueOrDefault(_roundTrips, true);
            answer = scripted ?? (failsHere ? RoundTripAnswer.Failed : RoundTripAnswer.Answered);
            _midRoundTrip = answer == RoundTripAnswer.TimedOut;
            if (!_midRoundTrip)
                _roundTrips++;
            Record(nameof(RoundTripSlice), hwnd, 0, 0, 0, timeoutMs);
        }
        if (answer == RoundTripAnswer.TimedOut)
            Hold(timeoutMs);
        return answer;
    }

    // Thread.Sleep rounds up to the 15.6 ms timer tick, which would stretch a budget of many slices well past its length.
    static void Hold(int ms)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (clock.ElapsedMilliseconds < ms)
        {
            var left = ms - (int)clock.ElapsedMilliseconds;
            if (left > 20)
                Thread.Sleep(left - 20);
            else
                Thread.Yield();
        }
    }

    public override void Wait(int ms, CancellationToken cancellationToken)
    {
        Record(nameof(Wait), 0, 0, 0, 0, ms);
        OnWait?.Invoke();
        cancellationToken.ThrowIfCancellationRequested();
    }

    /// <summary>Each key-state lock taken and released, with the thread and the count of <see cref="Calls"/> then.</summary>
    public List<(string Event, uint Thread, int CallCount)> KeyStateLocks { get; } = [];

    public override IDisposable LockKeyState(uint thread, CancellationToken cancellationToken)
    {
        var held = UseRealKeyStateLock ? base.LockKeyState(thread, cancellationToken) : null;
        lock (Calls)
            KeyStateLocks.Add(("lock", thread, Calls.Count));
        return new Released(() =>
        {
            lock (Calls)
                KeyStateLocks.Add(("unlock", thread, Calls.Count));
            held?.Dispose();
        });
    }

    sealed class Released(Action release) : IDisposable
    {
        public void Dispose() => release();
    }

    public void Dispose()
    {
        Current = _previousSink;
        AutomationSettings.Mouse = _previousMouse;
        AutomationSettings.Keyboard = _previousKeyboard;
    }

    void Record(string member, nint hwnd, uint message, nint wParam, nint lParam, int ms)
    {
        lock (Calls)
        {
            Calls.Add((member, hwnd, message, wParam, lParam, ms));
            CallThreads.Add(Environment.CurrentManagedThreadId);
        }
        if (_cancel is { } cancel && cancel.CallIndex == Calls.Count - 1)
            cancel.Source.Cancel();
    }

    Node Find(nint hwnd) => _nodes.First(n => n.Handle == hwnd);

    static bool Contains(AutoRect rect, int x, int y) => x >= rect.Left && x < rect.Right && y >= rect.Top && y < rect.Bottom;
}
