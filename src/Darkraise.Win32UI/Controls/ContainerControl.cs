namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Diagnostics;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

public partial class ContainerControl : Control
{
    private readonly List<Control> _children = [];
    public IReadOnlyList<Control> Children => _children;

    // The public IReadOnlyList enumerator boxes once per container per pass. Keep List's
    // mutation checks in the renderer without exposing the mutable list.
    internal readonly struct PaintChildren(List<Control> children)
    {
        public List<Control>.Enumerator GetEnumerator() => children.GetEnumerator();
    }

    internal PaintChildren ChildrenForPaint => new(_children);

    // Visibility and tree membership change less often than paint. Count descendants once,
    // including zero-size nodes (the diagnostic counts them). An overlay still needs the
    // live size and scope checks before it can prevent hoisting.
    internal readonly record struct VisualChildSummary(int Descendants, bool HasOverlay, bool HasTopChild);

    private VisualChildSummary? _paintSummary;

    internal VisualChildSummary ChildPaintSummary
    {
        get
        {
            if (_paintSummary is { } cached)
                return cached;
            int count = 0;
            bool overlay = false,
                top = false;
            foreach (var child in _children)
            {
                if (!child.IsVisualNode || !child.Visible)
                    continue;
                count++;
                overlay |= child.IsTopmostOverlay;
                top |= child.PaintOnTop;
                if (child is ContainerControl nested)
                {
                    var summary = nested.ChildPaintSummary;
                    count += summary.Descendants;
                    overlay |= summary.HasOverlay;
                }
            }
            var result = new VisualChildSummary(count, overlay, top);
            _paintSummary = result;
            return result;
        }
    }

    internal void InvalidatePaintSummary()
    {
        // A cached parent always populated every visible visual child's summary.
        for (ContainerControl? node = this; node?._paintSummary is not null; node = node.Parent as ContainerControl)
            node._paintSummary = null;
    }

    private Overflow? _overflowOverride;

    /// <summary>
    /// Whether this subtree can host a window-level overlay (dialog, drawer, sheet, or toast).
    /// The renderer consults the flag before walking descendants each frame to preserve overlay
    /// z-order. Specialized high-cardinality containers may opt out when their documented child
    /// model does not permit those overlays.
    /// </summary>
    protected internal virtual bool MayContainTopmostOverlays => true;

    /// <summary>
    /// CSS-style <c>overflow</c> for this container's CHILD controls only (design-system.md §13.2):
    /// <see cref="Overflow.Hidden"/> clips descendants to the border-inset padding box; it never
    /// clips this control's own <see cref="Control.OnPaintContent(IDrawingContext, Layout.Rectangle)"/> drawing — an owner-draw host must clip its own
    /// painting itself. Unset (the default) leaves each class's built-in clipping behaviour exactly as it was
    /// before this property existed, including a subclass's dynamic <c>ComputeBoxStyle</c> override; an
    /// explicit set here always wins over it.
    /// </summary>
    public Overflow Overflow
    {
        get => _overflowOverride ?? (ComputeBoxStyle().ClipChildren ? Overflow.Hidden : Overflow.Visible);
        set
        {
            if (_overflowOverride == value)
                return;
            _overflowOverride = value;
            InvalidateBoxStyle(animate: false);
        }
    }

    protected override BoxStyle ApplyOverflowOverride(BoxStyle s) =>
        _overflowOverride is { } o ? s with { ClipChildren = o == Overflow.Hidden } : s;

    public void Add(Control child) => Insert(_children.Count, child);

    /// <summary>
    /// Inserts a child at a specific position so a bound collection can keep its child order
    /// aligned with the source order.
    /// </summary>
    /// <param name="index">The position to insert at, clamped to the current child count.</param>
    /// <param name="child">The child control to insert.</param>
    public void Insert(int index, Control child)
    {
        index = Math.Clamp(index, 0, _children.Count);
        _children.Insert(index, child);
        InvalidatePaintSummary();
        Attach(child);

        using (FrameTimer.EnterLayout(this))
            PerformLayout();
        PendingHostLayout.Clear(this);
        RequestHostLayoutIfNeeded();
        InvalidateHostWhole();
        Automation.Providers.AutomationEvents.ChildrenChanged(this);
    }

