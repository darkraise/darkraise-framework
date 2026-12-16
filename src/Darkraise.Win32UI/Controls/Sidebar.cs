namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Controls.Scrolling;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Vertical navigation rail anchored to the left of a window — mirrors the
/// web template's <c>&lt;SidebarLayout&gt;</c>. Hosts an optional
/// <see cref="Header"/> slot, an arbitrary number of
/// <see cref="SidebarSection"/>s in a scrollable middle region, an optional
/// <see cref="Footer"/> slot, and a built-in collapse-toggle button that
/// flips between <see cref="ExpandedWidth"/> (default 256) and
/// <see cref="CollapsedWidth"/> (default 62). In collapsed mode every
/// section label and item label is hidden, so the rail shows icons only.
/// </summary>
public class Sidebar : Panel, IFrameTickable
{
    [ThemeExempt(
        "hand-tuned rail rhythm; diverges from navigation.md's SpacingLg-per-section model — "
            + "reconciliation owned by the 8.7 docs pass"
    )]
    private static readonly Padding SectionsHostPadding = new(0, 2, 0, 6);

    [ThemeExempt(
        "hand-tuned rail rhythm; diverges from navigation.md's SpacingLg-per-section model — "
            + "reconciliation owned by the 8.7 docs pass"
    )]
    private const int InterSectionGap = 2;

    private readonly Panel _topStrip;
    private readonly DockLayout _stripDock;
    private readonly StackLayout _stripCenterLayout;
    private readonly Panel _headerSlot;
    private readonly SidebarCollapseButton _collapseToggle;
    private readonly ScrollViewer _scroll;
    private readonly Panel _sectionsHost;
    private readonly Panel _footerHost;
    private readonly StackLayout _footerLayout;
    private bool _isCollapsed;
    private int _expandedWidth = 256;

    // The icon-static invariant: (CollapsedWidth − ScrollbarPainter.StripWidth) / 2
    // must equal the expanded icon column centre of 24 (section inset 4 + item
    // padding 12 + half the 16px icon) — so icons stay perfectly static while the
    // rail width animates. 62 satisfies it with the 14px permanently reserved lane.
    private int _collapsedWidth = 62;
    private bool _showCollapseToggle = true;
    private bool _reserveScrollbarLane = true;
    private bool _showHeaderWhenCollapsed;
    private bool _showEdgeDivider = true;
    private bool _showFooterDivider = true;
    private int _headerStripHeight = 48;
    private Padding _headerPadding; // seeded from Tokens in the ctor: Tokens is an instance member

    // ── Collapse/expand width transition ──
    private float _animProgress = 1f; // 1 = settled at the target width
    private int _animFromWidth;
    private int _animToWidth;
    private bool _animRegistered;

    /// <summary>Animation branch without a live FrameScheduler; tests drive OnFrameTick manually.</summary>
    internal bool ForceAnimateForTests;

