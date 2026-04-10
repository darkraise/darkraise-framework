namespace Darkraise.Win32UI.Graphics;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;

/// <summary>
/// Walks a control tree and paints each visual node using the CSS box model pipeline.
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

        var state = ctx.SaveState();

        var style = root.CurrentBoxStyle;
        PaintBoxChrome(root, ctx, style, clientWidth, clientHeight);
        root.OnPaintContent(ctx, ComputeContentArea(style, root.Padding, clientWidth, clientHeight));

        if (root is ContainerControl container)
        {
            foreach (var child in container.Children)
            {
                if (child.IsVisualNode)
                    RenderNode(child, ctx);
            }
        }

        ctx.RestoreState(state);
    }

    private static void RenderNode(Control node, IDrawingContext ctx)
    {
        if (!node.Visible || node.Width <= 0 || node.Height <= 0) return;

        var state = ctx.SaveState();
        ctx.Translate(node.X, node.Y);

        RenderBoxModel(node, ctx);

        ctx.RestoreState(state);
    }

    /// <summary>CSS Appendix E 7-step paint pipeline for box-model controls.</summary>
    private static void RenderBoxModel(Control node, IDrawingContext ctx)
    {
        var style = node.CurrentBoxStyle;
        float w = node.Width, h = node.Height;

        // Step 0: Opacity layer
        float effectiveOpacity = node.Opacity * style.Opacity;
        if (!node.Enabled)
            effectiveOpacity *= 0.5f;
        bool hasOpacity = effectiveOpacity < 0.999f;
        if (hasOpacity)
            ctx.PushOpacity(effectiveOpacity);

        // Steps 1-3: shadows, background, inset shadows, border
        PaintBoxChrome(node, ctx, style, w, h);

        // Step 4: Content
        var contentArea = ComputeContentArea(style, node.Padding, (int)w, (int)h);
        node.OnPaintContent(ctx, contentArea);

        // Step 5: Children (clipped to inner box)
        bool clipped = false;
        if (node is ContainerControl container && container.Children.Count > 0)
        {
            // CSS animation: apply transform + opacity BEFORE clipping so the
            // clip is in the animated coordinate space (matches browser behavior).
            var animate = node as Animate;
            bool hasAnimOpacity = false;

            // Ping dual render: render children at identity FIRST (persistent base element),
            // then render again with scale + opacity (expanding ring). Matches CSS animate-ping.
            if (animate is { NeedsDualRender: true })
            {
                // Pass 1: base element at identity (no transform, full opacity)
                foreach (var child in container.Children)
                {
                    if (child.IsVisualNode)
                        RenderNode(child, ctx);
                }
            }

            if (animate is not null)
            {
                float animOpacity = animate.GetAnimationOpacity();
                if (animOpacity < 1f)
                {
                    ctx.PushOpacity(animOpacity);
                    hasAnimOpacity = true;
                }
                animate.ApplyAnimationTransform(ctx, w, h);
            }

            if (style.ClipChildren)
            {
                // Axis-aligned clip for child containment.
                // SetClipPath with PushLayer+GeometricMask is broken with [GeneratedComInterface],
                // so we always use SetClip (axis-aligned). The bounds are the inner border box.
                float bw = style.BorderWidth;
                ctx.SetClip((int)bw, (int)bw, (int)(w - 2 * bw), (int)(h - 2 * bw));
                clipped = true;
            }

            // Pass 2 (or only pass for non-Ping): render children with animation transform
            foreach (var child in container.Children)
            {
                if (child.IsVisualNode)
                    RenderNode(child, ctx);
            }

            if (clipped)
                ctx.ResetClip();

            if (hasAnimOpacity)
                ctx.PopOpacity();
        }

        // Step 6: Focus ring (outside border, no layout impact)
        if (style.FocusRing is { } ring)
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

        // Steps 2+3: Background and border.
        // CSS box model: background fills the padding-box (inside border),
        // border is a separate ring around it. To avoid double-AA artifacts at
        // rounded corners, fill background at the inner bounds when bordered.
        float bw = style.BorderColor.HasValue ? style.BorderWidth : 0;
        bool hasBorder = bw > 0;
        bool hasRadius = style.Radius.HasRounding;

        if (hasBorder && style.Background.HasValue)
        {
            // Bordered + background: fill inner (padding-box), then stroke border.
            // Inner radius shrinks each corner by the border width to maintain
            // visual continuity between background fill and border stroke.
            var innerRadius = style.Radius.Inner(bw);
            if (hasRadius)
                ctx.FillRoundedRect(bw, bw, w - 2 * bw, h - 2 * bw, innerRadius, style.Background.Value);
            else
                ctx.FillRectangle(bw, bw, w - 2 * bw, h - 2 * bw, style.Background.Value);

            if (hasRadius)
                ctx.DrawRoundedRect(0, 0, w, h, style.Radius, style.BorderColor!.Value, bw);
            else
                ctx.DrawRectangle(0, 0, w, h, style.BorderColor!.Value, bw);
        }
        else if (style.Background.HasValue)
        {
            // Background only, no border
            if (hasRadius)
                ctx.FillRoundedRect(0, 0, w, h, style.Radius, style.Background.Value);
            else
                ctx.FillRectangle(0, 0, w, h, style.Background.Value);
        }
        else if (hasBorder)
        {
            // Border only, no background
            if (hasRadius)
                ctx.DrawRoundedRect(0, 0, w, h, style.Radius, style.BorderColor!.Value, bw);
            else
                ctx.DrawRectangle(0, 0, w, h, style.BorderColor!.Value, bw);
        }

        // Step 2.5: Inset shadows
        for (int i = 0; i < shadows.Length; i++)
        {
            if (shadows[i].Inset)
            {
                var s = shadows[i];
                float blur = MathF.Max(s.BlurRadius, 0);
                float spread = s.SpreadRadius;
                byte baseAlpha = s.Color.A;
                const int layers = 3;

                // Inset shadows use uniform radius — the multi-layer strip approximation
                // does not model per-corner geometry and uniform is a sufficient heuristic.
                float uniformR = style.Radius.Uniform;

                for (int layer = layers; layer >= 1; layer--)
                {
                    float inset = spread + blur * layer / layers;
                    float sx = MathF.Max(0, s.OffsetX) + inset;
                    float sy = MathF.Max(0, s.OffsetY) + inset;
                    float ex = MathF.Max(0, -s.OffsetX) + inset;
                    float ey = MathF.Max(0, -s.OffsetY) + inset;
                    float sw = w - sx - ex;
                    float sh = h - sy - ey;
                    if (sw <= 0 || sh <= 0) continue;

                    byte alpha = (byte)(baseAlpha * layer / (layers * 2));
                    var color = new Color(s.Color.R, s.Color.G, s.Color.B, alpha);
                    float ir = MathF.Max(uniformR - inset, 0);

                    float topH = MathF.Min(blur * layer / layers + MathF.Max(0, s.OffsetY), sh);
                    if (topH > 0) ctx.FillRoundedRect(sx, sy, sw, topH, ir, color);

                    float botH = MathF.Min(blur * layer / layers + MathF.Max(0, -s.OffsetY), sh);
                    if (botH > 0) ctx.FillRoundedRect(sx, h - ey - botH, sw, botH, ir, color);

                    float leftW = MathF.Min(blur * layer / layers + MathF.Max(0, s.OffsetX), sw);
                    if (leftW > 0) ctx.FillRoundedRect(sx, sy, leftW, sh, ir, color);

                    float rightW = MathF.Min(blur * layer / layers + MathF.Max(0, -s.OffsetX), sw);
                    if (rightW > 0) ctx.FillRoundedRect(w - ex - rightW, sy, rightW, sh, ir, color);
                }
            }
        }
    }

    /// <summary>Draw focus ring outside the element border (no layout impact).</summary>
    private static void PaintFocusRing(IDrawingContext ctx, float w, float h, CornerRadius radius, FocusRing ring)
    {
        float rx = -ring.Offset;
        float ry = -ring.Offset;
        float rw = w + ring.Offset * 2;
        float rh = h + ring.Offset * 2;

        if (!radius.HasRounding)
        {
            ctx.DrawRectangle(rx, ry, rw, rh, ring.Color, ring.Width);
            return;
        }

        // Expand each corner by the ring offset so the focus ring mirrors the
        // element's exact border-radius shape, including asymmetric radii.
        var ringRadius = new CornerRadius(
            radius.TopLeft + ring.Offset,
            radius.TopRight + ring.Offset,
            radius.BottomRight + ring.Offset,
            radius.BottomLeft + ring.Offset);

        ctx.DrawRoundedRect(rx, ry, rw, rh, ringRadius, ring.Color, ring.Width);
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

}
