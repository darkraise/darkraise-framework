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
    public virtual nint FocusWindow(nint top)
    {
        var info = new GUITHREADINFO { CbSize = (uint)Marshal.SizeOf<GUITHREADINFO>() };
        var thread = NativeMethods.GetWindowThreadProcessId(top, out _);
        return NativeMethods.GetGUIThreadInfo(thread, ref info) ? info.HwndFocus : 0;
    }

    /// <summary>The parent of a child window, or the desktop or 0 for a top-level one (never its owner).</summary>
    public virtual nint Parent(nint hwnd) => NativeMethods.GetAncestor(hwnd, NativeMethods.GA_PARENT);

    public virtual void Wait(int ms, CancellationToken cancellationToken) => AutomationWait.Ms(ms, cancellationToken);
}
