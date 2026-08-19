using System.Runtime.InteropServices;

namespace Darkraise.Win32UI.Core;

internal static class WindowClass
{
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> _registeredClasses = [];
    private static readonly WndProcDelegate _sharedWndProc = SharedWndProc;

    private const int GWLP_USERDATA = -21;

    /// <summary>
    /// Register a window class by name. Returns the class name.
    /// Idempotent — registering the same name twice is a no-op.
    /// </summary>
    public static string Register(string className, uint extraClassStyle = 0)
    {
        if (_registeredClasses.ContainsKey(className))
            return className;

        unsafe
        {
            fixed (char* pClassName = className)
            {
                var wc = new WNDCLASSEXW
                {
                    cbSize = (uint)sizeof(WNDCLASSEXW),
                    style = NativeConstants.CS_DBLCLKS | extraClassStyle,
                    lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_sharedWndProc),
                    hInstance = NativeMethods.GetModuleHandle(null),
                    hCursor = NativeMethods.LoadCursorW(IntPtr.Zero, (IntPtr)NativeConstants.IDC_ARROW),
                    lpszClassName = (IntPtr)pClassName,
                };

                var atom = NativeMethods.RegisterClassExW(ref wc);
                if (atom == 0)
                    throw new InvalidOperationException($"RegisterClassExW failed for '{className}'");
            }
        }

        _registeredClasses.TryAdd(className, true);
        return className;
    }

    /// <summary>
    /// Shared WndProc — routes messages to the NativeWindow instance stored via GCHandle in GWLP_USERDATA,
    /// and handles WM_INVOKE for the MessageLoop dispatcher window.
    /// </summary>
    private static IntPtr SharedWndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        // Exception boundary: this is the only managed entry point from native message dispatch.
        // An exception unwinding through the native frame is undefined behavior (a hard process
        // abort under NativeAOT), so route it to the MessageLoop's handler instead and let
        // DefWindowProc supply default handling for the failed message.
        try
        {
            // Handle MessageLoop invoke dispatch before NativeWindow routing.
            // The dispatcher window is created without a NativeWindow, so GWLP_USERDATA is zero.
            if (msg == MessageLoop.WM_INVOKE)
            {
                MessageLoop.ProcessInvokeQueue();
                return IntPtr.Zero;
            }

            // The dispatcher window's continuation timer: resumes an invoke drain that yielded
            // its dispatch so input/paint could run. Scoped to that window and that timer id, so
            // per-control timers (FrameScheduler, Animate, ...) route to their windows untouched.
            if (
                msg == NativeConstants.WM_TIMER
                && hWnd == MessageLoop.DispatcherHwnd
                && wParam == MessageLoop.DrainContinueTimerId
            )
            {
                MessageLoop.ContinueDrain();
                return IntPtr.Zero;
            }

            // During WM_CREATE, extract the NativeWindow GCHandle from CREATESTRUCT.lpCreateParams
            if (msg == NativeConstants.WM_CREATE)
            {
                unsafe
                {
                    var cs = (CREATESTRUCT*)lParam;
                    if (cs->lpCreateParams != IntPtr.Zero)
                        NativeMethods.SetWindowLongPtrW(hWnd, GWLP_USERDATA, cs->lpCreateParams);
                }
            }

            // Retrieve NativeWindow from GWLP_USERDATA
            var userData = NativeMethods.GetWindowLongPtrW(hWnd, GWLP_USERDATA);
            if (userData != IntPtr.Zero)
            {
                var handle = GCHandle.FromIntPtr(userData);
                if (handle.IsAllocated && handle.Target is NativeWindow window)
                    return window.ProcessMessage(msg, wParam, lParam);
            }
        }
        catch (Exception ex)
        {
            MessageLoop.HandleDispatchException(ex);
        }

        return NativeMethods.DefWindowProcW(hWnd, msg, wParam, lParam);
    }
}
