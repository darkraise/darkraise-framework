using System.Runtime.InteropServices;

namespace Darkraise.Win32UI.Core;

/// <summary>
/// Base class for any Win32 window. Manages HWND lifecycle and WndProc routing.
/// </summary>
internal class NativeWindow : IDisposable
{
    private GCHandle _gcHandle;
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<IntPtr, NativeWindow> _instances = new();

    internal static bool TryDispatchNativeInput(in MSG message)
    {
        if (
            !_instances.TryGetValue(message.hwnd, out var instance)
            || instance is not Controls.ControlWindow { Owner: Controls.Window window }
        )
            return false;
        try
        {
            return window.TryDispatchNativeKey(in message);
        }
        catch (Exception error)
        {
            MessageLoop.HandleDispatchException(error);
            return true;
        }
    }

    public IntPtr Handle { get; private set; }
    public bool IsCreated => Handle != IntPtr.Zero;

    /// <summary>
    /// Armed once by the test suite's module initializer; the exception below carries the rationale. Two
    /// <c>CreateWindowExW</c> calls sit outside it on purpose: <see cref="MessageLoop"/>'s dispatcher is a
    /// message-only window (parent <c>HWND_MESSAGE</c>), which never reaches the desktop and so cannot become the
    /// ghost window this ban prevents, and the loop's own tests need a real one; <see cref="Controls.TextBox"/>'s
    /// native <c>EDIT</c> is a child of a window this class created, so the ban already stops it at that parent.
    /// </summary>
    internal static bool DisallowHandleCreation;

    /// <summary>
    /// Exempts the calling thread from <see cref="DisallowHandleCreation"/>: set only by a test that pumps its own
    /// UI thread, which is what the guard otherwise has no way to tell apart from an xUnit worker.
    /// </summary>
    [ThreadStatic]
    internal static bool AllowHandleCreationOnThisThread;

    public void CreateHandle(
        string className,
        string? text,
        uint style,
        uint exStyle,
        int x,
        int y,
        int width,
        int height,
        IntPtr parent,
        uint extraClassStyle = 0
    )
    {
        if (IsCreated)
            return;

        if (DisallowHandleCreation && !AllowHandleCreationOnThisThread)
            throw new InvalidOperationException(
                $"A test tried to create a real HWND ('{className}'). Real windows on xUnit worker threads have "
                    + "no message pump — they linger as unresponsive ghost windows and destabilize the parallel "
                    + "suite. Use the HWND-free seams (MarkOpenForTest, HwndFreeOpenForTest, *ForTest accessors), "
                    + "or verify on-screen behavior in the GUI harness instead."
            );

        var registeredClass = WindowClass.Register(className, extraClassStyle);
        _gcHandle = GCHandle.Alloc(this);

        Handle = NativeMethods.CreateWindowExW(
            exStyle,
            registeredClass,
            text ?? string.Empty,
            style,
            x,
            y,
            width,
            height,
            parent,
            IntPtr.Zero,
            NativeMethods.GetModuleHandle(null),
            GCHandle.ToIntPtr(_gcHandle)
        );

        if (Handle == IntPtr.Zero)
        {
            _gcHandle.Free();
            throw new InvalidOperationException("CreateWindowExW failed");
        }
        _instances[Handle] = this;
    }

    public void DestroyHandle()
    {
        if (!IsCreated)
            return;
        NativeMethods.DestroyWindow(Handle);
        Handle = IntPtr.Zero;
        if (_gcHandle.IsAllocated)
            _gcHandle.Free();
    }

    /// <summary>
    /// Called by WindowClass.SharedWndProc for every message routed to this window.
    /// </summary>
    internal IntPtr ProcessMessage(uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (msg == NativeConstants.WM_DESTROY)
            _instances.TryRemove(Handle, out _);
        var result = WndProc(msg, wParam, lParam);

        if (msg == NativeConstants.WM_DESTROY)
        {
            // Clear GWLP_USERDATA before freeing the GCHandle: WM_NCDESTROY (and any other
            // trailing message) still routes through SharedWndProc, which would otherwise
            // dereference the freed — possibly reused — handle slot.
            if (Handle != IntPtr.Zero)
                NativeMethods.SetWindowLongPtrW(Handle, GWLP_USERDATA, IntPtr.Zero);
            Handle = IntPtr.Zero;
            if (_gcHandle.IsAllocated)
                _gcHandle.Free();
        }

        return result;
    }

    private const int GWLP_USERDATA = -21;

    /// <summary>
    /// Override in derived classes (Control) to handle messages.
    /// </summary>
    protected virtual IntPtr WndProc(uint msg, IntPtr wParam, IntPtr lParam)
    {
        return NativeMethods.DefWindowProcW(Handle, msg, wParam, lParam);
    }

    public void Dispose()
    {
        DestroyHandle();
        GC.SuppressFinalize(this);
    }

    ~NativeWindow()
    {
        if (_gcHandle.IsAllocated)
            _gcHandle.Free();
    }
}
