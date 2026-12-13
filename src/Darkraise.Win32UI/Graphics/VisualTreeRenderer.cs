namespace Darkraise.Win32UI.Graphics;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Walks a control tree and paints each visual node using the CSS box model pipeline.
/// </summary>
internal static class VisualTreeRenderer
{
    /// <summary>
    /// Count of overlay decorations that have skipped their own paint bracket and are still owed a slot
    /// in an enclosing scope's overlay layer. A scope walks its subtree only when this rose inside it, so
    /// a tree without a single decoration pays nothing for the layer. Thread-static because a render pass
    /// is thread-confined (one UI thread per window, and headless render tests run in parallel on the
    /// pool) — two concurrent passes must not share the counter. An unbalanced count could only ever
    /// cost one extra walk that paints nothing; it can never change a pixel.
    /// </summary>
    [ThreadStatic]
    private static int _pendingOverlayDecorations;

    /// <summary>Nodes whose own paint the last outermost <see cref="Render"/> on this thread skipped.</summary>
    [ThreadStatic]
    internal static int CulledNodeCountForTest;

    /// <summary>
    /// The paint rectangle in the current node's coordinates: <c>Dirty</c> is the seed, only ever
    /// translated; <c>Clip</c> is the seed cut by every clipping ancestor.
    /// </summary>
    private readonly record struct Cull(RectangleF Dirty, RectangleF Clip)
    {
        public Cull Offset(float dx, float dy) =>
            new(
                new RectangleF(Dirty.X - dx, Dirty.Y - dy, Dirty.Width, Dirty.Height),
                new RectangleF(Clip.X - dx, Clip.Y - dy, Clip.Width, Clip.Height)
            );
    }

    private static bool Misses(Control node, Cull cull)
    {
        // Its box and overscan do not bound what it paints, so a dirty rectangle on its overflow must reach it.
        if (node.PaintsBeyondOverscan)
            return false;
        var o = PartialRepaint.OverscanOf(node.CurrentBoxStyle);
        var area = node.AllowsPaintCulling ? cull.Clip : cull.Dirty;
        return node.X + node.Width + o.Right <= area.X
            || node.X - o.Left >= area.X + area.Width
            || node.Y + node.Height + o.Bottom <= area.Y
            || node.Y - o.Top >= area.Y + area.Height;
    }

    /// <summary>
    /// Render the visual tree starting from the root Window.
    /// clientWidth/clientHeight override root dimensions (Window outer size includes chrome).
    /// </summary>
    public static void Render(Control root, IDrawingContext ctx, int clientWidth, int clientHeight, Rectangle? cullRect = null)
    {
        // Controls such as Toggle and Swap render subtrees from inside an outer render, which must
        // not wipe the outer frame's count.
        if (s_renderDepth == 0)
            CulledNodeCountForTest = 0;
        if (!root.Visible)
            return;

        s_renderDepth++;
        try
        {
            RenderRoot(root, ctx, clientWidth, clientHeight, cullRect);
        }
        finally
        {
            s_renderDepth--;
        }
    }

    [ThreadStatic]
    private static int s_renderDepth;

    private static void RenderRoot(Control root, IDrawingContext ctx, int clientWidth, int clientHeight, Rectangle? cullRect)
    {
        Cull? cull = null;
        if (PartialRepaint.CullingEnabled)
        {
            var seed = cullRect ?? new Rectangle(0, 0, clientWidth, clientHeight);
            var seedF = new RectangleF(seed.X, seed.Y, seed.Width, seed.Height);
            cull = new Cull(seedF, seedF);
        }

        var state = ctx.SaveState();
        // Root runs the full 7-step pipeline at the current origin (no Translate —
        // the root sits at (0, 0)). Ensures opacity, disabled dim, child clipping,
        // and the focus ring apply to the root just like every other node.
        // hoisted: false — a root has no parent to own its overlay layer, so it hosts one itself and
        // paints its own foreground in place.
        RenderBoxModel(root, ctx, clientWidth, clientHeight, cull: cull);
        ctx.RestoreState(state);
    }