    private void Attach(Control child)
    {
        child.Parent = this; // Parent's setter bumps the host-surface generation

        if (child.IsVisualNode || IsVisualNode || OwnerWindow is not null)
        {
            // Visual-node mode: mark child as visual, propagate OwnerWindow
            child.IsVisualNode = true;
            child.OwnerWindow = this is Window w ? w : OwnerWindow ?? FindOwnerWindow();

            // Recursively set for grandchildren if child is a container
            if (child is ContainerControl cc)
                PropagateVisualMode(cc);
        }
        else if (Handle != IntPtr.Zero)
        {
            // HWND mode: create child HWND
            child.CreateHandle(Handle);

            // Immediately fill the new HWND with the correct background
            // to prevent black flash before first WM_PAINT
            if (child.Handle != IntPtr.Zero)
            {
                var hdc = NativeMethods.GetDC(child.Handle);
                if (hdc != IntPtr.Zero)
                {
                    NativeMethods.GetClientRect(child.Handle, out var childRect);
                    var bg = child.GetInheritedBackground();
                    var brush = NativeMethods.CreateSolidBrush((uint)bg.ToColorRef());
                    NativeMethods.FillRect(hdc, in childRect, brush);
                    NativeMethods.DeleteObject(brush);
                    _ = NativeMethods.ReleaseDC(child.Handle, hdc);
                }
            }
        }
    }

    public void Remove(Control child)
    {
        RemoveAndDispose(child);

        using (FrameTimer.EnterLayout(this))
            PerformLayout();
        PendingHostLayout.Clear(this);
        RequestHostLayoutIfNeeded();
        InvalidateHostWhole();
        Automation.Providers.AutomationEvents.ChildrenChanged(this);
    }

    /// <summary>
    /// Makes the children exactly <paramref name="children"/>, in that order, with one layout however many
    /// change. A child that is not in the sequence is removed and disposed as <see cref="Remove"/> does, one
    /// that is in both stays attached as it is, and a new one is attached as <see cref="Insert"/> does.
    /// </summary>
    /// <param name="children">The new children: no null and no control twice.</param>
    /// <exception cref="ArgumentException">A child is null or named twice; nothing has changed.</exception>
    public void ReplaceChildren(IEnumerable<Control> children)
    {
        ArgumentNullException.ThrowIfNull(children);
        Control[] next = [.. children];
        var wanted = new HashSet<Control>(ReferenceEqualityComparer.Instance);
        foreach (var child in next)
            if (child is null || !wanted.Add(child))
                throw new ArgumentException("The new children must hold no null and no control twice.", nameof(children));

        var held = new HashSet<Control>(_children, ReferenceEqualityComparer.Instance);
        foreach (var child in held)
            if (!wanted.Contains(child))
                RemoveAndDispose(child);

        _children.Clear();
        _children.AddRange(next);
        foreach (var child in next)
            if (!held.Contains(child))
                Attach(child);

        InvalidatePaintSummary();
        using (FrameTimer.EnterLayout(this))
            PerformLayout();
        PendingHostLayout.Clear(this);
        RequestHostLayoutIfNeeded();
        InvalidateHostWhole();
        Automation.Providers.AutomationEvents.ChildrenChanged(this);
    }

    private void RemoveAndDispose(Control child)
    {
        ReleaseFocusWithin(child);
        ReleaseCaptureWithin(child);
        _children.Remove(child);
        InvalidatePaintSummary();

        // Let the layout drop any per-child state (e.g. DockLayout's position map) so it
        // doesn't pin the removed control after disposal.
        Layout?.OnChildRemoved(child);

        // Dispose the child tree — releases cached COM resources (Icon paths, bindings,
        // native child HWNDs), unregisters from FrameScheduler, cleans up event handlers.
        DisposeTree(child);
    }

