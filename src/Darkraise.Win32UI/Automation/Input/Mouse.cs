using Darkraise.Win32UI.Automation.Types;
using Darkraise.Win32UI.Automation.Windows;
using Darkraise.Win32UI.Core;

namespace Darkraise.Win32UI.Automation.Input;

/// <summary>
/// Static class for mouse operations.
/// </summary>
/// <remarks>
/// Clicks, moves and drags take a <see cref="CancellationToken"/>. It is checked before every injected event and
/// ends every hold, click or movement delay early; a button the call pressed is released before the
/// <see cref="OperationCanceledException"/> propagates.
/// <para>
/// While <see cref="AutomationSettings.ThrowOnBlockedInput"/> is set, every method that moves, presses or turns throws
/// <see cref="InputBlockedException"/> when Windows does not take its input. A button the call pressed is still released,
/// and a release that Windows does not take never replaces an exception already on its way.
/// </para>
/// </remarks>
public static class Mouse
{
    /// <summary>Gets the current cursor position.</summary>
    public static AutoPoint Position => InputSink.Current.GetCursorPos();

    /// <summary>Left-clicks at the specified screen coordinates.</summary>
    public static void Click(int x, int y, CancellationToken cancellationToken = default) =>
        ClickCore(MouseButton.Left, x, y, 1, cancellationToken);

    /// <summary>Left-clicks at the specified point.</summary>
    public static void Click(AutoPoint point, CancellationToken cancellationToken = default) =>
        Click(point.X, point.Y, cancellationToken);

    /// <summary>Left-clicks at coordinates relative to a window's client area.</summary>
    public static void Click(WindowHandle window, int x, int y, CancellationToken cancellationToken = default)
    {
        var pt = window.ClientToScreen(new AutoPoint(x, y));
        Click(pt.X, pt.Y, cancellationToken);
    }

    /// <summary>Left-clicks at coordinates relative to a window using Coord.</summary>
    public static void Click(WindowHandle window, Coord x, Coord y, CancellationToken cancellationToken = default)
    {
        var rect = window.ClientRect;
        var sx = x.Resolve(0, rect.Width);
        var sy = y.Resolve(0, rect.Height);
        Click(window, sx, sy, cancellationToken);
    }

    /// <summary>Right-clicks at the specified screen coordinates.</summary>
    public static void RightClick(int x, int y, CancellationToken cancellationToken = default) =>
        ClickCore(MouseButton.Right, x, y, 1, cancellationToken);

    /// <summary>Right-clicks at coordinates relative to a window's client area.</summary>
    public static void RightClick(WindowHandle window, int x, int y, CancellationToken cancellationToken = default)
    {
        var pt = window.ClientToScreen(new AutoPoint(x, y));
        RightClick(pt.X, pt.Y, cancellationToken);
    }

    /// <summary>Double-clicks at the specified screen coordinates.</summary>
    public static void DoubleClick(int x, int y, CancellationToken cancellationToken = default) =>
        ClickCore(MouseButton.Left, x, y, 2, cancellationToken);

    /// <summary>Double-clicks at coordinates relative to a window's client area.</summary>
    public static void DoubleClick(WindowHandle window, int x, int y, CancellationToken cancellationToken = default)
    {
        var pt = window.ClientToScreen(new AutoPoint(x, y));
        DoubleClick(pt.X, pt.Y, cancellationToken);
    }

    /// <summary>Middle-clicks at the specified screen coordinates.</summary>
    public static void MiddleClick(int x, int y, CancellationToken cancellationToken = default) =>
        ClickCore(MouseButton.Middle, x, y, 1, cancellationToken);

    /// <summary>Clicks with the specified button at the specified coordinates.</summary>
    public static void ClickWith(
        MouseButton button,
        int x,
        int y,
        int clickCount = 1,
        CancellationToken cancellationToken = default
    ) => ClickCore(button, x, y, clickCount, cancellationToken);

    /// <summary>Moves the cursor to the specified screen coordinates.</summary>
    public static void Move(int x, int y, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        InputSink.ThrowIfRefused();
        var speed = AutomationSettings.Mouse.MoveSpeed;
        if (speed <= 0)
        {
            InputSink.Current.SetCursorPos(x, y);
            return;
        }
        SmoothMove(x, y, speed, cancellationToken);
    }

