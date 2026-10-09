using System.ComponentModel;
using System.Runtime.InteropServices;
using Darkraise.Win32UI.Automation.Types;

namespace Darkraise.AutomationHelper.Windows;

public readonly record struct PointPickerResult(AutoPoint Point, uint Argb, nint WindowHandle);

public sealed class NativePointColorPicker : IDisposable
{
    const int WM_NCCREATE = 0x0081;
    const int WM_NCDESTROY = 0x0082;
    const int WM_DESTROY = 0x0002;
    const int WM_PAINT = 0x000F;
    const int WM_MOUSEMOVE = 0x0200;
    const int WM_LBUTTONDOWN = 0x0201;
    const int WM_RBUTTONDOWN = 0x0204;
    const int WM_SETCURSOR = 0x0020;
    const int WM_KEYDOWN = 0x0100;
    const int WM_ERASEBKGND = 0x0014;

    const int VK_ESCAPE = 0x1B;
    const int VK_F3 = 0x72;

    const uint WS_POPUP = 0x80000000;
    const uint WS_VISIBLE = 0x10000000;
    const uint WS_EX_TOOLWINDOW = 0x00000080;
    const uint WS_EX_TOPMOST = 0x00000008;
    const uint WS_EX_TRANSPARENT = 0x00000020;
    const int GWL_EXSTYLE = -20;
    const int GWLP_USERDATA = -21;

    const int SM_XVIRTUALSCREEN = 76;
    const int SM_YVIRTUALSCREEN = 77;
    const int SM_CXVIRTUALSCREEN = 78;
    const int SM_CYVIRTUALSCREEN = 79;

    const int PS_SOLID = 0;
    const int NULL_BRUSH = 5;
    const int SRCCOPY = 0x00CC0020;
    const int TRANSPARENT = 1;
    const int IDC_CROSS = 32515;
    const int LOGPIXELSY = 90;
    const int FW_NORMAL = 400;
    const uint DEFAULT_CHARSET = 1;
    const uint OUT_DEFAULT_PRECIS = 0;
    const uint CLIP_DEFAULT_PRECIS = 0;
    const uint DEFAULT_QUALITY = 0;
    const uint DEFAULT_PITCH = 0;
    const uint DT_SINGLELINE = 0x00000020;
    const uint DT_NOPREFIX = 0x00000800;
    const uint DT_END_ELLIPSIS = 0x00008000;

    const int SW_SHOW = 5;

    const int SamplePixels = 19;
    const int MagnifierScale = 8;
    const int PanelPadding = 8;
    const int CursorOffset = 24;
    const int CursorCrossRadius = 10;
    const int CursorCrossGap = 4;

    static readonly WndProcDelegate s_wndProc = StaticWndProc;

    readonly int _virtualLeft;
    readonly int _virtualTop;
    readonly int _width;
    readonly int _height;

    readonly nint _memoryDc;
    readonly nint _memoryBitmap;
    readonly nint _memoryOldBitmap;

    readonly nint _borderPen;
    readonly nint _crossPen;
    readonly uint _textColor;
    readonly nint _panelBrush;
    readonly nint _nullBrush;
    readonly nint _crossCursor;
    readonly nint _infoFont;

    nint _hwnd;
    nint _hInstance;
    bool _classRegistered;
    string? _windowClassName;
    GCHandle _selfHandle;
    bool _selfHandleAllocated;

    bool _completed;
    bool _hasOverlay;
    bool _isBackgroundPainted;
    POINT _lastClientPoint;
    RECT _lastOverlayRect;
    PointPickerResult? _result;

    public static PointPickerResult? ShowDialog()
    {
        using var picker = new NativePointColorPicker();
        return picker.ShowInternal();
    }

