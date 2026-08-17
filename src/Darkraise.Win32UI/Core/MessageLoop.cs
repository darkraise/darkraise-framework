using System.Collections.Concurrent;
using System.Runtime.ExceptionServices;

namespace Darkraise.Win32UI.Core;

/// <summary>
/// Win32 message pump with UI thread marshaling support.
/// </summary>
public static class MessageLoop
{
    private static readonly ConcurrentQueue<Action> _invokeQueue = new();
    private static IntPtr _dispatcherHwnd;
    private static int _uiThreadId;
    private static volatile bool _stopped;
    private static volatile bool _pumping;
    private static ExceptionDispatchInfo? _pendingDispatchException;

    internal const uint WM_INVOKE = NativeConstants.WM_APP + 1;

    /// <summary>
    /// Raised when an exception escapes UI-thread dispatch (window message handlers, paint,
    /// layout, or marshaled callbacks). Set <see cref="DispatchExceptionEventArgs.Handled"/>
    /// to swallow it and continue; otherwise the loop exits and <see cref="Run"/> rethrows.
    /// </summary>
    public static event EventHandler<DispatchExceptionEventArgs>? UnhandledDispatchException;

    /// <summary>
    /// Initialize the message loop's dispatcher window (called during app startup).
    /// Idempotent; a second call on the same thread is a no-op, and calling again after the
    /// pump stopped re-arms marshaling for the calling thread.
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

        if (IsInitialized && !_stopped)
            return;

        _uiThreadId = Environment.CurrentManagedThreadId;
        _stopped = false;

        SynchronizationContext.SetSynchronizationContext(new Win32UISynchronizationContext());

        if (_dispatcherHwnd != IntPtr.Zero)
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

    /// <summary>
    /// Run the message pump (blocks until WM_QUIT). Returns the exit code passed to
    /// <see cref="Exit(int)"/> / carried by WM_QUIT.
    /// </summary>
    public static int Run()
    {
        _pumping = true;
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

            UiThreadWatchdog.BeginDispatch(msg.message);
            try
            {
                HandleMessageInline(in msg);
            }
            finally
            {
                UiThreadWatchdog.EndDispatch();
            }
        }

        NotifyStopped();
        RethrowPendingDispatchException();
        return exitCode;
    }

    private static void HandleMessageInline(in MSG msg)
    {
        // Ctrl+A "Select All" for EDIT controls — the single-line EDIT doesn't
        // handle this natively. Intercept before dispatch and send EM_SETSEL.
        if (
            msg.message == NativeConstants.WM_KEYDOWN
            && (int)msg.wParam == 0x41 // VK_A
            && (NativeMethods.GetKeyState(0x11) & 0x8000) != 0
        ) // VK_CONTROL held
        {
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
                done.Set();
            }
        });
        done.Wait();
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
    /// Returns true if called from the UI thread.
    /// </summary>
    public static bool CheckAccess() => Environment.CurrentManagedThreadId == _uiThreadId;

    /// <summary>
    /// Drains and executes all queued invoke actions. Called by SharedWndProc on WM_INVOKE.
    /// </summary>
    internal static void ProcessInvokeQueue()
    {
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
        }
    }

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