    // hoisted: false when the caller will NOT host this child's overlay decoration, so the child paints
    // it in place and owns the layer for its own subtree. Defaults to true — a child normally has an
    // enclosing scope (the nearest clipping/effect ancestor, or the render root) owning the layer for it.
    private static void RenderNode(
        Control node,
        IDrawingContext ctx,
        bool inEffectSpace = false,
        bool hoisted = true,
        Cull? cull = null
    )
    {
        if (!node.Visible || node.Width <= 0 || node.Height <= 0)
            return;

        bool paintSelf = true;
        if (cull is { } c && Misses(node, c))
        {
            bool isContainer = node is ContainerControl { Children.Count: > 0 };
            bool isEffect = node is IVisualEffect || node.GetChildRenderTransform() is not null;
            if (!isContainer || (node.CurrentBoxStyle.ClipChildren && !isEffect))
            {
                CulledNodeCountForTest += 1 + (node is ContainerControl skipped ? skipped.ChildPaintSummary.Descendants : 0);
                return;
            }
            CulledNodeCountForTest++;
            // An unclipped row can have visible overflow. Test its children
            // in local coordinates before paying for a native transform and
            // layer stack just to find that none of them can draw.
            if (!isEffect && node is ContainerControl row && AllChildrenMiss(row, c.Offset(node.X, node.Y), out int missed))
            {
                CulledNodeCountForTest += missed;
                return;
            }
            paintSelf = false;
        }

        // NodeGraph clips its children to the canvas. Retained node hosts keep their logical
        // visibility while panned off-screen so selection and reconnecting remain model-correct,
        // but walking their full card/template subtree still consumed a frame's CPU and D2D calls.
        // The host computes this cheap screen-space test while the viewport batch updates bounds.
        if (node is GraphNodeHost { IsInViewport: false })
            return;

        var state = ctx.SaveState();
        TranslateToNode(node, ctx, inEffectSpace);

        RenderBoxModel(node, ctx, node.Width, node.Height, inEffectSpace, hoisted, cull?.Offset(node.X, node.Y), paintSelf);

        ctx.RestoreState(state);
    }

    private static bool AllChildrenMiss(ContainerControl parent, Cull area, out int missed)
    {
        missed = 0;
        foreach (var child in parent.ChildrenForPaint)
        {
            if (!child.IsVisualNode || !child.Visible || child.Width <= 0 || child.Height <= 0)
                continue;
            if (!Misses(child, area))
                return false;
            if (child is ContainerControl { Children.Count: > 0 } nested)
            {
                if (!child.CurrentBoxStyle.ClipChildren || child is IVisualEffect || child.GetChildRenderTransform() is not null)
                    return false;
                missed += nested.ChildPaintSummary.Descendants;
            }
            missed++;
        }
        return true;
    }

    /// <summary>
    /// Offset the context to <paramref name="node"/>'s own origin. In effect space an ancestor
    /// effect/scale transform is in the matrix; Translate ops post-multiply (world space), so a raw
    /// (X, Y) offset would escape the scale/rotation and the subtree would detach from its chrome. Map
    /// the offset through the transform's linear part instead, keeping the whole subtree rigid.
    /// </summary>
    private static void TranslateToNode(Control node, IDrawingContext ctx, bool inEffectSpace)
    {
        if (inEffectSpace)
        {
            var (ox, oy) = ctx.TransformPoint(0f, 0f);
            var (tx, ty) = ctx.TransformPoint(node.X, node.Y);
            ctx.Translate(tx - ox, ty - oy);
        }
        else
        {
            ctx.Translate(node.X, node.Y);
        }
    }

    /// <summary>
    /// The alpha the node's own paint bracket runs under: its <see cref="Control.Opacity"/> times the
    /// style's, dimmed once for disabled or read-only. Read-only dims through the SAME single opacity
    /// layer, one step lighter than disabled — else-if, not a second multiply, so disabled wins and the
    /// two dims can never stack. The overlay layer re-applies this when it paints a hoisted decoration
    /// outside that bracket, so both call sites must derive it here and nowhere else.
    /// </summary>
    private static float EffectiveOpacity(Control node, BoxStyle style)
    {
        float opacity = node.Opacity * style.Opacity;
        if (!node.Enabled)
            opacity *= ThemeTokens.DisabledOpacity;
        else if (node.IsReadOnlyVisual)
            opacity *= ThemeTokens.ReadOnlyOpacity;
        return opacity;
    }

