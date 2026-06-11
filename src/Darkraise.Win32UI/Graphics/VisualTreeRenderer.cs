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
        if (!root.Visible)
            return;

        var state = ctx.SaveState();
        // Root runs the full 7-step pipeline at the current origin (no Translate —
        // the root sits at (0, 0)). Ensures opacity, disabled dim, child clipping,
        // and the focus ring apply to the root just like every other node.
        RenderBoxModel(root, ctx, clientWidth, clientHeight);
        ctx.RestoreState(state);
    }

    private static void RenderNode(Control node, IDrawingContext ctx, bool inEffectSpace = false)
    {
        if (!node.Visible || node.Width <= 0 || node.Height <= 0)
            return;

        var state = ctx.SaveState();
        if (inEffectSpace)
        {
            // An ancestor effect/scale transform is in the matrix. Translate ops
            // post-multiply (world space), so a raw (X, Y) offset would escape the
            // scale/rotation and the subtree would detach from its chrome. Map the
            // offset through the transform's linear part instead, keeping the whole
            // subtree rigid under the effect.
            var (ox, oy) = ctx.TransformPoint(0f, 0f);
            var (tx, ty) = ctx.TransformPoint(node.X, node.Y);
            ctx.Translate(tx - ox, ty - oy);
        }
        else
        {
            ctx.Translate(node.X, node.Y);
        }

        RenderBoxModel(node, ctx, node.Width, node.Height, inEffectSpace);

        ctx.RestoreState(state);
    }

    /// <summary>CSS Appendix E 7-step paint pipeline for box-model controls.</summary>
    private static void RenderBoxModel(Control node, IDrawingContext ctx, float w, float h, bool inEffectSpace = false)
    {
        var style = node.CurrentBoxStyle;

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
            // Render-time effect wrappers (Animate, Transition) apply an opacity +
            // transform to their children BEFORE clipping so the clip is in the
            // animated coordinate space (matches browser behavior).
            var animate = node as Animate;
            var effect = node as IVisualEffect;
            bool childEffectSpace = inEffectSpace;
            bool hasAnimOpacity = false;

            // Ping dual render: render children at identity FIRST (persistent base element),
            // then render again with scale + opacity (expanding ring). Matches CSS animate-ping.
            if (animate is { NeedsDualRender: true })
            {
                // Pass 1: base element at identity (no transform, full opacity)
                foreach (var child in container.Children)
                {
                    if (child.IsVisualNode)
                        RenderNode(child, ctx, inEffectSpace);
                }
            }

            // The animation transform mutates ctx directly. Snapshot the state
            // before applying it so it is unwound after the children render —
            // effect wrappers set ClipChildren=false, so the clip path (which would
            // otherwise restore the transform) never runs and the rotation/scale
            // would leak into every sibling painted after this node. RestoreState
            // also unwinds any clip/opacity layer pushed below.
            uint animState = ctx.SaveState();
            if (effect is not null)
            {
                // Slide clips children to the node box in NODE space, before the
                // transform, so a translated child reveals/hides within the box.
                if (effect.ClipToBounds)
                    ctx.SetClip(0, 0, (int)w, (int)h);

                float animOpacity = effect.EffectOpacity;
                if (animOpacity < 1f)
                {
                    ctx.PushOpacity(animOpacity);
                    hasAnimOpacity = true;
                }
                effect.ApplyEffectTransform(ctx, w, h);
                childEffectSpace = true;
            }

            if (style.ClipChildren)
            {
                // Clip children to the padding-box (border excluded). When the
                // parent has rounded corners, prefer a true rounded clip via
                // PushLayer so children never paint over the rounded edges; the
                // backend silently falls back to axis-aligned when rounding is
                // not supported.
                float bw = style.BorderWidth;
                float ix = bw,
                    iy = bw,
                    iw = w - 2 * bw,
                    ih = h - 2 * bw;
                if (style.Radius.HasRounding)
                {
                    var innerRadius = style.Radius.Inner(bw);
                    ctx.SetClipRoundedRect(ix, iy, iw, ih, innerRadius);
                }
                else
                {
                    ctx.SetClip((int)ix, (int)iy, (int)iw, (int)ih);
                }
                clipped = true;
            }

            // Scaling containers (Viewbox) transform their children's coordinate
            // space. Composed in WORLD space about the node's local origin — the
            // ctx ops apply in world coordinates (pre-multiply), so we scale about
            // the origin's world position and add the offset there, otherwise the
            // offset would itself be scaled and fling the content off-screen
            // (mirrors Animate's pivot transform). Applied AFTER the clip so the
            // clip stays in this node's own space and trims overflow to the node.
            if (node.GetChildRenderTransform() is { } childXf)
            {
                var (ox, oy) = ctx.TransformPoint(0f, 0f);
                ctx.Translate(-ox, -oy);
                ctx.Scale(childXf.ScaleX, childXf.ScaleY);
                ctx.Translate(ox + childXf.OffsetX, oy + childXf.OffsetY);
                childEffectSpace = true;
            }

            // Pass 2 (or only pass for non-Ping): render children with animation transform
            foreach (var child in container.Children)
            {
                if (child.IsVisualNode)
                    RenderNode(child, ctx, childEffectSpace);
            }

            if (clipped)
                ctx.ResetClip();

            if (hasAnimOpacity)
                ctx.PopOpacity();

            // Unwind the animation transform so it never bleeds into siblings.
            ctx.RestoreState(animState);
        }

        // Step 5.5: Foreground overlay (scrollbar thumbs, etc.) — painted
        // AFTER children + after ClipChildren is released so the overlay
        // sits on top of the whole control's footprint, not just the
        // padding-inset content area.
        node.OnPaintForeground(ctx, contentArea);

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
        // Step 1: Outer box shadows — reverse order so first shadow in list appears topmost.
        // For asymmetric corner radii, pick the largest corner so the shadow
        // ring fully encloses every corner; the uniform-radius approximation
        // then over-rounds the sharper corners by a few pixels, which reads
        // better than under-rounding the rounder ones. A future pass can
        // route through a per-corner path geometry when accuracy matters.
        var shadows = style.Shadows.Span;
        float shadowRadius = MathF.Max(
            MathF.Max(style.Radius.TopLeft, style.Radius.TopRight),
            MathF.Max(style.Radius.BottomLeft, style.Radius.BottomRight)
        );
        for (int i = shadows.Length - 1; i >= 0; i--)
        {
            if (!shadows[i].Inset)
                ctx.DrawBoxShadow(0, 0, w, h, shadowRadius, shadows[i]);
        }

        // Steps 2+3: Background and border.
        // CSS box model: background fills the padding-box (inside border),
        // border is a separate ring around it. To avoid double-AA artifacts at
        // rounded corners, fill background at the inner bounds when bordered.
        float bw = style.BorderColor.HasValue ? style.BorderWidth : 0;
        bool hasBorder = bw > 0;
        bool hasRadius = style.Radius.HasRounding;

        // BackgroundGradient is painted first (when present), so a solid
        // Background can layer on top as a vignette / tint.
        if (style.BackgroundGradient is { } grad)
        {
            float gx = hasBorder ? bw : 0;
            float gy = hasBorder ? bw : 0;
            float gw = w - 2 * gx;
            float gh = h - 2 * gy;
            var gRadius = hasBorder ? style.Radius.Inner(bw) : style.Radius;
            ctx.FillRoundedRectGradient(gx, gy, gw, gh, gRadius, grad);
        }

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

        // Step 2.5: Inset shadows.
        //
        // Multi-layer alpha approximation of a Gaussian inset blur. Two
        // corrections relative to the original implementation:
        //
        //  1. The four bands (top/bottom/left/right) no longer overlap at the
        //     corners. The earlier full-height left/right bands stacked on top
        //     of the top/bottom bands at every corner, producing visibly dark
        //     2x-alpha squares where the bands met.
        //  2. When the element has a rounded border, the entire inset-shadow
        //     paint is clipped to the inner rounded rect so the shadow follows
        //     the curvature instead of poking out into the corner radius.
        bool anyInset = false;
        for (int i = 0; i < shadows.Length; i++)
            if (shadows[i].Inset)
            {
                anyInset = true;
                break;
            }

        if (anyInset)
        {
            // `bw` is in scope from the background+border block above.
            float ix = bw,
                iy = bw,
                iw = w - 2 * bw,
                ih = h - 2 * bw;
            bool insetClipped = false;
            if (iw > 0 && ih > 0)
            {
                if (style.Radius.HasRounding)
                {
                    ctx.SetClipRoundedRect(ix, iy, iw, ih, style.Radius.Inner(bw));
                    insetClipped = true;
                }
                else
                {
                    ctx.SetClip((int)ix, (int)iy, (int)iw, (int)ih);
                    insetClipped = true;
                }
            }

            for (int i = 0; i < shadows.Length; i++)
            {
                if (!shadows[i].Inset)
                    continue;
                var s = shadows[i];
                float blur = MathF.Max(s.BlurRadius, 0);
                float spread = s.SpreadRadius;
                byte baseAlpha = s.Color.A;
                const int layers = 3;

                for (int layer = layers; layer >= 1; layer--)
                {
                    float inset = spread + blur * layer / layers;
                    float sx = MathF.Max(0, s.OffsetX) + inset;
                    float sy = MathF.Max(0, s.OffsetY) + inset;
                    float ex = MathF.Max(0, -s.OffsetX) + inset;
                    float ey = MathF.Max(0, -s.OffsetY) + inset;
                    float sw = w - sx - ex;
                    float sh = h - sy - ey;
                    if (sw <= 0 || sh <= 0)
                        continue;

                    byte alpha = (byte)(baseAlpha * layer / (layers * 2));
                    var color = new Color(s.Color.R, s.Color.G, s.Color.B, alpha);

                    float topH = MathF.Min(blur * layer / layers + MathF.Max(0, s.OffsetY), sh);
                    float botH = MathF.Min(blur * layer / layers + MathF.Max(0, -s.OffsetY), sh);
                    float leftW = MathF.Min(blur * layer / layers + MathF.Max(0, s.OffsetX), sw);
                    float rightW = MathF.Min(blur * layer / layers + MathF.Max(0, -s.OffsetX), sw);

                    // Top + bottom bands paint full width; the rounded clip
                    // owns the corner curvature so we don't need to round these.
                    if (topH > 0)
                        ctx.FillRectangle(sx, sy, sw, topH, color);
                    if (botH > 0)
                        ctx.FillRectangle(sx, h - ey - botH, sw, botH, color);

                    // Left + right bands paint ONLY between the top and bottom
                    // bands. This eliminates the corner overdraw that was
                    // doubling alpha at each corner of every layer.
                    float midY = sy + topH;
                    float midH = sh - topH - botH;
                    if (midH > 0)
                    {
                        if (leftW > 0)
                            ctx.FillRectangle(sx, midY, leftW, midH, color);
                        if (rightW > 0)
                            ctx.FillRectangle(w - ex - rightW, midY, rightW, midH, color);
                    }
                }
            }

            if (insetClipped)
                ctx.ResetClip();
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

        // Expand each rounded corner by the ring offset so the focus ring mirrors
        // the element's border-radius shape. Sharp corners (radius == 0) stay
        // sharp — growing a zero radius by the offset would round corners that
        // the element itself draws flat.
        var ringRadius = new CornerRadius(
            radius.TopLeft > 0 ? radius.TopLeft + ring.Offset : 0,
            radius.TopRight > 0 ? radius.TopRight + ring.Offset : 0,
            radius.BottomRight > 0 ? radius.BottomRight + ring.Offset : 0,
            radius.BottomLeft > 0 ? radius.BottomLeft + ring.Offset : 0
        );

        ctx.DrawRoundedRect(rx, ry, rw, rh, ringRadius, ring.Color, ring.Width);
    }

    /// <summary>Compute CSS content-box: bounds inside border and padding.</summary>
    private static Rectangle ComputeContentArea(BoxStyle style, Padding padding, int w, int h)
    {
        // Ceil instead of truncate so fractional border widths (e.g. 1.5f) never
        // leave a sub-pixel gap where content can paint over the border stroke.
        int bw = (int)MathF.Ceiling(style.BorderWidth);
        return new Rectangle(bw + padding.Left, bw + padding.Top, w - 2 * bw - padding.Horizontal, h - 2 * bw - padding.Vertical);
    }
}