    NativePointColorPicker()
    {
        _virtualLeft = GetSystemMetrics(SM_XVIRTUALSCREEN);
        _virtualTop = GetSystemMetrics(SM_YVIRTUALSCREEN);
        _width = GetSystemMetrics(SM_CXVIRTUALSCREEN);
        _height = GetSystemMetrics(SM_CYVIRTUALSCREEN);

        var screenDc = GetDC(nint.Zero);
        _memoryDc = CreateCompatibleDC(screenDc);
        if (_memoryDc == nint.Zero)
        {
            ReleaseDC(nint.Zero, screenDc);
            throw new InvalidOperationException("Failed to create memory DC for point picker.");
        }

        _memoryBitmap = CreateCompatibleBitmap(screenDc, _width, _height);
        if (_memoryBitmap == nint.Zero)
        {
            ReleaseDC(nint.Zero, screenDc);
            DeleteDC(_memoryDc);
            throw new InvalidOperationException("Failed to create memory bitmap for point picker.");
        }

        _memoryOldBitmap = SelectObject(_memoryDc, _memoryBitmap);
        if (!BitBlt(_memoryDc, 0, 0, _width, _height, screenDc, _virtualLeft, _virtualTop, SRCCOPY))
        {
            ReleaseDC(nint.Zero, screenDc);
            SelectObject(_memoryDc, _memoryOldBitmap);
            DeleteObject(_memoryBitmap);
            DeleteDC(_memoryDc);
            throw new InvalidOperationException("Failed to capture initial screen bitmap for point picker.");
        }

        _borderPen = CreatePen(PS_SOLID, 1, ToColorRef(255, 255, 255));
        _crossPen = CreatePen(PS_SOLID, 1, ToColorRef(255, 0, 0));
        _panelBrush = CreateSolidBrush(ToColorRef(20, 20, 20));
        _nullBrush = GetStockObject(NULL_BRUSH);
        _textColor = ToColorRef(154, 205, 50);
        _crossCursor = LoadCursorW(nint.Zero, (nint)IDC_CROSS);
        var dpiY = GetDeviceCaps(screenDc, LOGPIXELSY);
        var fontHeight = -Math.Max(11, (9 * dpiY + 36) / 72);
        _infoFont = CreateFontW(
            fontHeight,
            0,
            0,
            0,
            FW_NORMAL,
            0,
            0,
            0,
            DEFAULT_CHARSET,
            OUT_DEFAULT_PRECIS,
            CLIP_DEFAULT_PRECIS,
            DEFAULT_QUALITY,
            DEFAULT_PITCH,
            "Segoe UI"
        );
        ReleaseDC(nint.Zero, screenDc);
    }

    public void Dispose()
    {
        CloseWindow();
        CleanupWindowClass();

        if (_memoryDc != nint.Zero && _memoryOldBitmap != nint.Zero)
            SelectObject(_memoryDc, _memoryOldBitmap);

        if (_memoryBitmap != nint.Zero)
            DeleteObject(_memoryBitmap);

        if (_memoryDc != nint.Zero)
            DeleteDC(_memoryDc);

        if (_borderPen != nint.Zero)
            DeleteObject(_borderPen);

        if (_crossPen != nint.Zero)
            DeleteObject(_crossPen);

        if (_panelBrush != nint.Zero)
            DeleteObject(_panelBrush);

        if (_infoFont != nint.Zero)
            DeleteObject(_infoFont);
    }

    PointPickerResult? ShowInternal()
    {
        RegisterWindowClass();

        _selfHandle = GCHandle.Alloc(this);
        _selfHandleAllocated = true;

        _hwnd = CreateWindowExW(
            WS_EX_TOPMOST | WS_EX_TOOLWINDOW,
            _windowClassName!,
            string.Empty,
            WS_POPUP | WS_VISIBLE,
            _virtualLeft,
            _virtualTop,
            _width,
            _height,
            nint.Zero,
            nint.Zero,
            _hInstance,
            GCHandle.ToIntPtr(_selfHandle)
        );

        if (_hwnd == nint.Zero)
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Failed to create native picker window.");

        ShowWindow(_hwnd, SW_SHOW);
        UpdateWindow(_hwnd);
        SetForegroundWindow(_hwnd);
        SetFocus(_hwnd);
        SetCapture(_hwnd);

        while (!_completed)
        {
            var gm = GetMessageW(out var msg, nint.Zero, 0, 0);
            if (gm <= 0)
                break;

            TranslateMessage(ref msg);
            DispatchMessageW(ref msg);
        }

        if (!_completed)
            _result = null;

        CloseWindow();
        CleanupWindowClass();

        return _result;
    }

