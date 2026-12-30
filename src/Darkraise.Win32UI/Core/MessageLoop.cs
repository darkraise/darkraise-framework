using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.ExceptionServices;

namespace Darkraise.Win32UI.Core;

/// <summary>
/// Win32 message pump with UI thread marshaling support.
/// </summary>
/// <remarks>
/// Window-path state (this pump, window registration, capture, activation) belongs to the one UI thread.
/// Each control tree stays on the thread that built it. The process-wide registries an HWND-free control
/// path writes (bindings, view templates, toasts, banners and popovers, the host-surface generation) are
/// locked, so several such threads, a host's parallel tests among them, can build and dispose trees side by
/// side.
/// </remarks>
public static class MessageLoop
{
    private static readonly ConcurrentQueue<Action> _invokeQueue = new();
    private static IntPtr _dispatcherHwnd;
    private static int _uiThreadId;
    private static volatile bool _stopped;
    private static volatile bool _pumping;
    private static volatile bool _pumpPending;
    private static ExceptionDispatchInfo? _pendingDispatchException;

    internal const uint WM_INVOKE = NativeConstants.WM_APP + 1;

    // One 60Hz frame. Small enough that a flood of marshaled callbacks can never hold paint and
    // input hostage for longer than an animation frame per turn of the pump; large enough that the
    // ordinary case — a handful of quick callbacks per drain — completes in one slice exactly as it
    // did when the drain was unbounded.
    private static readonly long _drainBudgetTicks = Stopwatch.Frequency / 60;

    // Timer id on the dispatcher window used to resume a yielded drain. WM_TIMER is the
    // lowest-priority queued message, which is the point: the remainder of the queue runs AFTER
    // the input/paint the yield was taken for. Re-posting WM_INVOKE instead would not work —
    // posted messages outrank input and WM_PAINT in GetMessage's retrieval order, so the pump
    // would take the re-post straight back and never actually paint. 0x4452 is FrameScheduler's.
    internal const int DrainContinueTimerId = 0x4451;

    // True from "budget exhausted, continuation timer set" until that timer fires. While set,
    // WM_INVOKE dispatches are no-ops: every BeginInvoke posts its own WM_INVOKE, so a burst
    // leaves a tail of stale ones that would otherwise each start a new slice ahead of the very
    // paint/input the yield exists to let through. Touched on the UI thread only.
    private static bool _drainYielded;

    // Test seam: replaces the "can a continuation actually be scheduled?" decision, which needs a
    // live pump and a dispatcher window, so headless tests can drive the slicing loop by calling
    // ProcessInvokeQueue/ContinueDrain directly. Null in production.
    internal static Func<bool>? DrainYieldHookForTest;

    /// <summary>
    /// Raised when an exception escapes UI-thread dispatch (window message handlers, paint,
    /// layout, or marshaled callbacks). Set <see cref="DispatchExceptionEventArgs.Handled"/>
    /// to swallow it and continue; otherwise the loop exits and <see cref="Run"/> rethrows.
    /// </summary>
    public static event EventHandler<DispatchExceptionEventArgs>? UnhandledDispatchException;

    /// <summary>
    /// Raised on the UI thread after each message <see cref="Run"/> dispatched, with the message and the
    /// <see cref="Stopwatch"/> timestamps around its dispatch: how long the thread was away from the pump, and for
    /// what. For measuring; a pump nobody subscribes to reads no timestamp. A nested pump (a menu, a native dialog)
    /// counts as one dispatch.
    /// </summary>
    public static event Action<uint, long, long>? Dispatched;

