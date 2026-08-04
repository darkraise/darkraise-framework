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
        if (!root.Visible)
            return null;

        // For the root (Window), coordinates are already in client space
        return HitTestChildren(root, x, y);
    }

    private static Control? HitTestChildren(Control node, float x, float y)
    {
        if (node is ContainerControl container)
        {
            // Invert any child render transform (Viewbox scaling) so the point is
            // expressed in the children's own coordinate space before bounds tests.
            // Accumulating in float — rather than truncating at every level — keeps this
            // in step with CoordinateMapper.FromWindow, which truncates once at the end.
            if (node.GetChildRenderTransform() is { } xf)
            {
                if (xf.ScaleX != 0f)
                    x = (x - xf.OffsetX) / xf.ScaleX;
                if (xf.ScaleY != 0f)
                    y = (y - xf.OffsetY) / xf.ScaleY;
            }

            // Walk children in REVERSE order (last child = topmost in Z-order)
            for (int i = container.Children.Count - 1; i >= 0; i--)
            {
                var child = container.Children[i];
                // IsHitTestTransparent = skip the whole subtree (closing overlays).
                // IsHitTestVisible=false = skip the node but still descend — handled below.
                if (!child.Visible || !child.IsVisualNode || child.IsHitTestTransparent)
                    continue;

                // Check if point is within child's bounds
                float localX = x - child.X;
                float localY = y - child.Y;

                if (localX >= 0f && localX < child.Width && localY >= 0f && localY < child.Height)
                {
                    // A container can claim a sub-region of itself ahead of its
                    // children — an overlay scrollbar strip floats ABOVE content,
                    // so input there must reach the scrolling host, not the
                    // child painted underneath it.
                    if (child.IsHitTestVisible && child.ClaimsHitTestPoint((int)localX, (int)localY))
                        return child;

                    var deeper = HitTestChildren(child, localX, localY);
                    if (deeper is not null)
                        return deeper;

                    // The child itself catches the point only when it opts into hit-testing.
                    if (child.IsHitTestVisible)
                        return child;

                    // The child opts out (IsHitTestVisible=false) and nothing deeper was hit, so the point
                    // "passes through" to whatever is BEHIND it — keep scanning lower-Z siblings instead of
                    // swallowing the click (mirrors WPF/CSS pointer-events:none). Without this, a full-window
                    // passive overlay such as a Toast (only its card should catch input) blocks every click
                    // on the main window underneath it.
                }
            }
        }

        return null;
    }
}
