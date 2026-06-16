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
        var target = _capturedControl ?? HitTestEngine.HitTest(_window, windowX, windowY);

        // Handle hover enter/leave
        if (target != _hoveredControl)
        {
            if (_hoveredControl is not null)
            {
                _hoveredControl.IsHovered = false;
                _hoveredControl.OnMouseLeave();
            }

            _hoveredControl = target;

            if (_hoveredControl is not null)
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

        _pressedControl = target;
        target.IsPressed = true;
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
        var target = _capturedControl ?? _pressedControl;
        if (target is null)
            return;

        bool wasPressed = target.IsPressed;
        target.IsPressed = false;
        var (localX, localY) = ToLocal(target, windowX, windowY);
        target.OnMouseUp(button, localX, localY);

        if (wasPressed && button == MouseButton.Left)
            target.OnClick();

        _pressedControl = null;
    }

    public void HandleMouseLeave()
    {
        if (_hoveredControl is not null)
        {
            _hoveredControl.IsHovered = false;
            _hoveredControl.OnMouseLeave();
            _hoveredControl = null;
        }
    }

    public void HandleKeyDown(int keyCode)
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
                return;
            }
            if (!ctrl)
            {
                bool reverse = (NativeMethods.GetKeyState(0x10) & 0x8000) != 0; // VK_SHIFT
                var next = FocusManager.GetNextFocusable(_window, FocusedControl, reverse);
                if (next is not null)
                    SetFocus(next, focusVisible: true);
                return;
            }
        }

        FocusedControl?.OnKeyDown(keyCode);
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
