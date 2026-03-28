namespace Darkraise.Win32UI.Graphics;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;

/// <summary>
/// Walks a control tree and paints each visual node.
/// Used by Window to render the entire UI in a single pass.
/// </summary>
internal static class VisualTreeRenderer
{
    public static void Render(Control root, IDrawingContext ctx)
    {
        RenderNode(root, ctx);
    }

    private static void RenderNode(Control node, IDrawingContext ctx)
    {
        if (!node.Visible) return;

        // Save state, translate to node's position
        var state = ctx.SaveState();
        ctx.Translate(node.X, node.Y);

        // Clip to node's bounds
        ctx.SetClip(0, 0, node.Width, node.Height);

        // Paint this node
        var clipBounds = new Rectangle(0, 0, node.Width, node.Height);
        node.OnPaint(new PaintEventArgs(ctx, clipBounds));

        // Paint children (if container)
        if (node is ContainerControl container)
        {
            foreach (var child in container.Children)
            {
                if (child.IsVisualNode)
                    RenderNode(child, ctx);
                // Non-visual-node children (HWNDs like TextBox's EDIT) paint themselves
            }
        }

        ctx.RestoreState(state);
    }
}
