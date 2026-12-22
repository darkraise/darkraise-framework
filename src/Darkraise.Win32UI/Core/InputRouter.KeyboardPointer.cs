namespace Darkraise.Win32UI.Core;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

/// <summary>
/// The pointer moved by keys: what a window offers for work that is otherwise only done by dragging (a brush stroke, a
/// bone handle, a crop, a key on a timeline). <see cref="Window.KeyboardPointerKey"/> shows a cross in the focused
/// control; arrows move it, Space presses and releases, Enter clicks. The router hands every step to the controls as
/// the mouse message it stands for, so a tool that works by mouse works by keys with no code of its own.
/// </summary>
internal sealed partial class InputRouter
{
    private const int PointerStep = 8;
    private const int PointerLongStep = 40;

    private (int X, int Y) _keyPointer;
    private bool _keyPointerOn;
    private MouseButton? _keyPointerButton;
    private Control? _keyPointerControl;
    private (Control Control, float X, float Y)? _keyPointerBefore;
    private object? _keyPointerOverlay;
    private POINT _realCursor;
    private long _lastKeyPress;
    private (int X, int Y) _lastKeyPressAt;

    // The modifiers of a gesture are those held when it was pressed: while it runs, Ctrl and Shift choose how far an arrow goes.
    private (bool Ctrl, bool Shift, bool Alt) _gestureModifiers;

    // Set while a step of the pointer is handed out: focus moved by it shows its ring, as for any other key.
    private bool _dispatchingKeyPointer;

    /// <summary>Where the pointer moved by keys stands, in window units, or null while it is off.</summary>
    internal (int X, int Y)? KeyboardPointer => _keyPointerOn ? _keyPointer : null;

    /// <summary>Whether a button is held by the pointer moved by keys.</summary>
    internal bool KeyboardPointerPressed => _keyPointerOn && _keyPointerButton is not null;

    /// <summary>Offers a key-down to the pointer, ahead of every shortcut; true when it was the pointer's.</summary>
    internal bool HandleKeyboardPointerKey(int vk)
    {
        if (Window.KeyboardPointerKey == 0)
            return false;
        bool ctrl = InputState.IsKeyDown(0x11),
            shift = InputState.IsKeyDown(0x10),
            alt = InputState.IsKeyDown(0x12);
        if (!_keyPointerOn)
        {
            if (vk != Window.KeyboardPointerKey || ctrl || shift || alt || TopmostOverlayIsMenu)
                return false;
            StartKeyboardPointer();
            return true;
        }

        // A menu or a dropdown the pointer opened takes the keys until it closes. A tooltip that came up under the pointer takes none.
        if (
            TopmostOverlay is { } overlay and not Tooltip
            && overlay is not IPointerSession
            && !ReferenceEquals(overlay, _keyPointerOverlay)
        )
            return false;
        if (vk == Window.KeyboardPointerKey)
        {
            EndKeyboardPointer();
            return true;
        }

        int step =
            ctrl ? 1
            : shift ? PointerLongStep
            : PointerStep;
        switch (vk)
        {
            case VirtualKeys.Left:
                MoveKeyboardPointer(-step, 0);
                return true;
            case VirtualKeys.Right:
                MoveKeyboardPointer(step, 0);
                return true;
            case VirtualKeys.Up:
                MoveKeyboardPointer(0, -step);
                return true;
            case VirtualKeys.Down:
                MoveKeyboardPointer(0, step);
                return true;
            case VirtualKeys.Home when _keyPointerControl is { } control:
                (float cx, float cy) = CentreOf(control);
                MoveKeyboardPointer((int)cx - _keyPointer.X, (int)cy - _keyPointer.Y);
                return true;
            case VirtualKeys.Prior or VirtualKeys.Next:
                WheelAtKeyboardPointer(vk == VirtualKeys.Prior ? 120 : -120, ctrl, shift);
                return true;
            case VirtualKeys.Space:
                TogglePress(MouseButton.Left, ctrl, shift, alt);
                return true;
            case 0x2D: // VK_INSERT: the right button, held as Space holds the left one
                TogglePress(MouseButton.Right, ctrl, shift, alt);
                return true;
            case VirtualKeys.Return:
                if (_keyPointerButton is null)
                    PressKeyboardPointer(MouseButton.Left, ctrl, shift, alt);
                ReleaseKeyboardPointer();
                return true;
            case VirtualKeys.Apps:
                if (_keyPointerButton is not null)
                    return true;
                PressKeyboardPointer(MouseButton.Right, false, false, false);
                ReleaseKeyboardPointer();
                return true;
            case VkEscape:
                if (_keyPointerButton is not null)
                    CancelKeyboardPointerPress();
                else
                    EndKeyboardPointer();
                return true;
            case VirtualKeys.Tab when !ctrl:
                if (_keyPointerButton is not null)
                    return true;
                EndKeyboardPointer();
                return false;
            default:
                return false;
        }
    }

