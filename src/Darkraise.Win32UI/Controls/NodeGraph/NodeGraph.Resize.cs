namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Theming;

/// <summary>
/// Which of a node's six resize grips a gesture has hold of. There are deliberately no mid-edge
/// Left/Right grips: those points are where the default connection handles sit, and the press
/// path gives connections precedence, so such grips could never be grabbed. The corners resize
/// both axes anyway.
/// </summary>
public enum GraphResizeHandle
{
    TopLeft,
    Top,
    TopRight,
    BottomRight,
    Bottom,
    BottomLeft,
}

public partial class NodeGraph
{
    [ThemeExempt("resize grip pick radius in graph units - handle geometry, matches HandleHitRadius")]
    internal const float ResizeHandleHitRadius = 6f;

    [ThemeExempt("resize grip visual half-size in graph units - handle geometry, matches HandleVisualRadius")]
    internal const float ResizeHandleVisualRadius = 4f;

    /// <summary>The grip centres, in graph space, for a node's six resize handles.</summary>
    internal static GraphPoint ResizeHandlePosition(GraphNode node, GraphResizeHandle handle)
    {
        float l = node.X,
            t = node.Y;
        float r = node.X + node.EffectiveWidth,
            b = node.Y + node.EffectiveHeight;
        float cx = (l + r) / 2f;
        return handle switch
        {
            GraphResizeHandle.TopLeft => new GraphPoint(l, t),
            GraphResizeHandle.Top => new GraphPoint(cx, t),
            GraphResizeHandle.TopRight => new GraphPoint(r, t),
            GraphResizeHandle.BottomRight => new GraphPoint(r, b),
            GraphResizeHandle.Bottom => new GraphPoint(cx, b),
            _ => new GraphPoint(l, b),
        };
    }

    /// <summary>The resize grip under a screen point, or null. Only selected resizable nodes have them.</summary>
    internal (GraphNode Node, GraphResizeHandle Handle)? ResizeHandleAt(float screenX, float screenY)
    {
        var p = ScreenToGraph(screenX, screenY);
        for (int i = Nodes.Count - 1; i >= 0; i--)
        {
            var node = Nodes[i];
            if (!node.Visible || !node.Resizable || !node.Selected)
                continue;

            foreach (var handle in Enum.GetValues<GraphResizeHandle>())
            {
                var centre = ResizeHandlePosition(node, handle);
                float dx = p.X - centre.X;
                float dy = p.Y - centre.Y;
                if (dx * dx + dy * dy <= ResizeHandleHitRadius * ResizeHandleHitRadius)
                    return (node, handle);
            }
        }

        return null;
    }
}
