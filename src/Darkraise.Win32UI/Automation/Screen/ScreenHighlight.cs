using System.Runtime.InteropServices;
using Darkraise.Win32UI.Automation.Capture;
using Darkraise.Win32UI.Automation.Types;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;

namespace Darkraise.Win32UI.Automation.Screen;

/// <summary>A click-through frame shown around a screen rectangle for a time; a new highlight replaces the last.</summary>
public static unsafe class ScreenHighlight
{
    const int BorderLogicalPixels = 3;
    const int GlowLogicalPixels = 3;

    // A fifth of the frame colour: a soft ring, as a 3px box-shadow spread at 20% alpha draws it.
    const byte GlowAlpha = 51;
    const string ClassName = "DarkraiseScreenHighlight";
    const uint WM_APP_SHOW = NativeConstants.WM_APP + 1;
    const uint WM_APP_HIDE = NativeConstants.WM_APP + 2;
    const nint HideTimer = 1;

    static readonly Color AccentColor = new(0x00, 0x78, 0xD4);

    static readonly object s_gate = new();
    static nint s_window;
    static AutoRect s_rect;
    static TimeSpan s_duration;
    static Color s_color;
    static bool s_glow;

    /// <summary>Frames <paramref name="rect"/> for <paramref name="duration"/>, replacing any frame on screen.</summary>
    public static void Show(AutoRect rect, TimeSpan duration) => Show(rect, duration, AccentColor);

    /// <summary>
    /// Frames <paramref name="rect"/> in <paramref name="color"/> for <paramref name="duration"/>, replacing any frame
    /// on screen; <paramref name="glow"/> adds a translucent ring of the same colour outside the frame.
    /// </summary>
    public static void Show(AutoRect rect, TimeSpan duration, Color color, bool glow = false)
    {
        lock (s_gate)
        {
            EnsureWindow();
            s_rect = rect;
            s_duration = duration;
            s_color = color;
            s_glow = glow;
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

    internal static AutoRect FrameRect(AutoRect rect, double scale, bool glow = false)
    {
        var reach = Border(scale) + Glow(scale, glow);
        return AutoRect.FromXYWH(rect.Left - reach, rect.Top - reach, rect.Width + 2 * reach, rect.Height + 2 * reach);
    }

    static int Border(double scale) => (int)Math.Round(BorderLogicalPixels * scale);

    static int Glow(double scale, bool glow) => glow ? (int)Math.Round(GlowLogicalPixels * scale) : 0;

    /// <summary>
    /// The frame window's premultiplied BGRA pixels, row by row: the glow ring outermost, then the opaque border, and
    /// nothing over the framed rectangle so it stays visible and clicks pass through to it.
    /// </summary>
    internal static uint[] FramePixels(int width, int height, int border, int glow, Color color)
    {
        var pixels = new uint[width * height];
        var solid = Premultiplied(color, 255);
        var soft = Premultiplied(color, GlowAlpha);
        var ring = glow + border;
        for (var y = 0; y < height; y++)
        {
            var row = pixels.AsSpan(y * width, width);
            var fromEdge = Math.Min(y, height - 1 - y);
            for (var x = 0; x < width; x++)
            {
                var depth = Math.Min(fromEdge, Math.Min(x, width - 1 - x));
                if (depth >= ring)
                {
                    // The rest of this row up to the right-hand ring is inside the frame.
                    x = width - 1 - ring;
                    continue;
                }
                row[x] = depth < glow ? soft : solid;
            }
        }
        return pixels;
    }

    static uint Premultiplied(Color color, byte alpha) =>
        (uint)alpha << 24
        | (uint)(color.R * alpha / 255) << 16
        | (uint)(color.G * alpha / 255) << 8
        | (uint)(color.B * alpha / 255);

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
            default:
                return NativeMethods.DefWindowProcW(window, message, wParam, lParam);
        }
    }

    static void Place(nint window)
    {
        AutoRect rect;
        TimeSpan duration;
        Color color;
        bool glow;
        lock (s_gate)
        {
            rect = s_rect;
            duration = s_duration;
            color = s_color;
            glow = s_glow;
        }
        var scale = ScreenInfo.Of(rect.Center).ScaleFactor;
        var frame = FrameRect(rect, scale, glow);
        var pixels = FramePixels(frame.Width, frame.Height, Border(scale), Glow(scale, glow), color);
        _ = NativeMethods.SetWindowPos(
            window,
            NativeConstants.HWND_TOPMOST,
            frame.Left,
            frame.Top,
            frame.Width,
            frame.Height,
            NativeConstants.SWP_NOACTIVATE | NativeConstants.SWP_SHOWWINDOW
        );
        Present(window, frame, pixels);
        _ = NativeMethods.SetTimer(window, HideTimer, (uint)Math.Clamp(duration.TotalMilliseconds, 1, int.MaxValue), (nint)0);
    }

    // Per-pixel alpha, so the glow blends over whatever lies beneath the frame.
    static void Present(nint window, AutoRect frame, uint[] pixels)
    {
        var screenDc = NativeMethods.GetDC(0);
        var memoryDc = NativeMethods.CreateCompatibleDC(screenDc);
        var info = new BITMAPINFO
        {
            BmiHeader = new BITMAPINFOHEADER
            {
                biSize = (uint)sizeof(BITMAPINFOHEADER),
                biWidth = frame.Width,
                biHeight = -frame.Height,
                biPlanes = 1,
                biBitCount = 32,
                biCompression = NativeConstants.BI_RGB,
            },
        };
        var bitmap = NativeMethods.CreateDIBSection(screenDc, ref info, NativeConstants.DIB_RGB_COLORS, out var bits, 0, 0);
        if (bitmap != 0 && bits != 0)
        {
            pixels.AsSpan().CopyTo(new Span<uint>((void*)bits, pixels.Length));
            var previous = NativeMethods.SelectObject(memoryDc, bitmap);
            var source = new POINT(0, 0);
            var destination = new POINT(frame.Left, frame.Top);
            var size = new SIZE(frame.Width, frame.Height);
            var blend = new BLENDFUNCTION
            {
                BlendOp = NativeMethods.AC_SRC_OVER,
                SourceConstantAlpha = 255,
                AlphaFormat = NativeMethods.AC_SRC_ALPHA,
            };
            _ = NativeMethods.UpdateLayeredWindow(
                window,
                screenDc,
                ref destination,
                ref size,
                memoryDc,
                ref source,
                0,
                ref blend,
                NativeMethods.ULW_ALPHA
            );
            _ = NativeMethods.SelectObject(memoryDc, previous);
            _ = NativeMethods.DeleteObject(bitmap);
        }
        _ = NativeMethods.DeleteDC(memoryDc);
        _ = NativeMethods.ReleaseDC(0, screenDc);
    }
}