    private void StartKeyboardPointer()
    {
        InputState.GetCursorPos(out _realCursor);
        _keyPointerOn = true;
        _keyPointerButton = null;
        _keyPointerOverlay = TopmostOverlay;
        _keyPointerControl = FocusedControl is { } focused && IsShownInTree(focused) ? focused : null;
        (float x, float y) = CentreOf(_keyPointerControl ?? _window);
        // Back in the same control, it goes on where it was.
        if (_keyPointerBefore is { } before && ReferenceEquals(before.Control, _keyPointerControl))
            (x, y) = (before.X, before.Y);
        InputState.KeyPointer = this;
        _keyPointer = ((int)x, (int)y);
        if (FocusedControl is { } control)
            control.IsFocusVisible = true;
        MoveKeyboardPointer(0, 0);
    }

    /// <summary>Takes the pointer away; a button it still holds is let go as a cancelled gesture.</summary>
    internal void EndKeyboardPointer()
    {
        if (!_keyPointerOn)
            return;
        if (_keyPointerButton is not null)
            CancelKeyboardPointerPress();
        if (_keyPointerControl is { } control)
            _keyPointerBefore = (control, _keyPointer.X, _keyPointer.Y);
        _keyPointerOn = false;
        if (ReferenceEquals(InputState.KeyPointer, this))
            InputState.KeyPointer = null;
        HandleMouseLeave();
        _window.InvalidateVisual();
    }

    /// <summary>A mouse message of the real mouse: true while it says only where the cursor already was, and must be left out.</summary>
    internal bool KeyboardPointerKeepsMouse(bool move)
    {
        if (!_keyPointerOn)
            return false;
        if (
            move
            && InputState.GetRealCursorPos(out var now)
            && Math.Abs(now.X - _realCursor.X) < 4
            && Math.Abs(now.Y - _realCursor.Y) < 4
        )
            return true;
        EndKeyboardPointer();
        return false;
    }

    private void MoveKeyboardPointer(int dx, int dy)
    {
        // In small steps, as a mouse would send them: tools that sample a drag see the way, not only its end.
        int steps = Math.Max(1, (Math.Max(Math.Abs(dx), Math.Abs(dy)) + PointerStep - 1) / PointerStep);
        (int x0, int y0) = _keyPointer;
        for (int i = 1; i <= steps; i++)
        {
            _keyPointer = (
                Math.Clamp(x0 + dx * i / steps, 0, Math.Max(0, _window.ClientUnits.Width - 1)),
                Math.Clamp(y0 + dy * i / steps, 0, Math.Max(0, _window.ClientUnits.Height - 1))
            );
            Dispatch(() => HandleMouseMove(_keyPointer.X, _keyPointer.Y));
        }

        _window.InvalidateVisual();
    }

    private void TogglePress(MouseButton button, bool ctrl, bool shift, bool alt)
    {
        if (_keyPointerButton is not null)
            ReleaseKeyboardPointer();
        else
            PressKeyboardPointer(button, ctrl, shift, alt);
    }

    private void PressKeyboardPointer(MouseButton button, bool ctrl, bool shift, bool alt)
    {
        _keyPointerButton = button;
        _gestureModifiers = (ctrl, shift, alt);
        long now = Environment.TickCount64;
        bool twice =
            button == MouseButton.Left
            && now - _lastKeyPress <= NativeMethods.GetDoubleClickTime()
            && _lastKeyPressAt == _keyPointer;
        (_lastKeyPress, _lastKeyPressAt) = (twice ? 0 : now, _keyPointer);
        Dispatch(() =>
        {
            HandleMouseDown(button, _keyPointer.X, _keyPointer.Y);
            if (twice)
                HandleMouseDoubleClick(button, _keyPointer.X, _keyPointer.Y);
        });
        _window.InvalidateVisual();
    }

    private void ReleaseKeyboardPointer()
    {
        if (_keyPointerButton is not { } button)
            return;
        Dispatch(() =>
        {
            _keyPointerButton = null;
            HandleMouseUp(button, _keyPointer.X, _keyPointer.Y);
        });
        _gestureModifiers = default;
        _window.InvalidateVisual();
    }

    private void CancelKeyboardPointerPress()
    {
        _keyPointerButton = null;
        _gestureModifiers = default;
        Dispatch(() =>
        {
            NativeMethods.ReleaseCapture();
            HandleCaptureLost();
        });
        _window.InvalidateVisual();
    }

    private void WheelAtKeyboardPointer(int delta, bool ctrl, bool shift) =>
        Dispatch(() => _window.WheelAt(_keyPointer.X, _keyPointer.Y, delta, ctrl, shift));