    /// <summary>Moves the cursor to a point.</summary>
    public static void Move(AutoPoint point, CancellationToken cancellationToken = default) =>
        Move(point.X, point.Y, cancellationToken);

    /// <summary>Moves the cursor relative to a window's client area.</summary>
    public static void Move(WindowHandle window, int x, int y, CancellationToken cancellationToken = default)
    {
        var pt = window.ClientToScreen(new AutoPoint(x, y));
        Move(pt.X, pt.Y, cancellationToken);
    }

    /// <summary>Moves the cursor by a relative offset.</summary>
    public static void MoveBy(int dx, int dy, CancellationToken cancellationToken = default)
    {
        var pos = Position;
        Move(pos.X + dx, pos.Y + dy, cancellationToken);
    }

    /// <summary>Presses the left mouse button down.</summary>
    public static void LeftDown() => SendMouseEvent(NativeConstants.MOUSEEVENTF_LEFTDOWN, 0);

    /// <summary>Releases the left mouse button.</summary>
    public static void LeftUp() => SendMouseEvent(NativeConstants.MOUSEEVENTF_LEFTUP, 0);

    /// <summary>Presses the right mouse button down.</summary>
    public static void RightDown() => SendMouseEvent(NativeConstants.MOUSEEVENTF_RIGHTDOWN, 0);

    /// <summary>Releases the right mouse button.</summary>
    public static void RightUp() => SendMouseEvent(NativeConstants.MOUSEEVENTF_RIGHTUP, 0);

    /// <summary>Scrolls the mouse wheel.</summary>
    /// <param name="clicks">Positive = scroll up, negative = scroll down.</param>
    public static void Wheel(int clicks) => SendMouseEvent(NativeConstants.MOUSEEVENTF_WHEEL, (uint)(clicks * 120));

    /// <summary>Scrolls the mouse wheel horizontally.</summary>
    public static void HWheel(int clicks) => SendMouseEvent(NativeConstants.MOUSEEVENTF_HWHEEL, (uint)(clicks * 120));