    void RegisterWindowClass()
    {
        if (_classRegistered)
            return;

        _hInstance = GetModuleHandleW(null);
        _windowClassName = $"Darkraise.NativeColorPicker.{Guid.NewGuid():N}";

        var wc = new WNDCLASSEX
        {
            CbSize = (uint)Marshal.SizeOf<WNDCLASSEX>(),
            Style = 0,
            LpfnWndProc = s_wndProc,
            CbClsExtra = 0,
            CbWndExtra = 0,
            HInstance = _hInstance,
            HIcon = nint.Zero,
            HCursor = _crossCursor,
            HbrBackground = nint.Zero,
            LpszMenuName = null,
            LpszClassName = _windowClassName,
            HIconSm = nint.Zero,
        };

        if (RegisterClassExW(ref wc) == 0)
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Failed to register native picker window class.");

        _classRegistered = true;
    }

    void CleanupWindowClass()
    {
        if (_selfHandleAllocated)
        {
            _selfHandle.Free();
            _selfHandleAllocated = false;
        }

        if (_classRegistered && !string.IsNullOrEmpty(_windowClassName))
        {
            UnregisterClassW(_windowClassName, _hInstance);
            _classRegistered = false;
        }
    }

    void CloseWindow()
    {
        ReleaseCapture();

        if (_hwnd != nint.Zero)
        {
            if (IsWindow(_hwnd))
                DestroyWindow(_hwnd);

            _hwnd = nint.Zero;
        }
    }

    static nint StaticWndProc(nint hWnd, uint msg, nint wParam, nint lParam)
    {
        if (msg == WM_NCCREATE)
        {
            var cs = Marshal.PtrToStructure<CREATESTRUCTW>(lParam);
            SetWindowLongPtrW(hWnd, GWLP_USERDATA, cs.LpCreateParams);
        }

        var userdata = GetWindowLongPtrW(hWnd, GWLP_USERDATA);
        if (userdata != nint.Zero)
        {
            var handle = GCHandle.FromIntPtr(userdata);
            if (handle.Target is NativePointColorPicker picker)
                return picker.InstanceWndProc(hWnd, (int)msg, wParam, lParam);
        }

        return DefWindowProcW(hWnd, msg, wParam, lParam);
    }

    nint InstanceWndProc(nint hwnd, int msg, nint wParam, nint lParam)
    {
        switch (msg)
        {
            case WM_PAINT:
                PaintAll(hwnd);
                return nint.Zero;

            case WM_ERASEBKGND:
                return (nint)1;

            case WM_SETCURSOR:
                if (_crossCursor != nint.Zero)
                    SetCursor(_crossCursor);
                return (nint)1;

            case WM_MOUSEMOVE:
                RenderFrame(hwnd, PointFromLParam(lParam));
                return nint.Zero;

            case WM_LBUTTONDOWN:
                SelectPoint(PointFromLParam(lParam));
                return nint.Zero;

            case WM_RBUTTONDOWN:
                Cancel();
                return nint.Zero;

            case WM_KEYDOWN:
                if ((int)wParam == VK_ESCAPE)
                {
                    Cancel();
                    return nint.Zero;
                }

                if ((int)wParam == VK_F3)
                {
                    if (GetCursorPos(out var pt))
                    {
                        SelectPoint(new POINT { X = pt.X - _virtualLeft, Y = pt.Y - _virtualTop });
                    }
                    return nint.Zero;
                }
                break;

            case WM_DESTROY:
                ReleaseCapture();
                return nint.Zero;

            case WM_NCDESTROY:
                SetWindowLongPtrW(hwnd, GWLP_USERDATA, nint.Zero);
                _hwnd = nint.Zero;
                return nint.Zero;
        }

        return DefWindowProcW(hwnd, (uint)msg, wParam, lParam);
    }

    void PaintAll(nint hwnd)
    {
        var ps = new PAINTSTRUCT();
        var dc = BeginPaint(hwnd, ref ps);
        try
        {
            BlitBackground(dc, new RECT(0, 0, _width, _height));
            _isBackgroundPainted = true;

            if (_hasOverlay)
                _lastOverlayRect = DrawOverlay(dc, _lastClientPoint);
        }
        finally
        {
            EndPaint(hwnd, ref ps);
        }
    }

