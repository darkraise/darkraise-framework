using Darkraise.Win32UI.Automation.Types;
using Darkraise.Win32UI.Automation.Windows;
using Darkraise.Win32UI.Core;

namespace Darkraise.Win32UI.Automation.Input;

/// <summary>
/// Delivers mouse and keyboard input to a window by posting messages to it, without moving the real cursor, pressing
/// real keys or bringing the window to the front. The window may be covered by other windows.
/// </summary>
/// <remarks>
/// Every method checks the window first and throws <see cref="WindowInputException"/> before posting anything when it
/// is destroyed, minimized, not responding, scaled by Windows, or when a point lies outside its client area. Points
/// are in the client coordinates of the window passed in. Not every application honours posted input.
/// </remarks>
public static class WindowInput
{
    /// <summary>
    /// The shortest time a button or key is held, in milliseconds: shorter holds were missed by applications that
    /// poll their input.
    /// </summary>
    public const int MinimumHoldMilliseconds = 40;

    const int DragSteps = 20;
    const int DragStepMilliseconds = 15;
    const string ElevatedMessage = "target window is elevated; run Automator elevated to automate it";

    /// <summary>
    /// Clicks the deepest visible, enabled child of <paramref name="window"/> at <paramref name="clientPoint"/>.
    /// </summary>
    /// <returns>The window that received the messages.</returns>
    /// <exception cref="WindowInputException">The window cannot take input; nothing was posted.</exception>
    public static WindowHandle Click(
        WindowHandle window,
        AutoPoint clientPoint,
        MouseButton button = MouseButton.Left,
        int clicks = 1,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(clicks, 1);
        cancellationToken.ThrowIfCancellationRequested();
        var sink = WindowInputSink.Current;
        CheckTarget(sink, window.Handle, clientPoint);

        var (target, point) = DeepestChild(sink, window.Handle, clientPoint);
        var flags = ButtonFlags(button);
        var position = Pack(point.X, point.Y);
        var hold = Math.Max(AutomationSettings.Mouse.ClickHoldTime, MinimumHoldMilliseconds);
        var doubleClickClass = (sink.ClassStyle(target) & NativeConstants.CS_DBLCLKS) != 0;

        PostOrThrow(sink, target, NativeConstants.WM_MOUSEMOVE, 0, position);
        for (var i = 0; i < clicks; i++)
        {
            if (i > 0)
                Pause(sink, AutomationSettings.Mouse.ClickSpeed, cancellationToken);
            var down = i % 2 == 1 && doubleClickClass ? flags.DoubleClick : flags.Down;
            PostOrThrow(sink, target, down, flags.WParam, position);
            try
            {
                sink.Wait(hold, cancellationToken);
            }
            finally
            {
                sink.Post(target, flags.Up, flags.WParam & ~flags.KeyState, position);
            }
        }
        return new WindowHandle(target);
    }

    /// <summary>
    /// Drags from <paramref name="from"/> to <paramref name="to"/>. Every message goes to the child found at
    /// <paramref name="from"/>, in its client coordinates, as mouse capture would deliver them. A cancelled drag still
    /// releases the button.
    /// </summary>
    /// <returns>The window that received the messages.</returns>
    /// <exception cref="WindowInputException">The window cannot take input; nothing was posted.</exception>
    public static WindowHandle Drag(
        WindowHandle window,
        AutoPoint from,
        AutoPoint to,
        MouseButton button = MouseButton.Left,
        CancellationToken cancellationToken = default
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        var sink = WindowInputSink.Current;
        CheckTarget(sink, window.Handle, from);
        CheckInside(sink, window.Handle, to);

        var (target, start) = DeepestChild(sink, window.Handle, from);
        var flags = ButtonFlags(button);
        var dx = to.X - from.X;
        var dy = to.Y - from.Y;
        var current = start;

        PostOrThrow(sink, target, flags.Down, flags.WParam, Pack(start.X, start.Y));
        try
        {
            for (var k = 1; k <= DragSteps; k++)
            {
                current = new AutoPoint(
                    start.X + (int)Math.Round(dx * k / (double)DragSteps, MidpointRounding.AwayFromZero),
                    start.Y + (int)Math.Round(dy * k / (double)DragSteps, MidpointRounding.AwayFromZero)
                );
                PostOrThrow(sink, target, NativeConstants.WM_MOUSEMOVE, flags.WParam, Pack(current.X, current.Y));
                sink.Wait(DragStepMilliseconds, cancellationToken);
            }
        }
        finally
        {
            sink.Post(target, flags.Up, flags.WParam & ~flags.KeyState, Pack(current.X, current.Y));
        }
        return new WindowHandle(target);
    }

    /// <summary>Turns the wheel of the deepest child at <paramref name="clientPoint"/> by whole notches.</summary>
    /// <param name="window">The window whose child receives the message.</param>
    /// <param name="clientPoint">The point in <paramref name="window"/>'s client coordinates.</param>
    /// <param name="notches">Positive turns away from the user (scrolls up), negative towards.</param>
    /// <returns>The window that received the message.</returns>
    /// <exception cref="WindowInputException">The window cannot take input; nothing was posted.</exception>
    public static WindowHandle Wheel(WindowHandle window, AutoPoint clientPoint, int notches)
    {
        var sink = WindowInputSink.Current;
        CheckTarget(sink, window.Handle, clientPoint);

        var (target, _) = DeepestChild(sink, window.Handle, clientPoint);
        var origin = sink.ClientRectOnScreen(window.Handle);
        var delta = (nint)(short)(notches * 120) << 16;
        PostOrThrow(
            sink,
            target,
            NativeConstants.WM_MOUSEWHEEL,
            delta,
            Pack(origin.Left + clientPoint.X, origin.Top + clientPoint.Y)
        );
        return new WindowHandle(target);
    }

