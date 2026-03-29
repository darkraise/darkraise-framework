namespace Darkraise.Win32UI.Graphics;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;

/// <summary>
/// Walks a control tree and paints each visual node using either the CSS box model
/// pipeline (for controls with UsesBoxModel=true) or the legacy OnPaint path.
/// </summary>
internal static class VisualTreeRenderer
{
    /// <summary>
    /// Render the visual tree starting from the root Window.
    /// clientWidth/clientHeight override root dimensions (Window outer size includes chrome).
    /// </summary>
    public static void Render(Control root, IDrawingContext ctx, int clientWidth, int clientHeight)
    {
        if (!root.Visible) return;

        var rootBounds = new Rectangle(0, 0, clientWidth, clientHeight);

        if (root.UsesBoxModel)
        {
            var style = root.CurrentBoxStyle;
            PaintBoxChrome(root, ctx, style, clientWidth, clientHeight);
            root.OnPaintContent(ctx, ComputeContentArea(style, root.Padding, clientWidth, clientHeight));
        }
        else
        {
            root.OnPaint(new PaintEventArgs(ctx, rootBounds));
        }

        if (root is ContainerControl container)
        {
            foreach (var child in container.Children)
            {
                if (child.IsVisualNode)
                    RenderNode(child, ctx);
            }
        }
    }

    private static void RenderNode(Control node, IDrawingContext ctx)
    {
        if (!node.Visible || node.Width <= 0 || node.Height <= 0) return;

        var state = ctx.SaveState();
        ctx.Translate(node.X, node.Y);

        if (node.UsesBoxModel)
            RenderBoxModel(node, ctx);
        else
            RenderLegacy(node, ctx);

        ctx.RestoreState(state);
    }

    /// <summary>CSS Appendix E 7-step paint pipeline for box-model controls.</summary>
    private static void RenderBoxModel(Control node, IDrawingContext ctx)
    {
        var style = node.CurrentBoxStyle;
        float w = node.Width, h = node.Height;

        // Step 0: Opacity layer
        bool hasOpacity = !node.Enabled || style.Opacity < 1f;
        if (hasOpacity)
            ctx.PushOpacity(node.Enabled ? style.Opacity : 0.5f);

        // Steps 1-3: shadows, background, inset shadows, border
        PaintBoxChrome(node, ctx, style, w, h);

        // Step 4: Content
        var contentArea = ComputeContentArea(style, node.Padding, (int)w, (int)h);
        node.OnPaintContent(ctx, contentArea);

        // Step 5: Children (clipped to inner box)
        bool clipped = false;
        if (node is ContainerControl container && container.Children.Count > 0)
        {
            if (style.ClipChildren)
            {
                float bw = style.BorderWidth;
                if (style.Radius.HasRounding)
                {
                    var innerRadius = style.Radius.Inner(bw);
                    using var clip = ctx.CreatePath();
                    clip.AddRoundedRect(bw, bw, w - 2 * bw, h - 2 * bw, innerRadius.Uniform);
                    ctx.SetClipPath(clip);
                }
                else
                {
                    ctx.SetClip(0, 0, node.Width, node.Height);
                }
                clipped = true;
            }

            foreach (var child in container.Children)
            {
                if (child.IsVisualNode)
                    RenderNode(child, ctx);
            }
        }

        // Reset clip before focus ring — the ring draws outside the control bounds
        if (clipped)
            ctx.ResetClip();

        // Step 6: Focus ring (outside border, no layout impact)
        if (node.IsFocused && style.FocusRing is { } ring)
            PaintFocusRing(ctx, w, h, style.Radius, ring);

        // Step 7: Pop opacity
        if (hasOpacity)
            ctx.PopOpacity();
    }

    /// <summary>Paint steps 1-3: outer shadows, background, inset shadows, border.</summary>
    private static void PaintBoxChrome(Control node, IDrawingContext ctx, BoxStyle style, float w, float h)
    {
        // Step 1: Outer box shadows — reverse order so first shadow in list appears topmost
        var shadows = style.Shadows.Span;
        for (int i = shadows.Length - 1; i >= 0; i--)
        {
            if (!shadows[i].Inset)
                ctx.DrawBoxShadow(0, 0, w, h, style.Radius.Uniform, shadows[i]);
        }

        // Step 2: Background
        if (style.Background.HasValue)
        {
            if (style.Radius.HasRounding)
                ctx.FillRoundedRect(0, 0, w, h, style.Radius.Uniform, style.Background.Value);
            else
                ctx.FillRectangle(0, 0, w, h, style.Background.Value);
        }

        // Step 2.5: Inset shadows — simple fill approximation inside element bounds
        for (int i = 0; i < shadows.Length; i++)
        {
            if (shadows[i].Inset)
            {
                var s = shadows[i];
                float insetY = MathF.Max(0, s.OffsetY);
                float insetH = s.BlurRadius > 0 ? s.BlurRadius : 1f;
                ctx.FillRectangle(0, insetY, w, insetH, s.Color);
            }
        }

        // Step 3: Border
        if (style.BorderColor.HasValue && style.BorderWidth > 0)
        {
            if (style.Radius.HasRounding)
                ctx.FillRoundedRectWithBorder(0, 0, w, h, style.Radius.Uniform,
                    style.Background ?? Color.Transparent, style.BorderColor.Value, style.BorderWidth);
            else
                ctx.DrawRectangle(0, 0, w, h, style.BorderColor.Value, style.BorderWidth);
        }
    }

    /// <summary>Draw focus ring outside the element border (no layout impact).</summary>
    private static void PaintFocusRing(IDrawingContext ctx, float w, float h, CornerRadius radius, FocusRing ring)
    {
        float rx = -ring.Offset;
        float ry = -ring.Offset;
        float rw = w + ring.Offset * 2;
        float rh = h + ring.Offset * 2;
        float rr = radius.HasRounding ? radius.Uniform + ring.Offset : 0;

        if (rr > 0)
            ctx.DrawRoundedRect(rx, ry, rw, rh, rr, ring.Color, ring.Width);
        else
            ctx.DrawRectangle(rx, ry, rw, rh, ring.Color, ring.Width);
    }

    /// <summary>Compute CSS content-box: bounds inside border and padding.</summary>
    private static Rectangle ComputeContentArea(BoxStyle style, Padding padding, int w, int h)
    {
        int bw = (int)style.BorderWidth;
        return new Rectangle(
            bw + padding.Left,
            bw + padding.Top,
            w - 2 * bw - padding.Horizontal,
            h - 2 * bw - padding.Vertical);
    }

    /// <summary>Legacy paint path for controls not yet migrated to box model.</summary>
    private static void RenderLegacy(Control node, IDrawingContext ctx)
    {
        ctx.SetClip(0, 0, node.Width, node.Height);

        var clipBounds = new Rectangle(0, 0, node.Width, node.Height);
        node.OnPaint(new PaintEventArgs(ctx, clipBounds));

        if (node is ContainerControl container)
        {
            foreach (var child in container.Children)
            {
                if (child.IsVisualNode)
                    RenderNode(child, ctx);
            }
        }
    }
}
