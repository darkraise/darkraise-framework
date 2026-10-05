using System.Runtime.InteropServices;
using Darkraise.Automation.Interop;
using Darkraise.Automation.Types;
using Darkraise.Automation.Windows;

namespace Darkraise.Automation.Input;

/// <summary>
/// Static class for mouse operations.
/// </summary>
public static class Mouse
{
    /// <summary>Gets the current cursor position.</summary>
    public static AutoPoint Position
    {
        get
        {
            NativeMethods.GetCursorPos(out var pt);
            return new AutoPoint(pt.X, pt.Y);
        }
    }

    /// <summary>Left-clicks at the specified screen coordinates.</summary>
    public static void Click(int x, int y) => ClickCore(MouseButton.Left, x, y, 1);

    /// <summary>Left-clicks at the specified point.</summary>
    public static void Click(AutoPoint point) => Click(point.X, point.Y);

    /// <summary>Left-clicks at coordinates relative to a window's client area.</summary>
    public static void Click(WindowHandle window, int x, int y)
    {
        var pt = window.ClientToScreen(new AutoPoint(x, y));
        Click(pt.X, pt.Y);
    }

    /// <summary>Left-clicks at coordinates relative to a window using Coord.</summary>
    public static void Click(WindowHandle window, Coord x, Coord y)
    {
        var rect = window.ClientRect;
        var sx = x.Resolve(0, rect.Width);
        var sy = y.Resolve(0, rect.Height);
        Click(window, sx, sy);
    }

    /// <summary>Right-clicks at the specified screen coordinates.</summary>
    public static void RightClick(int x, int y) => ClickCore(MouseButton.Right, x, y, 1);

    /// <summary>Right-clicks at coordinates relative to a window's client area.</summary>
    public static void RightClick(WindowHandle window, int x, int y)
    {
        var pt = window.ClientToScreen(new AutoPoint(x, y));
        RightClick(pt.X, pt.Y);
    }

    /// <summary>Double-clicks at the specified screen coordinates.</summary>
    public static void DoubleClick(int x, int y) => ClickCore(MouseButton.Left, x, y, 2);

    /// <summary>Double-clicks at coordinates relative to a window's client area.</summary>
    public static void DoubleClick(WindowHandle window, int x, int y)
    {
        var pt = window.ClientToScreen(new AutoPoint(x, y));
        DoubleClick(pt.X, pt.Y);
    }

    /// <summary>Middle-clicks at the specified screen coordinates.</summary>
    public static void MiddleClick(int x, int y) => ClickCore(MouseButton.Middle, x, y, 1);

    /// <summary>Clicks with the specified button at the specified coordinates.</summary>
    public static void ClickEx(MouseButton button, int x, int y, int clickCount = 1) => ClickCore(button, x, y, clickCount);

    /// <summary>Moves the cursor to the specified screen coordinates.</summary>
    public static void Move(int x, int y)
    {
        var speed = AutomationSettings.Mouse.MoveSpeed;
        if (speed <= 0)
        {
            NativeMethods.SetCursorPos(x, y);
            return;
        }
        SmoothMove(x, y, speed);
    }

    /// <summary>Moves the cursor to a point.</summary>
    public static void Move(AutoPoint point) => Move(point.X, point.Y);

    /// <summary>Moves the cursor relative to a window's client area.</summary>
    public static void Move(WindowHandle window, int x, int y)
    {
        var pt = window.ClientToScreen(new AutoPoint(x, y));
        Move(pt.X, pt.Y);
    }