    static void CheckTarget(WindowInputSink sink, nint window, AutoPoint clientPoint)
    {
        CheckWindow(sink, window);
        CheckInside(sink, window, clientPoint);
    }

    static void CheckWindow(WindowInputSink sink, nint window)
    {
        if (window == 0 || !sink.Exists(window))
            throw new WindowInputException(WindowInputFailure.Destroyed, "The window no longer exists.");
        if (sink.IsMinimized(window))
            throw new WindowInputException(WindowInputFailure.Minimized, "The window is minimized.");
        if (sink.IsHung(window))
            throw new WindowInputException(WindowInputFailure.NotResponding, "The window is not responding.");
        if (sink.IsScaled(window))
            throw new WindowInputException(WindowInputFailure.Scaled, "The window is scaled by Windows on its monitor.");
    }

    static void CheckInside(WindowInputSink sink, nint window, AutoPoint clientPoint)
    {
        var client = sink.ClientRectOnScreen(window);
        if (clientPoint.X < 0 || clientPoint.Y < 0 || clientPoint.X >= client.Width || clientPoint.Y >= client.Height)
            throw new WindowInputException(
                WindowInputFailure.OutsideClientArea,
                $"The point {clientPoint.X}, {clientPoint.Y} lies outside the window's client area."
            );
    }

    /// <summary>Descends from <paramref name="window"/> to the deepest child at the point, one step at a time.</summary>
    static (nint Target, AutoPoint Point) DeepestChild(WindowInputSink sink, nint window, AutoPoint clientPoint)
    {
        var current = window;
        var point = clientPoint;
        while (true)
        {
            var child = sink.ChildAt(current, point);
            if (child == 0 || child == current)
                return (current, point);
            var parentOrigin = sink.ClientRectOnScreen(current);
            var childOrigin = sink.ClientRectOnScreen(child);
            point = new AutoPoint(point.X + parentOrigin.Left - childOrigin.Left, point.Y + parentOrigin.Top - childOrigin.Top);
            current = child;
        }
    }

    internal static void PostOrThrow(WindowInputSink sink, nint hwnd, uint message, nint wParam, nint lParam)
    {
        var error = sink.Post(hwnd, message, wParam, lParam);
        switch (error)
        {
            case 0:
                return;
            case NativeMethods.ERROR_ACCESS_DENIED:
                throw new WindowInputException(WindowInputFailure.AccessDenied, ElevatedMessage);
            case NativeMethods.ERROR_INVALID_WINDOW_HANDLE:
                throw new WindowInputException(WindowInputFailure.Destroyed, "The window no longer exists.");
            case NativeMethods.ERROR_NOT_ENOUGH_QUOTA:
                throw new WindowInputException(
                    WindowInputFailure.NotResponding,
                    "The window is not responding: its message queue is full."
                );
            default:
                throw new System.ComponentModel.Win32Exception(error);
        }
    }

    static void Pause(WindowInputSink sink, int ms, CancellationToken cancellationToken)
    {
        if (ms > 0)
            sink.Wait(ms, cancellationToken);
    }

    internal static nint Pack(int low, int high) => (nint)(((high & 0xFFFF) << 16) | (low & 0xFFFF));

    readonly record struct Buttons(uint Down, uint Up, uint DoubleClick, nint WParam, nint KeyState);

    static Buttons ButtonFlags(MouseButton button) =>
        button switch
        {
            MouseButton.Right => new(
                NativeConstants.WM_RBUTTONDOWN,
                NativeConstants.WM_RBUTTONUP,
                NativeConstants.WM_RBUTTONDBLCLK,
                NativeMethods.MK_RBUTTON,
                NativeMethods.MK_RBUTTON
            ),
            MouseButton.Middle => new(
                NativeConstants.WM_MBUTTONDOWN,
                NativeConstants.WM_MBUTTONUP,
                NativeConstants.WM_MBUTTONDBLCLK,
                NativeMethods.MK_MBUTTON,
                NativeMethods.MK_MBUTTON
            ),
            MouseButton.X1 => new(
                NativeMethods.WM_XBUTTONDOWN,
                NativeMethods.WM_XBUTTONUP,
                NativeMethods.WM_XBUTTONDBLCLK,
                ((nint)NativeConstants.XBUTTON1 << 16) | NativeMethods.MK_XBUTTON1,
                NativeMethods.MK_XBUTTON1
            ),
            MouseButton.X2 => new(
                NativeMethods.WM_XBUTTONDOWN,
                NativeMethods.WM_XBUTTONUP,
                NativeMethods.WM_XBUTTONDBLCLK,
                ((nint)NativeConstants.XBUTTON2 << 16) | NativeMethods.MK_XBUTTON2,
                NativeMethods.MK_XBUTTON2
            ),
            _ => new(
                NativeConstants.WM_LBUTTONDOWN,
                NativeConstants.WM_LBUTTONUP,
                NativeConstants.WM_LBUTTONDBLCLK,
                NativeMethods.MK_LBUTTON,
                NativeMethods.MK_LBUTTON
            ),
        };
}