    private void Dispatch(Action step)
    {
        bool prior = _dispatchingKeyPointer;
        _dispatchingKeyPointer = true;
        try
        {
            step();
        }
        finally
        {
            _dispatchingKeyPointer = prior;
        }
    }

    /// <summary>The state of a key or button as the gesture sees it, or null to ask the keyboard.</summary>
    internal bool? KeyboardPointerKeyState(int vk)
    {
        switch (vk)
        {
            case 0x01:
                return _keyPointerButton == MouseButton.Left;
            case 0x02:
                return _keyPointerButton == MouseButton.Right;
        }

        if (!_dispatchingKeyPointer)
            return null;
        return vk switch
        {
            0x10 or 0xA0 => _gestureModifiers.Shift,
            0x11 or 0xA2 => _gestureModifiers.Ctrl,
            0x12 or 0xA4 => _gestureModifiers.Alt,
            0xA1 or 0xA3 or 0xA5 or VirtualKeys.Space => false,
            _ => null,
        };
    }

    internal POINT KeyboardPointerOnScreen()
    {
        var point = new POINT { X = _window.ToPhysical(_keyPointer.X), Y = _window.ToPhysical(_keyPointer.Y) };
        NativeMethods.ClientToScreen(_window.Handle, ref point);
        return point;
    }

    /// <summary>The middle of the part of a control that is in view.</summary>
    private (float X, float Y) CentreOf(Control control)
    {
        if (ReferenceEquals(control, _window))
            return (_window.ClientUnits.Width / 2f, _window.ClientUnits.Height / 2f);
        (float left, float top) = control.PointToWindow(0, 0);
        (float right, float bottom) = (left + control.Width, top + control.Height);
        for (var parent = control.Parent; parent is not null && !ReferenceEquals(parent, _window); parent = parent.Parent)
        {
            (float px, float py) = parent.PointToWindow(0, 0);
            (left, top) = (Math.Max(left, px), Math.Max(top, py));
            (right, bottom) = (Math.Min(right, px + parent.Width), Math.Min(bottom, py + parent.Height));
        }

        return ((left + right) / 2, (top + bottom) / 2);
    }

    internal const string KeyboardPointerHint = "Arrows move (Shift far, Ctrl by 1)   Space holds   Enter clicks   Esc leaves";

    /// <summary>Draws the cross over everything in the window, and beside the bottom edge what its keys do.</summary>
    internal void PaintKeyboardPointer(IDrawingContext ctx, int width, int height)
    {
        if (!_keyPointerOn)
            return;
        ThemeTokens tokens = ThemeManager.Current;
        (float x, float y) = (_keyPointer.X + 0.5f, _keyPointer.Y + 0.5f);
        Color dark = Color.FromArgb(220, 0, 0, 0),
            light = Color.White;
        foreach ((Color color, float thickness) in (ReadOnlySpan<(Color, float)>)[(dark, 3.5f), (light, 1.5f)])
        {
            ctx.DrawLine(x - 14, y, x - 4, y, color, thickness);
            ctx.DrawLine(x + 4, y, x + 14, y, color, thickness);
            ctx.DrawLine(x, y - 14, x, y - 4, color, thickness);
            ctx.DrawLine(x, y + 4, x, y + 14, color, thickness);
        }

        Color ring = tokens.Primary.Base;
        ctx.DrawEllipse(x - 9, y - 9, 18, 18, dark, 4f);
        ctx.DrawEllipse(x - 9, y - 9, 18, 18, ring, _keyPointerButton is null ? 2f : 4f);
        if (_keyPointerButton is not null)
            ctx.FillEllipse(x - 2, y - 2, 4, 4, ring);

        const float FontSize = 12f;
        (float textWidth, float textHeight) = ctx.MeasureText(KeyboardPointerHint, tokens.FontFamily, FontSize, 0);
        int boxWidth = Math.Min(width - 16, (int)textWidth + 28),
            boxHeight = (int)textHeight + 12;
        int left = (width - boxWidth) / 2;
        // Out of the way of the cross itself.
        int top = _keyPointer.Y > height - 3 * boxHeight - 24 ? 8 : height - boxHeight - 8;
        ctx.FillRoundedRect(left, top, boxWidth, boxHeight, tokens.RadiusMd, tokens.SurfaceOverlay);
        ctx.DrawRoundedRect(left, top, boxWidth, boxHeight, tokens.RadiusMd, tokens.BorderFocus);
        ctx.DrawText(
            KeyboardPointerHint,
            tokens.FontFamily,
            FontSize,
            0,
            tokens.Foreground,
            left + 12,
            top,
            boxWidth - 24,
            boxHeight,
            hAlign: 1,
            vAlign: 1,
            trim: true
        );
    }
}
