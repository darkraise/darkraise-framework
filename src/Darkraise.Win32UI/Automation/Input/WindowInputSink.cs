using System.Runtime.InteropServices;
using Darkraise.Win32UI.Automation.Types;
using Darkraise.Win32UI.Automation.Windows;
using Darkraise.Win32UI.Core;

namespace Darkraise.Win32UI.Automation.Input;

/// <summary>
/// The single point through which <see cref="WindowInput"/> posts messages and reads window state.
/// </summary>
/// <remarks>
/// Tests replace <see cref="Current"/> with a recorder so posted input runs without a real window. The instance is
/// process-wide, so a test that replaces it must run with parallelization disabled.
/// </remarks>
internal class WindowInputSink
{
    internal static WindowInputSink Current { get; set; } = new();

    /// <summary>Posts a message; returns the Win32 error, or 0 on success.</summary>
    public virtual int Post(nint hwnd, uint message, nint wParam, nint lParam) =>
        NativeMethods.PostMessage(hwnd, message, wParam, lParam) ? 0 : Marshal.GetLastWin32Error();

    /// <summary>
    /// One <c>ChildWindowFromPointEx</c> step: the visible, enabled child of <paramref name="parent"/> at a point in
    /// its client coordinates, <paramref name="parent"/> itself when no child is there, or 0 outside it.
    /// </summary>
    public virtual nint ChildAt(nint parent, AutoPoint clientPoint) =>
        NativeMethods.ChildWindowFromPointEx(
            parent,
            new POINT(clientPoint.X, clientPoint.Y),
            NativeMethods.CWP_SKIPINVISIBLE | NativeMethods.CWP_SKIPDISABLED
        );

    public virtual uint ClassStyle(nint hwnd) => NativeMethods.GetClassLongW(hwnd, NativeMethods.GCL_STYLE);

    public virtual bool Exists(nint hwnd) => NativeMethods.IsWindow(hwnd);

    public virtual bool IsMinimized(nint hwnd) => NativeMethods.IsIconic(hwnd);

    public virtual bool IsHung(nint hwnd) => NativeMethods.IsHungAppWindow(hwnd);

    public virtual bool IsScaled(nint hwnd) => new WindowHandle(hwnd).IsDpiScaled;

    public virtual AutoRect ClientRectOnScreen(nint hwnd) => new WindowHandle(hwnd).ClientRectInScreen;

    /// <summary>The focus window of <paramref name="top"/>'s thread, or 0 when it has none.</summary>
    public virtual nint FocusWindow(nint top) => InputStateOf(NativeMethods.GetWindowThreadProcessId(top, out _))?.HwndFocus ?? 0;

    // Null for a thread that has ended or has no input queue; thread 0 reads the foreground thread.
    static GUITHREADINFO? InputStateOf(uint thread)
    {
        var info = new GUITHREADINFO { CbSize = (uint)Marshal.SizeOf<GUITHREADINFO>() };
        return NativeMethods.GetGUIThreadInfo(thread, ref info) ? info : null;
    }

    /// <summary>The parent of a child window, or the desktop or 0 for a top-level one (never its owner).</summary>
    public virtual nint Parent(nint hwnd) => NativeMethods.GetAncestor(hwnd, NativeMethods.GA_PARENT);

    [ThreadStatic]
    static uint _attachedThread;

    /// <summary>
    /// Attaches the calling thread's input to <paramref name="top"/>'s thread, or detaches it from the thread it last
    /// attached to.
    /// </summary>
    public virtual bool Attach(nint top, bool attach)
    {
        var current = NativeMethods.GetCurrentThreadId();
        if (!attach)
        {
            // The window may be gone by now (the keys can close it), so detach by the remembered thread, not the handle.
            var attached = _attachedThread != 0 ? _attachedThread : ThreadOf(top);
            _attachedThread = 0;
            // A thread that has ended has no input queue to detach from, and no key state where a modifier could stay down.
            return NativeMethods.AttachThreadInput(current, attached, false) || (attached != 0 && InputStateOf(attached) is null);
        }

        // A thread has no message queue until it calls a USER function, and AttachThreadInput fails without one.
        NativeMethods.PeekMessageW(out _, 0, 0, 0, NativeConstants.PM_NOREMOVE);
        var thread = ThreadOf(top);
        if (!NativeMethods.AttachThreadInput(current, thread, true))
            return false;
        _attachedThread = thread;
        return true;
    }

    /// <summary>
    /// The calling thread's 256-byte key state, shared with an attached thread, or null when it cannot be read.
    /// </summary>
    public virtual unsafe byte[]? GetKeyState()
    {
        var state = new byte[256];
        fixed (byte* pointer = state)
            return NativeMethods.GetKeyboardState(pointer) ? state : null;
    }

