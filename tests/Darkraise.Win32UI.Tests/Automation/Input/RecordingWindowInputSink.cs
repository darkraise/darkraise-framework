using Darkraise.Win32UI.Automation;
using Darkraise.Win32UI.Automation.Input;
using Darkraise.Win32UI.Automation.Types;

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

    /// <summary>The Win32 error <see cref="Post"/> answers, by the index of the post among all posts.</summary>
    public Dictionary<int, int> PostResults { get; } = [];

    public nint Focus { get; set; }

    /// <summary>The thread <see cref="ThreadOf"/> answers for every window.</summary>
    public uint TargetThread { get; set; } = 7;

    public uint ForegroundThreadId { get; set; } = 99;

    public bool AttachResult { get; set; } = true;

    public bool DetachResult { get; set; } = true;

    /// <summary>The state <see cref="GetKeyState"/> answers a copy of; null makes the read fail.</summary>
    public byte[]? KeyState { get; set; } = new byte[256];

    public bool SetKeyStateResult { get; set; } = true;

    /// <summary>Overrides <see cref="SetKeyStateResult"/> by the index of the write among all writes.</summary>
    public Dictionary<int, bool> SetKeyStateResults { get; } = [];

    /// <summary>A copy of every state passed to <see cref="SetKeyState"/>, in order.</summary>
    public List<byte[]> WrittenStates { get; } = [];

    /// <summary>What <see cref="RoundTrip"/> answers, by the index of the round trip among all round trips.</summary>
    public Dictionary<int, bool> RoundTripResults { get; } = [];

    int _roundTrips;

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
        Record(nameof(Post), hwnd, message, wParam, lParam, 0);
        return PostResults.GetValueOrDefault(_posts++);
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
        Record(nameof(GetKeyState), 0, 0, 0, 0, 0);
        return KeyState is null ? null : (byte[])KeyState.Clone();
    }

    public override bool SetKeyState(byte[] state)
    {
        Record(nameof(SetKeyState), 0, 0, 0, 0, 0);
        WrittenStates.Add((byte[])state.Clone());
        return SetKeyStateResults.GetValueOrDefault(WrittenStates.Count - 1, SetKeyStateResult);
    }

    public override uint ForegroundThread() => ForegroundThreadId;

    public override uint ThreadOf(nint hwnd) => TargetThread;

    public override bool RoundTrip(nint hwnd, int timeoutMs)
    {
        Record(nameof(RoundTrip), hwnd, 0, 0, 0, timeoutMs);
        return RoundTripResults.GetValueOrDefault(_roundTrips++, true);
    }

    public override void Wait(int ms, CancellationToken cancellationToken)
    {
        Record(nameof(Wait), 0, 0, 0, 0, ms);
        cancellationToken.ThrowIfCancellationRequested();
    }

    /// <summary>Each key-state lock taken and released, with the thread and the count of <see cref="Calls"/> then.</summary>
    public List<(string Event, uint Thread, int CallCount)> KeyStateLocks { get; } = [];

    public override IDisposable LockKeyState(uint thread, CancellationToken cancellationToken)
    {
        KeyStateLocks.Add(("lock", thread, Calls.Count));
        return new Released(() => KeyStateLocks.Add(("unlock", thread, Calls.Count)));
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
        Calls.Add((member, hwnd, message, wParam, lParam, ms));
        if (_cancel is { } cancel && cancel.CallIndex == Calls.Count - 1)
            cancel.Source.Cancel();
    }

    Node Find(nint hwnd) => _nodes.First(n => n.Handle == hwnd);

    static bool Contains(AutoRect rect, int x, int y) => x >= rect.Left && x < rect.Right && y >= rect.Top && y < rect.Bottom;
}
