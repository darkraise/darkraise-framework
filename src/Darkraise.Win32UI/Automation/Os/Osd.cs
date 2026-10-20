using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Darkraise.Win32UI.Automation.Interop;
using Darkraise.Win32UI.Automation.Screen;
using Darkraise.Win32UI.Automation.Types;

namespace Darkraise.Win32UI.Automation.Os;

/// <summary>
/// On-screen display overlay using a layered, topmost, click-through window.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class Osd : IDisposable
{
    static int _classCounter;

    nint _hwnd;
    bool _disposed;
    NativeMethods.WndProc? _wndProc; // prevent GC collection of delegate

    Osd(nint hwnd, NativeMethods.WndProc wndProc)
    {
        _hwnd = hwnd;
        _wndProc = wndProc;
    }

    /// <summary>
    /// Shows a text overlay on screen.
    /// </summary>
    /// <param name="text">Text to display.</param>
    /// <param name="durationMs">Auto-hide duration in milliseconds. 0 = no auto-hide.</param>
    /// <param name="position">Screen position.</param>
    /// <returns>An <see cref="Osd"/> instance that must be disposed to clean up.</returns>
    public static Osd ShowText(string text, int durationMs = 3000, OsdPosition position = OsdPosition.TopRight)
    {
        ArgumentNullException.ThrowIfNull(text);

        Osd? osd = null;
        var ready = new ManualResetEventSlim(false);

        var thread = new Thread(() =>
        {
            var className = $"DarkraiseOsd_{Interlocked.Increment(ref _classCounter)}";
            NativeMethods.WndProc wndProc = (hWnd, msg, wParam, lParam) =>
            {
                if (msg == NativeConstants.WM_TIMER)
                {
                    NativeMethods.KillTimer(hWnd, 1);
                    NativeMethods.DestroyWindow(hWnd);
                    return 0;
                }
                if (msg == NativeConstants.WM_CLOSE)
                {
                    NativeMethods.DestroyWindow(hWnd);
                    return 0;
                }
                if (msg == 0x0002) // WM_DESTROY
                {
                    NativeMethods.PostQuitMessage(0);
                    return 0;
                }
                return NativeMethods.DefWindowProcW(hWnd, msg, wParam, lParam);
            };

            var wc = new WNDCLASS
            {
                LpfnWndProc = wndProc,
                LpszClassName = className,
                HbrBackground = 0,
            };
            NativeMethods.RegisterClassW(ref wc);

            // Measure text and compute position
            var screen = ScreenInfo.Primary.WorkArea;
            int width = Math.Min(text.Length * 10 + 40, 600);
            int height = 40;
            var (x, y) = ComputePosition(position, screen, width, height);

            // WS_EX_LAYERED | WS_EX_TOPMOST | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE
            uint exStyle =
                NativeConstants.WS_EX_LAYERED
                | NativeConstants.WS_EX_TOPMOST
                | NativeConstants.WS_EX_TRANSPARENT
                | NativeConstants.WS_EX_TOOLWINDOW
                | NativeConstants.WS_EX_NOACTIVATE;

            var hwnd = NativeMethods.CreateWindowExW(
                exStyle,
                className,
                null,
                NativeConstants.WS_POPUP | NativeConstants.WS_VISIBLE,
                x,
                y,
                width,
                height,
                0,
                0,
                0,
                0
            );

            if (hwnd != 0)
            {
                RenderText(hwnd, text, width, height);

                if (durationMs > 0)
                    NativeMethods.SetTimer(hwnd, 1, (uint)durationMs, 0);
            }

            osd = new Osd(hwnd, wndProc);
            ready.Set();

            // Message loop
            while (NativeMethods.GetMessage(out var msg, 0, 0, 0) > 0)
            {
                NativeMethods.TranslateMessage(in msg);
                NativeMethods.DispatchMessageW(in msg);
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
        ready.Wait(5000);

        return osd ?? new Osd(0, null!);
    }

    /// <summary>
    /// Shows a rectangle outline overlay on screen.
    /// </summary>
    /// <param name="rect">Screen rectangle to outline.</param>
    /// <param name="durationMs">Auto-hide duration in milliseconds. 0 = no auto-hide.</param>
    /// <param name="color">BGR color of the outline (e.g. 0x0000FF for red).</param>
    /// <returns>An <see cref="Osd"/> instance that must be disposed to clean up.</returns>
    public static Osd ShowRect(AutoRect rect, int durationMs = 3000, uint color = 0x0000FF)
    {
        Osd? osd = null;
        var ready = new ManualResetEventSlim(false);

        var thread = new Thread(() =>
        {
            var className = $"DarkraiseOsdRect_{Interlocked.Increment(ref _classCounter)}";
            NativeMethods.WndProc wndProc = (hWnd, msg, wParam, lParam) =>
            {
                if (msg == NativeConstants.WM_TIMER)
                {
                    NativeMethods.KillTimer(hWnd, 1);
                    NativeMethods.DestroyWindow(hWnd);
                    return 0;
                }
                if (msg == 0x0002) // WM_DESTROY
                {
                    NativeMethods.PostQuitMessage(0);
                    return 0;
                }
                return NativeMethods.DefWindowProcW(hWnd, msg, wParam, lParam);
            };

            var wc = new WNDCLASS
            {
                LpfnWndProc = wndProc,
                LpszClassName = className,
                HbrBackground = 0,
            };
            NativeMethods.RegisterClassW(ref wc);

            uint exStyle =
                NativeConstants.WS_EX_LAYERED
                | NativeConstants.WS_EX_TOPMOST
                | NativeConstants.WS_EX_TRANSPARENT
                | NativeConstants.WS_EX_TOOLWINDOW
                | NativeConstants.WS_EX_NOACTIVATE;

            var hwnd = NativeMethods.CreateWindowExW(
                exStyle,
                className,
                null,
                NativeConstants.WS_POPUP | NativeConstants.WS_VISIBLE,
                rect.Left,
                rect.Top,
                rect.Width,
                rect.Height,
                0,
                0,
                0,
                0
            );

            if (hwnd != 0)
            {
                RenderRect(hwnd, rect.Width, rect.Height, color);

                if (durationMs > 0)
                    NativeMethods.SetTimer(hwnd, 1, (uint)durationMs, 0);
            }

            osd = new Osd(hwnd, wndProc);
            ready.Set();

            while (NativeMethods.GetMessage(out var msg, 0, 0, 0) > 0)
            {
                NativeMethods.TranslateMessage(in msg);
                NativeMethods.DispatchMessageW(in msg);
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
        ready.Wait(5000);

        return osd ?? new Osd(0, null!);
    }

    /// <summary>Hides the overlay immediately.</summary>
    public void Hide()
    {
        if (_hwnd != 0)
        {
            NativeMethods.PostMessage(_hwnd, NativeConstants.WM_CLOSE, 0, 0);
        }
    }

    /// <summary>Destroys the overlay window and releases resources.</summary>
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        Hide();
        _hwnd = 0;
        _wndProc = null;
    }

    static (int x, int y) ComputePosition(OsdPosition position, AutoRect screen, int width, int height)
    {
        const int margin = 10;
        return position switch
        {
            OsdPosition.TopLeft => (screen.Left + margin, screen.Top + margin),
            OsdPosition.TopRight => (screen.Right - width - margin, screen.Top + margin),
            OsdPosition.BottomLeft => (screen.Left + margin, screen.Bottom - height - margin),
            OsdPosition.BottomRight => (screen.Right - width - margin, screen.Bottom - height - margin),
            OsdPosition.Center => (screen.Left + (screen.Width - width) / 2, screen.Top + (screen.Height - height) / 2),
            _ => (screen.Left + margin, screen.Top + margin),
        };
    }

    static void RenderText(nint hwnd, string text, int width, int height)
    {
        var screenDc = NativeMethods.GetDC(0);
        var memDc = NativeMethods.CreateCompatibleDC(screenDc);
        var hBitmap = NativeMethods.CreateCompatibleBitmap(screenDc, width, height);
        var oldBmp = NativeMethods.SelectObject(memDc, hBitmap);

        // Fill background with semi-transparent black
        var bgBrush = NativeMethods.CreateSolidBrush(0x00302020);
        var rc = new RECT(0, 0, width, height);
        _ = NativeMethods.FillRect(memDc, in rc, bgBrush);
        NativeMethods.DeleteObject(bgBrush);

        // Draw text
        var font = NativeMethods.CreateFontW(
            -16,
            0,
            0,
            0,
            NativeMethods.FW_NORMAL,
            0,
            0,
            0,
            NativeConstants.DEFAULT_CHARSET,
            NativeMethods.OUT_DEFAULT_PRECIS,
            NativeMethods.CLIP_DEFAULT_PRECIS,
            NativeConstants.CLEARTYPE_QUALITY,
            NativeMethods.DEFAULT_PITCH,
            "Segoe UI"
        );
        var oldFont = NativeMethods.SelectObject(memDc, font);
        _ = NativeMethods.SetBkMode(memDc, NativeConstants.TRANSPARENT);
        _ = NativeMethods.SetTextColor(memDc, 0x00FFFFFF); // white
        _ = NativeMethods.DrawTextW(
            memDc,
            text,
            -1,
            ref rc,
            NativeMethods.DT_CENTER | NativeMethods.DT_VCENTER | NativeMethods.DT_SINGLELINE
        );
        NativeMethods.SelectObject(memDc, oldFont);
        NativeMethods.DeleteObject(font);

        // Update layered window
        var ptSrc = new POINT(0, 0);
        var ptDst = new POINT(0, 0);
        NativeMethods.GetWindowRect(hwnd, out var wr);
        ptDst.X = wr.Left;
        ptDst.Y = wr.Top;
        var size = new SIZE(width, height);
        var blend = new BLENDFUNCTION
        {
            BlendOp = NativeMethods.AC_SRC_OVER,
            SourceConstantAlpha = 220,
            AlphaFormat = 0,
        };
        NativeMethods.UpdateLayeredWindow(
            hwnd,
            screenDc,
            ref ptDst,
            ref size,
            memDc,
            ref ptSrc,
            0,
            ref blend,
            NativeMethods.ULW_ALPHA
        );

        NativeMethods.SelectObject(memDc, oldBmp);
        NativeMethods.DeleteObject(hBitmap);
        NativeMethods.DeleteDC(memDc);
        _ = NativeMethods.ReleaseDC(0, screenDc);
    }

    static void RenderRect(nint hwnd, int width, int height, uint color)
    {
        var screenDc = NativeMethods.GetDC(0);
        var memDc = NativeMethods.CreateCompatibleDC(screenDc);
        var hBitmap = NativeMethods.CreateCompatibleBitmap(screenDc, width, height);
        var oldBmp = NativeMethods.SelectObject(memDc, hBitmap);

        // Draw frame
        var brush = NativeMethods.CreateSolidBrush(color);
        var rc = new RECT(0, 0, width, height);
        _ = NativeMethods.FrameRect(memDc, ref rc, brush);
        // Inner frame for thickness
        var rc2 = new RECT(1, 1, width - 1, height - 1);
        _ = NativeMethods.FrameRect(memDc, ref rc2, brush);
        NativeMethods.DeleteObject(brush);

        // Update layered window
        var ptSrc = new POINT(0, 0);
        NativeMethods.GetWindowRect(hwnd, out var wr);
        var ptDst = new POINT(wr.Left, wr.Top);
        var size = new SIZE(width, height);
        var blend = new BLENDFUNCTION
        {
            BlendOp = NativeMethods.AC_SRC_OVER,
            SourceConstantAlpha = 200,
            AlphaFormat = 0,
        };
        NativeMethods.UpdateLayeredWindow(
            hwnd,
            screenDc,
            ref ptDst,
            ref size,
            memDc,
            ref ptSrc,
            0,
            ref blend,
            NativeMethods.ULW_ALPHA
        );

        NativeMethods.SelectObject(memDc, oldBmp);
        NativeMethods.DeleteObject(hBitmap);
        NativeMethods.DeleteDC(memDc);
        _ = NativeMethods.ReleaseDC(0, screenDc);
    }
}