    public Sidebar()
    {
        // Render the sidebar with the dedicated surface token so light/dark
        // and accent-color choices all flow through naturally.
        Surface = SurfaceLevel.Sidebar;
        ShowBorder = false;
        Padding = Padding.Zero;

        // Dock structure: top strip pinned top (always present when the
        // collapse toggle is visible), footer pinned bottom, scroll fills
        // the middle so a long nav list scrolls without pushing the footer
        // off-screen.
        var dock = new DockLayout();
        Layout = dock;

        _headerSlot = new Panel
        {
            Padding = Padding.Zero,
            Surface = SurfaceLevel.None,
            Visible = false, // shown once a Header control is supplied
        };
        _collapseToggle = new SidebarCollapseButton();
        _collapseToggle.Click += ToggleCollapsed;

        _headerPadding = new Padding(Tokens.SpacingSm);
        _topStrip = new Panel { Surface = SurfaceLevel.None };
        ApplyStripMetrics();
        _stripDock = new DockLayout();
        _stripDock.SetDockPosition(_collapseToggle, DockPosition.Right);
        _stripDock.SetDockPosition(_headerSlot, DockPosition.Fill);
        // Center, not Stretch, for the collapsed strip: the toggle is the only
        // visible child and must center in the narrow rail like the collapsed
        // section items below it.
        _stripCenterLayout = new StackLayout(Orientation.Vertical) { Align = StackAlign.Center };
        _topStrip.Layout = _stripDock;
        _topStrip.Add(_collapseToggle);
        _topStrip.Add(_headerSlot);

        // The lane is reserved permanently so the icon column never shifts when
        // the nav list starts to overflow, and the hover track panel never
        // covers items.
        _scroll = new ScrollViewer { AlwaysReserveScrollbarSpace = true };
        _sectionsHost = new Panel
        {
            Padding = SectionsHostPadding,
            Surface = SurfaceLevel.None,
            Layout = new StackLayout(Orientation.Vertical, InterSectionGap),
        };
        _scroll.Add(_sectionsHost);

        // Stretch expanded so a footer control fills the rail like the default
        // auto-fill did; flipped to Center while collapsed so a square footer
        // SidebarItem centers in the rail like the section items above it.
        _footerLayout = new StackLayout(Orientation.Vertical);
        _footerHost = new Panel
        {
            // Match SidebarSection's horizontal inset (4) so a footer SidebarItem's icon lines up
            // with the section items above it — both collapsed (icon-only) and expanded. The right
            // side adds the scrollbar lane so the footer centers within the same lane-reduced
            // width as the scroll viewport above it.
            Padding = new Padding(
                Tokens.SpacingXs,
                Tokens.SpacingSm,
                Tokens.SpacingXs + ScrollbarPainter.StripWidth,
                Tokens.SpacingSm
            ),
            Surface = SurfaceLevel.None,
            Visible = false,
            Layout = _footerLayout,
        };

        dock.SetDockPosition(_topStrip, DockPosition.Top);
        dock.SetDockPosition(_footerHost, DockPosition.Bottom);
        dock.SetDockPosition(_scroll, DockPosition.Fill);

        Add(_topStrip);
        Add(_footerHost);
        Add(_scroll);

        Width = _expandedWidth;
    }

    /// <summary>
    /// Optional control rendered in the top strip — typically a
    /// <c>BrandLogo</c> or app name. Sits to the left of the built-in
    /// collapse-toggle button.
    /// </summary>
    public Control? Header
    {
        get => _headerSlot.Children.Count > 0 ? _headerSlot.Children[0] : null;
        set
        {
            while (_headerSlot.Children.Count > 0)
                _headerSlot.Remove(_headerSlot.Children[0]);
            if (value is not null)
                _headerSlot.Add(value);
            UpdateHeaderVisibility();
            UpdateTopStripVisibility();
        }
    }

    /// <summary>
    /// Optional control rendered at the bottom — typically a user avatar /
    /// settings button or a theme switcher.
    /// </summary>
    public Control? Footer
    {
        get => _footerHost.Children.Count > 0 ? _footerHost.Children[0] : null;
        set
        {
            while (_footerHost.Children.Count > 0)
                _footerHost.Remove(_footerHost.Children[0]);
            if (value is not null)
                _footerHost.Add(value);
            // A footer SidebarItem should hide/show its label with the rail, like section items.
            if (value is SidebarItem footerItem)
                footerItem.IsCollapsed = _isCollapsed;
            UpdateFooterAlignment();
            _footerHost.Visible = value is not null;
            PerformLayout();
        }
    }