    void RenderFrame(nint hwnd, POINT clientPoint)
    {
        clientPoint = ClampToClient(clientPoint);

        var dc = GetDC(hwnd);
        try
        {
            if (!_isBackgroundPainted)
            {
                BlitBackground(dc, new RECT(0, 0, _width, _height));
                _isBackgroundPainted = true;
            }

            if (_hasOverlay)
                BlitBackground(dc, _lastOverlayRect);

            _lastOverlayRect = DrawOverlay(dc, clientPoint);
            _lastClientPoint = clientPoint;
            _hasOverlay = true;
        }
        finally
        {
            ReleaseDC(hwnd, dc);
        }
    }

    RECT DrawOverlay(nint dc, POINT clientPoint)
    {
        var color = GetColorAt(clientPoint.X, clientPoint.Y);

        int magnifierImageSize = SamplePixels * MagnifierScale;
        int panelWidth = Math.Max(magnifierImageSize + PanelPadding * 2, 250);
        const int textAreaHeight = 34;
        const int textLineHeight = 14;
        int panelHeight = magnifierImageSize + PanelPadding * 2 + textAreaHeight;

        int panelX = clientPoint.X + CursorOffset;
        int panelY = clientPoint.Y + CursorOffset;

        if (panelX + panelWidth > _width - 8)
            panelX = clientPoint.X - panelWidth - CursorOffset;

        if (panelY + panelHeight > _height - 8)
            panelY = clientPoint.Y - panelHeight - CursorOffset;

        panelX = Math.Clamp(panelX, 8, Math.Max(8, _width - panelWidth - 8));
        panelY = Math.Clamp(panelY, 8, Math.Max(8, _height - panelHeight - 8));

        var panelRect = new RECT(panelX, panelY, panelX + panelWidth, panelY + panelHeight);
        FillRect(dc, ref panelRect, _panelBrush);
        DrawRect(dc, panelRect, _borderPen);

        int srcX = Math.Clamp(clientPoint.X - (SamplePixels / 2), 0, Math.Max(0, _width - SamplePixels));
        int srcY = Math.Clamp(clientPoint.Y - (SamplePixels / 2), 0, Math.Max(0, _height - SamplePixels));
        int destX = panelX + PanelPadding;
        int destY = panelY + PanelPadding;

        StretchBlt(
            dc,
            destX,
            destY,
            magnifierImageSize,
            magnifierImageSize,
            _memoryDc,
            srcX,
            srcY,
            SamplePixels,
            SamplePixels,
            SRCCOPY
        );

        var magnifierRect = new RECT(destX - 1, destY - 1, destX + magnifierImageSize + 1, destY + magnifierImageSize + 1);
        DrawRect(dc, magnifierRect, _borderPen);

        int centerX = destX + (magnifierImageSize / 2);
        int centerY = destY + (magnifierImageSize / 2);
        DrawLine(dc, centerX, destY, centerX, destY + magnifierImageSize, _crossPen);
        DrawLine(dc, destX, centerY, destX + magnifierImageSize, centerY, _crossPen);

        var swatchRect = new RECT(destX + magnifierImageSize + 10, destY, destX + magnifierImageSize + 34, destY + 24);
        using var swatchBrush = new SafeGdiBrush(CreateSolidBrush(ToColorRef(color.R, color.G, color.B)));
        FillRect(dc, ref swatchRect, swatchBrush.Handle);
        DrawRect(dc, swatchRect, _borderPen);

        var screenX = clientPoint.X + _virtualLeft;
        var screenY = clientPoint.Y + _virtualTop;
        var infoLine = $"({screenX}, {screenY})  #{color.R:X2}{color.G:X2}{color.B:X2}";
        const string guideLine = "Click/F3 pick  Esc cancel";
        var textTop = panelY + panelHeight - textAreaHeight + 1;
        var infoRect = new RECT(panelX + PanelPadding, textTop, panelX + panelWidth - PanelPadding, textTop + textLineHeight);
        var guideRect = new RECT(
            panelX + PanelPadding,
            textTop + textLineHeight + 1,
            panelX + panelWidth - PanelPadding,
            panelY + panelHeight - 2
        );

        var oldFont = nint.Zero;
        if (_infoFont != nint.Zero)
            oldFont = SelectObject(dc, _infoFont);

        SetBkMode(dc, TRANSPARENT);
        SetTextColor(dc, _textColor);
        DrawTextW(dc, infoLine, infoLine.Length, ref infoRect, DT_SINGLELINE | DT_NOPREFIX | DT_END_ELLIPSIS);
        DrawTextW(dc, guideLine, guideLine.Length, ref guideRect, DT_SINGLELINE | DT_NOPREFIX | DT_END_ELLIPSIS);

        if (oldFont != nint.Zero)
            SelectObject(dc, oldFont);

        var cursorRect = DrawCursorCross(dc, clientPoint.X, clientPoint.Y);
        return Union(panelRect, cursorRect);
    }

