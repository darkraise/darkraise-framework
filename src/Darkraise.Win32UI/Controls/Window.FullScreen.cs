namespace Darkraise.Win32UI.Controls;

using System.Runtime.InteropServices;
using Darkraise.Win32UI.Core;

public partial class Window
{
    // WINDOWPLACEMENT as Windows takes it: without the device rectangle that the declaration ends with.
    private const uint PlacementLength = 44;

    private bool _isFullScreen;
    private bool _hidesTitleBar;
    private (WINDOWPLACEMENT Placement, IntPtr Style)? _beforeFullScreen;

    /// <summary>
    /// Whether the window covers its whole monitor, the taskbar included, without a frame and without its
    /// <see cref="TitleBar"/>. Turning it off brings back the size, the place and the maximized state it had. The host
    /// offers a key that leads back (F11, Escape), since no caption button does.
    /// </summary>
    public bool IsFullScreen
    {
        get => _isFullScreen;
        set
        {
            if (_isFullScreen == value)
                return;
            _isFullScreen = value;
            if (_titleBar is { } bar)
            {
                if (value)
                    _hidesTitleBar = bar.Visible;
                if (_hidesTitleBar)
                    bar.Visible = !value;
            }
            if (Handle == IntPtr.Zero)
                return;
            if (value)
                CoverMonitor();
            else
                LeaveMonitor();
            FullScreenChanged?.Invoke(value);
            PerformLayout();
            InvalidateVisual();
        }
    }

    /// <summary>Raised when <see cref="IsFullScreen"/> changed on a window that is realized, with the new value.</summary>
    public event Action<bool>? FullScreenChanged;

    private void CoverMonitor()
    {
        var placement = new WINDOWPLACEMENT { Length = PlacementLength };
        var info = new MONITORINFO { cbSize = (uint)Marshal.SizeOf<MONITORINFO>() };
        IntPtr monitor = NativeMethods.MonitorFromWindow(Handle, NativeConstants.MONITOR_DEFAULTTONEAREST);
        if (!NativeMethods.GetWindowPlacement(Handle, ref placement) || !NativeMethods.GetMonitorInfo(monitor, ref info))
            return;
        IntPtr style = NativeMethods.GetWindowLongPtrW(Handle, NativeConstants.GWL_STYLE);
        _beforeFullScreen = (placement, style);
        long frameless = style.ToInt64() & ~(long)(NativeConstants.WS_CAPTION | NativeConstants.WS_THICKFRAME);
        NativeMethods.SetWindowLongPtrW(Handle, NativeConstants.GWL_STYLE, (IntPtr)frameless);
        NativeMethods.SetWindowPos(
            Handle,
            NativeConstants.HWND_TOP,
            info.rcMonitor.Left,
            info.rcMonitor.Top,
            info.rcMonitor.Width,
            info.rcMonitor.Height,
            NativeConstants.SWP_FRAMECHANGED
        );
    }

    private void LeaveMonitor()
    {
        if (_beforeFullScreen is not { } before)
            return;
        _beforeFullScreen = null;
        NativeMethods.SetWindowLongPtrW(Handle, NativeConstants.GWL_STYLE, before.Style);
        WINDOWPLACEMENT placement = before.Placement;
        NativeMethods.SetWindowPlacement(Handle, ref placement);
        RefreshFrame(activate: true);
    }
}