    /// <summary>
    /// Whether the rail permanently reserves a <see cref="ScrollbarPainter.StripWidth"/> lane down its
    /// right edge. True (the default) keeps the icon column from shifting when a long nav list starts
    /// to overflow, at the cost of an off-centre look: the lane is dead space no item may use, so a
    /// collapsed icon square sits nearer the left edge than the right.
    /// <para>False centres every strip, item and footer in the rail's full width. Only for a rail whose
    /// contents cannot overflow — a fixed handful of items — since a scrollbar appearing there would
    /// then shift the icons it covers.</para>
    /// </summary>
    public bool ReserveScrollbarLane
    {
        get => _reserveScrollbarLane;
        set
        {
            if (_reserveScrollbarLane == value)
                return;
            _reserveScrollbarLane = value;
            int lane = value ? ScrollbarPainter.StripWidth : 0;
            _scroll.AlwaysReserveScrollbarSpace = value;
            ApplyStripMetrics();
            _footerHost.Padding = _footerHost.Padding with { Right = Tokens.SpacingXs + lane };
            PerformLayout();
        }
    }

    /// <summary>
    /// Height of the top strip that carries the <see cref="Header"/> and the collapse toggle, in
    /// pixels. Default 48 — enough for the toggle button and a line of brand text. Raise it for a rail
    /// whose header is an image that should be given real room.
    /// </summary>
    public int HeaderStripHeight
    {
        get => _headerStripHeight;
        set
        {
            if (_headerStripHeight == value)
                return;
            _headerStripHeight = value;
            ApplyStripMetrics();
            PerformLayout();
        }
    }

    /// <summary>
    /// Inset around the top strip's content. Default <see cref="ThemeTokens.SpacingSm"/> on every side;
    /// the reserved scrollbar lane is added to the right of it, never folded into it, so
    /// <see cref="ReserveScrollbarLane"/> stays independent of what is authored here.
    /// <para>Shrink it to give a header image more of the rail's width — the gap it leaves to the rail's
    /// edges is exactly this padding.</para>
    /// </summary>
    public Padding HeaderPadding
    {
        get => _headerPadding;
        set
        {
            if (_headerPadding == value)
                return;
            _headerPadding = value;
            ApplyStripMetrics();
            PerformLayout();
        }
    }

    /// <summary>
    /// Whether the hairline down the rail's right edge is painted (the web layout's <c>border-r</c>).
    /// True (the default) is for a rail flush against the content it sits beside, where the two surfaces
    /// can be near-identical and need separating.
    /// <para>False is for a rail that is already separated some other way — an inset island with its own
    /// rounded corners, where the hairline would run straight past those corners and read as a seam the
    /// shape does not have.</para>
    /// </summary>
    public bool ShowEdgeDivider
    {
        get => _showEdgeDivider;
        set
        {
            if (_showEdgeDivider == value)
                return;
            _showEdgeDivider = value;
            Invalidate();
        }
    }

    /// <summary>
    /// Whether the hairline above the <see cref="Footer"/> slot is painted. True (the default) fences
    /// the footer off as its own region, which a rail of text rows needs.
    /// <para>False is for a rail whose footer already reads as separate — an icon rail with real space
    /// under the last item, where the line only adds a seam across an otherwise open column.</para>
    /// </summary>
    public bool ShowFooterDivider
    {
        get => _showFooterDivider;
        set
        {
            if (_showFooterDivider == value)
                return;
            _showFooterDivider = value;
            Invalidate();
        }
    }

    /// <summary>
    /// Whether the <see cref="Header"/> slot stays on screen while the rail is collapsed. False (the
    /// default) hides it, because a header is usually a wordmark that cannot survive the narrow rail.
    /// True is for a header that is already icon-shaped and meant to be seen in both modes.
    /// </summary>
    public bool ShowHeaderWhenCollapsed
    {
        get => _showHeaderWhenCollapsed;
        set
        {
            if (_showHeaderWhenCollapsed == value)
                return;
            _showHeaderWhenCollapsed = value;
            UpdateHeaderVisibility();
            UpdateTopStripVisibility();
            PerformLayout();
        }
    }