    RECT DrawCursorCross(nint dc, int x, int y)
    {
        int minX = 0;
        int minY = 0;
        int maxX = _width - 1;
        int maxY = _height - 1;

        DrawLine(dc, Math.Max(minX, x - CursorCrossRadius), y, Math.Max(minX, x - CursorCrossGap), y, _crossPen);
        DrawLine(dc, Math.Min(maxX, x + CursorCrossGap), y, Math.Min(maxX, x + CursorCrossRadius), y, _crossPen);
        DrawLine(dc, x, Math.Max(minY, y - CursorCrossRadius), x, Math.Max(minY, y - CursorCrossGap), _crossPen);
        DrawLine(dc, x, Math.Min(maxY, y + CursorCrossGap), x, Math.Min(maxY, y + CursorCrossRadius), _crossPen);

        return new RECT(
            Math.Max(0, x - CursorCrossRadius - 1),
            Math.Max(0, y - CursorCrossRadius - 1),
            Math.Min(_width, x + CursorCrossRadius + 2),
            Math.Min(_height, y + CursorCrossRadius + 2)
        );
    }

    void BlitBackground(nint dc, RECT rect)
    {
        var clipped = IntersectWithClient(rect);
        if (clipped.Right <= clipped.Left || clipped.Bottom <= clipped.Top)
            return;

        int width = clipped.Right - clipped.Left;
        int height = clipped.Bottom - clipped.Top;
        BitBlt(dc, clipped.Left, clipped.Top, width, height, _memoryDc, clipped.Left, clipped.Top, SRCCOPY);
    }

    void SelectPoint(POINT clientPoint)
    {
        if (_completed)
            return;

        clientPoint = ClampToClient(clientPoint);

        int screenX = clientPoint.X + _virtualLeft;
        int screenY = clientPoint.Y + _virtualTop;
        uint argb = GetPixelArgb(clientPoint.X, clientPoint.Y);
        var hwnd = GetWindowFromScreenPoint(screenX, screenY);

        _result = new PointPickerResult(new AutoPoint(screenX, screenY), argb, hwnd);
        _completed = true;
        CloseWindow();
    }

    void Cancel()
    {
        if (_completed)
            return;

        _result = null;
        _completed = true;
        CloseWindow();
    }

    nint GetWindowFromScreenPoint(int screenX, int screenY)
    {
        if (_hwnd == nint.Zero)
            return nint.Zero;

        var exStyle = GetWindowLongPtrW(_hwnd, GWL_EXSTYLE);

        try
        {
            SetWindowLongPtrW(_hwnd, GWL_EXSTYLE, (nint)(exStyle.ToInt64() | WS_EX_TRANSPARENT));
            return WindowFromPoint(new POINT { X = screenX, Y = screenY });
        }
        finally
        {
            SetWindowLongPtrW(_hwnd, GWL_EXSTYLE, exStyle);
        }
    }

    Pixel GetColorAt(int x, int y)
    {
        var argb = GetPixelArgb(x, y);
        return new Pixel
        {
            R = (byte)((argb >> 16) & 0xFF),
            G = (byte)((argb >> 8) & 0xFF),
            B = (byte)(argb & 0xFF),
        };
    }

    uint GetPixelArgb(int x, int y)
    {
        var colorRef = GetPixel(_memoryDc, x, y);
        var r = colorRef & 0xFF;
        var g = (colorRef >> 8) & 0xFF;
        var b = (colorRef >> 16) & 0xFF;
        return 0xFF000000u | (r << 16) | (g << 8) | b;
    }

    POINT ClampToClient(POINT point)
    {
        point.X = Math.Clamp(point.X, 0, Math.Max(0, _width - 1));
        point.Y = Math.Clamp(point.Y, 0, Math.Max(0, _height - 1));
        return point;
    }

    RECT IntersectWithClient(RECT rect)
    {
        return new RECT(
            Math.Clamp(rect.Left, 0, _width),
            Math.Clamp(rect.Top, 0, _height),
            Math.Clamp(rect.Right, 0, _width),
            Math.Clamp(rect.Bottom, 0, _height)
        );
    }