    /// <summary>Drags from one point to another using the left mouse button.</summary>
    /// <remarks>A cancelled drag releases the button where the cursor is, which can drop the item early.</remarks>
    public static void Drag(
        int x1,
        int y1,
        int x2,
        int y2,
        MouseButton button = MouseButton.Left,
        CancellationToken cancellationToken = default
    )
    {
        var (downFlag, upFlag, data) = GetButtonFlags(button);
        Move(x1, y1, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        SendMouseEvent(downFlag, data);
        InputBlockedException? blocked = null;
        try
        {
            var holdTime = AutomationSettings.Mouse.ClickHoldTime;
            Delay(holdTime, cancellationToken);
            Move(x2, y2, cancellationToken);
            Delay(holdTime, cancellationToken);
        }
        finally
        {
            blocked = TrySendMouseEvent(upFlag, data);
        }
        InputSink.ThrowIfBlocked(blocked);
    }

    /// <summary>Drags from one point to another.</summary>
    public static void Drag(
        AutoPoint from,
        AutoPoint to,
        MouseButton button = MouseButton.Left,
        CancellationToken cancellationToken = default
    ) => Drag(from.X, from.Y, to.X, to.Y, button, cancellationToken);

    /// <summary>Drags relative to a window's client area.</summary>
    public static void Drag(
        WindowHandle window,
        int x1,
        int y1,
        int x2,
        int y2,
        MouseButton button = MouseButton.Left,
        CancellationToken cancellationToken = default
    )
    {
        var pt1 = window.ClientToScreen(new AutoPoint(x1, y1));
        var pt2 = window.ClientToScreen(new AutoPoint(x2, y2));
        Drag(pt1.X, pt1.Y, pt2.X, pt2.Y, button, cancellationToken);
    }

    /// <summary>Waits for a mouse click.</summary>
    public static bool WaitForClick(
        double timeoutSeconds,
        MouseButton button = MouseButton.Left,
        CancellationToken cancellationToken = default
    )
    {
        var vk = button switch
        {
            MouseButton.Left => 0x01,
            MouseButton.Right => 0x02,
            MouseButton.Middle => 0x04,
            MouseButton.X1 => 0x05,
            MouseButton.X2 => 0x06,
            _ => 0x01,
        };
        return AutomationWait.WaitFor(
            timeoutSeconds,
            () => (NativeMethods.GetAsyncKeyState(vk) & 0x8000) != 0,
            cancellationToken
        );
    }

    static void ClickCore(MouseButton button, int x, int y, int clickCount, CancellationToken cancellationToken)
    {
        var opts = AutomationSettings.Mouse;
        Move(x, y, cancellationToken);

        var (downFlag, upFlag, data) = GetButtonFlags(button);

        for (int i = 0; i < clickCount; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            SendMouseEvent(downFlag, data);
            InputBlockedException? blocked = null;
            try
            {
                Delay(opts.ClickHoldTime, cancellationToken);
            }
            finally
            {
                blocked = TrySendMouseEvent(upFlag, data);
            }
            InputSink.ThrowIfBlocked(blocked);
            if (i < clickCount - 1)
                Delay(opts.ClickSpeed, cancellationToken);
        }

        Delay(opts.ClickSpeed, cancellationToken);
    }

    internal static (uint down, uint up, uint data) GetButtonFlags(MouseButton button) =>
        button switch
        {
            MouseButton.Left => (NativeConstants.MOUSEEVENTF_LEFTDOWN, NativeConstants.MOUSEEVENTF_LEFTUP, 0),
            MouseButton.Right => (NativeConstants.MOUSEEVENTF_RIGHTDOWN, NativeConstants.MOUSEEVENTF_RIGHTUP, 0),
            MouseButton.Middle => (NativeConstants.MOUSEEVENTF_MIDDLEDOWN, NativeConstants.MOUSEEVENTF_MIDDLEUP, 0),
            MouseButton.X1 => (NativeConstants.MOUSEEVENTF_XDOWN, NativeConstants.MOUSEEVENTF_XUP, NativeConstants.XBUTTON1),
            MouseButton.X2 => (NativeConstants.MOUSEEVENTF_XDOWN, NativeConstants.MOUSEEVENTF_XUP, NativeConstants.XBUTTON2),
            _ => (NativeConstants.MOUSEEVENTF_LEFTDOWN, NativeConstants.MOUSEEVENTF_LEFTUP, 0),
        };

    static void Delay(int milliseconds, CancellationToken cancellationToken)
    {
        if (milliseconds > 0)
            AutomationWait.Ms(milliseconds, cancellationToken);
    }

    static void SendMouseEvent(uint flags, uint data) => InputSink.ThrowIfBlocked(TrySendMouseEvent(flags, data));

    /// <summary>Sends one mouse event as <see cref="InputSink.TrySendInput"/> does.</summary>
    internal static InputBlockedException? TrySendMouseEvent(uint flags, uint data)
    {
        InputSink.ThrowIfRefused();
        var input = new INPUT
        {
            Type = NativeConstants.INPUT_MOUSE,
            Union = new INPUTUNION
            {
                Mouse = new MOUSEINPUT { Flags = flags, MouseData = data },
            },
        };
        return InputSink.Current.TrySendInput([input]);
    }

    static void SmoothMove(int targetX, int targetY, int durationMs, CancellationToken cancellationToken)
    {
        var start = InputSink.Current.GetCursorPos();
        var startTime = Environment.TickCount64;

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var elapsed = Environment.TickCount64 - startTime;
            if (elapsed >= durationMs)
                break;

            var t = (double)elapsed / durationMs;
            // Ease-out cubic
            t = 1 - Math.Pow(1 - t, 3);
            var cx = (int)(start.X + (targetX - start.X) * t);
            var cy = (int)(start.Y + (targetY - start.Y) * t);
            InputSink.Current.SetCursorPos(cx, cy);
            // NOTE: A 1 ms wait has approximately 15 ms resolution on Windows due to the default
            // system timer resolution. Use timeBeginPeriod(1) before this loop if higher precision
            // is required, and restore it with timeEndPeriod(1) afterwards.
            AutomationWait.Ms(1, cancellationToken);
        }

        InputSink.Current.SetCursorPos(targetX, targetY);
    }
}
