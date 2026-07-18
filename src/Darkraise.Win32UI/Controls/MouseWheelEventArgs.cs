namespace Darkraise.Win32UI.Controls;

/// <summary>High-resolution wheel delta with modifier and client-position state. FX-03.</summary>
public readonly record struct MouseWheelEventArgs(int Delta, bool Horizontal, KeyModifiers Modifiers, int X, int Y);

/// <summary>
/// Offers a wheel event to the hit-test target and its ancestors, innermost first,
/// before the framework's internal <c>IScrollable.HandleScroll</c> walk. Pure so it is
/// unit-testable without an HWND (the <see cref="Window.ResolveSetCursorId"/> precedent).
/// </summary>
internal static class WheelRouter
{
    internal static bool Dispatch(Control? target, in MouseWheelEventArgs e)
    {
        for (var c = target; c is not null; c = c.Parent)
        {
            if (c.OnMouseWheel(in e))
                return true;
        }
        return false;
    }
}