    /// <summary>
    /// Initialize the message loop's dispatcher window (called during app startup).
    /// Idempotent; a second call on the same thread is a no-op, and calling again after the
    /// pump stopped, or after the UI thread exited, re-arms marshaling for the calling thread.
    /// </summary>
    internal static void Initialize()
    {
        // 32-bit user32.dll does not export SetWindowLongPtrW/GetWindowLongPtrW (they are
        // macros over SetWindowLongW on x86), so the first window would crash deep in
        // marshaling. Fail fast with an actionable message instead.
        if (IntPtr.Size == 4)
            throw new PlatformNotSupportedException(
                "Darkraise.Win32UI requires a 64-bit process (x64 or ARM64). Remove PlatformTarget=x86 / Prefer32Bit from the application project."
            );

        // A thread's windows are destroyed when it exits, so a dead dispatcher window means a dead UI thread. Windows may
        // already have reused that HWND for another thread's window, so a live one counts only when this thread owns it.
        if (IsInitialized && !_stopped && IsLiveWindow(_dispatcherHwnd) && OwnedByCallingThread(_dispatcherHwnd))
            return;

        _uiThreadId = Environment.CurrentManagedThreadId;
        _stopped = false;
        // Nothing has promised a pump yet; DarkraiseApplication declares one right after this.
        // Reset here so a re-initialize after a stopped pump does not inherit the old promise.
        _pumpPending = false;

        SynchronizationContext.SetSynchronizationContext(new Win32UISynchronizationContext());

        // Posted messages go to the window's own thread; one owned by another thread is abandoned, as a
        // window cannot be destroyed from outside its thread.
        if (_dispatcherHwnd != IntPtr.Zero && OwnedByCallingThread(_dispatcherHwnd))
            return;

        NativeMethods.SetProcessDpiAwarenessContext(NativeConstants.DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);

        // Create a message-only window (parent HWND_MESSAGE, same pattern as TrayIcon) for
        // receiving WM_INVOKE. With a zero parent this was a real top-level window: invisible,
        // but enumerable, DWM-tracked, and leaked for the process lifetime — one stray
        // "not responding" window per test host. Message-only windows receive posted/sent
        // messages (all the dispatcher needs) but never appear on the desktop. Note they also
        // never receive broadcasts (WM_SETTINGCHANGE etc.) — the dispatcher never handled any.
        var className = WindowClass.Register("DarkraiseMessageLoop");
        _dispatcherHwnd = NativeMethods.CreateWindowExW(
            0,
            className,
            string.Empty,
            0,
            0,
            0,
            0,
            0,
            NativeConstants.HWND_MESSAGE,
            IntPtr.Zero,
            NativeMethods.GetModuleHandle(null),
            IntPtr.Zero
        );
    }

    internal static Func<IntPtr, bool>? IsWindowForTest;
    internal static Func<IntPtr, uint>? WindowThreadForTest;

    private static bool IsLiveWindow(IntPtr hwnd) => IsWindowForTest?.Invoke(hwnd) ?? NativeMethods.IsWindow(hwnd);

    private static bool OwnedByCallingThread(IntPtr hwnd) =>
        (WindowThreadForTest?.Invoke(hwnd) ?? NativeMethods.GetWindowThreadProcessId(hwnd, out _))
        == NativeMethods.GetCurrentThreadId();

    // Test seam: clears the UI-thread id and the stopped flag, which nothing in production can do, so a
    // test of the Initialize lifecycle holds whichever test ran before it. The dispatcher HWND and the
    // calling thread's SynchronizationContext survive: the next Initialize reuses the HWND and installs a
    // new context, so this is not a return to the never-initialized state.
    internal static void ResetForTest()
    {
        _uiThreadId = 0;
        _stopped = false;
    }

    /// <summary>
    /// Run the message pump (blocks until WM_QUIT). Returns the exit code passed to
    /// <see cref="Exit(int)"/> / carried by WM_QUIT.
    /// </summary>
    public static int Run()
    {
        _pumping = true;
        _pumpPending = false;
        int exitCode = 0;
        while (true)
        {
            var result = NativeMethods.GetMessage(out var msg, IntPtr.Zero, 0, 0);
            if (result <= 0)
            {
                if (result == 0)
                    exitCode = (int)msg.wParam;
                break;
            }

            var dispatched = Dispatched;
            long dispatchStart = dispatched is null ? 0 : Stopwatch.GetTimestamp();
            UiThreadWatchdog.BeginDispatch(msg.message);
            try
            {
                HandleMessageInline(in msg);
            }
            finally
            {
                UiThreadWatchdog.EndDispatch();
            }

            dispatched?.Invoke(msg.message, dispatchStart, Stopwatch.GetTimestamp());
        }

        NotifyStopped();
        RethrowPendingDispatchException();
        return exitCode;
    }

    internal static void HandleMessageInline(in MSG msg)
    {
        if (msg.message is >= NativeConstants.WM_KEYDOWN and <= 0x109 && Controls.Window.DrivenKeyState is not null)
            Controls.Window.ApplyDrivenKeys();
        if (NativeWindow.TryDispatchNativeInput(in msg))
            return;

        // Ctrl+A "Select All" for EDIT controls — the single-line EDIT doesn't
        // handle this natively. Intercept before dispatch and send EM_SETSEL.
        if (msg.message == NativeConstants.WM_KEYDOWN && InputState.IsSelectAll((int)msg.wParam))
        {
            if (Controls.TextBox.SelectAllInEdit(msg.hwnd, msg.message, msg.wParam, msg.lParam))
                return;
            // Check if the target is an EDIT control
            var className = new char[8];
            unsafe
            {
                fixed (char* p = className)
                {
                    if (
                        NativeMethods.GetClassNameW(msg.hwnd, (IntPtr)p, 8) > 0
                        && new string(p).StartsWith("Edit", StringComparison.OrdinalIgnoreCase)
                    )
                    {
                        NativeMethods.SendMessage(msg.hwnd, NativeConstants.EM_SETSEL, IntPtr.Zero, (IntPtr)(-1));
                        return; // consumed — don't dispatch
                    }
                }
            }
        }

        NativeMethods.TranslateMessage(in msg);
        NativeMethods.DispatchMessageW(in msg);
    }