    /// <summary>
    /// Whether <paramref name="node"/> hosts the overlay layer for its own subtree. It does when its
    /// child bracket cannot be escaped without changing how a hoisted decoration would LOOK: it clips,
    /// transforms or fades its children. Every other container is transparent, so a decoration
    /// composites above every body inside the NEAREST clipping/effect ancestor rather than only above
    /// its immediate siblings. <see cref="RenderBoxModel"/> asks this to decide whether to host and
    /// <see cref="PaintOverlayLayer"/> asks it to decide whether to reach through — the two answers must
    /// agree exactly, which is why the predicate lives in one place.
    /// <para>
    /// Appearance is only half the problem; z-order also needs "what must stay ON TOP", and that lives
    /// in <see cref="ContainsVisibleTopmostOverlay"/> instead of here. It does not need to be a disjunct
    /// of this predicate: a scope containing a visible window-level overlay never hoists, so nothing is
    /// ever pending inside it and neither the layer nor a reach-through walk can run there. See the
    /// invariant argued at the layer's emission site.
    /// </para>
    /// </summary>
    private static bool IsOverlayScopeBoundary(Control node, BoxStyle style, float effectiveOpacity) =>
        style.ClipChildren || effectiveOpacity < 0.999f || node is IVisualEffect || node.GetChildRenderTransform() is not null;

    /// <summary>
    /// Whether anything in <paramref name="container"/>'s subtree is a window-level overlay that will
    /// actually paint (see <see cref="Control.IsTopmostOverlay"/>). A whole SUBTREE, not the direct child
    /// list: one plain wrapper <c>Panel</c> around a dialog is enough to hide it from a shallow scan, and
    /// the ancestor would then hoist a decoration straight over the scrim. Gated on the same conditions
    /// the child loops and <see cref="RenderNode"/> use, because an overlay that paints nothing cannot be
    /// covered — a closed <c>ModalDialog</c> sets <c>Visible = false</c>, and parking one in the tree and
    /// toggling <c>IsOpen</c> is the idiomatic pattern, so an ungated test would silently disable the
    /// overlay layer for every badge in the window.
    /// </summary>
    private static bool ContainsVisibleTopmostOverlay(ContainerControl container)
    {
        if (!container.MayContainTopmostOverlays || !container.ChildPaintSummary.HasOverlay)
            return false;

        foreach (var child in container.ChildrenForPaint)
        {
            if (!child.IsVisualNode || !child.Visible || child.Width <= 0 || child.Height <= 0)
                continue;
            if (child.IsTopmostOverlay)
                return true;
            if (child is ContainerControl nested && nested.Children.Count > 0 && ContainsVisibleTopmostOverlay(nested))
                return true;
        }
        return false;
    }

    /// <summary>
    /// The overlay layer: paints every hoisted decoration under <paramref name="container"/>, in child
    /// order, after all body content in this scope. Runs inside the caller's child clip and effect
    /// transform, so a clipping ancestor still trims the decoration and an animated one still carries
    /// it. Reaches through transparent containers but stops at a nested scope boundary, which paints its
    /// own layer. Decoration-versus-decoration is a genuine tie and resolves by child-list position, the
    /// CSS document-order rule.
    /// </summary>
    private static void PaintOverlayLayer(ContainerControl container, IDrawingContext ctx, bool inEffectSpace, Cull? cull)
    {
        foreach (var child in container.ChildrenForPaint)
        {
            if (!child.IsVisualNode || !child.Visible || child.Width <= 0 || child.Height <= 0)
                continue;

            // The same test RenderNode applied: a decoration whose body was culled was never owed.
            bool missed = cull is { } c && Misses(child, c);
            bool decorates = child.PaintsOverlayDecoration && !missed;
            var nested = child as ContainerControl;
            if (!decorates && nested is null or { Children.Count: 0 })
                continue;

            var style = child.CurrentBoxStyle;
            float opacity = EffectiveOpacity(child, style);
            bool reachThrough = nested is { Children.Count: > 0 } && !IsOverlayScopeBoundary(child, style, opacity);
            if (!decorates && !reachThrough)
                continue;

            var state = ctx.SaveState();
            TranslateToNode(child, ctx, inEffectSpace);
            // The decoration left its own box-model bracket behind, so re-apply the one step that must
            // still wrap it: a disabled or faded Badge has to fade its pill with the rest of itself.
            bool hasOpacity = opacity < 0.999f;
            if (hasOpacity)
                ctx.PushOpacity(opacity);

            if (decorates)
                child.OnPaintForeground(ctx, ComputeContentArea(style, child.Padding, (int)child.Width, (int)child.Height));
            if (reachThrough)
                PaintOverlayLayer(nested!, ctx, inEffectSpace, cull?.Offset(child.X, child.Y));

            if (hasOpacity)
                ctx.PopOpacity();
            ctx.RestoreState(state);
        }
    }