    /// <summary>
    /// <see cref="PerformLayout"/> arranges children inside bounds this container already has, and
    /// returns without doing anything at all when it has none. A visual node only ever receives
    /// bounds from an ancestor's measure pass, so a child added to a not-yet-measured container is
    /// attached, painted correctly and given zero space for as long as the container lives — nothing
    /// downstream of the arrange re-measures anyone. Walking up restarts the measure that will size
    /// it.
    ///
    /// <para>
    /// An already-measured container needs the exact same walk-up when its content no longer fits the
    /// bounds it was last given — e.g. a taller field swapping into an already-laid-out panel (v0.7b's
    /// Properties-panel finding, deferred to framework level until this task: the panel kept its
    /// placeholder height while real fields grew past it, so a click on the overflow hit-tested into
    /// whichever control happened to sit underneath instead). Re-running <see cref="Control.Measure"/>
    /// locally first — the exact call <see cref="Layout"/>'s own Arrange already makes while sizing
    /// children, so this adds one more like-for-like local Measure for any container whose Layout
    /// arranges by measuring (every <see cref="Layout.ILayoutManager"/> this project ships does) —
    /// tells us whether a walk-up is worth trying: a container pinned by an explicit Width AND Height,
    /// or one whose content still fits what it already has, costs nothing beyond that one probe,
    /// keeping the original one-local-arrange-per-<see cref="Add"/> promise for the common case.
    /// </para>
    ///
    /// <para>
    /// The condition below tests "content does not fit the bounds this container currently has" —
    /// <i>not</i> "content just grew". That state persists for as long as the container remains
    /// under-provisioned, whether or not anything about its content changed since the last check, so
    /// on its own this would walk up on every single Add/Remove of a container an ancestor
    /// permanently under-sizes relative to its content (a content-hugging panel in a fixed-height dock
    /// slot, say) — one whole host relayout per Add that can never change the outcome, since nothing
    /// about that ancestor's own arrangement depends on what this container measures.
    /// <see cref="_futileWalkUpSize"/> remembers the exact size a walk-up already tried and failed to
    /// grow past, so a repeat of that same failure is skipped until this container's OWN size moves
    /// for any reason — at which point trying again might succeed, so it is given a real chance to.
    /// </para>
    ///
    /// <para>
    /// Only growth is checked, not shrinkage. A cross-axis Stretch child — the common case for a
    /// vertical panel's width — always measures at or below the container's current width (Measure
    /// never applies stretch; only Arrange does), so comparing for ANY difference rather than only a
    /// bigger one would walk up on nearly every Add/Remove of a stretch-laid-out container, defeating
    /// the point of probing first. Shrinking back down when content is removed stays exactly as it was
    /// before this task (not attempted): the mis-hit-test this fixes is a container too SMALL for its
    /// content, never one too big.
    /// </para>
    /// </summary>
    private void RequestHostLayoutIfNeeded()
    {
        if (!IsVisualNode)
            return;

        if (Width <= 0 || Height <= 0)
        {
            _futileWalkUpSize = null;
            RequestHostLayout();
            return;
        }

        if (HasExplicitWidth && HasExplicitHeight)
            return;

        var current = new Size(Width, Height);
        var natural = Measure(current);
        if (natural.Width <= current.Width && natural.Height <= current.Height)
        {
            _futileWalkUpSize = null;
            return;
        }

        if (_futileWalkUpSize == current)
            return;

        RequestHostLayout();

        _futileWalkUpSize = Width == current.Width && Height == current.Height ? current : null;
    }

    /// <summary>See the last <c>&lt;para&gt;</c> on <see cref="RequestHostLayoutIfNeeded"/>.</summary>
    private Size? _futileWalkUpSize;

    /// <summary>
    /// Move an existing child to the end of <see cref="Children"/>. Needed because
    /// <c>HitTestEngine</c> picks in plain reverse insertion order and never consults
    /// <see cref="Control.PaintOnTop"/>, so a control that must be picked first has to be
    /// last in the list as well as painted last.
    /// </summary>
    public void BringToFront(Control child)
    {
        ArgumentNullException.ThrowIfNull(child);
        int index = _children.IndexOf(child);
        if (index < 0 || index == _children.Count - 1)
            return;

        _children.RemoveAt(index);
        _children.Add(child);
        Invalidate();
    }

    /// <summary>
    /// Replace the child order wholesale with the same set of children. Paint order and hit-test
    /// order both follow the list, so a caller that keeps a sort key of its own (NodeGraph's z-order)
    /// applies it here rather than through N calls to <see cref="BringToFront"/>. No layout runs —
    /// positions are untouched — and nothing is disposed or re-parented.
    /// </summary>
    internal void ReorderChildren(IReadOnlyList<Control> ordered)
    {
        ArgumentNullException.ThrowIfNull(ordered);
        if (ordered.Count != _children.Count)
            throw new ArgumentException("The new order must contain every child exactly once.", nameof(ordered));

        var seen = new HashSet<Control>(ReferenceEqualityComparer.Instance);
        foreach (var child in ordered)
            if (!seen.Add(child) || !ReferenceEquals(child.Parent, this))
                throw new ArgumentException("The new order must contain every child exactly once.", nameof(ordered));

        _children.Clear();
        _children.AddRange(ordered);
        Invalidate();
    }

