using System.Runtime.InteropServices;
using Darkraise.Win32UI.Automation.Capture;
using Darkraise.Win32UI.Automation.Types;
using Darkraise.Win32UI.Core;

namespace Darkraise.Win32UI.Automation.Screen;

/// <summary>A click-through frame shown around a screen rectangle for a time; a new highlight replaces the last.</summary>
public static unsafe class ScreenHighlight
{
    const int BorderLogicalPixels = 3;
    const string ClassName = "DarkraiseScreenHighlight";
    const uint WM_APP_SHOW = NativeConstants.WM_APP + 1;
    const uint WM_APP_HIDE = NativeConstants.WM_APP + 2;
    const nint HideTimer = 1;

    // COLORREF values, 0x00BBGGRR.
    const uint AccentColor = 0x00D47800;
    const uint SeeThroughColor = 0x00FF00FF;

    static readonly object s_gate = new();
    static nint s_window;
    static AutoRect s_rect;
    static TimeSpan s_duration;

    // Touched only on the window's thread.
    static int s_border;

    /// <summary>Frames <paramref name="rect"/> for <paramref name="duration"/>, replacing any frame on screen.</summary>
    public static void Show(AutoRect rect, TimeSpan duration)
    {
        lock (s_gate)
        {
            EnsureWindow();
            s_rect = rect;
            s_duration = duration;
            _ = NativeMethods.PostMessage(s_window, WM_APP_SHOW, 0, 0);
        }
    }

    /// <summary>Takes the frame off the screen at once.</summary>
    public static void Hide()
    {
        lock (s_gate)
        {
            if (s_window != 0)
                _ = NativeMethods.PostMessage(s_window, WM_APP_HIDE, 0, 0);
        }
    }

    internal static AutoRect FrameRect(AutoRect rect, double scale)
    {
        var border = Border(scale);
        return AutoRect.FromXYWH(rect.Left - border, rect.Top - border, rect.Width + 2 * border, rect.Height + 2 * border);
    }

    static int Border(double scale) => (int)Math.Round(BorderLogicalPixels * scale);

    // Under s_gate, which the new thread does not take, so waiting for it here cannot deadlock.
    static void EnsureWindow()
    {
        if (s_window != 0)
            return;
        using var ready = new ManualResetEventSlim();
        var thread = new Thread(() => Run(ready)) { IsBackground = true, Name = "Screen highlight" };
        thread.Start();
        ready.Wait();
        if (s_window == 0)
            throw new InvalidOperationException("The screen highlight's window could not be created.");
    }

    static void Run(ManualResetEventSlim ready)
    {
        CaptureNative.UsePerMonitorV2();
        var instance = NativeMethods.GetModuleHandle(null);
        fixed (char* name = ClassName)
        {
            var windowClass = new WNDCLASSEXW
            {
                cbSize = (uint)sizeof(WNDCLASSEXW),
                lpfnWndProc = (nint)(delegate* unmanaged<nint, uint, nint, nint, nint>)&WindowProc,
                hInstance = instance,
                lpszClassName = (nint)name,
            };
            _ = NativeMethods.RegisterClassExW(ref windowClass);
        }
        var window = NativeMethods.CreateWindowExW(
            NativeConstants.WS_EX_LAYERED
                | NativeConstants.WS_EX_TRANSPARENT
                | NativeConstants.WS_EX_TOPMOST
                | NativeConstants.WS_EX_TOOLWINDOW
                | NativeConstants.WS_EX_NOACTIVATE,
            ClassName,
            "Highlight",
            NativeConstants.WS_POPUP,
            0,
            0,
            0,
            0,
            0,
            0,
            instance,
            0
        );
        if (window != 0)
            _ = NativeMethods.SetLayeredWindowAttributes(window, SeeThroughColor, 0, NativeConstants.LWA_COLORKEY);
        s_window = window;
        ready.Set();
        if (window == 0)
            return;
        while (NativeMethods.GetMessage(out var message, 0, 0, 0) > 0)
        {
            _ = NativeMethods.TranslateMessage(in message);
            _ = NativeMethods.DispatchMessageW(in message);
        }
    }

    [UnmanagedCallersOnly]
    static nint WindowProc(nint window, uint message, nint wParam, nint lParam)
    {
        switch (message)
        {
            case WM_APP_SHOW:
                Place(window);
                return 0;
            case WM_APP_HIDE:
            case NativeConstants.WM_TIMER:
                _ = NativeMethods.KillTimer(window, HideTimer);
                _ = NativeMethods.ShowWindow(window, NativeConstants.SW_HIDE);
                return 0;
            case NativeConstants.WM_PAINT:
                Paint(window);
                return 0;
            default:
                return NativeMethods.DefWindowProcW(window, message, wParam, lParam);
        }
    }

    static void Place(nint window)
    {
        AutoRect rect;
        TimeSpan duration;
        lock (s_gate)
        {
            rect = s_rect;
            duration = s_duration;
        }
        var scale = ScreenInfo.Of(rect.Center).ScaleFactor;
        var frame = FrameRect(rect, scale);
        s_border = Border(scale);
        _ = NativeMethods.SetWindowPos(
            window,
            NativeConstants.HWND_TOPMOST,
            frame.Left,
            frame.Top,
            frame.Width,
            frame.Height,
            NativeConstants.SWP_NOACTIVATE | NativeConstants.SWP_SHOWWINDOW
        );
        _ = NativeMethods.InvalidateRect(window, 0, false);
        _ = NativeMethods.SetTimer(window, HideTimer, (uint)Math.Clamp(duration.TotalMilliseconds, 1, int.MaxValue), (nint)0);
    }

    static void Paint(nint window)
    {
        var dc = NativeMethods.BeginPaint(window, out var paint);
        _ = NativeMethods.GetClientRect(window, out var client);
        var seeThrough = NativeMethods.CreateSolidBrush(SeeThroughColor);
        var accent = NativeMethods.CreateSolidBrush(AccentColor);
        _ = NativeMethods.FillRect(dc, in client, accent);
        var inside = new RECT
        {
            Left = s_border,
            Top = s_border,
            Right = client.Right - s_border,
            Bottom = client.Bottom - s_border,
        };
        _ = NativeMethods.FillRect(dc, in inside, seeThrough);
        _ = NativeMethods.DeleteObject(accent);
        _ = NativeMethods.DeleteObject(seeThrough);
        _ = NativeMethods.EndPaint(window, in paint);
    }
}