    static RECT Union(RECT a, RECT b)
    {
        return new RECT(
            Math.Min(a.Left, b.Left),
            Math.Min(a.Top, b.Top),
            Math.Max(a.Right, b.Right),
            Math.Max(a.Bottom, b.Bottom)
        );
    }

    static uint ToColorRef(byte r, byte g, byte b) => (uint)(r | (g << 8) | (b << 16));

    static POINT PointFromLParam(nint lParam)
    {
        long value = lParam.ToInt64();
        return new POINT { X = unchecked((short)(value & 0xFFFF)), Y = unchecked((short)((value >> 16) & 0xFFFF)) };
    }

    static void DrawLine(nint dc, int x1, int y1, int x2, int y2, nint pen)
    {
        var oldPen = SelectObject(dc, pen);
        MoveToEx(dc, x1, y1, nint.Zero);
        LineTo(dc, x2, y2);
        SelectObject(dc, oldPen);
    }

    void DrawRect(nint dc, RECT rect, nint pen)
    {
        var oldPen = SelectObject(dc, pen);
        var oldBrush = SelectObject(dc, _nullBrush);
        Rectangle(dc, rect.Left, rect.Top, rect.Right, rect.Bottom);
        SelectObject(dc, oldBrush);
        SelectObject(dc, oldPen);
    }

    struct Pixel
    {
        public byte R;
        public byte G;
        public byte B;
    }

    sealed class SafeGdiBrush : IDisposable
    {
        public nint Handle { get; }

        public SafeGdiBrush(nint handle)
        {
            Handle = handle;
        }

