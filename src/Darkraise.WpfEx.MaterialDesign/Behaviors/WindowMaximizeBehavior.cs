using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Xaml.Behaviors;

namespace Darkraise.WpfEx.MaterialDesign.Behaviors;

public class WindowMaximizeBehavior : Behavior<Window>
{
    [DllImport("user32.dll")]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr handle, int flags);

    private const int MONITOR_DEFAULTTONEAREST = 0x00000002;

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;

        public void Init()
        {
            cbSize = Marshal.SizeOf(typeof(MONITORINFO));
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int left;
        public int top;
        public int right;
        public int bottom;
    }

    protected override void OnAttached()
    {
        base.OnAttached();
        AssociatedObject.SourceInitialized += Window_SourceInitialized;
    }

    protected override void OnDetaching()
    {
        AssociatedObject.SourceInitialized -= Window_SourceInitialized;
        base.OnDetaching();
    }

    private void Window_SourceInitialized(object? sender, EventArgs e)
    {
        var handle = new WindowInteropHelper(AssociatedObject).Handle;
        var source = HwndSource.FromHwnd(handle);
        source?.AddHook(WindowProc);
    }

    private IntPtr WindowProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        switch (msg)
        {
            case 0x0024: // WM_GETMINMAXINFO
                WmGetMinMaxInfo(hwnd, lParam);
                handled = true;
                break;
        }

        return IntPtr.Zero;
    }

    private void WmGetMinMaxInfo(IntPtr hwnd, IntPtr lParam)
    {
        if (lParam == IntPtr.Zero)
        {
            return; // Safeguard against null pointer
        }

        var mmi = Marshal.PtrToStructure<MINMAXINFO>(lParam);
        var monitor = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);

        if (monitor != IntPtr.Zero)
        {
            var monitorInfo = new MONITORINFO();
            monitorInfo.Init();
            GetMonitorInfo(monitor, ref monitorInfo);

            var rcWorkArea = monitorInfo.rcWork;
            var rcMonitor = monitorInfo.rcMonitor;

            mmi.ptMaxPosition.x = rcWorkArea.left - rcMonitor.left;
            mmi.ptMaxPosition.y = rcWorkArea.top - rcMonitor.top;
            mmi.ptMaxSize.x = rcWorkArea.right - rcWorkArea.left;
            mmi.ptMaxSize.y = rcWorkArea.bottom - rcWorkArea.top;
        }

        Marshal.StructureToPtr(mmi, lParam, true);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MINMAXINFO
    {
        public POINT ptReserved;
        public POINT ptMaxSize;
        public POINT ptMaxPosition;
        public POINT ptMinTrackSize;
        public POINT ptMaxTrackSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int x;
        public int y;
    }
}
