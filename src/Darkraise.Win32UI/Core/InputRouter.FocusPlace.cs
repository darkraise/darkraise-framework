namespace Darkraise.Win32UI.Core;

using Darkraise.Win32UI.Controls;

/// <summary>
/// Focus that is not lost: when the focused control goes away (its page is hidden, a list is built anew from its own
/// button), the place it had is remembered, and the control now standing there takes the focus. On for windows that set
/// <see cref="Window.KeepsFocusPlace"/>.
/// </summary>
internal sealed partial class InputRouter
{
    // The containers the last focused control stood in, outermost first, each with the index of the child leading to it.
    private readonly List<(ContainerControl Container, int Index)> _focusPlace = [];
    private bool _placeVisible;
    private bool _placeCheckPosted;

    private void NoteFocusPlace(Control? control)
    {
        if (control is null || !_window.KeepsFocusPlace || !IsWithinScope(control, _window))
            return;
        _focusPlace.Clear();
        for (Control c = control; c.Parent is ContainerControl parent; c = parent)
            _focusPlace.Insert(0, (parent, IndexOf(parent, c)));
    }

    private static int IndexOf(ContainerControl parent, Control child)
    {
        for (int i = 0; i < parent.Children.Count; i++)
        {
            if (ReferenceEquals(parent.Children[i], child))
                return i;
        }

        return 0;
    }

    /// <summary>Something in the window was hidden or taken away: once the change is complete, the focus is looked after.</summary>
    internal void FocusMayBeLost()
    {
        if (!_window.KeepsFocusPlace || _placeCheckPosted || _focusPlace.Count == 0)
            return;
        if (FocusedControl is { } focused)
            _placeVisible = focused.IsFocusVisible;
        _placeCheckPosted = true;
        MessageLoop.BeginInvoke(() =>
        {
            _placeCheckPosted = false;
            KeepFocusPlace();
        });
    }

    /// <summary>
    /// Moves the focus to the control nearest to where it was when its own is gone. One that is only disabled keeps it:
    /// handing it to a neighbour would let the next Enter do something else.
    /// </summary>
    private void KeepFocusPlace()
    {
        if (
            !_window.KeepsFocusPlace
            || _focusPlace.Count == 0
            || (FocusedControl is { } focused && (IsShownInTree(focused) || !WasInPlace(focused)))
        )
            return;
        Control scope = CurrentFocusScope;
        for (int i = _focusPlace.Count - 1; i >= 0; i--)
        {
            (ContainerControl container, int index) = _focusPlace[i];
            if (!IsShownInTree(container) || !IsWithinScope(container, scope))
                continue;
            // The same way down as before, for a list built anew; then what follows, then what came before.
            Control? found = index < container.Children.Count ? SamePlace(container.Children[index], i + 1) : null;
            for (int n = index + 1; found is null && n < container.Children.Count; n++)
                found = FocusManager.GetFocusableControls(container.Children[n]).FirstOrDefault();
            for (int n = Math.Min(index, container.Children.Count) - 1; found is null && n >= 0; n--)
                found = FocusManager.GetFocusableControls(container.Children[n]).LastOrDefault();
            if (found is null)
                continue;
            RestoreFocus(found, _placeVisible || _lastInputWasKeyboard);
            return;
        }

        if (FocusedControl is not null)
            SetFocus(null);
    }

    // Focus inside an open popover is its own: the popover is the root of what it shows.
    private bool WasInPlace(Control control)
    {
        Control root = control;
        while (root.Parent is { } parent)
            root = parent;
        return root is not Popover && (root is not Window other || ReferenceEquals(other, _window));
    }

    private Control? SamePlace(Control start, int depth)
    {
        if (!IsShownInTree(start))
            return null;
        Control at = start;
        for (; depth < _focusPlace.Count && at is ContainerControl container && container.Children.Count > 0; depth++)
            at = container.Children[Math.Min(_focusPlace[depth].Index, container.Children.Count - 1)];
        return (IsShownInTree(at) ? FocusManager.GetFocusableControls(at).FirstOrDefault() : null)
            ?? FocusManager.GetFocusableControls(start).FirstOrDefault();
    }

    /// <summary>Whether a control is in this window with every container above it shown.</summary>
    private bool IsShownInTree(Control control)
    {
        for (Control? c = control; c is not null; c = c.Parent)
        {
            if (!c.Visible)
                return false;
            if (ReferenceEquals(c, _window))
                return true;
        }

        return false;
    }
}
