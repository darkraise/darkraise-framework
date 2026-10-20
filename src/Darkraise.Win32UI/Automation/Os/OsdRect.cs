using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Darkraise.Win32UI.Automation.Interop;
using Darkraise.Win32UI.Automation.Types;

namespace Darkraise.Win32UI.Automation.Os;

/// <summary>
/// On-screen rectangle overlay using a Win32 layered window with color key transparency.
/// Supports movable/resizable rectangles, multiple rectangles, color animation (blinking),
/// and optional labels. Uses GDI rendering with WM_PAINT for efficient updates.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class OsdRect : IDisposable
{
    // Color key — pixels with this exact color become transparent
    const uint ColorKey = 0x00F5F4F5; // BGR: light gray that's unlikely in UI borders

    nint _hwnd;
    uint _threadId;
    bool _disposed;
    NativeMethods.WndProc? _wndProc; // prevent GC collection

    // Current state (accessed from window thread only)
    OsdRectEntry[] _rects = [];
    uint _borderColor = 0x0000FF; // BGR red
    int _borderWidth = 3;
    bool _animating;
    uint _animColorA;
    uint _animColorB;
    bool _animFlip;

    OsdRect() { }

    /// <summary>
    /// Creates and shows an OSD rectangle overlay.
    /// </summary>
    /// <param name="rect">Screen rectangle to outline.</param>
    /// <param name="color">BGR color (e.g. 0x0000FF = red, 0x00FF00 = green, 0xFF0000 = blue).</param>
    /// <param name="borderWidth">Border thickness in pixels.</param>
    /// <returns>An <see cref="OsdRect"/> instance. Dispose to remove.</returns>
    public static OsdRect Show(AutoRect rect, uint color = 0x0000FF, int borderWidth = 3)
    {
        return Show([new OsdRectEntry(rect)], color, borderWidth);
    }

    /// <summary>
    /// Creates and shows an OSD with multiple rectangles.
    /// </summary>
    public static OsdRect Show(OsdRectEntry[] rects, uint color = 0x0000FF, int borderWidth = 3)
    {
        var osd = new OsdRect
        {
            _rects = rects,
            _borderColor = color,
            _borderWidth = borderWidth,
        };
        osd.CreateWindow();
        return osd;
    }

    /// <summary>
    /// Updates the rectangle position and size without recreating the window.
    /// </summary>
    public void Update(AutoRect rect)
    {
        Update([new OsdRectEntry(rect)]);
    }

    /// <summary>
    /// Updates multiple rectangles.
    /// </summary>
    public void Update(OsdRectEntry[] rects)
    {
        if (_hwnd == 0)
            return;
        _rects = rects;

        var bounds = ComputeBounds(rects);
        NativeMethods.MoveWindow(_hwnd, bounds.Left, bounds.Top, bounds.Width, bounds.Height, false);
        NativeMethods.InvalidateRect(_hwnd, 0, true);
    }

    /// <summary>
    /// Updates position and color.
    /// </summary>
    public void Update(AutoRect rect, uint color)
    {
        _borderColor = color;
        _animating = false;
        Update(rect);
    }

    /// <summary>
    /// Sets the border color and repaints.
    /// </summary>
    public void SetColor(uint bgrColor)
    {
        _borderColor = bgrColor;
        _animating = false;
        if (_hwnd != 0)
            NativeMethods.InvalidateRect(_hwnd, 0, true);
    }

    /// <summary>
    /// Starts a blinking animation alternating between two colors.
    /// </summary>
    /// <param name="colorA">First color (BGR).</param>
    /// <param name="colorB">Second color (BGR).</param>
    /// <param name="intervalMs">Interval per blink in milliseconds.</param>
    /// <param name="cycles">Number of full cycles (A→B). 0 = infinite.</param>
    public void StartAnimation(uint colorA = 0x0000FF, uint colorB = 0xFF0000, int intervalMs = 250, int cycles = 4)
    {
        if (_hwnd == 0)
            return;

        _animColorA = colorA;
        _animColorB = colorB;
        _animFlip = false;
        _animating = true;
        _borderColor = colorA;

        // Timer ID 2 for animation
        NativeMethods.SetTimer(_hwnd, 2, (uint)intervalMs, 0);

        if (cycles > 0)
        {
            // Timer ID 3 to stop animation after N cycles
            NativeMethods.SetTimer(_hwnd, 3, (uint)(intervalMs * cycles * 2), 0);
        }
    }

    /// <summary>
    /// Stops the blinking animation.
    /// </summary>
    public void StopAnimation()
    {
        _animating = false;
        if (_hwnd != 0)
        {
            NativeMethods.KillTimer(_hwnd, 2);
            NativeMethods.KillTimer(_hwnd, 3);
        }
    }

    /// <summary>Hides the overlay.</summary>
    public void Hide()
    {
        if (_hwnd != 0)
            NativeMethods.PostMessage(_hwnd, NativeConstants.WM_CLOSE, 0, 0);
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

    void CreateWindow()
    {
        var ready = new ManualResetEventSlim(false);

        var thread = new Thread(() =>
        {
            _threadId = GetCurrentThreadId();

            var className = $"DarkraiseOsdRect_{Environment.TickCount64}";
            _wndProc = WndProcHandler;

            var wc = new WNDCLASS
            {
                LpfnWndProc = _wndProc,
                LpszClassName = className,
                HbrBackground = NativeMethods.CreateSolidBrush(ColorKey),
            };
            NativeMethods.RegisterClassW(ref wc);

            var bounds = ComputeBounds(_rects);

            uint exStyle =
                NativeConstants.WS_EX_LAYERED
                | NativeConstants.WS_EX_TOPMOST
                | NativeConstants.WS_EX_TRANSPARENT
                | NativeConstants.WS_EX_TOOLWINDOW
                | NativeConstants.WS_EX_NOACTIVATE;

            _hwnd = NativeMethods.CreateWindowExW(
                exStyle,
                className,
                null,
                NativeConstants.WS_POPUP | NativeConstants.WS_VISIBLE,
                bounds.Left,
                bounds.Top,
                bounds.Width,
                bounds.Height,
                0,
                0,
                0,
                0
            );

            if (_hwnd != 0)
            {
                // Color key transparency: pixels matching ColorKey become transparent
                NativeMethods.SetLayeredWindowAttributes(_hwnd, ColorKey, 0, NativeConstants.LWA_COLORKEY);
            }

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
    }

    nint WndProcHandler(nint hWnd, uint msg, nint wParam, nint lParam)
    {
        switch (msg)
        {
            case NativeConstants.WM_PAINT:
                Paint(hWnd);
                return 0;

            case (uint)NativeConstants.WM_ERASEBKGND:
                return 1; // We handle erasing in WM_PAINT

            case NativeConstants.WM_TIMER when (nuint)wParam == 2:
                if (_animating)
                {
                    _animFlip = !_animFlip;
                    _borderColor = _animFlip ? _animColorB : _animColorA;
                    NativeMethods.InvalidateRect(hWnd, 0, true);
                }
                return 0;

            case NativeConstants.WM_TIMER when (nuint)wParam == 3:
                // Stop animation after cycles
                StopAnimation();
                return 0;

            case NativeConstants.WM_TIMER when (nuint)wParam == 1:
                // Auto-hide timer
                NativeMethods.KillTimer(hWnd, 1);
                NativeMethods.DestroyWindow(hWnd);
                return 0;

            case NativeConstants.WM_DESTROY:
                NativeMethods.KillTimer(hWnd, 1);
                NativeMethods.KillTimer(hWnd, 2);
                NativeMethods.KillTimer(hWnd, 3);
                NativeMethods.PostMessage(0, NativeConstants.WM_QUIT, 0, 0);
                return 0;

            case (uint)NativeConstants.WM_CLOSE:
                NativeMethods.DestroyWindow(hWnd);
                return 0;

            default:
                return NativeMethods.DefWindowProcW(hWnd, msg, wParam, lParam);
        }
    }

    void Paint(nint hWnd)
    {
        NativeMethods.BeginPaint(hWnd, out var ps);

        NativeMethods.GetClientRect(hWnd, out var clientRect);
        var screenDc = NativeMethods.GetDC(0);
        var memDc = NativeMethods.CreateCompatibleDC(screenDc);
        var hBitmap = NativeMethods.CreateCompatibleBitmap(screenDc, clientRect.Width, clientRect.Height);
        var oldBmp = NativeMethods.SelectObject(memDc, hBitmap);

        // Fill with color key (becomes transparent)
        var bgBrush = NativeMethods.CreateSolidBrush(ColorKey);
        _ = NativeMethods.FillRect(memDc, in clientRect, bgBrush);
        NativeMethods.DeleteObject(bgBrush);

        // Get window position for coordinate conversion
        NativeMethods.GetWindowRect(hWnd, out var windowRect);

        // Draw each rectangle
        var pen = NativeMethods.CreatePen(NativeMethods.PS_INSIDEFRAME, _borderWidth, _borderColor);
        var nullBrush = NativeMethods.GetStockObject(NativeMethods.NULL_BRUSH);
        var oldPen = NativeMethods.SelectObject(memDc, pen);
        var oldBrush = NativeMethods.SelectObject(memDc, nullBrush);

        foreach (var entry in _rects)
        {
            // Convert screen coords to client coords
            int left = entry.Rect.Left - windowRect.Left;
            int top = entry.Rect.Top - windowRect.Top;
            int right = entry.Rect.Right - windowRect.Left;
            int bottom = entry.Rect.Bottom - windowRect.Top;

            NativeMethods.Rectangle(memDc, left, top, right, bottom);

            // Draw label if present
            if (!string.IsNullOrEmpty(entry.Label))
                DrawLabel(memDc, entry.Label, left, top, right);
        }

        NativeMethods.SelectObject(memDc, oldPen);
        NativeMethods.SelectObject(memDc, oldBrush);
        NativeMethods.DeleteObject(pen);

        // Blit to window
        var hdc = NativeMethods.GetDC(hWnd);
        NativeMethods.BitBlt(hdc, 0, 0, clientRect.Width, clientRect.Height, memDc, 0, 0, NativeConstants.SRCCOPY);
        _ = NativeMethods.ReleaseDC(hWnd, hdc);

        // Cleanup
        NativeMethods.SelectObject(memDc, oldBmp);
        NativeMethods.DeleteObject(hBitmap);
        NativeMethods.DeleteDC(memDc);
        _ = NativeMethods.ReleaseDC(0, screenDc);

        NativeMethods.EndPaint(hWnd, in ps);
    }

    void DrawLabel(nint hdc, string label, int left, int top, int right)
    {
        // Draw label above the rectangle
        int labelHeight = 18;
        int labelY = top - labelHeight - 2;
        if (labelY < 0)
            labelY = top + 2; // Flip below if no space above

        var labelRect = new RECT(left, labelY, right, labelY + labelHeight);

        // Background
        var labelBg = NativeMethods.CreateSolidBrush(_borderColor);
        _ = NativeMethods.FillRect(hdc, in labelRect, labelBg);
        NativeMethods.DeleteObject(labelBg);

        // Text
        var font = NativeMethods.CreateFontW(
            -12,
            0,
            0,
            0,
            NativeMethods.FW_BOLD,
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
        var oldFont = NativeMethods.SelectObject(hdc, font);
        _ = NativeMethods.SetBkMode(hdc, NativeConstants.TRANSPARENT);
        _ = NativeMethods.SetTextColor(hdc, 0x00FFFFFF); // white
        _ = NativeMethods.DrawTextW(
            hdc,
            label,
            -1,
            ref labelRect,
            NativeMethods.DT_CENTER | NativeMethods.DT_VCENTER | NativeMethods.DT_SINGLELINE
        );
        NativeMethods.SelectObject(hdc, oldFont);
        NativeMethods.DeleteObject(font);
    }

    static AutoRect ComputeBounds(OsdRectEntry[] rects)
    {
        if (rects.Length == 0)
            return AutoRect.Empty;

        int left = int.MaxValue,
            top = int.MaxValue;
        int right = int.MinValue,
            bottom = int.MinValue;

        foreach (var entry in rects)
        {
            var r = entry.Rect;
            if (r.Left < left)
                left = r.Left;
            if (r.Top < top)
                top = r.Top;
            if (r.Right > right)
                right = r.Right;
            if (r.Bottom > bottom)
                bottom = r.Bottom;
        }

        // Add padding for labels above rectangles
        const int labelPadding = 22;
        top -= labelPadding;

        return new AutoRect(left, top, right, bottom);
    }

    [DllImport("kernel32.dll")]
    static extern uint GetCurrentThreadId();
}

/// <summary>
/// A single rectangle entry for <see cref="OsdRect"/> display.
/// </summary>
public readonly record struct OsdRectEntry(AutoRect Rect, string? Label = null);
