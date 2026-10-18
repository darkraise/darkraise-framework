using System.Runtime.InteropServices;

namespace Darkraise.Win32UI.Automation.Dialog;

/// <summary>
/// Internal helper that creates a lightweight native Win32 input dialog using
/// CreateWindowExW and a custom message loop — no WinForms, WPF, or third-party
/// libraries required.
/// </summary>
/// <remarks>
/// The dialog layout is constructed entirely from Win32 calls:
/// <list type="bullet">
///   <item>A top-level overlapped window acts as the dialog frame.</item>
///   <item>A STATIC control displays the prompt text.</item>
///   <item>An EDIT control accepts user input.</item>
///   <item>Two BUTTON controls provide OK and Cancel.</item>
/// </list>
/// The message loop runs on the calling thread, which must be an STA thread.
/// <c>AutomationDialog.ShowInput</c> runs this on a dedicated STA thread.
/// </remarks>
internal static class InputDialogHelper
{
    // -------------------------------------------------------------------------
    // P/Invoke surface (local — not exposed to the rest of the codebase)
    // -------------------------------------------------------------------------

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern nint CreateWindowExW(
        uint dwExStyle,
        string lpClassName,
        string? lpWindowName,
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

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern nint SendMessageW(nint hWnd, uint msg, nint wParam, nint lParam);

    [DllImport("user32.dll")]
    static extern bool ShowWindow(nint hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    static extern bool UpdateWindow(nint hWnd);

    [DllImport("user32.dll")]
    static extern bool DestroyWindow(nint hWnd);

    [DllImport("user32.dll")]
    static extern int GetMessageW(out MSG msg, nint hWnd, uint filterMin, uint filterMax);

    [DllImport("user32.dll")]
    static extern bool TranslateMessage(ref MSG msg);

    [DllImport("user32.dll")]
    static extern nint DispatchMessageW(ref MSG msg);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern ushort RegisterClassExW(ref WNDCLASSEX lpwcx);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern bool UnregisterClassW(string lpClassName, nint hInstance);

    [DllImport("user32.dll")]
    static extern bool SetForegroundWindow(nint hWnd);

    [DllImport("user32.dll")]
    static extern nint SetFocus(nint hWnd);

    [DllImport("user32.dll")]
    static extern nint GetDlgItem(nint hDlg, int nIDDlgItem);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern int GetWindowTextLengthW(nint hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern int GetWindowTextW(nint hWnd, char[] lpString, int nMaxCount);

    [DllImport("user32.dll")]
    static extern bool PostQuitMessage(int nExitCode);

    [DllImport("user32.dll")]
    static extern nint DefWindowProcW(nint hWnd, uint msg, nint wParam, nint lParam);

    [DllImport("user32.dll")]
    static extern bool GetClientRect(nint hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    static extern bool MoveWindow(nint hWnd, int x, int y, int width, int height, bool repaint);

    [DllImport("user32.dll")]
    static extern bool SetWindowPos(nint hWnd, nint hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);

    [DllImport("user32.dll")]
    static extern nint GetSystemMetrics(int nIndex);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern nint GetModuleHandleW(string? lpModuleName);

    [DllImport("user32.dll")]
    static extern nint LoadCursorW(nint hInstance, nint lpCursorName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern nint SendDlgItemMessageW(nint hDlg, int nIDDlgItem, uint msg, nint wParam, nint lParam);

    [DllImport("user32.dll")]
    static extern bool InvalidateRect(nint hWnd, nint lpRect, bool bErase);

    // -------------------------------------------------------------------------
    // Win32 constants
    // -------------------------------------------------------------------------

    const uint WS_OVERLAPPEDWINDOW = 0x00CF0000;
    const uint WS_VISIBLE = 0x10000000;
    const uint WS_CHILD = 0x40000000;
    const uint WS_TABSTOP = 0x00010000;
    const uint WS_GROUP = 0x00020000;
    const uint WS_BORDER = 0x00800000;
    const uint ES_AUTOHSCROLL = 0x0080;
    const uint SS_LEFT = 0x00000000;
    const uint BS_PUSHBUTTON = 0x00000000;
    const uint BS_DEFPUSHBUTTON = 0x00000001;
    const uint WM_CREATE = 0x0001;
    const uint WM_COMMAND = 0x0111;
    const uint WM_CLOSE = 0x0010;
    const uint WM_DESTROY = 0x0002;
    const uint WM_SETTEXT = 0x000C;
    const uint WM_GETTEXT = 0x000D;
    const uint WM_GETTEXTLENGTH = 0x000E;
    const uint EM_SETSEL = 0x00B1;
    const int BN_CLICKED = 0;
    const int HIWORD_SHIFT = 16;
    const int ID_OK = 1;
    const int ID_CANCEL = 2;
    const int ID_EDIT = 100;
    const int ID_PROMPT = 101;
    const int SW_SHOW = 5;
    const int SM_CXSCREEN = 0;
    const int SM_CYSCREEN = 1;
    const uint SWP_NOZORDER = 0x0004;

    // -------------------------------------------------------------------------
    // State shared between the WndProc and the Show method
    // -------------------------------------------------------------------------

    // Each invocation uses a unique class name to avoid race conditions when
    // ShowInput is called concurrently.
    [ThreadStatic]
    static string? _resultValue;

    [ThreadStatic]
    static bool _accepted;

    [ThreadStatic]
    static nint _editHandle;

    [ThreadStatic]
    static string? _defaultText;

    // WndProc delegate must stay alive for the lifetime of the window.
    [ThreadStatic]
    static WndProcDelegate? _wndProc;

    delegate nint WndProcDelegate(nint hWnd, uint msg, nint wParam, nint lParam);

    // -------------------------------------------------------------------------
    // Public entry point
    // -------------------------------------------------------------------------

    /// <summary>
    /// Shows the input dialog on the current (STA) thread.
    /// Returns the entered text, or <see langword="null"/> if cancelled.
    /// Once <paramref name="cancellationToken"/> is cancelled the dialog closes as if Cancel were clicked.
    /// </summary>
    internal static string? Show(string prompt, string title, string defaultValue, CancellationToken cancellationToken)
    {
        _accepted = false;
        _resultValue = null;
        _defaultText = defaultValue;

        var className = $"DrkInputDlg_{Environment.CurrentManagedThreadId}_{Environment.TickCount64}";
        var hInstance = GetModuleHandleW(null);

        _wndProc = WndProc;
        var wc = new WNDCLASSEX
        {
            CbSize = (uint)Marshal.SizeOf<WNDCLASSEX>(),
            Style = 0,
            LpfnWndProc = Marshal.GetFunctionPointerForDelegate(_wndProc),
            CbClsExtra = 0,
            CbWndExtra = 0,
            HInstance = hInstance,
            HIcon = nint.Zero,
            HCursor = LoadCursorW(nint.Zero, (nint)32512), // IDC_ARROW
            HbrBackground = (nint)6, // COLOR_WINDOW + 1
            LpszMenuName = null,
            ClassName = className,
            HIconSm = nint.Zero,
        };

        var atom = RegisterClassExW(ref wc);
        if (atom == 0)
            return null;

        // Dialog dimensions
        const int dlgW = 400;
        const int dlgH = 160;

        // Centre on screen
        var screenW = (int)GetSystemMetrics(SM_CXSCREEN);
        var screenH = (int)GetSystemMetrics(SM_CYSCREEN);
        var startX = (screenW - dlgW) / 2;
        var startY = (screenH - dlgH) / 2;

        var hWnd = CreateWindowExW(
            0,
            className,
            title,
            WS_OVERLAPPEDWINDOW
                & ~(uint)
                    0x00040000 /* ~WS_THICKFRAME */
            , // no resizing
            startX,
            startY,
            dlgW,
            dlgH,
            nint.Zero,
            nint.Zero,
            hInstance,
            nint.Zero
        );

        if (hWnd == nint.Zero)
        {
            UnregisterClassW(className, hInstance);
            return null;
        }

        // Store the prompt in the STATIC child (created in WM_CREATE via CreateWindowExW).
        // We need to set text after the window is created; do it via SendMessage.
        SendMessageW(GetDlgItem(hWnd, ID_PROMPT), WM_SETTEXT, 0, Marshal.StringToHGlobalUni(prompt));

        ShowWindow(hWnd, SW_SHOW);
        UpdateWindow(hWnd);
        SetForegroundWindow(hWnd);

        // The token is polled from this thread's own loop, so the close never races the window across threads.
        Interop.TimerProc? cancelPoll = null;
        nuint cancelTimer = 0;
        if (cancellationToken.CanBeCanceled)
        {
            cancelPoll = (_, _, _, _) =>
            {
                if (cancellationToken.IsCancellationRequested)
                    SendMessageW(hWnd, WM_CLOSE, 0, 0);
            };
            cancelTimer = Interop.NativeMethods.SetTimer(
                0,
                0,
                AutomationDialog.CancelPollMilliseconds,
                Marshal.GetFunctionPointerForDelegate(cancelPoll)
            );
            if (cancelTimer == 0)
            {
                DestroyWindow(hWnd);
                UnregisterClassW(className, hInstance);
                throw new InvalidOperationException("SetTimer failed, so the input dialog could not be made cancellable.");
            }
        }

        // Standard message loop — runs until PostQuitMessage is called.
        while (GetMessageW(out var msg, nint.Zero, 0, 0) > 0)
        {
            TranslateMessage(ref msg);
            DispatchMessageW(ref msg);
        }

        if (cancelTimer != 0)
            Interop.NativeMethods.KillTimer(0, cancelTimer);
        GC.KeepAlive(cancelPoll);

        UnregisterClassW(className, hInstance);

        return _accepted ? _resultValue : null;
    }

    // -------------------------------------------------------------------------
    // Window procedure
    // -------------------------------------------------------------------------

    static nint WndProc(nint hWnd, uint msg, nint wParam, nint lParam)
    {
        switch (msg)
        {
            case WM_CREATE:
                CreateChildren(hWnd);
                return 0;

            case WM_COMMAND:
            {
                var notificationCode = (int)(wParam >> HIWORD_SHIFT) & 0xFFFF;
                var controlId = (int)(wParam & 0xFFFF);

                if (notificationCode == BN_CLICKED)
                {
                    if (controlId == ID_OK)
                    {
                        // Read text from the edit control.
                        var editHwnd = _editHandle != nint.Zero ? _editHandle : GetDlgItem(hWnd, ID_EDIT);

                        var len = GetWindowTextLengthW(editHwnd);
                        if (len > 0)
                        {
                            var buf = new char[len + 1];
                            var copied = GetWindowTextW(editHwnd, buf, buf.Length);
                            _resultValue = new string(buf, 0, copied);
                        }
                        else
                        {
                            _resultValue = "";
                        }

                        _accepted = true;
                        DestroyWindow(hWnd);
                        return 0;
                    }

                    if (controlId == ID_CANCEL)
                    {
                        _accepted = false;
                        DestroyWindow(hWnd);
                        return 0;
                    }
                }

                break;
            }

            case WM_CLOSE:
                _accepted = false;
                DestroyWindow(hWnd);
                return 0;

            case WM_DESTROY:
                PostQuitMessage(0);
                return 0;
        }

        return DefWindowProcW(hWnd, msg, wParam, lParam);
    }

    // -------------------------------------------------------------------------
    // Child control creation
    // -------------------------------------------------------------------------

    static void CreateChildren(nint hWnd)
    {
        const int margin = 12;
        const int btnW = 80;
        const int btnH = 26;
        const int editH = 24;
        const int labelH = 20;

        // Approximate client area (dlgW=400, dlgH=160 minus caption/border overhead)
        const int clientW = 384;

        var hInstance = GetModuleHandleW(null);

        // Prompt label (STATIC)
        CreateWindowExW(
            0,
            "STATIC",
            "",
            WS_CHILD | WS_VISIBLE | SS_LEFT,
            margin,
            margin,
            clientW - margin * 2,
            labelH,
            hWnd,
            (nint)ID_PROMPT,
            hInstance,
            nint.Zero
        );

        // Edit control
        var editHwnd = CreateWindowExW(
            0x0200 /* WS_EX_CLIENTEDGE */
            ,
            "EDIT",
            "",
            WS_CHILD | WS_VISIBLE | WS_BORDER | WS_TABSTOP | ES_AUTOHSCROLL,
            margin,
            margin + labelH + 6,
            clientW - margin * 2,
            editH,
            hWnd,
            (nint)ID_EDIT,
            hInstance,
            nint.Zero
        );

        _editHandle = editHwnd;

        // Pre-fill default value.
        if (!string.IsNullOrEmpty(_defaultText))
        {
            SendMessageW(editHwnd, WM_SETTEXT, 0, Marshal.StringToHGlobalUni(_defaultText));
            // Select all text so the user can immediately type to replace.
            SendMessageW(editHwnd, EM_SETSEL, 0, -1);
        }

        SetFocus(editHwnd);

        // OK button
        var btnTop = margin + labelH + 6 + editH + 12;
        CreateWindowExW(
            0,
            "BUTTON",
            "OK",
            WS_CHILD | WS_VISIBLE | WS_TABSTOP | BS_DEFPUSHBUTTON,
            clientW - margin - btnW * 2 - 6,
            btnTop,
            btnW,
            btnH,
            hWnd,
            (nint)ID_OK,
            hInstance,
            nint.Zero
        );

        // Cancel button
        CreateWindowExW(
            0,
            "BUTTON",
            "Cancel",
            WS_CHILD | WS_VISIBLE | WS_TABSTOP | BS_PUSHBUTTON,
            clientW - margin - btnW,
            btnTop,
            btnW,
            btnH,
            hWnd,
            (nint)ID_CANCEL,
            hInstance,
            nint.Zero
        );
    }

    // -------------------------------------------------------------------------
    // Structures
    // -------------------------------------------------------------------------

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct WNDCLASSEX
    {
        public uint CbSize;
        public uint Style;
        public nint LpfnWndProc;
        public int CbClsExtra;
        public int CbWndExtra;
        public nint HInstance;
        public nint HIcon;
        public nint HCursor;
        public nint HbrBackground;

        [MarshalAs(UnmanagedType.LPWStr)]
        public string? LpszMenuName;

        [MarshalAs(UnmanagedType.LPWStr)]
        public string? ClassName;
        public nint HIconSm;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct MSG
    {
        public nint Hwnd;
        public uint Message;
        public nint WParam;
        public nint LParam;
        public uint Time;
        public POINT Pt;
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
        public int Left,
            Top,
            Right,
            Bottom;
    }
}