    /// <summary>
    /// Post work to the UI thread (non-blocking).
    /// </summary>
    public static void BeginInvoke(Action action)
    {
        _invokeQueue.Enqueue(action);
        if (_dispatcherHwnd != IntPtr.Zero)
            NativeMethods.PostMessage(_dispatcherHwnd, WM_INVOKE, IntPtr.Zero, IntPtr.Zero);
    }

    /// <summary>
    /// Post work to the UI thread and wait for completion (blocking).
    /// </summary>
    public static void Invoke(Action action)
    {
        if (CheckAccess())
        {
            action();
            return;
        }

        if (!IsInitialized || _stopped)
            throw new InvalidOperationException(
                "MessageLoop is not running: cross-thread Invoke would deadlock because no UI thread is pumping messages."
            );

        using var done = new ManualResetEventSlim(false);
        Exception? captured = null;
        BeginInvoke(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                captured = ex;
            }
            finally
            {
                try
                {
                    done.Set();
                }
                catch (ObjectDisposedException)
                {
                    // The waiter already gave up on a stopped pump and disposed the handle.
                    // A later drain must not turn that into a fatal dispatch exception.
                }
            }
        });

        // The pump can exit between the running-check above and this wait. Poll so that
        // a shutdown in that window fails fast instead of blocking forever; nested/modal
        // pumps still drain WM_INVOKE, so only an actual stop aborts here.
        //
        // PumpPending is what separates "has not started yet" from "already stopped" — IsRunning
        // alone reads false for both. During application startup (Initialize -> ... -> Run) the
        // work IS deliverable: its WM_INVOKE is posted and drains the moment the pump starts, so
        // aborting there killed queued work that would have run. A host that never promises a pump
        // (headless harnesses, unit tests) still fails fast on the first poll, as before.
        while (!done.Wait(250))
        {
            if (!IsRunning && !_pumpPending)
            {
                throw new InvalidOperationException(
                    "MessageLoop stopped before the queued work could run: cross-thread Invoke would hang."
                );
            }
        }

        if (captured is not null)
            throw new AggregateException(captured);
    }

    /// <summary>
    /// Returns true if the message loop has been initialized.
    /// </summary>
    public static bool IsInitialized => _uiThreadId != 0;

    /// <summary>
    /// Returns true while the message pump is actually running. Marshaling helpers should
    /// queue work only when this is true — before <see cref="Run"/> (and after it exits)
    /// queued work would never drain.
    /// </summary>
    public static bool IsRunning => _pumping && !_stopped;

    /// <summary>
    /// Declares that this host will call <see cref="Run"/> once startup finishes, so blocking
    /// marshalers can tell the pre-pump window apart from a pump that has already exited. Cleared
    /// by <see cref="Initialize"/>, by <see cref="NotifyStopped"/>, and by
    /// <see cref="NotifyPumpAbandoned"/> for a host that bails out before ever pumping.
    /// </summary>
    internal static void NotifyPumpPending() => _pumpPending = true;

    /// <summary>
    /// Withdraws the promise made by <see cref="NotifyPumpPending"/> — the host is returning
    /// without ever running the pump, so queued cross-thread work must stop waiting for it.
    /// </summary>
    internal static void NotifyPumpAbandoned() => _pumpPending = false;

    /// <summary>True between <see cref="NotifyPumpPending"/> and the pump actually starting.</summary>
    internal static bool IsPumpPending => _pumpPending;

    /// <summary>
    /// Returns true if called from the UI thread.
    /// </summary>
    public static bool CheckAccess() => Environment.CurrentManagedThreadId == _uiThreadId;

    /// <summary>
    /// Executes queued invoke actions in FIFO order. Called by SharedWndProc on WM_INVOKE.
    /// Bounded per dispatch: once a slice has spent its one-frame budget, the remainder is
    /// deferred to a low-priority timer on the dispatcher window so the pump can service input
    /// and paint in between — the previous unbounded drain froze the window for the length of
    /// whatever burst was queued. Every action still runs exactly once, in order; a slice always
    /// makes progress (the budget is checked after an action, never before the first). Without a
    /// running pump (headless callers, tests) nothing would ever service a deferral, so the drain
    /// stays fully synchronous: post-then-drain-once still runs everything.
    /// </summary>
    internal static void ProcessInvokeQueue()
    {
        if (_drainYielded)
            return; // stale WM_INVOKE during a yield: the continuation timer owns the remainder

        // Names this drain in stall reports: every freeze this queue has caused logged
        // "activity=?", leaving the log unable to say WHAT was blocking the pump.
        using var activity = UiThreadWatchdog.Activity("invoke-drain");

        long sliceStart = Stopwatch.GetTimestamp();
        while (_invokeQueue.TryDequeue(out var action))
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                if (!HandleDispatchException(ex))
                    return; // fatal: the loop is exiting, drop the rest of the queue
            }

            if (!_invokeQueue.IsEmpty && Stopwatch.GetTimestamp() - sliceStart >= _drainBudgetTicks && TryYieldDrain())
                return;
        }
    }

    /// <summary>
    /// Tries to hand the rest of the queue to a scheduled continuation so this dispatch can
    /// return. False means "keep draining inline": there is no pump to service a continuation,
    /// or the timer could not be created — a slow drain is recoverable, stranded work is not.
    /// </summary>
    private static bool TryYieldDrain()
    {
        if (DrainYieldHookForTest is { } hook)
        {
            if (!hook())
                return false;
            _drainYielded = true;
            return true;
        }

        if (!IsRunning || _dispatcherHwnd == IntPtr.Zero)
            return false;

        if (NativeMethods.SetTimer(_dispatcherHwnd, DrainContinueTimerId, 0, IntPtr.Zero) == IntPtr.Zero)
            return false;

        _drainYielded = true;
        return true;
    }

    /// <summary>
    /// Resumes a yielded drain. Called by SharedWndProc when the continuation timer fires (and
    /// by tests standing in for it). Harmless when nothing was yielded.
    /// </summary>
    internal static void ContinueDrain()
    {
        if (_dispatcherHwnd != IntPtr.Zero)
            NativeMethods.KillTimer(_dispatcherHwnd, DrainContinueTimerId);
        _drainYielded = false;
        ProcessInvokeQueue();
    }

    /// <summary>The dispatcher window, so SharedWndProc can scope its WM_TIMER handling to it.</summary>
    internal static IntPtr DispatcherHwnd => _dispatcherHwnd;

    /// <summary>
    /// Routes an exception that escaped UI-thread dispatch through
    /// <see cref="UnhandledDispatchException"/>. Returns true if a subscriber handled it.
    /// Unhandled exceptions are stored for rethrow out of <see cref="Run"/> and the loop
    /// is asked to exit — never unwound through the native WndProc boundary, which would
    /// be a process abort under NativeAOT.
    /// </summary>
    internal static bool HandleDispatchException(Exception exception)
    {
        var args = new DispatchExceptionEventArgs(exception);
        try
        {
            UnhandledDispatchException?.Invoke(null, args);
        }
        catch
        {
            // A throwing handler must not mask the original exception.
        }

        if (args.Handled)
            return true;

        _pendingDispatchException ??= ExceptionDispatchInfo.Capture(exception);
        Exit();
        return false;
    }

    /// <summary>
    /// Rethrows (once) the exception that shut the loop down. Called by <see cref="Run"/>.
    /// </summary>
    internal static void RethrowPendingDispatchException()
    {
        var pending = _pendingDispatchException;
        _pendingDispatchException = null;
        pending?.Throw();
    }

    /// <summary>
    /// Marks the pump as stopped so later cross-thread marshaling fails fast instead of
    /// deadlocking. Called when <see cref="Run"/> returns.
    /// </summary>
    internal static void NotifyStopped()
    {
        _stopped = true;
        _pumping = false;
        _pumpPending = false;
        // A yield latched while the pump was alive would strand the queue for good now that its
        // continuation timer has nobody to dispatch it; direct ProcessInvokeQueue callers (the
        // re-initialize path, headless harnesses) must find the drain unlatched.
        if (_drainYielded)
        {
            _drainYielded = false;
            if (_dispatcherHwnd != IntPtr.Zero)
                NativeMethods.KillTimer(_dispatcherHwnd, DrainContinueTimerId);
        }
    }

    /// <summary>
    /// Exit the message loop.
    /// </summary>
    public static void Exit() => Exit(0);

    /// <summary>
    /// Exit the message loop with an exit code, returned by <see cref="Run"/>.
    /// </summary>
    public static void Exit(int exitCode) => NativeMethods.PostQuitMessage(exitCode);
}
