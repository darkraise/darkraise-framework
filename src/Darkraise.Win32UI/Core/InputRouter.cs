namespace Darkraise.Win32UI.Core;

using Darkraise.Win32UI.Controls;

/// <summary>
/// Routes mouse and keyboard input from a Window's HWND to visual tree nodes.
/// </summary>
internal sealed class InputRouter
{
    private readonly Window _window;
    internal Control? HoveredControl => _hoveredControl;
    private Control? _hoveredControl;
    private Control? _pressedControl;
    private Control? _capturedControl;

    public InputRouter(Window window)
    {
        _window = window;
    }

    /// <summary>Currently focused control in this window.</summary>
    public Control? FocusedControl { get; internal set; }

    /// <summary>Capture all mouse input to a specific control (for drag operations).</summary>
    public void Capture(Control control)
    {
        _capturedControl = control;
        NativeMethods.SetCapture(_window.Handle);
    }

    public void ReleaseCapture()
    {
        _capturedControl = null;
        NativeMethods.ReleaseCapture();
    }

    public void HandleMouseMove(int windowX, int windowY)
    {
        var hit = HitTestEngine.HitTest(_window, windowX, windowY);
        var target = _capturedControl ?? hit;

        // Press follows hover — except under explicit capture, where the control owns the
        // whole drag: a resize grip must stay pressed while the cursor runs ahead of it.
        if (_pressedControl is not null)
            _pressedControl.IsPressed = _capturedControl == _pressedControl || hit == _pressedControl;

        // Handle hover enter/leave
        if (target != _hoveredControl)
        {
            // Only fire leave on a control that actually received IsHovered — a disabled
            // control never does (below), so it must not get a spurious OnMouseLeave either.
            if (_hoveredControl is { IsHovered: true })
            {
                _hoveredControl.IsHovered = false;
                _hoveredControl.OnMouseLeave();
            }

            _hoveredControl = target;

            // G3: disabled paints its REST colors, dimmed — never the hover variant. Track the
            // control as "current" above (so re-entering it below is a no-op) but withhold
            // IsHovered/OnMouseEnter while it's disabled.
            if (_hoveredControl is { Enabled: true })
            {
                _hoveredControl.IsHovered = true;
                _hoveredControl.OnMouseEnter();
            }
        }

        // Forward move to target with local coordinates
        if (target is not null)
        {
            var (localX, localY) = ToLocal(target, windowX, windowY);
            target.OnMouseMove(localX, localY);
        }
    }

    public void HandleMouseDown(MouseButton button, int windowX, int windowY)
    {
        var target = _capturedControl ?? HitTestEngine.HitTest(_window, windowX, windowY);
        if (target is null)
            return;

        // A disabled control absorbs the click (no fall-through to what's behind it) but
        // doesn't press, focus, or fire — matching WPF's IsEnabled=false input semantics.
        if (!target.Enabled)
            return;

        // A stale armed control (capture stolen by a popup, so its mouse-up never reached us)
        // must un-press before a new press arms.
        if (_pressedControl is not null && _pressedControl != target)
            _pressedControl.IsPressed = false;

        _pressedControl = target;
        target.IsPressed = true;

        // Capture so the matching mouse-up reaches this window even when released outside it;
        // otherwise the armed control's pressed state would be stuck.
        NativeMethods.SetCapture(_window.Handle);
        var focusBefore = FocusedControl;
        var (localX, localY) = ToLocal(target, windowX, windowY);
        target.OnMouseDown(button, localX, localY);

        // Set focus on click — not focus-visible (no ring). Skip it if OnMouseDown already
        // redirected focus itself (e.g. a DataGrid opening an inline cell editor and focusing
        // that editor); otherwise we'd immediately steal focus back and close the editor.
        if (target.Focusable && target != FocusedControl && FocusedControl == focusBefore)
            SetFocus(target, focusVisible: false);
    }

    public void HandleMouseUp(MouseButton button, int windowX, int windowY)
    {
        var hit = HitTestEngine.HitTest(_window, windowX, windowY);
        var armed = _pressedControl;
        var target = _capturedControl ?? armed;

        // Release the implicit press capture before routing the up, so a handler that opens a
        // capture-holding popup (menu, popover) isn't immediately un-captured by us.
        if (armed is not null && _capturedControl is null)
            NativeMethods.ReleaseCapture();

        if (armed is not null)
        {
            armed.IsPressed = false;
            _pressedControl = null;
        }

        if (target is null)
            return;

        var (localX, localY) = ToLocal(target, windowX, windowY);
        target.OnMouseUp(button, localX, localY);

        if (button == MouseButton.Left && armed is not null && hit == armed)
            armed.OnClick();
    }

