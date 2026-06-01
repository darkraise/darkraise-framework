using System.Runtime.InteropServices;

namespace Darkraise.Win32UI.Core;

/// <summary>
/// Base class for any Win32 window. Manages HWND lifecycle and WndProc routing.
/// </summary>
internal class NativeWindow : IDisposable
{
    private GCHandle _gcHandle;

    public IntPtr Handle { get; private set; }
    public bool IsCreated => Handle != IntPtr.Zero;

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
        var result = WndProc(msg, wParam, lParam);

        if (msg == NativeConstants.WM_DESTROY)
        {
            Handle = IntPtr.Zero;
            if (_gcHandle.IsAllocated)
                _gcHandle.Free();
        }

        return result;
    }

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