    /// <summary>
    /// Removes <paramref name="child"/> from the tree WITHOUT disposing it or its descendants — the
    /// counterpart of <see cref="Remove"/>, which disposes the whole subtree. Use this whenever the
    /// caller keeps the child and intends to <see cref="Add"/> it again (a cached page, a re-parented
    /// popover): removing and re-adding such a child leaves it disposed and silently inert.
    /// </summary>
    public void Detach(Control child)
    {
        ReleaseFocusWithin(child);
        _children.Remove(child);
        InvalidatePaintSummary();
        child.IsVisualNode = false;
        PropagateDetach(child);
        child.Parent = null;
        InvalidateHostWhole();
        Automation.Providers.AutomationEvents.ChildrenChanged(this);
    }

    /// <summary>
    /// A subtree leaving the window must not keep its focus. The router would go on routing keys to a
    /// control nobody can see, and Enter would still click a removed button — the common case being a
    /// panel that rebuilds its buttons from inside one of their own click handlers.
    /// </summary>
    private void ReleaseFocusWithin(Control subtree)
    {
        var router = (this as Window ?? OwnerWindow ?? FindOwnerWindow())?.InputRouter;
        for (var control = router?.FocusedControl; control is not null; control = control.Parent)
        {
            if (ReferenceEquals(control, subtree))
            {
                router!.FocusMayBeLost();
                router.SetFocus(null);
                return;
            }
        }
    }

    // A disposed control must not keep the mouse. One that is only moved does: it may be in the middle of its drag.
    private void ReleaseCaptureWithin(Control subtree)
    {
        var router = (this as Window ?? OwnerWindow ?? FindOwnerWindow())?.InputRouter;
        for (var control = router?.CapturedControl; control is not null; control = control.Parent)
        {
            if (ReferenceEquals(control, subtree))
            {
                router!.ReleaseCapture();
                return;
            }
        }
    }

    /// <summary>
    /// Inverse of <see cref="PropagateVisualMode"/>: clears <see cref="Control.OwnerWindow"/> across a whole
    /// subtree that is leaving the visual tree without being disposed. It must reach descendants, not just
    /// the detached root: <see cref="Graphics.FrameScheduler"/> only drops a continuous control once its
    /// OwnerWindow reads null, so a nested animating control left holding a stale OwnerWindow keeps ticking
    /// — and keeps the whole window repainting — for the rest of the process.
    ///
    /// Descendant <see cref="Control.Parent"/> links stay intact so the subtree can be re-attached whole, and
    /// <see cref="Control.IsVisualNode"/> is left alone here (only the detached root clears it, as before) —
    /// the attach path restores both regardless, and narrowing what detach touches keeps HWND-mode re-adds
    /// behaving exactly as they did.
    /// </summary>
    internal static void PropagateDetach(Control root)
    {
        if (root is ContainerControl cc)
        {
            foreach (var child in cc._children)
                PropagateDetach(child);
        }

        root.OwnerWindow = null;
    }

    /// <summary>
    /// Disposes every child tree and empties the children list. Used by window teardown so a
    /// closed window's content graph releases bindings, COM caches, and static-registry entries.
    /// </summary>
    internal void DisposeChildren()
    {
        var children = _children.ToArray();
        _children.Clear();
        InvalidatePaintSummary();
        foreach (var child in children)
            DisposeTree(child);
    }

    /// <summary>
    /// Dispose a control and everything under it. <see cref="Control.Dispose"/> is flat, so a
    /// caller that owns a composite child and disposes it directly strands every descendant's
    /// native handle and scheduler registration.
    /// </summary>
    internal static void DisposeTree(Control control)
    {
        if (control is ContainerControl cc)
        {
            foreach (var grandchild in cc.Children)
                DisposeTree(grandchild);
        }
        control.IsVisualNode = false;
        control.OwnerWindow = null;
        control.Parent = null;
        control.Dispose();
    }

    internal static void PropagateVisualMode(ContainerControl container)
    {
        foreach (var child in container.Children)
        {
            child.IsVisualNode = true;
            child.OwnerWindow = container.OwnerWindow;

            if (child is ContainerControl cc)
                PropagateVisualMode(cc);
        }
    }