    public void HandleMouseLeave()
    {
        // Keep the armed reference so dragging back over the control re-presses it. A captured
        // drag keeps its press even outside the window — SetCapture keeps mouse-moves flowing.
        if (_pressedControl is not null && _capturedControl != _pressedControl)
            _pressedControl.IsPressed = false;

        if (_hoveredControl is not null)
        {
            if (_hoveredControl.IsHovered)
            {
                _hoveredControl.IsHovered = false;
                _hoveredControl.OnMouseLeave();
            }
            _hoveredControl = null;
        }
    }

    /// <summary>Returns <c>true</c> if some control in the focus chain consumed the key.</summary>
    public bool HandleKeyDown(int keyCode)
    {
        // Tab navigation — only plain Tab and Shift+Tab move focus.
        // Ctrl+Tab is forwarded to the focused control (e.g. TabControl uses it for tab cycling).
        if (keyCode == 0x09) // VK_TAB
        {
            bool ctrl = (NativeMethods.GetKeyState(0x11) & 0x8000) != 0; // VK_CONTROL
            // A focused editor (e.g. CodeDisplay) can claim Tab to insert indentation.
            if (!ctrl && FocusedControl?.WantsTabKey == true)
            {
                FocusedControl.OnKeyDown(keyCode);
                return true;
            }
            if (!ctrl)
            {
                bool reverse = (NativeMethods.GetKeyState(0x10) & 0x8000) != 0; // VK_SHIFT
                var next = FocusManager.GetNextFocusable(_window, FocusedControl, reverse);
                if (next is not null)
                    SetFocus(next, focusVisible: true);
                return true;
            }
            // Ctrl+Tab falls through to the normal bubble below (e.g. TabControl cycling).
        }

        return BubbleKeyDown(FocusedControl, keyCode);
    }

    /// <summary>
    /// Walk from <paramref name="start"/> up through <see cref="Control.Parent"/> ancestors, calling
    /// <see cref="Control.OnKeyDown"/> on each until one returns <c>true</c> (stop) or the root is
    /// passed. <see cref="HandleKeyDown"/> uses this starting at <see cref="FocusedControl"/>; a
    /// native-EDIT host (TextBox/Textarea) also calls it directly, starting at itself, when its
    /// subclassed EDIT sees a key the router's WM_KEYDOWN dispatch never reaches — there
    /// <see cref="FocusedControl"/> may not even be the hosting control (e.g. inside a Popover,
    /// which tracks its own focus outside this router), so the caller passes it explicitly.
    /// </summary>
    internal bool BubbleKeyDown(Control? start, int keyCode)
    {
        for (var c = start; c is not null; c = c.Parent)
            if (c.OnKeyDown(keyCode))
                return true;
        return false;
    }

    public void HandleKeyUp(int keyCode)
    {
        FocusedControl?.OnKeyUp(keyCode);
    }

    public void HandleChar(char c)
    {
        FocusedControl?.OnChar(c);
    }

    public void SetFocus(Control? control, bool focusVisible = false)
    {
        if (FocusedControl == control)
            return;

        if (FocusedControl is not null)
        {
            FocusedControl.IsFocused = false;
            FocusedControl.IsFocusVisible = false;
            FocusedControl.OnLostFocus();
        }

        FocusedControl = control;

        // Pull OS keyboard focus to the main window so visual-node controls (which have no
        // HWND of their own) receive WM_CHAR/WM_KEYDOWN. A native-input control (TextBox)
        // re-grabs OS focus for its EDIT in OnGotFocus below. Without this, focus moving from
        // a TextBox's EDIT to a visual-node editor would leave the EDIT with OS keyboard focus,
        // making the visual-node editor appear read-only.
        if (_window.Handle != IntPtr.Zero)
            NativeMethods.SetFocus(_window.Handle);

        if (control is not null)
        {
            control.IsFocused = true;
            control.IsFocusVisible = focusVisible;
            control.OnGotFocus();
        }
    }

    /// <summary>Convert window coordinates to control-local coordinates.</summary>
    private static (int X, int Y) ToLocal(Control control, int windowX, int windowY)
    {
        int x = windowX,
            y = windowY;
        var current = control;
        while (current is not null && current is not Window)
        {
            x -= current.X;
            y -= current.Y;
            current = current.Parent;
        }

        return (x, y);
    }
}