    /// <summary>
    /// Show or hide the built-in collapse-toggle button. When false, the
    /// caller is responsible for flipping <see cref="IsCollapsed"/> from
    /// elsewhere (a top-bar button, a keyboard shortcut, etc.). Default true.
    /// </summary>
    public bool ShowCollapseToggle
    {
        get => _showCollapseToggle;
        set
        {
            if (_showCollapseToggle == value)
                return;
            _showCollapseToggle = value;
            _collapseToggle.Visible = value;
            UpdateTopStripVisibility();
        }
    }

    /// <summary>Width of the sidebar in expanded mode. Default 256 px.</summary>
    public int ExpandedWidth
    {
        get => _expandedWidth;
        set
        {
            _expandedWidth = value;
            if (!_isCollapsed)
                Width = value;
        }
    }

    /// <summary>Width of the sidebar in collapsed mode. Default 62 px — half of the
    /// width left of the reserved scrollbar lane ((62 − 14) / 2 = 24) matches the
    /// expanded icon column centre so icons stay static during the collapse/expand
    /// transition.</summary>
    public int CollapsedWidth
    {
        get => _collapsedWidth;
        set
        {
            _collapsedWidth = value;
            if (_isCollapsed)
                Width = value;
        }
    }

    private float? _transitionDurationMsOverride;

    /// <summary>
    /// Collapse/expand width animation duration. Defaults live to the §7 expressive tempo
    /// (<see cref="ThemeTokens.MotionExpressiveMs"/>, 240ms) until a consumer sets it explicitly,
    /// which then wins. Zero snaps instantly.
    /// </summary>
    public TimeSpan TransitionDuration
    {
        get => TimeSpan.FromMilliseconds(_transitionDurationMsOverride ?? ThemeTokens.MotionExpressiveMs);
        set => _transitionDurationMsOverride = (float)value.TotalMilliseconds;
    }

    /// <summary>
    /// Collapsed mode hides every label, narrows the rail to
    /// <see cref="CollapsedWidth"/>, propagates the collapse flag into each
    /// section so item labels disappear in sync, and flips the built-in
    /// toggle button's icon between left and right double-chevrons.
    /// </summary>
    public bool IsCollapsed
    {
        get => _isCollapsed;
        set
        {
            if (_isCollapsed == value)
                return;
            _isCollapsed = value;

            // Toggle glyph flips to point the way the click would expand.
            _collapseToggle.IconKind = value ? IconKind.ChevronsRight : IconKind.ChevronsLeft;

            if (value)
            {
                // Items stay full rows whose labels fade out while the right
                // edge slides toward the static icon column; the square swap
                // happens at completion, where the geometry coincides. Only the
                // header hides up front — the toggle rides the moving edge.
                UpdateHeaderVisibility();
            }
            else
            {
                // Rows return immediately (labels transparent, fading in) so
                // the right edge slides away from the static icons; the strip
                // dock puts the toggle back on that moving edge.
                _topStrip.Layout = _stripDock;
                ApplyExpandedContent();
            }

            int target = value ? _collapsedWidth : _expandedWidth;
            if (CanAnimateWidth && Width != target && TransitionDuration > TimeSpan.Zero)
            {
                // Mid-flight reversals resume the fade from its current value;
                // fresh transitions seed fully-visible (collapse) / transparent (expand).
                _fadeFrom = _animRegistered ? _labelFade : (value ? 1f : 0f);
                SetLabelFade(_fadeFrom);
                _animFromWidth = Width;
                _animToWidth = target;
                _animProgress = 0f;
                StartAnim();
                Invalidate();
                return; // per-frame ticks relayout from here until settled
            }

            // Cancel any armed animation: reversing before the first tick (or a
            // zero-duration toggle) would otherwise leave a stale tween running
            // toward the OLD target after this snap.
            _animProgress = 1f;
            StopAnim();
            SetAuthoredWidth(target);
            OnTransitionCompleted();
        }
    }