        public void Dispose()
        {
            if (Handle != nint.Zero)
                DeleteObject(Handle);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;

        public RECT(int left, int top, int right, int bottom)
        {
            Left = left;
            Top = top;
            Right = right;
            Bottom = bottom;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct PAINTSTRUCT
    {
        public nint Hdc;
        public int FErase;
        public RECT RcPaint;
        public int FRestore;
        public int FIncUpdate;

        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)]
        public byte[] RgbReserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct MSG
    {
        public nint Hwnd;
        public uint Message;
        public nuint WParam;
        public nint LParam;
        public uint Time;
        public POINT Pt;
        public uint LPrivate;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct WNDCLASSEX
    {
        public uint CbSize;
        public uint Style;
        public WndProcDelegate LpfnWndProc;
        public int CbClsExtra;
        public int CbWndExtra;
        public nint HInstance;
        public nint HIcon;
        public nint HCursor;
        public nint HbrBackground;

        [MarshalAs(UnmanagedType.LPWStr)]
        public string? LpszMenuName;

        [MarshalAs(UnmanagedType.LPWStr)]
        public string LpszClassName;
        public nint HIconSm;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct CREATESTRUCTW
    {
        public nint LpCreateParams;
        public nint HInstance;
        public nint HMenu;
        public nint HwndParent;
        public int Cy;
        public int Cx;
        public int Y;
        public int X;
        public int Style;
        public nint LpszName;
        public nint LpszClass;
        public uint DwExStyle;
    }

    delegate nint WndProcDelegate(nint hWnd, uint msg, nint wParam, nint lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern nint GetModuleHandleW(string? lpModuleName);

    [DllImport("user32.dll")]
    static extern int GetSystemMetrics(int nIndex);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern ushort RegisterClassExW(ref WNDCLASSEX lpwcx);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool UnregisterClassW(string lpClassName, nint hInstance);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern nint CreateWindowExW(
        uint dwExStyle,
        string lpClassName,
        string lpWindowName,
        uint dwStyle,
        int x,
        int y,
        int nWidth,
        int nHeight,
        nint hWndParent,
        nint hMenu,
        nint hInstance,
        nint lpParam
    );

    [DllImport("user32.dll")]
    static extern bool DestroyWindow(nint hWnd);

    [DllImport("user32.dll")]
    static extern bool IsWindow(nint hWnd);

    [DllImport("user32.dll")]
    static extern nint DefWindowProcW(nint hWnd, uint msg, nint wParam, nint lParam);

    [DllImport("user32.dll")]
    static extern nint BeginPaint(nint hWnd, ref PAINTSTRUCT lpPaint);

    [DllImport("user32.dll")]
    static extern bool EndPaint(nint hWnd, ref PAINTSTRUCT lpPaint);

    [DllImport("user32.dll")]
    static extern nint GetDC(nint hWnd);

    [DllImport("user32.dll")]
    static extern int ReleaseDC(nint hWnd, nint hDc);

    [DllImport("user32.dll")]
    static extern bool UpdateWindow(nint hWnd);

    [DllImport("user32.dll")]
    static extern nint SetFocus(nint hWnd);

    [DllImport("user32.dll")]
    static extern bool SetForegroundWindow(nint hWnd);

    [DllImport("user32.dll")]
    static extern bool ShowWindow(nint hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    static extern nint SetCapture(nint hWnd);

    [DllImport("user32.dll")]
    static extern bool ReleaseCapture();

    [DllImport("user32.dll")]
    static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll")]
    static extern nint WindowFromPoint(POINT point);

    [DllImport("user32.dll")]
    static extern nint LoadCursorW(nint hInstance, nint lpCursorName);

    [DllImport("user32.dll")]
    static extern nint SetCursor(nint hCursor);

    [DllImport("user32.dll")]
    static extern int GetMessageW(out MSG lpMsg, nint hWnd, uint wMsgFilterMin, uint wMsgFilterMax);

    [DllImport("user32.dll")]
    static extern bool TranslateMessage(ref MSG lpMsg);

    [DllImport("user32.dll")]
    static extern nint DispatchMessageW(ref MSG lpMsg);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    static extern nint GetWindowLongPtrW(nint hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    static extern nint SetWindowLongPtrW(nint hWnd, int nIndex, nint dwNewLong);

    [DllImport("gdi32.dll")]
    static extern nint CreateCompatibleDC(nint hdc);

    [DllImport("gdi32.dll")]
    static extern nint CreateCompatibleBitmap(nint hdc, int cx, int cy);

    [DllImport("gdi32.dll")]
    static extern bool DeleteDC(nint hdc);

    [DllImport("gdi32.dll")]
    static extern bool BitBlt(nint hdc, int x, int y, int cx, int cy, nint hdcSrc, int x1, int y1, int rop);

    [DllImport("gdi32.dll")]
    static extern bool StretchBlt(nint hdc, int x, int y, int cx, int cy, nint hdcSrc, int x1, int y1, int cx1, int cy1, int rop);

    [DllImport("gdi32.dll")]
    static extern uint GetPixel(nint hdc, int x, int y);

    [DllImport("gdi32.dll")]
    static extern nint CreatePen(int iStyle, int cWidth, uint color);

    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
    static extern nint CreateFontW(
        int cHeight,
        int cWidth,
        int cEscapement,
        int cOrientation,
        int cWeight,
        uint bItalic,
        uint bUnderline,
        uint bStrikeOut,
        uint iCharSet,
        uint iOutPrecision,
        uint iClipPrecision,
        uint iQuality,
        uint iPitchAndFamily,
        string? pszFaceName
    );

    [DllImport("gdi32.dll")]
    static extern int GetDeviceCaps(nint hdc, int index);

    [DllImport("gdi32.dll")]
    static extern nint CreateSolidBrush(uint color);

    [DllImport("gdi32.dll")]
    static extern nint SelectObject(nint hdc, nint h);

    [DllImport("gdi32.dll")]
    static extern bool DeleteObject(nint hObject);

    [DllImport("gdi32.dll")]
    static extern bool MoveToEx(nint hdc, int x, int y, nint lpPoint);

    [DllImport("gdi32.dll")]
    static extern bool LineTo(nint hdc, int x, int y);

    [DllImport("gdi32.dll")]
    static extern bool Rectangle(nint hdc, int left, int top, int right, int bottom);

    [DllImport("gdi32.dll")]
    static extern int SetBkMode(nint hdc, int mode);

    [DllImport("gdi32.dll")]
    static extern uint SetTextColor(nint hdc, uint color);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern int DrawTextW(nint hdc, string lpchText, int cchText, ref RECT lprc, uint format);

    [DllImport("user32.dll")]
    static extern int FillRect(nint hdc, ref RECT lprc, nint hbr);

    [DllImport("gdi32.dll")]
    static extern nint GetStockObject(int i);
}