    /// <summary>
    /// Walk <paramref name="root"/> and its descendants, invoking
    /// <see cref="Control.OnThemeChanged"/> on each so cached box styles and
    /// token-derived sizes re-resolve to the active theme. Visual-node controls
    /// don't self-subscribe to <see cref="ThemeManager.TokensChanged"/> (only
    /// HWND-owning controls do, in <c>CreateHandleCore</c>), so a host that
    /// renders a retained subtree — the main <see cref="Window"/> and overlay
    /// windows like <see cref="Popover"/> — must drive this on theme change.
    /// </summary>
    internal static void RefreshThemeTree(Control root)
    {
        root.OnThemeChanged();
        if (root is ContainerControl cc)
        {
            // Snapshot: an OnThemeChanged handler may re-layout and mutate the
            // children list (e.g. Section/Stack rebuild their layout).
            var children = cc._children.ToArray();
            foreach (var child in children)
                RefreshThemeTree(child);
        }
        root.RunTokenBindings();
    }

    /// <summary>
    /// Walk <paramref name="root"/> and its descendants, invoking
    /// <see cref="Control.OnUiScaleChanged"/> on each. The window drives this after adopting a new UI
    /// scale and before re-laying out, so a control sees the new scale while its old layout still
    /// stands — which is what lets one anchor itself across the reflow.
    /// </summary>
    internal static void RefreshScaleTree(Control root)
    {
        root.OnUiScaleChanged();
        if (root is ContainerControl cc)
        {
            // Snapshot: a handler may re-layout and mutate the children list.
            var children = cc._children.ToArray();
            foreach (var child in children)
                RefreshScaleTree(child);
        }
    }

    /// <summary>The scale that turns this HWND's physical client rect into the logical bounds it lays out in.</summary>
    private protected virtual float ClientScale => DpiUtil.ScaleFor(Handle);

    public virtual void PerformLayout()
    {
        using var layoutScope = FrameTimer.EnterLayout(this);
        try
        {
            Rectangle bounds;

            if (IsVisualNode)
            {
                // Visual-node mode: use stored geometry
                if (Width <= 0 || Height <= 0)
                    return;
                bounds = new Rectangle(0, 0, Width, Height);
            }
            else
            {
                if (Handle == IntPtr.Zero)
                    return;
                NativeMethods.GetClientRect(Handle, out var rect);
                // GetClientRect reports physical pixels; the arrange pass below runs in logical units.
                float scale = ClientScale;
                bounds = new Rectangle(0, 0, DpiUtil.ToLogical(rect.Width, scale), DpiUtil.ToLogical(rect.Height, scale));
            }

            ArrangeWithin(bounds);
        }
        finally
        {
            // A pass of a recorded host absorbs its pending request. Clear returns at once for a visual node,
            // which is every nested container of a pass.
            PendingHostLayout.Clear(this);
        }
    }

    /// <summary>The layout pass of <see cref="PerformLayout"/> once its bounds are known, for a host that knows its
    /// client area without asking the HWND.</summary>
    private protected void ArrangeWithin(Rectangle bounds)
    {
        // Only an explicitly opted-in container resolves here. Resolving unconditionally would make
        // EVERY ContainerControl a query subject — including composites like Resizable whose own
        // width is the whole splitter rather than any one panel.
        if (IsExplicitQueryContainer)
            ResolveResponsive(bounds.Width - Padding.Horizontal, widthIsImposed: true);

        if (ArrangesChildrenItself)
            return;

        if (Layout is not null)
        {
            Layout.Arrange(InFlowChildren, bounds, Padding);
            ArrangeOverlays(bounds);
        }
        else
        {
            // A hidden child keeps its last bounds: showing it requests the layout that places it.
            foreach (var child in _children)
            {
                if (child.Visible)
                    ArrangeFill(child, bounds);
            }
        }
    }

    /// <summary>
    /// The children a <see cref="Layout"/> places. A window-level overlay covers its whole host, so a
    /// layout manager must neither give it a slot nor let it take space from its siblings.
    /// </summary>
    private protected IReadOnlyList<Control> InFlowChildren
    {
        get
        {
            List<Control>? inFlow = null;
            for (int i = 0; i < _children.Count; i++)
            {
                if (_children[i].IsTopmostOverlay)
                    inFlow ??= _children.GetRange(0, i);
                else
                    inFlow?.Add(_children[i]);
            }

            return inFlow ?? _children;
        }
    }

    private protected void ArrangeOverlays(Rectangle bounds)
    {
        foreach (var child in _children)
        {
            if (child.IsTopmostOverlay && child.Visible)
                ArrangeFill(child, bounds);
        }
    }