    private bool CanAnimateWidth => ForceAnimateForTests || OwnerWindow?.FrameScheduler is not null;

    private void ApplyCollapsedContent()
    {
        // Hide the user's header content when collapsed so only the toggle
        // remains visible in the narrow rail, unless the caller opted it in.
        UpdateHeaderVisibility();
        foreach (var child in _sectionsHost.Children)
            if (child is SidebarSection s)
                s.IsCollapsed = true;
        // Keep a footer item (e.g. a Settings button) in sync so its label hides too.
        if (_footerHost.Children.Count > 0 && _footerHost.Children[0] is SidebarItem footerItem)
            footerItem.IsCollapsed = true;
        UpdateFooterAlignment();
    }

    private void ApplyExpandedContent()
    {
        foreach (var child in _sectionsHost.Children)
            if (child is SidebarSection s)
                s.IsCollapsed = false;
        if (_footerHost.Children.Count > 0 && _footerHost.Children[0] is SidebarItem footerItem)
            footerItem.IsCollapsed = false;
        UpdateFooterAlignment();
    }

    private float _labelFade = 1f;
    private float _fadeFrom = 1f;

    private void SetLabelFade(float opacity)
    {
        _labelFade = opacity;
        foreach (var child in _sectionsHost.Children)
            if (child is SidebarSection s)
                s.SetLabelFade(opacity);
        if (_footerHost.Children.Count > 0 && _footerHost.Children[0] is SidebarItem footerItem)
            footerItem.SetLabelFade(opacity);
    }

    private void OnTransitionCompleted()
    {
        if (_isCollapsed)
        {
            ApplyCollapsedContent();
            // At the default collapsed width the centered strip coincides with
            // the right-docked one, so the toggle settles without a jump.
            _topStrip.Layout = _stripCenterLayout;
        }
        else
        {
            UpdateHeaderVisibility();
        }
        // Settle the fade at the resting opacity: collapsed = text hidden (the title still holds its
        // space), expanded = fully in. Item labels are structurally hidden when collapsed, so a 0 here
        // is harmless for them.
        SetLabelFade(_isCollapsed ? 0f : 1f);
        RelayoutRail();
    }

    // Setting Width via the property only invalidates the render host — the
    // parent layout doesn't re-measure unless we ask it to. Walk up to the
    // nearest ContainerControl and re-arrange so the content area tracks the
    // rail's footprint (every animation frame, and once on snap).
    private void RelayoutRail()
    {
        if (Parent is ContainerControl parent)
            parent.PerformLayout();
        PerformLayout();
        OwnerWindow?.InvalidateVisual();
    }

    void IFrameTickable.OnFrameTick(float deltaMs)
    {
        if (_animProgress >= 1f)
        {
            StopAnim();
            return;
        }
        float duration = MotionSettings.Clamp((float)TransitionDuration.TotalMilliseconds);
        _animProgress = duration <= 0 ? 1f : System.Math.Min(1f, _animProgress + deltaMs / duration);
        float eased = OverlayMotion.EaseOut(_animProgress);
        SetAuthoredWidth(_animFromWidth + (int)System.MathF.Round((_animToWidth - _animFromWidth) * eased));

        if (_animProgress >= 1f)
        {
            SetAuthoredWidth(_animToWidth);
            StopAnim();
            OnTransitionCompleted();
            return;
        }
        float fadeTarget = _isCollapsed ? 0f : 1f;
        SetLabelFade(_fadeFrom + (fadeTarget - _fadeFrom) * eased);
        RelayoutRail();
    }

    private void StartAnim()
    {
        if (_animRegistered)
            return;
        OwnerWindow?.FrameScheduler?.RegisterContinuous(this);
        _animRegistered = true;
    }

    private void StopAnim()
    {
        if (!_animRegistered)
            return;
        OwnerWindow?.FrameScheduler?.UnregisterContinuous(this);
        _animRegistered = false;
    }