    public virtual unsafe bool SetKeyState(byte[] state)
    {
        fixed (byte* pointer = state)
            return NativeMethods.SetKeyboardState(pointer);
    }

    /// <summary>The thread of the foreground window, or 0 when there is none.</summary>
    public virtual uint ForegroundThread()
    {
        var foreground = NativeMethods.GetForegroundWindow();
        return foreground == 0 ? 0 : NativeMethods.GetWindowThreadProcessId(foreground, out _);
    }

    public virtual uint ThreadOf(nint hwnd) => NativeMethods.GetWindowThreadProcessId(hwnd, out _);

    /// <summary>
    /// The active window of <paramref name="thread"/>'s input queue, or 0 when it has none or cannot be read. Threads whose
    /// input queues are attached report the same window, so this sees a shared key state that thread ids do not.
    /// </summary>
    public virtual nint ActiveWindowOf(uint thread)
    {
        // 0 is the thread of a window that is gone.
        return thread == 0 ? 0 : InputStateOf(thread)?.HwndActive ?? 0;
    }

    /// <summary>The foreground window, or 0 when there is none.</summary>
    public virtual nint ForegroundWindow() => NativeMethods.GetForegroundWindow();

    /// <summary>
    /// Sends <c>WM_NULL</c> once and waits up to <paramref name="timeoutMs"/> for the window's thread to answer.
    /// </summary>
    public virtual RoundTripAnswer RoundTripSlice(nint hwnd, int timeoutMs)
    {
        var answered = NativeMethods.SendMessageTimeoutW(
            hwnd,
            NativeConstants.WM_NULL,
            0,
            0,
            NativeConstants.SMTO_ABORTIFHUNG,
            (uint)timeoutMs,
            out _
        );
        if (answered != 0)
            return RoundTripAnswer.Answered;
        return Marshal.GetLastPInvokeError() == ErrorTimeout ? RoundTripAnswer.TimedOut : RoundTripAnswer.Failed;
    }

    const int ErrorTimeout = 1460;

    /// <summary>
    /// Waits up to <paramref name="timeoutMs"/> for the window's thread to answer, in slices of at most
    /// <see cref="WindowInput.RoundTripSliceMilliseconds"/> so a cancellation is seen between them; false on a hung or
    /// gone window, at once, or when the time runs out.
    /// </summary>
    /// <remarks>
    /// Each slice asks anew. A window that is busy with another message answers the slice that finds it free again; one
    /// that spends more than a slice on <c>WM_NULL</c> itself would answer none, but no such application is known.
    /// </remarks>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public bool RoundTrip(nint hwnd, int timeoutMs, CancellationToken cancellationToken)
    {
        // Counted by the time each slice asked for, not the clock: a slice that answers ends the round trip anyway.
        for (var left = timeoutMs; left > 0; )
        {
            cancellationToken.ThrowIfCancellationRequested();
            var slice = Math.Min(WindowInput.RoundTripSliceMilliseconds, left);
            switch (RoundTripSlice(hwnd, slice))
            {
                case RoundTripAnswer.Answered:
                    return true;
                case RoundTripAnswer.Failed:
                    return false;
            }
            left -= slice;
        }
        return false;
    }

    public virtual void Wait(int ms, CancellationToken cancellationToken) => AutomationWait.Ms(ms, cancellationToken);

    /// <summary>
    /// Takes the session-wide key-state lock before <paramref name="thread"/>'s key state is marked, so two senders, in
    /// this process or another, never mark and restore a key state at once. Dispose the result on the calling thread to
    /// release it.
    /// </summary>
    /// <remarks>
    /// One lock for every thread: two threads whose input queues are attached share one key state, and their ids do not
    /// show it.
    /// </remarks>
    public virtual IDisposable LockKeyState(uint thread, CancellationToken cancellationToken)
    {
        var mutex = new Mutex(false, @"Local\Darkraise.WindowInput.KeyState");
        try
        {
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    if (mutex.WaitOne(50))
                        break;
                }
                // A sender that ended while holding it gives the lock to the next waiter.
                catch (AbandonedMutexException)
                {
                    break;
                }
            }
        }
        catch
        {
            mutex.Dispose();
            throw;
        }
        return new KeyStateLock(mutex);
    }

    sealed class KeyStateLock(Mutex mutex) : IDisposable
    {
        public void Dispose()
        {
            mutex.ReleaseMutex();
            mutex.Dispose();
        }
    }
}

/// <summary>How one slice of a round trip ended.</summary>
internal enum RoundTripAnswer
{
    /// <summary>The window's thread answered.</summary>
    Answered,

    /// <summary>The slice's timeout passed with no answer.</summary>
    TimedOut,

    /// <summary>The window is hung or gone, or the message could not be sent.</summary>
    Failed,
}
