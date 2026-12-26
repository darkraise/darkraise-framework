using Darkraise.Win32UI.Automation.Input;
using Darkraise.Win32UI.Automation.Types;
using Darkraise.Win32UI.Core;
using Marshal = global::System.Runtime.InteropServices.Marshal;

namespace Darkraise.Win32UI.Automation.Windows;

public readonly partial struct WindowHandle
{
    /// <summary>Activates the window and brings it to the foreground.</summary>
    public bool Activate()
    {
        InputSink.ThrowIfRefused();
        if (IsNull)
            return false;
        if (IsMinimized)
            NativeMethods.ShowWindow(_handle, NativeConstants.SW_RESTORE);
        return NativeMethods.SetForegroundWindow(_handle);
    }

    /// <summary>
    /// As <see cref="Activate()"/>, but a window that hangs cannot hold it: returns once the window is in the foreground,
    /// or says why it is not.
    /// </summary>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public WindowActionResult Activate(CancellationToken cancellationToken)
    {
        InputSink.ThrowIfRefused();
        return WindowRequest.Current.Activate(_handle, cancellationToken);
    }

    /// <summary>Posts WM_CLOSE to the window.</summary>
    /// <returns>
    /// True if the message was posted, which does not mean the window has closed. False for a null handle, a destroyed
    /// window, or a window of a higher-integrity (for example elevated) process.
    /// </returns>
    public bool Close() => !IsNull && NativeMethods.PostMessage(_handle, NativeConstants.WM_CLOSE, 0, 0);

    /// <summary>Sets this window as the foreground window.</summary>
    public bool SetForeground()
    {
        InputSink.ThrowIfRefused();
        return NativeMethods.SetForegroundWindow(_handle);
    }

    /// <summary>Shows the window using the specified command.</summary>
    public void Show(int showCommand = NativeConstants.SW_SHOW) => NativeMethods.ShowWindow(_handle, showCommand);

    /// <summary>Hides the window.</summary>
    public void Hide() => NativeMethods.ShowWindow(_handle, NativeConstants.SW_HIDE);

    /// <summary>Minimizes the window.</summary>
    public void Minimize() => NativeMethods.ShowWindow(_handle, NativeConstants.SW_MINIMIZE);

    /// <summary>
    /// As <see cref="Minimize()"/>, but a window that hangs cannot hold it: returns once the window is minimized, or says
    /// why it is not.
    /// </summary>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public WindowActionResult Minimize(CancellationToken cancellationToken) =>
        WindowRequest.Current.Show(_handle, NativeConstants.SW_MINIMIZE, cancellationToken);

    /// <summary>Maximizes the window.</summary>
    public void Maximize() => NativeMethods.ShowWindow(_handle, NativeConstants.SW_SHOWMAXIMIZED);

    /// <summary>
    /// As <see cref="Maximize()"/>, but a window that hangs cannot hold it: returns once the window is maximized, or says
    /// why it is not.
    /// </summary>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public WindowActionResult Maximize(CancellationToken cancellationToken) =>
        WindowRequest.Current.Show(_handle, NativeConstants.SW_SHOWMAXIMIZED, cancellationToken);

    /// <summary>Restores a minimized/maximized window.</summary>
    public void Restore() => NativeMethods.ShowWindow(_handle, NativeConstants.SW_RESTORE);

    /// <summary>
    /// As <see cref="Restore()"/>, but a window that hangs cannot hold it: returns once the window is restored, or says why
    /// it is not.
    /// </summary>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public WindowActionResult Restore(CancellationToken cancellationToken) =>
        WindowRequest.Current.Show(_handle, NativeConstants.SW_RESTORE, cancellationToken);

    /// <summary>Minimizes the window without activating any window, so the foreground and focus stay where they are.</summary>
    public void MinimizeNoActivate() => NativeMethods.ShowWindow(_handle, NativeConstants.SW_SHOWMINNOACTIVE);

    /// <summary>
    /// As <see cref="MinimizeNoActivate()"/>, but a window that hangs cannot hold it: returns once the window is minimized,
    /// or says why it is not.
    /// </summary>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public WindowActionResult MinimizeNoActivate(CancellationToken cancellationToken) =>
        WindowRequest.Current.Show(_handle, NativeConstants.SW_SHOWMINNOACTIVE, cancellationToken);

    /// <summary>Shows the window at its last size and position without activating it.</summary>
    public void RestoreNoActivate() => NativeMethods.ShowWindow(_handle, NativeConstants.SW_SHOWNOACTIVATE);

    /// <summary>
    /// As <see cref="RestoreNoActivate()"/>, but a window that hangs cannot hold it: returns once the window is restored,
    /// or says why it is not.
    /// </summary>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public WindowActionResult RestoreNoActivate(CancellationToken cancellationToken) =>
        WindowRequest.Current.Show(_handle, NativeConstants.SW_SHOWNOACTIVATE, cancellationToken);

    /// <summary>Moves the window to the specified position.</summary>
    /// <returns>False for a null handle or when Windows refuses the move, for example for a destroyed window or one of an elevated process.</returns>
    public bool Move(int x, int y) =>
        !IsNull
        && NativeMethods.SetWindowPos(
            _handle,
            0,
            x,
            y,
            0,
            0,
            NativeConstants.SWP_NOSIZE | NativeConstants.SWP_NOZORDER | NativeConstants.SWP_NOACTIVATE
        );

    /// <summary>Resizes the window.</summary>
    /// <returns>False for a null handle or when Windows refuses the resize, for example for a destroyed window or one of an elevated process.</returns>
    public bool Resize(int width, int height) =>
        !IsNull
        && NativeMethods.SetWindowPos(
            _handle,
            0,
            0,
            0,
            width,
            height,
            NativeConstants.SWP_NOMOVE | NativeConstants.SWP_NOZORDER | NativeConstants.SWP_NOACTIVATE
        );

    /// <summary>Moves and resizes the window.</summary>
    /// <returns>False for a null handle or when Windows refuses the change, for example for a destroyed window or one of an elevated process.</returns>
    public bool MoveResize(int x, int y, int width, int height) =>
        !IsNull
        && NativeMethods.SetWindowPos(
            _handle,
            0,
            x,
            y,
            width,
            height,
            NativeConstants.SWP_NOZORDER | NativeConstants.SWP_NOACTIVATE
        );

    /// <summary>Moves and resizes the window to the specified rect.</summary>
    /// <returns>False for a null handle or when Windows refuses the change.</returns>
    public bool MoveResize(AutoRect rect) => MoveResize(rect.Left, rect.Top, rect.Width, rect.Height);

    /// <summary>
    /// As <see cref="MoveResize(int, int, int, int)"/>, but a window that hangs cannot hold it: returns once the window has
    /// taken the place, or says why it has not.
    /// </summary>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public WindowActionResult MoveResize(int x, int y, int width, int height, CancellationToken cancellationToken) =>
        WindowRequest.MoveResize(_handle, AutoRect.FromXYWH(x, y, width, height), cancellationToken);

    /// <summary>Enables or disables the window.</summary>
    public void SetEnabled(bool enabled) => NativeMethods.EnableWindow(_handle, enabled);

    /// <summary>Sets or clears the always-on-top (topmost) style.</summary>
    public void SetAlwaysOnTop(bool topmost)
    {
        // Windows can report success and leave a window that no SetWindowPos has placed yet as it was; placing it first helps.
        if (topmost && !IsTopMost)
            PlaceAfter(NativeConstants.HWND_NOTOPMOST);
        PlaceAfter(topmost ? NativeConstants.HWND_TOPMOST : NativeConstants.HWND_NOTOPMOST);
    }

    void PlaceAfter(nint window) =>
        NativeMethods.SetWindowPos(
            _handle,
            window,
            0,
            0,
            0,
            0,
            NativeConstants.SWP_NOMOVE | NativeConstants.SWP_NOSIZE | NativeConstants.SWP_NOACTIVATE
        );

    /// <summary>Sends a window message synchronously.</summary>
    public nint Send(uint msg, nint wParam = 0, nint lParam = 0) => NativeMethods.SendMessage(_handle, msg, wParam, lParam);

    /// <summary>Posts a window message asynchronously.</summary>
    public bool Post(uint msg, nint wParam = 0, nint lParam = 0) => NativeMethods.PostMessage(_handle, msg, wParam, lParam);

    /// <summary>Sends a message with timeout.</summary>
    public nint SendTimeout(uint msg, nint wParam, nint lParam, uint timeoutMs, uint flags = NativeConstants.SMTO_ABORTIFHUNG)
    {
        NativeMethods.SendMessageTimeoutW(_handle, msg, wParam, lParam, flags, timeoutMs, out var result);
        return result;
    }

    /// <summary>Sets the window text/title.</summary>
    public void SetText(string text)
    {
        var ptr = Marshal.StringToHGlobalUni(text);
        try
        {
            Send(NativeConstants.WM_SETTEXT, 0, ptr);
        }
        finally
        {
            Marshal.FreeHGlobal(ptr);
        }
    }

    /// <summary>
    /// Waits until the window is closed or the timeout expires.
    /// </summary>
    public bool WaitForClosed(double timeoutSeconds = 0, CancellationToken cancellationToken = default)
    {
        var handle = _handle;
        return AutomationWait.WaitFor(timeoutSeconds, () => !NativeMethods.IsWindow(handle), cancellationToken);
    }

    /// <summary>
    /// Waits until this window becomes the active foreground window.
    /// </summary>
    public bool WaitForActive(double timeoutSeconds = 0, CancellationToken cancellationToken = default)
    {
        var handle = _handle;
        return AutomationWait.WaitFor(timeoutSeconds, () => NativeMethods.GetForegroundWindow() == handle, cancellationToken);
    }

    /// <summary>Sets the window transparency (0 = invisible, 255 = opaque).</summary>
    public void SetTransparency(byte alpha)
    {
        var exStyle = ExStyle;
        if ((exStyle & NativeConstants.WS_EX_LAYERED) == 0)
            NativeMethods.SetWindowLongPtrW(
                _handle,
                NativeConstants.GWL_EXSTYLE,
                (nint)(exStyle | NativeConstants.WS_EX_LAYERED)
            );
        NativeMethods.SetLayeredWindowAttributes(_handle, 0, alpha, 0x02); // LWA_ALPHA
    }

    /// <summary>Gets the window transparency (0-255).</summary>
    public byte GetTransparency()
    {
        NativeMethods.GetLayeredWindowAttributes(_handle, out _, out var alpha, out _);
        return alpha;
    }

    /// <summary>Flashes the window to attract attention.</summary>
    public void Flash(int count = 3)
    {
        var fwi = new FLASHWINFO
        {
            cbSize = (uint)Marshal.SizeOf<FLASHWINFO>(),
            hwnd = _handle,
            dwFlags = 0x03, // FLASHW_ALL
            uCount = (uint)count,
            dwTimeout = 0,
        };
        NativeMethods.FlashWindowEx(ref fwi);
    }

    /// <summary>Stops flashing.</summary>
    public void StopFlash()
    {
        var fwi = new FLASHWINFO
        {
            cbSize = (uint)Marshal.SizeOf<FLASHWINFO>(),
            hwnd = _handle,
            dwFlags = 0, // FLASHW_STOP
            uCount = 0,
            dwTimeout = 0,
        };
        NativeMethods.FlashWindowEx(ref fwi);
    }

    /// <summary>Centers the window on its current monitor.</summary>
    public void CenterOnScreen()
    {
        var monitor = Screen.ScreenInfo.Of(new WindowHandle(_handle));
        var work = monitor.WorkArea;
        var rect = Rect;
        var x = work.Left + (work.Width - rect.Width) / 2;
        var y = work.Top + (work.Height - rect.Height) / 2;
        Move(x, y);
    }

    /// <summary>Saves the current window rect for later restoration.</summary>
    public AutoRect SaveRect() => Rect;

    /// <summary>Restores a previously saved window rect.</summary>
    public void RestoreRect(AutoRect savedRect) => MoveResize(savedRect);

    /// <summary>Sets a window style flag.</summary>
    public void SetStyle(uint styleFlag, bool set = true)
    {
        var current = Style;
        var newStyle = set ? (current | styleFlag) : (current & ~styleFlag);
        NativeMethods.SetWindowLongPtrW(_handle, NativeConstants.GWL_STYLE, (nint)newStyle);
        NativeMethods.SetWindowPos(
            _handle,
            0,
            0,
            0,
            0,
            0,
            NativeConstants.SWP_NOMOVE
                | NativeConstants.SWP_NOSIZE
                | NativeConstants.SWP_NOZORDER
                | NativeConstants.SWP_FRAMECHANGED
        );
    }

    /// <summary>Sets an extended window style flag.</summary>
    public void SetExStyle(uint styleFlag, bool set = true)
    {
        var current = ExStyle;
        var newStyle = set ? (current | styleFlag) : (current & ~styleFlag);
        NativeMethods.SetWindowLongPtrW(_handle, NativeConstants.GWL_EXSTYLE, (nint)newStyle);
        NativeMethods.SetWindowPos(
            _handle,
            0,
            0,
            0,
            0,
            0,
            NativeConstants.SWP_NOMOVE
                | NativeConstants.SWP_NOSIZE
                | NativeConstants.SWP_NOZORDER
                | NativeConstants.SWP_FRAMECHANGED
        );
    }

    /// <summary>Brings window to the top of the Z-order without activating it.</summary>
    public void BringToTop() =>
        NativeMethods.SetWindowPos(
            _handle,
            NativeConstants.HWND_TOP,
            0,
            0,
            0,
            0,
            NativeConstants.SWP_NOMOVE | NativeConstants.SWP_NOSIZE | NativeConstants.SWP_NOACTIVATE
        );

    /// <summary>Sends the window to the bottom of the Z-order.</summary>
    public void SendToBottom() =>
        NativeMethods.SetWindowPos(
            _handle,
            NativeConstants.HWND_BOTTOM,
            0,
            0,
            0,
            0,
            NativeConstants.SWP_NOMOVE | NativeConstants.SWP_NOSIZE | NativeConstants.SWP_NOACTIVATE
        );

    /// <summary>
    /// Terminates the process that owns this window.
    /// </summary>
    /// <param name="timeoutMs">Maximum time to wait for the process to exit.</param>
    /// <returns>True if the process was terminated successfully.</returns>
    public bool Kill(int timeoutMs = 5000)
    {
        var pid = ProcessId;
        if (pid == 0)
            return false;
        return Process.ProcessHelper.Terminate((int)pid, waitForExit: true, timeoutMs);
    }

    /// <summary>
    /// Ensures the window is fully within the visible screen area.
    /// Moves and/or resizes the window if necessary.
    /// </summary>
    public void EnsureInScreen()
    {
        if (IsNull)
            return;

        var wndRect = Rect;
        var monitor = Screen.ScreenInfo.Of(new WindowHandle(_handle));
        var work = monitor.WorkArea;

        int x = wndRect.Left;
        int y = wndRect.Top;
        int w = wndRect.Width;
        int h = wndRect.Height;

        // Clamp size to work area
        if (w > work.Width)
            w = work.Width;
        if (h > work.Height)
            h = work.Height;

        // Clamp position
        if (x < work.Left)
            x = work.Left;
        if (y < work.Top)
            y = work.Top;
        if (x + w > work.Right)
            x = work.Right - w;
        if (y + h > work.Bottom)
            y = work.Bottom - h;

        if (x != wndRect.Left || y != wndRect.Top || w != wndRect.Width || h != wndRect.Height)
            MoveResize(x, y, w, h);
    }
}
