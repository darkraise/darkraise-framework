using System.Collections.Concurrent;

namespace Darkraise.Win32UI.Core;

/// <summary>
/// Win32 message pump with UI thread marshaling support.
/// </summary>
public static class MessageLoop
{
    private static readonly ConcurrentQueue<Action> _invokeQueue = new();
    private static IntPtr _dispatcherHwnd;
    private static int _uiThreadId;

    internal const uint WM_INVOKE = NativeConstants.WM_APP + 1;

    /// <summary>
    /// Initialize the message loop's dispatcher window (called during app startup).
    /// </summary>
    internal static void Initialize()
    {
        _uiThreadId = Environment.CurrentManagedThreadId;

        NativeMethods.SetProcessDpiAwarenessContext(NativeConstants.DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);

        // Create a hidden window for receiving WM_INVOKE messages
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
            IntPtr.Zero,
            IntPtr.Zero,
            NativeMethods.GetModuleHandle(null),
            IntPtr.Zero
        );
    }

    /// <summary>
    /// Run the message pump (blocks until WM_QUIT).
    /// </summary>
    public static void Run()
    {
        while (NativeMethods.GetMessage(out var msg, IntPtr.Zero, 0, 0) > 0)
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
                            continue; // consumed — don't dispatch
                        }
                    }
                }
            }

            NativeMethods.TranslateMessage(in msg);
            NativeMethods.DispatchMessageW(in msg);
        }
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
                System.Diagnostics.Debug.WriteLine($"MessageLoop invoke error: {ex}");
            }
        }
    }

    /// <summary>
    /// Exit the message loop.
    /// </summary>
    public static void Exit() => NativeMethods.PostQuitMessage(0);
}