    /// <summary>
    /// True for a container that places its own children after this pass — a splitter, whose panes come
    /// from its own model rather than from a <see cref="Layout"/>. The base pass then resolves geometry
    /// and responsive queries but arranges nothing, so a child is not first stretched to the whole
    /// container and then moved to its real slot: that second arrange recurses the child's entire
    /// subtree, and a child keying a cache off its width rebuilds it once per layout for nothing.
    /// </summary>
    protected virtual bool ArrangesChildrenItself => false;

    /// <summary>
    /// Arrange <paramref name="child"/> to fill <paramref name="slot"/> deflated by the child's
    /// <see cref="Control.Margin"/>, but never stretch an axis the child sized explicitly: a child with an
    /// explicit <see cref="Control.Width"/> or <see cref="Control.Height"/> keeps that size and is pinned to the
    /// deflated slot's top-left. Mirrors CSS — a definite size wins over a stretching parent.
    /// </summary>
    private protected static void ArrangeFill(Control child, Rectangle slot)
    {
        var box = MarginMath.Deflate(slot, child.Margin);
        int w = child.HasExplicitWidth ? child.Width : box.Width;
        int h = child.HasExplicitHeight ? child.Height : box.Height;
        child.ArrangeOverride(new Rectangle(box.X, box.Y, w, h));
    }

    protected internal override void OnResize()
    {
        base.OnResize();
        PerformLayout();
    }

    protected override void OnHandleCreated()
    {
        base.OnHandleCreated();

        foreach (var child in _children)
        {
            // Skip visual-node children — they don't get HWNDs
            if (child.IsVisualNode)
                continue;

            if (!child.Handle.Equals(IntPtr.Zero))
                continue;

            child.CreateHandle(Handle);
        }
    }

    /// <summary>
    /// Measures a wrapper that hugs one child: the child is offered the space inside this control's border and
    /// padding, less its own margin, and this control reports that box around it (or its authored size).
    /// </summary>
    private protected Size MeasureHuggedChild(Control child, Size available)
    {
        var size = InflateByBoxInsets(MarginMath.Grow(child.Measure(HuggedChildOffer(child, available)), child.Margin));
        return new Size(HasExplicitWidth ? AuthoredWidth : size.Width, HasExplicitHeight ? AuthoredHeight : size.Height);
    }

    /// <summary>
    /// Arranges the hugged child at its measured size at the top-left of the content box, after its margin,
    /// rather than stretching it to fill.
    /// </summary>
    private protected void ArrangeHuggedChild(Control child)
    {
        var (left, top, _, _) = RestingBorderInsets();
        var desired = child.Measure(HuggedChildOffer(child, new Size(Width, Height)));
        var margin = child.Margin;
        child.ArrangeOverride(
            new Rectangle(left + Padding.Left + margin.Left, top + Padding.Top + margin.Top, desired.Width, desired.Height)
        );
    }

    private Size HuggedChildOffer(Control child, Size available)
    {
        var insets = InflateByBoxInsets(Size.Empty);
        var inner = new Size(Math.Max(available.Width - insets.Width, 0), Math.Max(available.Height - insets.Height, 0));
        return MarginMath.Shrink(inner, child.Margin);
    }

    public override Size MeasureOverride(Size available)
    {
        // If explicit size is set, use it
        if (HasExplicitWidth && HasExplicitHeight)
            return new Size(AuthoredWidth, AuthoredHeight);

        // Delegate to layout manager if available
        if (Layout is not null)
            return Layout.Measure(InFlowChildren, available, Padding);

        // No layout — measure as the union of all children
        int maxW = 0,
            maxH = 0;
        foreach (var child in _children)
        {
            if (!child.Visible)
                continue;
            var childSize = child.Measure(available);
            var m = child.Margin;
            maxW = Math.Max(maxW, childSize.Width + m.Horizontal);
            maxH = Math.Max(maxH, childSize.Height + m.Vertical);
        }

        return new Size(
            HasExplicitWidth ? AuthoredWidth : maxW + Padding.Horizontal,
            HasExplicitHeight ? AuthoredHeight : maxH + Padding.Vertical
        );
    }

    public override Color GetPaintedBackground() => Tokens.SurfaceBase;

    protected internal override void OnPaint(PaintEventArgs e)
    {
        e.Context.FillRectangle(0, 0, e.ClipBounds.Width, e.ClipBounds.Height, GetPaintedBackground());
    }

    protected override void OnHandleDestroyed()
    {
        foreach (var child in _children)
        {
            if (!child.IsVisualNode)
                child.DestroyHandle();
        }

        base.OnHandleDestroyed();
    }
}
