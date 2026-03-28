namespace Darkraise.Win32UI.Core;

using Darkraise.Win32UI.Controls;

/// <summary>
/// Hit-tests a visual tree to find the deepest control under a given point.
/// </summary>
internal static class HitTestEngine
{
    /// <summary>
    /// Find the deepest visible control under the given point (in parent-local coordinates).
    /// Returns null if no control is hit.
    /// </summary>
    public static Control? HitTest(Control root, int x, int y)
    {
        if (!root.Visible) return null;

        // For the root (Window), coordinates are already in client space
        return HitTestChildren(root, x, y);
    }

    private static Control? HitTestChildren(Control node, int x, int y)
    {
        if (node is ContainerControl container)
        {
            // Walk children in REVERSE order (last child = topmost in Z-order)
            for (int i = container.Children.Count - 1; i >= 0; i--)
            {
                var child = container.Children[i];
                if (!child.Visible || !child.IsVisualNode) continue;

                // Check if point is within child's bounds
                int localX = x - child.X;
                int localY = y - child.Y;

                if (localX >= 0 && localX < child.Width && localY >= 0 && localY < child.Height)
                {
                    // Recurse into child
                    var deeper = HitTestChildren(child, localX, localY);
                    return deeper ?? child;
                }
            }
        }

        return null;
    }
}