    protected override void OnDisposing()
    {
        StopAnim();
        base.OnDisposing();
    }

    protected internal override void OnPaintForeground(IDrawingContext ctx, Rectangle contentArea)
    {
        base.OnPaintForeground(ctx, contentArea);
        // Right-edge divider (web SidebarLayout border-r) — the rail surface can
        // sit close to the content background, so the hairline keeps the two
        // regions separable in every theme. The -0.5 centers the 1px stroke on
        // the last pixel column instead of antialiasing across two.
        if (_showEdgeDivider)
            ctx.DrawLine(Width - 0.5f, 0, Width - 0.5f, Height, Tokens.Border, 1f);

        // Divider above the footer slot so it reads as its own region (the
        // header needs none — the scroll area's top edge separates it already).
        if (_showFooterDivider && _footerHost.Visible)
        {
            float y = _footerHost.Y - 0.5f;
            ctx.DrawLine(0, y, Width, y, Tokens.Border, 1f);
        }
    }

    /// <summary>Flip the collapsed state — wired to the built-in toggle button's click.</summary>
    public void ToggleCollapsed() => IsCollapsed = !_isCollapsed;

    /// <summary>Append a <see cref="SidebarSection"/> to the body.</summary>
    public SidebarSection AddSection(SidebarSection section)
    {
        section.IsCollapsed = _isCollapsed;
        _sectionsHost.Add(section);
        return section;
    }

    /// <summary>Convenience: build and append a section in one call.</summary>
    public SidebarSection AddSection(string? label = null) => AddSection(new SidebarSection(label));

    /// <summary>
    /// Enumerate every <see cref="SidebarItem"/> in the order the user
    /// would see it. Useful for callers that wire click handlers post-hoc
    /// or want to drive the active-item state externally.
    /// </summary>
    public System.Collections.Generic.IEnumerable<SidebarItem> AllItems
    {
        get
        {
            foreach (var child in _sectionsHost.Children)
                if (child is SidebarSection section)
                    foreach (var item in section.Items)
                        yield return item;
        }
    }

    internal StackAlign FooterAlignment => _footerLayout.Align;

    private void UpdateFooterAlignment()
    {
        // Center only a collapsed SidebarItem footer — it measures as a small
        // square that must center in the rail. Any other footer keeps Stretch:
        // StackLayout clamps a stretched child to the rail width, whereas Center
        // would arrange a wider-than-rail control (e.g. a text Button) at a
        // negative offset and let it bleed past the unclipped rail edges.
        // Keyed off the ITEM's flag, not _isCollapsed: items keep their row form
        // while the collapse tween runs and only become squares at completion,
        // so the footer must stay stretched until the swap actually happens.
        bool squareFooter = _footerHost.Children.Count > 0 && _footerHost.Children[0] is SidebarItem { IsCollapsed: true };
        _footerLayout.Align = squareFooter ? StackAlign.Center : StackAlign.Stretch;
    }

    // The scrollbar lane is added to the authored right inset, never folded into it, so turning the
    // lane off restores exactly the padding the caller asked for.
    private void ApplyStripMetrics()
    {
        int lane = _reserveScrollbarLane ? ScrollbarPainter.StripWidth : 0;
        _topStrip.Padding = _headerPadding with { Right = _headerPadding.Right + lane };
        _topStrip.Height = _headerStripHeight;
    }

    private void UpdateHeaderVisibility() =>
        _headerSlot.Visible = _headerSlot.Children.Count > 0 && (_showHeaderWhenCollapsed || !_isCollapsed);

    private void UpdateTopStripVisibility()
    {
        // The top strip stays visible whenever either the toggle button or
        // user-supplied header content has something to show.
        _topStrip.Visible = _showCollapseToggle || _headerSlot.Children.Count > 0;
        PerformLayout();
    }
}
