using System.Runtime.InteropServices;
using Darkraise.Win32UI.Automation.Types;
using Darkraise.Win32UI.Core;
using SysDiagnostics = global::System.Diagnostics;

namespace Darkraise.Win32UI.Automation.Windows;

public readonly partial struct WindowHandle
{
    /// <summary>Gets the window title/name.</summary>
    public string Name
    {
        get
        {
            if (IsNull)
                return "";
            var len = NativeMethods.GetWindowTextLengthW(_handle);
            if (len <= 0)
                return "";
            var buf = new char[len + 1];
            var copied = NativeMethods.GetWindowTextW(_handle, buf, buf.Length);
            return new string(buf, 0, copied);
        }
    }

    /// <summary>Gets the window class name.</summary>
    public string ClassName
    {
        get
        {
            if (IsNull)
                return "";
            var buf = new char[256];
            var len = NativeMethods.GetClassNameW(_handle, buf, buf.Length);
            return len > 0 ? new string(buf, 0, len) : "";
        }
    }

    /// <summary>Gets the process name (without extension).</summary>
    public string ProgramName
    {
        get
        {
            try
            {
                _ = NativeMethods.GetWindowThreadProcessId(_handle, out var pid);
                if (pid == 0)
                    return "";
                using var proc = SysDiagnostics.Process.GetProcessById((int)pid);
                return proc.ProcessName;
            }
            catch
            {
                return "";
            }
        }
    }

    /// <summary>Gets the full executable path of the owning process.</summary>
    public string ProgramPath
    {
        get
        {
            _ = NativeMethods.GetWindowThreadProcessId(_handle, out var pid);
            if (pid == 0)
                return "";
            var hProc = NativeMethods.OpenProcess(NativeConstants.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (hProc == 0)
                return "";
            try
            {
                var buf = new char[1024];
                uint size = (uint)buf.Length;
                return NativeMethods.QueryFullProcessImageNameW(hProc, 0, buf, ref size) ? new string(buf, 0, (int)size) : "";
            }
            finally
            {
                NativeMethods.CloseHandle(hProc);
            }
        }
    }

    /// <summary>Gets the process ID.</summary>
    public uint ProcessId
    {
        get
        {
            _ = NativeMethods.GetWindowThreadProcessId(_handle, out var pid);
            return pid;
        }
    }

    /// <summary>
    /// True if the process that owns this window runs with an elevated token.
    /// </summary>
    /// <remarks>
    /// A process that is not elevated cannot move, close or send input to such a window (UIPI). False for a null or
    /// destroyed window, and when the owning process cannot be queried, which is the case for processes of other
    /// accounts such as SYSTEM services.
    /// </remarks>
    public bool IsElevated
    {
        get
        {
            if (IsNull)
                return false;
            _ = NativeMethods.GetWindowThreadProcessId(_handle, out var pid);
            if (pid == 0)
                return false;

            var process = NativeMethods.OpenProcess(NativeConstants.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (process == 0)
                return false;
            try
            {
                if (!NativeMethods.OpenProcessToken(process, NativeMethods.TOKEN_QUERY, out var token))
                    return false;
                try
                {
                    var buffer = Marshal.AllocHGlobal(sizeof(uint));
                    try
                    {
                        return NativeMethods.GetTokenInformation(token, NativeMethods.TokenElevation, buffer, sizeof(uint), out _)
                            && Marshal.ReadInt32(buffer) != 0;
                    }
                    finally
                    {
                        Marshal.FreeHGlobal(buffer);
                    }
                }
                finally
                {
                    NativeMethods.CloseHandle(token);
                }
            }
            finally
            {
                NativeMethods.CloseHandle(process);
            }
        }
    }

    /// <summary>Gets the thread ID that created the window.</summary>
    public uint ThreadId => NativeMethods.GetWindowThreadProcessId(_handle, out _);

    /// <summary>Gets the window rectangle in screen coordinates.</summary>
    public AutoRect Rect
    {
        get
        {
            NativeMethods.GetWindowRect(_handle, out var r);
            return new AutoRect(r.Left, r.Top, r.Right, r.Bottom);
        }
    }

    /// <summary>Gets the client area rectangle (relative to client area, so Left/Top are 0).</summary>
    public AutoRect ClientRect
    {
        get
        {
            NativeMethods.GetClientRect(_handle, out var r);
            return new AutoRect(r.Left, r.Top, r.Right, r.Bottom);
        }
    }

    /// <summary>Gets the client area rectangle in screen coordinates.</summary>
    public AutoRect ClientRectInScreen
    {
        get
        {
            NativeMethods.GetClientRect(_handle, out var r);
            // Two points count as a rectangle, which keeps its left edge left when the window is laid out right to left.
            Span<POINT> corners = [new(r.Left, r.Top), new(r.Right, r.Bottom)];
            _ = NativeMethods.MapWindowPoints(_handle, 0, ref corners[0], corners.Length);
            return new AutoRect(corners[0].X, corners[0].Y, corners[1].X, corners[1].Y);
        }
    }

    /// <summary>True if the window is visible.</summary>
    public bool IsVisible => NativeMethods.IsWindowVisible(_handle);

    /// <summary>True if the window is minimized.</summary>
    public bool IsMinimized => NativeMethods.IsIconic(_handle);

    /// <summary>True if the window is maximized.</summary>
    public bool IsMaximized => NativeMethods.IsZoomed(_handle);

    /// <summary>True if the window is enabled.</summary>
    public bool IsEnabled => NativeMethods.IsWindowEnabled(_handle);

    /// <summary>Gets the window style flags.</summary>
    public uint Style => (uint)(long)NativeMethods.GetWindowLongPtrW(_handle, NativeConstants.GWL_STYLE);

    /// <summary>Gets the extended window style flags.</summary>
    public uint ExStyle => (uint)(long)NativeMethods.GetWindowLongPtrW(_handle, NativeConstants.GWL_EXSTYLE);

    /// <summary>True if the window has WS_POPUP style.</summary>
    public bool IsPopup => (Style & NativeConstants.WS_POPUP) != 0;

    /// <summary>True if the window has WS_CHILD style.</summary>
    public bool IsChild => (Style & NativeConstants.WS_CHILD) != 0;

    /// <summary>True if the window is a top-level window (not a child).</summary>
    public bool IsTopLevel => !IsChild;

    /// <summary>True if the window is the currently active foreground window.</summary>
    public bool IsActive => NativeMethods.GetForegroundWindow() == _handle;

    /// <summary>True if the window has WS_EX_TOPMOST style.</summary>
    public bool IsTopMost => (ExStyle & NativeConstants.WS_EX_TOPMOST) != 0;

    /// <summary>Gets the owner window.</summary>
    public WindowHandle Owner => new(NativeMethods.GetWindow(_handle, NativeMethods.GW_OWNER));

    /// <summary>Gets the parent window.</summary>
    public WindowHandle Parent => new(NativeMethods.GetParent(_handle));

    /// <summary>Gets the top-level ancestor window.</summary>
    public WindowHandle TopLevelWindow => new(NativeMethods.GetAncestor(_handle, NativeConstants.GA_ROOT));

    /// <summary>Gets the root owner window.</summary>
    public WindowHandle RootOwner => new(NativeMethods.GetAncestor(_handle, NativeMethods.GA_ROOTOWNER));

    /// <summary>Gets the control ID for child windows.</summary>
    public int ControlId => NativeMethods.GetDlgCtrlID(_handle);

    /// <summary>True if the window appears to be full-screen (covers the entire monitor).</summary>
    public bool IsFullScreen
    {
        get
        {
            if (IsNull)
                return false;
            var monitor = NativeMethods.MonitorFromWindow(
                _handle,
                2 /* MONITOR_DEFAULTTONEAREST */
            );
            var info = new MONITORINFO { cbSize = (uint)Marshal.SizeOf<MONITORINFO>() };
            if (!NativeMethods.GetMonitorInfo(monitor, ref info))
                return false;
            var rect = Rect;
            return rect.Left <= info.rcMonitor.Left
                && rect.Top <= info.rcMonitor.Top
                && rect.Right >= info.rcMonitor.Right
                && rect.Bottom >= info.rcMonitor.Bottom;
        }
    }

    /// <summary>Converts a point from client coordinates to screen coordinates.</summary>
    public AutoPoint ClientToScreen(AutoPoint clientPoint)
    {
        var pt = new POINT(clientPoint.X, clientPoint.Y);
        NativeMethods.ClientToScreen(_handle, ref pt);
        return new AutoPoint(pt.X, pt.Y);
    }

    /// <summary>Converts a point from screen coordinates to client coordinates.</summary>
    public AutoPoint ScreenToClient(AutoPoint screenPoint)
    {
        var pt = new POINT(screenPoint.X, screenPoint.Y);
        NativeMethods.ScreenToClient(_handle, ref pt);
        return new AutoPoint(pt.X, pt.Y);
    }

    /// <summary>Gets the DPI for this window.</summary>
    public uint Dpi => NativeMethods.GetDpiForWindow(_handle);

    /// <summary>
    /// True when Windows scales this window's pixels: its DPI differs from the effective DPI of the monitor it is on,
    /// as for a DPI-unaware window on a monitor above 100 %.
    /// </summary>
    public bool IsDpiScaled
    {
        get
        {
            var monitor = NativeMethods.MonitorFromWindow(_handle, NativeConstants.MONITOR_DEFAULTTONEAREST);
            if (NativeMethods.GetDpiForMonitor(monitor, NativeMethods.MDT_EFFECTIVE_DPI, out var monitorDpi, out _) != 0)
                return false;
            return IsScaledDpi((int)Dpi, (int)monitorDpi);
        }
    }

    internal static bool IsScaledDpi(int windowDpi, int monitorDpi) => windowDpi != monitorDpi;

    /// <summary>Gets the DPI scale factor (1.0 = 96 DPI, 1.25 = 120 DPI, etc.).</summary>
    public double DpiScale => Dpi / 96.0;

    /// <summary>
    /// True if the window has the WS_EX_LAYOUTRTL extended style: it is mirrored, so its client x coordinate runs from the
    /// right edge.
    /// </summary>
    public bool IsLaidOutRightToLeft => (ExStyle & WsExLayoutRtl) != 0;

    const uint WsExLayoutRtl = 0x00400000;

    /// <summary>True if the window has the WS_EX_LAYERED extended style (required for transparency).</summary>
    public bool HasTransparency => (ExStyle & NativeConstants.WS_EX_LAYERED) != 0;
}