    /// <summary>Moves the cursor by a relative offset.</summary>
    public static void MoveBy(int dx, int dy)
    {
        var pos = Position;
        Move(pos.X + dx, pos.Y + dy);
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
    public static void Drag(int x1, int y1, int x2, int y2, MouseButton button = MouseButton.Left)
    {
        var (downFlag, upFlag, data) = GetButtonFlags(button);
        Move(x1, y1);
        SendMouseEvent(downFlag, data);
        var holdTime = AutomationSettings.Mouse.ClickHoldTime;
        if (holdTime > 0)
            Thread.Sleep(holdTime);
        Move(x2, y2);
        if (holdTime > 0)
            Thread.Sleep(holdTime);
        SendMouseEvent(upFlag, data);
    }

    /// <summary>Drags from one point to another.</summary>
    public static void Drag(AutoPoint from, AutoPoint to, MouseButton button = MouseButton.Left) =>
        Drag(from.X, from.Y, to.X, to.Y, button);

    /// <summary>Drags relative to a window's client area.</summary>
    public static void Drag(WindowHandle window, int x1, int y1, int x2, int y2, MouseButton button = MouseButton.Left)
    {
        var pt1 = window.ClientToScreen(new AutoPoint(x1, y1));
        var pt2 = window.ClientToScreen(new AutoPoint(x2, y2));
        Drag(pt1.X, pt1.Y, pt2.X, pt2.Y, button);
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

    static void ClickCore(MouseButton button, int x, int y, int clickCount)
    {
        var opts = AutomationSettings.Mouse;
        Move(x, y);

        var (downFlag, upFlag, data) = GetButtonFlags(button);

        for (int i = 0; i < clickCount; i++)
        {
            SendMouseEvent(downFlag, data);
            if (opts.ClickHoldTime > 0)
                Thread.Sleep(opts.ClickHoldTime);
            SendMouseEvent(upFlag, data);
            if (i < clickCount - 1 && opts.ClickSpeed > 0)
                Thread.Sleep(opts.ClickSpeed);
        }

        if (opts.ClickSpeed > 0)
            Thread.Sleep(opts.ClickSpeed);
    }

    static (uint down, uint up, uint data) GetButtonFlags(MouseButton button) =>
        button switch
        {
            MouseButton.Left => (NativeConstants.MOUSEEVENTF_LEFTDOWN, NativeConstants.MOUSEEVENTF_LEFTUP, 0),
            MouseButton.Right => (NativeConstants.MOUSEEVENTF_RIGHTDOWN, NativeConstants.MOUSEEVENTF_RIGHTUP, 0),
            MouseButton.Middle => (NativeConstants.MOUSEEVENTF_MIDDLEDOWN, NativeConstants.MOUSEEVENTF_MIDDLEUP, 0),
            MouseButton.X1 => (NativeConstants.MOUSEEVENTF_XDOWN, NativeConstants.MOUSEEVENTF_XUP, NativeConstants.XBUTTON1),
            MouseButton.X2 => (NativeConstants.MOUSEEVENTF_XDOWN, NativeConstants.MOUSEEVENTF_XUP, NativeConstants.XBUTTON2),
            _ => (NativeConstants.MOUSEEVENTF_LEFTDOWN, NativeConstants.MOUSEEVENTF_LEFTUP, 0),
        };

    static void SendMouseEvent(uint flags, uint data)
    {
        var input = new INPUT
        {
            Type = NativeConstants.INPUT_MOUSE,
            Union = new INPUTUNION
            {
                Mouse = new MOUSEINPUT { Flags = flags, MouseData = data },
            },
        };
        NativeMethods.SendInput(1, [input], Marshal.SizeOf<INPUT>());
    }

    static void SmoothMove(int targetX, int targetY, int durationMs)
    {
        NativeMethods.GetCursorPos(out var start);
        var startTime = Environment.TickCount64;

        while (true)
        {
            var elapsed = Environment.TickCount64 - startTime;
            if (elapsed >= durationMs)
                break;

            var t = (double)elapsed / durationMs;
            // Ease-out cubic
            t = 1 - Math.Pow(1 - t, 3);
            var cx = (int)(start.X + (targetX - start.X) * t);
            var cy = (int)(start.Y + (targetY - start.Y) * t);
            NativeMethods.SetCursorPos(cx, cy);
            // NOTE: Thread.Sleep(1) has approximately 15 ms resolution on Windows due to the default
            // system timer resolution. Use timeBeginPeriod(1) before this loop if higher precision
            // is required, and restore it with timeEndPeriod(1) afterwards.
            Thread.Sleep(1);
        }

        NativeMethods.SetCursorPos(targetX, targetY);
    }
}
