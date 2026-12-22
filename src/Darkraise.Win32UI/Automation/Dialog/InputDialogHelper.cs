using System.ComponentModel;
using System.Runtime.InteropServices;
using Darkraise.Win32UI.Core;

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

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern nint SendDlgItemMessageW(nint hDlg, int nIDDlgItem, uint msg, nint wParam, nint lParam);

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

    // Windows' reason when a control could not be created, which can be 0; null when all of them were.
    [ThreadStatic]
    static int? _controlError;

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
    /// <exception cref="Win32Exception">The dialog could not be created; the message ends with Windows' reason.</exception>
    internal static unsafe string? Show(string prompt, string title, string defaultValue, CancellationToken cancellationToken)
    {
        _accepted = false;
        _resultValue = null;
        _defaultText = defaultValue;
        _controlError = null;

        var className = $"DrkInputDlg_{Environment.CurrentManagedThreadId}_{Environment.TickCount64}";
        var hInstance = NativeMethods.GetModuleHandle(null);

        _wndProc = WndProc;
        ushort atom;
        fixed (char* classNamePtr = className)
        {
            var wc = new WNDCLASSEXW
            {
                cbSize = (uint)Marshal.SizeOf<WNDCLASSEXW>(),
                style = 0,
                lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_wndProc),
                cbClsExtra = 0,
                cbWndExtra = 0,
                hInstance = hInstance,
                hIcon = nint.Zero,
                hCursor = NativeMethods.LoadCursorW(nint.Zero, (nint)32512), // IDC_ARROW
                hbrBackground = (nint)6, // COLOR_WINDOW + 1
                lpszMenuName = IntPtr.Zero,
                lpszClassName = (IntPtr)classNamePtr,
                hIconSm = nint.Zero,
            };

            // RegisterClassExW copies the class name, so the pin has to cover only this call.
            atom = NativeMethods.RegisterClassExW(ref wc);
        }
        if (atom == 0)
            throw NotCreated(Marshal.GetLastPInvokeError());

        // Dialog dimensions
        const int dlgW = 400;
        const int dlgH = 160;

        // Centre on screen
        var screenW = NativeMethods.GetSystemMetrics(SM_CXSCREEN);
        var screenH = NativeMethods.GetSystemMetrics(SM_CYSCREEN);
        var startX = (screenW - dlgW) / 2;
        var startY = (screenH - dlgH) / 2;

        var hWnd = NativeMethods.CreateWindowExW(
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
            var error = _controlError ?? Marshal.GetLastPInvokeError();
            NativeMethods.UnregisterClassW(className, hInstance);
            throw NotCreated(error);
        }

        // Store the prompt in the STATIC child (created in WM_CREATE via CreateWindowExW).
        // We need to set text after the window is created; do it via SendMessage.
        NativeMethods.SendMessage(NativeMethods.GetDlgItem(hWnd, ID_PROMPT), WM_SETTEXT, 0, prompt);

        NativeMethods.ShowWindow(hWnd, SW_SHOW);
        NativeMethods.UpdateWindow(hWnd);
        NativeMethods.SetForegroundWindow(hWnd);

        // The token is polled from this thread's own loop, so the close never races the window across threads.
        TimerProc? cancelPoll = null;
        nint cancelTimer = 0;
        if (cancellationToken.CanBeCanceled)
        {
            cancelPoll = (_, _, _, _) =>
            {
                if (cancellationToken.IsCancellationRequested)
                    NativeMethods.SendMessage(hWnd, WM_CLOSE, 0, 0);
            };
            cancelTimer = NativeMethods.SetTimer(
                0,
                0,
                AutomationDialog.CancelPollMilliseconds,
                Marshal.GetFunctionPointerForDelegate(cancelPoll)
            );
            if (cancelTimer == 0)
            {
                var error = Marshal.GetLastPInvokeError();
                NativeMethods.DestroyWindow(hWnd);
                NativeMethods.UnregisterClassW(className, hInstance);
                throw NotCreated(error);
            }
        }

        // Standard message loop — runs until PostQuitMessage is called.
        while (NativeMethods.GetMessage(out var msg, nint.Zero, 0, 0) > 0)
        {
            NativeMethods.TranslateMessage(in msg);
            NativeMethods.DispatchMessageW(in msg);
        }

        if (cancelTimer != 0)
            NativeMethods.KillTimer(0, cancelTimer);
        GC.KeepAlive(cancelPoll);

        NativeMethods.UnregisterClassW(className, hInstance);

        return _accepted ? _resultValue : null;
    }

    static Win32Exception NotCreated(int error) =>
        new(error, $"The input dialog could not be created. {new Win32Exception(error).Message}");

    // -------------------------------------------------------------------------
    // Window procedure
    // -------------------------------------------------------------------------

    static nint WndProc(nint hWnd, uint msg, nint wParam, nint lParam)
    {
        switch (msg)
        {
            case WM_CREATE:
                CreateChildren(hWnd);
                return _controlError is null ? 0 : -1; // -1 makes the CreateWindowExW of the dialog fail.

            case WM_COMMAND:
            {
                var notificationCode = (int)(wParam >> HIWORD_SHIFT) & 0xFFFF;
                var controlId = (int)(wParam & 0xFFFF);

                if (notificationCode == BN_CLICKED)
                {
                    if (controlId == ID_OK)
                    {
                        // Read text from the edit control.
                        var editHwnd = _editHandle != nint.Zero ? _editHandle : NativeMethods.GetDlgItem(hWnd, ID_EDIT);

                        var len = NativeMethods.GetWindowTextLengthW(editHwnd);
                        if (len > 0)
                        {
                            var buf = new char[len + 1];
                            var copied = NativeMethods.GetWindowTextW(editHwnd, buf, buf.Length);
                            _resultValue = new string(buf, 0, copied);
                        }
                        else
                        {
                            _resultValue = "";
                        }

                        _accepted = true;
                        NativeMethods.DestroyWindow(hWnd);
                        return 0;
                    }

                    if (controlId == ID_CANCEL)
                    {
                        _accepted = false;
                        NativeMethods.DestroyWindow(hWnd);
                        return 0;
                    }
                }

                break;
            }

            case WM_CLOSE:
                _accepted = false;
                NativeMethods.DestroyWindow(hWnd);
                return 0;

            case WM_DESTROY:
                NativeMethods.PostQuitMessage(0);
                return 0;
        }

        return NativeMethods.DefWindowProcW(hWnd, msg, wParam, lParam);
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

        // Prompt label (STATIC)
        CreateControl(
            0,
            "STATIC",
            "",
            WS_CHILD | WS_VISIBLE | SS_LEFT,
            margin,
            margin,
            clientW - margin * 2,
            labelH,
            hWnd,
            ID_PROMPT
        );

        // Edit control
        var editHwnd = CreateControl(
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
            ID_EDIT
        );

        _editHandle = editHwnd;

        // Pre-fill default value.
        if (!string.IsNullOrEmpty(_defaultText))
        {
            NativeMethods.SendMessage(editHwnd, WM_SETTEXT, 0, _defaultText);
            // Select all text so the user can immediately type to replace.
            NativeMethods.SendMessage(editHwnd, EM_SETSEL, 0, -1);
        }

        NativeMethods.SetFocus(editHwnd);

        // OK button
        var btnTop = margin + labelH + 6 + editH + 12;
        CreateControl(
            0,
            "BUTTON",
            "OK",
            WS_CHILD | WS_VISIBLE | WS_TABSTOP | BS_DEFPUSHBUTTON,
            clientW - margin - btnW * 2 - 6,
            btnTop,
            btnW,
            btnH,
            hWnd,
            ID_OK
        );

        // Cancel button
        CreateControl(
            0,
            "BUTTON",
            "Cancel",
            WS_CHILD | WS_VISIBLE | WS_TABSTOP | BS_PUSHBUTTON,
            clientW - margin - btnW,
            btnTop,
            btnW,
            btnH,
            hWnd,
            ID_CANCEL
        );
    }

    static nint CreateControl(
        uint exStyle,
        string className,
        string text,
        uint style,
        int x,
        int y,
        int width,
        int height,
        nint parent,
        int id
    )
    {
        var hInstance = NativeMethods.GetModuleHandle(null);
        var control = NativeMethods.CreateWindowExW(
            exStyle,
            className,
            text,
            style,
            x,
            y,
            width,
            height,
            parent,
            id,
            hInstance,
            0
        );
        if (control == 0)
            _controlError ??= Marshal.GetLastPInvokeError();
        return control;
    }
}