    /// <summary>CSS Appendix E 7-step paint pipeline for box-model controls.</summary>
    private static void RenderBoxModel(
        Control node,
        IDrawingContext ctx,
        float w,
        float h,
        bool inEffectSpace = false,
        bool hoisted = false,
        Cull? cull = null,
        bool paintSelf = true
    )
    {
        node.SyncBoxStyleToState();
        var style = node.CurrentBoxStyle;
        if (paintSelf && !OffscreenRenderScope.IsGating)
        {
            node.LastPaintedOverscan = PartialRepaint.OverscanOf(style);
            node.RecordPaintedBox(new Rectangle(node.X, node.Y, (int)w, (int)h));
        }

        // Step 0: Opacity layer
        float effectiveOpacity = EffectiveOpacity(node, style);
        bool hasOpacity = effectiveOpacity < 0.999f;
        if (hasOpacity)
            ctx.PushOpacity(effectiveOpacity);

        // Steps 1-3: shadows, background, inset shadows, border
        if (paintSelf)
            PaintBoxChrome(ctx, style, w, h);

        // Step 4: Content
        var contentArea = ComputeContentArea(style, node.Padding, (int)w, (int)h);
        if (paintSelf)
            PaintNodeContent(node, ctx, style, contentArea);

        // Step 5: Children (clipped to inner box)
        bool clipped = false;
        if (node is ContainerControl container && container.Children.Count > 0)
        {
            // Snapshot before any child paints: only decorations hoisted from THIS subtree may be
            // flushed here, never one an earlier sibling's scope already owns.
            int overlayMark = _pendingOverlayDecorations;

            // A window-level overlay (Dialog, Drawer, Sheet, Toast) is contractually the topmost thing in
            // its parent. Hoisting a decoration out of a SIBLING subtree would float it over that
            // overlay's scrim and card, so a scope containing one hoists nothing: every child hosts its
            // own layer and each decoration stays inside the subtree it belongs to.
            //
            // `hoisted` short-circuits the scan, and is a correctness argument rather than an
            // optimisation. Containment is monotonic — an overlay in a child's subtree is also in the
            // parent's — so `hoisted == true` (the caller hoists, therefore the caller scanned its own
            // LARGER subtree and found none) already answers this one. That step depends on `false` never
            // being a truncated answer: the scan early-exits only on a POSITIVE result, and `||` means it
            // is not called at all when `hoisted` is true, so every `false` is a completed full traversal.
            // The chain bottoms out at a render root, which always scans.
            //
            // Subtrees without visible overlay candidates answer from the cached summary.
            bool hoistChildren = hoisted || !ContainsVisibleTopmostOverlay(container);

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
                // Pass 1: base element at identity (no transform, full opacity).
                // hoisted: false — this pass IS the resting element the user reads. Deferring its
                // decoration would hand the only copy to the effect pass below, where it would come
                // back scaled and faded, so the resting badge would vanish entirely.
                foreach (var child in container.ChildrenForPaint)
                {
                    if (child.IsVisualNode)
                        RenderNode(child, ctx, inEffectSpace, hoisted: false);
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
                // Clip children to the padding-box (border excluded), inset per-edge by the effective
                // (possibly non-uniform) border thickness so children never paint over any edge. When
                // the parent has rounded corners, prefer a true rounded clip via PushLayer; the backend
                // silently falls back to axis-aligned when rounding is not supported.
                var cbt = style.EffectiveBorderThickness;
                float ix = cbt.Left,
                    iy = cbt.Top,
                    iw = w - cbt.Horizontal,
                    ih = h - cbt.Vertical;
                // Rounded clip only when the border is uniform — a non-uniform border renders square
                // corners, so its children must clip square too (else corners mismatch the edges).
                if (style.Radius.HasRounding && cbt.IsUniform)
                {
                    ctx.SetClipRoundedRect(ix, iy, iw, ih, style.Radius.Inner(cbt.Uniform));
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
            // Effect space drops culling: a transformed child's pixels are not where its box says.
            Cull? childCull = childEffectSpace ? null : cull;
            if (childCull is { } cc && style.ClipChildren)
            {
                var border = style.EffectiveBorderThickness;
                float left = MathF.Max(cc.Clip.X, border.Left),
                    top = MathF.Max(cc.Clip.Y, border.Top),
                    right = MathF.Min(cc.Clip.X + cc.Clip.Width, w - border.Right),
                    bottom = MathF.Min(cc.Clip.Y + cc.Clip.Height, h - border.Bottom);
                childCull = cc with
                {
                    Clip = new RectangleF(left, top, MathF.Max(0f, right - left), MathF.Max(0f, bottom - top)),
                };
            }

            if (node.GetChildRenderTransform() is { } childXf)
            {
                var (ox, oy) = ctx.TransformPoint(0f, 0f);
                ctx.Translate(-ox, -oy);
                ctx.Scale(childXf.ScaleX, childXf.ScaleY);
                ctx.Translate(ox + childXf.OffsetX, oy + childXf.OffsetY);
                childEffectSpace = true;
                childCull = null;
            }

            // Pass 2 (or only pass for non-Ping): render children with animation transform.
            // Two sub-passes within the same clip so PaintOnTop children composite ABOVE their normal
            // siblings, while keeping their child-list position for layout and hit-testing.
            foreach (var child in container.ChildrenForPaint)
            {
                if (child.IsVisualNode && !child.PaintOnTop)
                    RenderNode(child, ctx, childEffectSpace, hoistChildren, childCull);
            }
            if (container.ChildPaintSummary.HasTopChild)
            {
                foreach (var child in container.ChildrenForPaint)
                {
                    if (child.IsVisualNode && child.PaintOnTop)
                        RenderNode(child, ctx, childEffectSpace, hoistChildren, childCull);
                }
            }

            // Sub-pass 3 — the overlay layer, above BOTH body sub-passes. PaintOnTop ranks whole
            // subtrees, so a badge's own wrapped body rides up with its pill and two adjacent badges
            // end up in one layer where the later body covers the earlier pill. Decorations composite
            // here instead, after every body in this scope. Still inside the ClipChildren bracket
            // released below, so a clipping ancestor trims the decoration exactly as it always did.
            //
            // The invariant IsOverlayScopeBoundary relies on: this scope holds no visible window-level
            // overlay. If it did, hoistChildren was false, so every child was rendered unhoisted and
            // therefore hosted its own layer and consumed its own pending count back to its own mark —
            // leaving nothing above overlayMark here, and the walk never runs.
            if ((!hoisted || IsOverlayScopeBoundary(node, style, effectiveOpacity)) && _pendingOverlayDecorations > overlayMark)
            {
                PaintOverlayLayer(container, ctx, childEffectSpace, childCull);
                _pendingOverlayDecorations = overlayMark;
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
        // padding-inset content area. An overlay DECORATION is the exception:
        // painting it here would leave it under every sibling body arranged
        // later, so it is owed to the enclosing scope's overlay layer instead.
        if (paintSelf && hoisted && node.PaintsOverlayDecoration)
            _pendingOverlayDecorations++;
        else if (paintSelf)
            node.OnPaintForeground(ctx, contentArea);

        // Step 6: Focus ring (outside border, no layout impact)
        if (paintSelf)
            PaintFocusRing(ctx, w, h, style);

        // Step 7: Pop opacity
        if (hasOpacity)
            ctx.PopOpacity();
    }

    /// <summary>
    /// Paint step 4: the node's OWN content, bracketed by a content-box clip when the style sets
    /// <see cref="BoxStyle.ClipContent"/>. <see cref="BoxStyle.ClipChildren"/> below bounds child controls
    /// only, so within the central render pass this is the single mechanism keeping a host that draws past
    /// its content box (a scrolling ticker, a zoomed image) inside its own bounds. The clip is established
    /// BEFORE the control paints and covers the whole call, so every early-return path inside it is bounded
    /// too. Nesting is safe: the backend clip stack intersects rather than replaces, and
    /// <see cref="IDrawingContext.SaveState"/> records the clip depth so the paired restore unwinds exactly
    /// this clip.
    /// <para>
    /// Scope limit: the HWND-hosted paint paths do NOT route through here — <see cref="Controls.TextBox"/>,
    /// <see cref="Controls.MenuPopup"/>, and <see cref="Controls.Popover"/> each invoke
    /// <c>OnPaintContent</c> directly from their own window's paint handler, so a control painting through
    /// one of those ignores <see cref="BoxStyle.ClipContent"/> entirely and must clip its own drawing.
    /// </para>
    /// </summary>
    internal static void PaintNodeContent(Control node, IDrawingContext ctx, BoxStyle style, Rectangle contentArea)
    {
        if (!style.ClipContent)
        {
            node.OnPaintContent(ctx, contentArea);
            return;
        }

        var state = ctx.SaveState();
        ctx.SetClip(contentArea.X, contentArea.Y, contentArea.Width, contentArea.Height);
        node.OnPaintContent(ctx, contentArea);
        ctx.RestoreState(state);
    }

    /// <summary>
    /// Paint steps 1-3: outer shadows, background + border, inset shadows. The single box-chrome painter
    /// for the framework — the central render pass and HWND-hosted controls (e.g. TextBox) both call this,
    /// so border geometry (uniform vs per-edge, concentric thick fills, square per-edge corners) is defined
    /// in exactly one place. Driven entirely by <paramref name="style"/>; shadow steps are no-ops when the
    /// style declares none.
    /// </summary>
    internal static void PaintBoxChrome(IDrawingContext ctx, BoxStyle style, float w, float h)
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
        // CSS box model: background fills the padding-box (inside border), border is a separate ring
        // around it. The effective thickness is per-edge when BorderThickness is set, else uniform
        // BorderWidth. Border paints only when a BorderColor is present.
        var bt = style.BorderColor.HasValue ? style.EffectiveBorderThickness : BorderThickness.Zero;
        bool hasBorder = bt.HasBorder;
        bool hasRadius = style.Radius.HasRounding;

        if (bt.IsUniform)
        {
            // Uniform border (the common case): a single rounded-rect stroke — identical to the
            // pre-per-edge behaviour. To avoid double-AA at rounded corners, fill the background at the
            // inner bounds when bordered.
            float bw = bt.Uniform;

            // BackgroundGradient is painted first (when present), so a solid Background can layer on
            // top as a vignette / tint.
            if (style.BackgroundGradient is { } grad)
            {
                float gx = hasBorder ? bw : 0;
                float gy = hasBorder ? bw : 0;
                var gRadius = hasBorder ? style.Radius.Inner(bw) : style.Radius;
                ctx.FillRoundedRectGradient(gx, gy, w - 2 * gx, h - 2 * gy, gRadius, grad);
            }

            if (hasBorder && style.Background.HasValue)
            {
                if (hasRadius && style.Background.Value.A == 255)
                {
                    // Bordered + OPAQUE background: CSS border-box via two concentric fills — the whole
                    // rounded rect in the border colour, then the inner rounded rect (inset by bw, radius
                    // shrunk by bw) in the background. This keeps a uniform-width border with correctly
                    // rounded INNER corners at ANY thickness. A centred stroke would leave a wedge-shaped
                    // gap at each inner corner of a thick rounded border (the stroke's inner edge sits at
                    // radius - bw/2 but the fill is at radius - bw).
                    ctx.FillRoundedRect(0, 0, w, h, style.Radius, style.BorderColor!.Value);
                    ctx.FillRoundedRect(bw, bw, w - 2 * bw, h - 2 * bw, style.Radius.Inner(bw), style.Background.Value);
                }
                else if (hasRadius)
                {
                    // Translucent/gradient background: keep the inner fill + centred stroke so the backdrop
                    // shows through the interior (the two-fill outer paint would occlude it).
                    ctx.FillRoundedRect(bw, bw, w - 2 * bw, h - 2 * bw, style.Radius.Inner(bw), style.Background.Value);
                    ctx.DrawRoundedRect(0, 0, w, h, style.Radius, style.BorderColor!.Value, bw);
                }
                else
                {
                    ctx.FillRectangle(bw, bw, w - 2 * bw, h - 2 * bw, style.Background.Value);
                    ctx.DrawRectangle(0, 0, w, h, style.BorderColor!.Value, bw);
                }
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
        }
        else
        {
            // Per-edge border: differing edge widths. Rounded corners with mismatched edge widths are
            // an ill-defined mitre problem, so per-edge borders render with SQUARE corners (Radius is
            // honoured only for uniform borders). Fill the padding-box, then paint each edge as a
            // rectangle — overlapping corners share the single BorderColor, so the overlap is invisible.
            if (style.BackgroundGradient is { } grad)
                ctx.FillRoundedRectGradient(bt.Left, bt.Top, w - bt.Horizontal, h - bt.Vertical, CornerRadius.Zero, grad);
            if (style.Background.HasValue)
                ctx.FillRectangle(bt.Left, bt.Top, w - bt.Horizontal, h - bt.Vertical, style.Background.Value);

            var bc = style.BorderColor!.Value;
            if (bt.Top > 0)
                ctx.FillRectangle(0, 0, w, bt.Top, bc);
            if (bt.Bottom > 0)
                ctx.FillRectangle(0, h - bt.Bottom, w, bt.Bottom, bc);
            if (bt.Left > 0)
                ctx.FillRectangle(0, 0, bt.Left, h, bc);
            if (bt.Right > 0)
                ctx.FillRectangle(w - bt.Right, 0, bt.Right, h, bc);
        }

        // The field indicator sits inside the existing bottom border. Never change
        // text metrics, inset children or introduce a per-field layer on focus.
        if (style.FieldEdge != FieldEdge.None && hasBorder && bt.IsUniform && h >= 2)
        {
            float left = style.Radius.BottomLeft;
            float width = w - left - style.Radius.BottomRight;
            if (width > 0)
            {
                var tokens = ThemeManager.Current;
                float height = style.FieldEdge == FieldEdge.Rest ? 1 : 2;
                var color = style.FieldEdge switch
                {
                    FieldEdge.Focus => tokens.BorderFocus,
                    FieldEdge.Error => tokens.Destructive.Base,
                    _ => tokens.ForegroundMuted,
                };
                ctx.FillRectangle(left, h - height, width, height, color);
            }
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
            // Inset to the padding-box using the effective per-edge thickness (`bt` from the
            // background+border block above); the uniform case reduces to the former 2*bw inset.
            float ix = bt.Left,
                iy = bt.Top,
                iw = w - bt.Horizontal,
                ih = h - bt.Vertical;
            bool insetClipped = false;
            if (iw > 0 && ih > 0)
            {
                var insetRadius = style.EffectiveRadius;
                if (insetRadius.HasRounding)
                {
                    ctx.SetClipRoundedRect(ix, iy, iw, ih, insetRadius.Inner(bt.Uniform));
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

    /// <summary>
    /// Draw the focus indicator (no layout impact). The single focus painter for the whole framework: both
    /// the central render pass and HWND-hosted controls (e.g. TextBox) call this, so it always tracks the
    /// control's painted border. A PER-EDGE border has no single ring — the indicator mirrors its per-edge
    /// geometry exactly (only edges that carry a border are focused, each at its own thickness), so the
    /// focused border respects <see cref="BoxStyle.BorderThickness"/> (a bottom-only border focuses only the
    /// bottom edge). A UNIFORM (or absent) border paints up to two strokes: an optional flush ring at
    /// <see cref="FocusRing.InnerColor"/>/<see cref="FocusRing.InnerWidth"/> (the §6 two-part treatment's
    /// 1px <c>BorderFocus</c> outline), then the halo — radius from <see cref="BoxStyle.EffectiveRadius"/>,
    /// width from <see cref="BoxStyle.EffectiveFocusRingWidth"/> (grows to the border, never collapses
    /// below the designed width).
    /// </summary>
    internal static void PaintFocusRing(IDrawingContext ctx, float w, float h, BoxStyle style)
    {
        if (style.FocusRing is not { } ring)
            return;

        // Per-edge border: focus only the bordered edges, each at its own thickness, overlaying the painted
        // border edge in the ring colour (so on focus that edge reads as the focus colour). InnerColor (the
        // §6 two-part treatment's opaque BorderFocus ring) takes priority over the translucent halo colour
        // here — a 25%-alpha edge would barely read as focused. The ring offset is a uniform-ring concept
        // (rounded expansion); per-edge edges are square, so the strokes sit flush.
        var bt = style.PaintedBorderThickness;
        if (bt.HasBorder && !bt.IsUniform)
        {
            var edgeColor = ring.InnerColor ?? ring.Color;
            if (bt.Top > 0)
                ctx.FillRectangle(0, 0, w, bt.Top, edgeColor);
            if (bt.Bottom > 0)
                ctx.FillRectangle(0, h - bt.Bottom, w, bt.Bottom, edgeColor);
            if (bt.Left > 0)
                ctx.FillRectangle(0, 0, bt.Left, h, edgeColor);
            if (bt.Right > 0)
                ctx.FillRectangle(w - bt.Right, 0, bt.Right, h, edgeColor);
            return;
        }

        var inset = ring.Inset;
        PaintFocusRingAt(
            ctx,
            inset,
            inset,
            w - inset * 2,
            h - inset * 2,
            style.EffectiveRadius,
            ring,
            style.EffectiveFocusRingWidth
        );
    }

    /// <summary>
    /// The uniform two-part §6 treatment around an arbitrary rounded rect in the caller's local
    /// space. The style-driven pass above delegates here for whole-control rings; controls whose
    /// spec rings a SUB-element (ToggleSwitch's track pill, Slider's thumb circle) call it directly
    /// from their paint pass with that element's rect — same recipe, one painter.
    /// </summary>
    internal static void PaintFocusRingAt(
        IDrawingContext ctx,
        float x,
        float y,
        float w,
        float h,
        CornerRadius radius,
        FocusRing ring,
        float haloWidth
    )
    {
        // Two-part treatment (design-system.md §6): a flush ring at the element bounds, painted before
        // the halo below. Single-stroke recipes (Input, per-field error) leave InnerColor null and paint
        // only the halo, exactly as before this struct grew a second color/width pair.
        if (ring.InnerColor is { } innerColor)
        {
            if (!radius.HasRounding)
                ctx.DrawRectangle(x, y, w, h, innerColor, ring.InnerWidth);
            else
                ctx.DrawRoundedRect(x, y, w, h, radius, innerColor, ring.InnerWidth);
        }

        float rx = x - ring.Offset;
        float ry = y - ring.Offset;
        float rw = w + ring.Offset * 2;
        float rh = h + ring.Offset * 2;

        if (!radius.HasRounding)
        {
            ctx.DrawRectangle(rx, ry, rw, rh, ring.Color, haloWidth);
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

        ctx.DrawRoundedRect(rx, ry, rw, rh, ringRadius, ring.Color, haloWidth);
    }

    /// <summary>Compute CSS content-box: bounds inside border and padding.</summary>
    private static Rectangle ComputeContentArea(BoxStyle style, Padding padding, int w, int h)
    {
        // Ceil instead of truncate so fractional border widths (e.g. 1.5f) never leave a sub-pixel gap
        // where content can paint over the border stroke. Inset per-edge from the effective (possibly
        // non-uniform) thickness; the uniform case reduces to the former 2*BorderWidth inset.
        var bt = style.EffectiveBorderThickness;
        int l = (int)MathF.Ceiling(bt.Left),
            t = (int)MathF.Ceiling(bt.Top),
            r = (int)MathF.Ceiling(bt.Right),
            b = (int)MathF.Ceiling(bt.Bottom);
        return new Rectangle(l + padding.Left, t + padding.Top, w - l - r - padding.Horizontal, h - t - b - padding.Vertical);
    }
}
