namespace Darkraise.Win32UI.Core;

using Darkraise.Win32UI.Controls;

/// <summary>
/// Maps points between a control's local space, its owning window's client space, and the
/// client space of the nearest ancestor that owns a native HWND. Every hop honours the
/// ancestor's <see cref="ChildRenderTransform"/>, so scaling containers stay consistent
/// between hit-testing, input delivery and popup placement.
/// </summary>
internal static class CoordinateMapper
{
    /// <summary>Map a point in <paramref name="control"/>'s local space up into window client space.</summary>
    internal static (float X, float Y) ToWindow(Control control, float localX, float localY)
    {
        float x = localX,
            y = localY;
        var current = control;
        while (current is not null and not Window)
        {
            x += current.X;
            y += current.Y;

            var parent = current.Parent;
            if (parent?.GetChildRenderTransform() is { } xf)
            {
                x = x * xf.ScaleX + xf.OffsetX;
                y = y * xf.ScaleY + xf.OffsetY;
            }

            current = parent;
        }

        return (x, y);
    }

    /// <summary>Map a point in window client space down into <paramref name="control"/>'s local space.</summary>
    internal static (float X, float Y) FromWindow(Control control, float windowX, float windowY)
    {
        var chain = BuildChain(control);
        float x = windowX,
            y = windowY;

        // Walk root-to-leaf: invert each container's child transform, then subtract the
        // child's own origin — the order HitTestEngine uses.
        for (int i = chain.Count - 1; i >= 0; i--)
        {
            var node = chain[i];
            if (node.Parent?.GetChildRenderTransform() is { } xf)
            {
                if (xf.ScaleX != 0f)
                    x = (x - xf.OffsetX) / xf.ScaleX;
                if (xf.ScaleY != 0f)
                    y = (y - xf.OffsetY) / xf.ScaleY;
            }

            x -= node.X;
            y -= node.Y;
        }

        return (x, y);
    }

    /// <summary>
    /// The nearest HWND owner in <paramref name="control"/>'s own chain — <paramref name="control"/>
    /// itself, or the nearest ancestor — together with its origin in that owner's client space and
    /// the render scale accumulated along the way. Popup placement needs the scale so an anchor
    /// rect inside a scaled container is sized correctly.
    /// </summary>
    internal static (IntPtr Host, float X, float Y, float ScaleX, float ScaleY) ToHwndClient(Control control)
    {
        float x = 0f,
            y = 0f,
            sx = 1f,
            sy = 1f;
        var current = control;

        while (current is not null)
        {
            // Match Popover.FindHwndAncestor: test the node itself — including the very first,
            // the queried control — before folding in its own offset. A control that owns its
            // own live HWND reports zero offset and unit scale, exactly as the legacy walk did.
            if (!current.IsVisualNode && current.Handle != IntPtr.Zero)
                return (current.Handle, x, y, sx, sy);

            x += current.X;
            y += current.Y;

            var parent = current.Parent;
            if (parent is null)
                break;

            if (parent.GetChildRenderTransform() is { } xf)
            {
                x = x * xf.ScaleX + xf.OffsetX;
                y = y * xf.ScaleY + xf.OffsetY;
                sx *= xf.ScaleX;
                sy *= xf.ScaleY;
            }

            current = parent;
        }

        return (IntPtr.Zero, x, y, sx, sy);
    }

    private static List<Control> BuildChain(Control control)
    {
        var chain = new List<Control>();
        var current = control;
        while (current is not null and not Window)
        {
            chain.Add(current);
            current = current.Parent;
        }

        return chain;
    }
}
