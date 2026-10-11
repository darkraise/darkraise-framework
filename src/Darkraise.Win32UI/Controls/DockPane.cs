namespace Darkraise.Win32UI.Controls;

using System;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// An inline edge-docked panel that takes layout space and pushes its siblings (it never overlays,
/// unlike <see cref="Drawer"/>/<see cref="Sheet"/>). Hosts a single <see cref="Content"/> control;
/// the docked extent is content-sized by default or a fixed <see cref="Extent"/>, and animates in/out
/// with <see cref="IsOpen"/>. Placed in a parent <see cref="DockLayout"/> (e.g. the AppShell's) so it
/// persists across page navigation.
/// </summary>
public class DockPane : Panel, IFrameTickable
{
    private readonly DockLayout _dock = new();
    private Control? _userContent;
    private ScrollViewer? _scroll;
    private DockPaneResizeGrip? _grip;
    private DockPaneTrigger? _trigger;

    private bool _isOpen = true;
    private float _openFraction = 1f; // 0 = collapsed, 1 = expanded
    private float _animFrom;
    private float _animTo;
    private float _animElapsed;
    private bool _animRegistered;

    public DockPane()
    {
        Surface = SurfaceLevel.Sidebar;
        ShowBorder = false;
        Padding = Padding.Zero;
        Layout = _dock;
    }

    private DockEdge _edge = DockEdge.Right;

    /// <summary>Edge this pane anchors to. Drives the measured axis and the inner-edge divider/grip side.</summary>
    public DockEdge Edge
    {
        get => _edge;
        set
        {
            if (_edge == value)
                return;
            _edge = value;
            RequestHostLayout();
            Invalidate();
        }
    }

    /// <summary>Hosted content; wrapped in an internal ScrollViewer so it clips/scrolls within the pane
    /// (see <see cref="ContentOverflow"/>). In content-sized mode the inner content drives the extent.</summary>
    public Control? Content
    {
        get => _userContent;
        set
        {
            if (ReferenceEquals(_userContent, value))
                return;
            if (_scroll is null)
            {
                _scroll = new ScrollViewer { Overflow = _contentOverflow };
                Add(_scroll);
            }
            if (_userContent is not null)
                _scroll.Remove(_userContent);
            _userContent = value;
            if (value is not null)
                _scroll.Add(value);
            EnsureChildOrder();
            RequestHostLayout();
            ApplyCollapsedVisibility();
        }
    }

    private bool _showResizeGrip;

    /// <summary>When true AND in fixed-extent mode, shows a drag-to-resize grip on the inner edge.</summary>
    public bool ShowResizeGrip
    {
        get => _showResizeGrip;
        set
        {
            if (_showResizeGrip == value)
                return;
            _showResizeGrip = value;
            UpdateGrip();
        }
    }

    private void UpdateGrip()
    {
        bool want = _showResizeGrip && _extent > 0;
        if (want == (_grip is not null))
            return;
        if (want)
        {
            _grip = new DockPaneResizeGrip(this);
            Add(_grip);
        }
        else if (_grip is not null)
        {
            Remove(_grip);
            _grip = null;
        }
        EnsureChildOrder();
        RequestHostLayout();
        ApplyCollapsedVisibility();
    }

    internal int CurrentExtentForGrip => Extent;

    /// <summary>Set a new fixed extent from a drag, clamped to [MinExtent, MaxExtent], and reflow the host.</summary>
    internal void SetExtentFromDrag(int extent)
    {
        int clamped = System.Math.Clamp(extent, MinExtent, ClampMax);
        // A move that resolves to the same extent (sub-pixel jitter, or sitting at a clamp) must do no
        // work — a redundant host relayout each frame stutters the drag.
        if (clamped == Extent)
            return;
        Extent = clamped;
        // WM_PAINT is the lowest-priority message, so the WM_MOUSEMOVE flood starves it during a drag and
        // the pane lags the cursor; flush a synchronous repaint so the resize tracks the pointer.
        UpdateRenderHostNow();
    }

    private int _extent;

    /// <summary>Fixed docked size in px (width for Right, height for Bottom). 0 (default) = content-sized.</summary>
    public int Extent
    {
        get => _extent;
        set
        {
            if (_extent == value)
                return;
            _extent = value;
            UpdateGrip();
            RequestHostLayout();
            Invalidate();
        }
    }

    /// <summary>Lower clamp for the docked extent (px). Default 0.</summary>
    public int MinExtent { get; set; }

    /// <summary>Upper clamp for the docked extent (px). Default int.MaxValue.</summary>
    public int MaxExtent { get; set; } = int.MaxValue;

    private string? _title;
    private IconKind? _icon;

    /// <summary>Label shown on the collapsed tab (peek mode).</summary>
    public string? Title
    {
        get => _title;
        set
        {
            if (_title == value)
                return;
            _title = value;
            RequestHostLayout();
            Invalidate();
        }
    }

    /// <summary>Glyph shown on the collapsed tab (peek mode).</summary>
    public IconKind? Icon
    {
        get => _icon;
        set
        {
            if (_icon == value)
                return;
            _icon = value;
            RequestHostLayout();
            Invalidate();
        }
    }

    private ScrollOverflow _contentOverflow = ScrollOverflow.Vertical;

    /// <summary>Overflow mode of the internal ScrollViewer hosting <see cref="Content"/>. Default
    /// <see cref="ScrollOverflow.Vertical"/>.</summary>
    public ScrollOverflow ContentOverflow
    {
        get => _contentOverflow;
        set
        {
            if (_contentOverflow == value)
                return;
            _contentOverflow = value;
            if (_scroll is not null)
                _scroll.Overflow = value;
        }
    }

    private int _collapsedExtent;

    /// <summary>When &gt; 0, a closed pane shrinks to this px strip (showing the collapsed tab) instead of
    /// fully hiding. Default 0 (fully hidden).</summary>
    public int CollapsedExtent
    {
        get => _collapsedExtent;
        set
        {
            if (_collapsedExtent == value)
                return;
            _collapsedExtent = value;
            RequestHostLayout();
            Invalidate();
            ApplyCollapsedVisibility();
        }
    }

    /// <summary>Open/close slide duration. Zero snaps instantly.</summary>
    [ThemeExempt(
        "containers.md:529 pins DockPane's slide: 'TransitionDuration (default 200ms, ease-out)' — a spec-fixed "
            + "off-ladder default; reduced motion is handled by the existing zero-duration snap path"
    )]
    public TimeSpan TransitionDuration { get; set; } = TimeSpan.FromMilliseconds(200);

    /// <summary>Raised on the logical <see cref="IsOpen"/> change (immediate, not when the slide settles).</summary>
    public event Action<bool>? OpenChanged;

    /// <summary>Show/hide the pane. Toggling animates the docked extent 0..target (the "fly in/out").</summary>
    public bool IsOpen
    {
        get => _isOpen;
        set
        {
            if (_isOpen == value)
                return;
            _isOpen = value;
            OpenChanged?.Invoke(value);

            if (value)
                ApplyCollapsedVisibility(); // reveal content/grip before the slide-in

            float target = value ? 1f : 0f;
            if (CanAnimate && _openFraction != target && TransitionDuration > TimeSpan.Zero)
            {
                _animFrom = _openFraction;
                _animTo = target;
                _animElapsed = 0f;
                StartAnim();
                Invalidate();
                return;
            }
            StopAnim();
            _openFraction = target;
            if (!value)
                ApplyCollapsedVisibility(); // snap-collapse: swap to the tab now
            RequestHostLayout();
            Invalidate();
        }
    }

    private bool CanAnimate => IsVisualNode && CrossExtent > 0 && OwnerWindow?.FrameScheduler is not null;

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

    void IFrameTickable.OnFrameTick(float deltaMs) => Advance(deltaMs);

    private void Advance(float deltaMs)
    {
        _animElapsed += deltaMs;
        float dur = MotionSettings.Clamp((float)TransitionDuration.TotalMilliseconds);
        float t = dur <= 0f ? 1f : System.Math.Clamp(_animElapsed / dur, 0f, 1f);
        _openFraction = _animFrom + (_animTo - _animFrom) * OverlayMotion.EaseOut(t);
        if (t >= 1f)
        {
            _openFraction = _animTo;
            StopAnim();
            if (!_isOpen)
                ApplyCollapsedVisibility();
            RequestHostLayout();
            return;
        }
        RequestHostLayout();
    }

    // Only clip while sliding so the resting pane keeps overflow:visible (Panel default).
    protected override bool ClipsContent => _animRegistered;

    protected override void OnDisposing()
    {
        StopAnim();
        base.OnDisposing();
    }

    // ── Test seams (deterministic ticking without a live FrameScheduler) ──
    internal void BeginToggleForTests(bool open)
    {
        _isOpen = open;
        _animFrom = _openFraction;
        _animTo = open ? 1f : 0f;
        _animElapsed = 0f;
        _animRegistered = true; // so ClipsContent treats it as animating
    }

    internal void TickForTests(float deltaMs = 16f) => Advance(deltaMs);

    internal double OpenProgressForTests => _openFraction;

    /// <summary>True when the docked axis is horizontal (Edge == Right) — the extent is the pane width.</summary>
    private bool Horizontal => _edge == DockEdge.Right;

    // The axis perpendicular to the dock (Height for a Right pane, Width for a Bottom pane). It stays
    // non-zero whenever the pane is laid out — unlike the docked axis, which is 0 while collapsed.
    private int CrossExtent => Horizontal ? Height : Width;

    internal int CrossExtentForTests => CrossExtent;

    private int NaturalExtent(Size available, out int cross)
    {
        if (Extent > 0)
        {
            cross = 0; // no content was measured; the cross-axis guard below has nothing to fall back to
            return Extent; // fixed total (already includes the trigger rail)
        }
        if (_userContent is null)
        {
            cross = 0;
            return _collapsedExtent;
        }
        var c = _userContent.Measure(available);
        cross = Horizontal ? c.Height : c.Width;
        return (Horizontal ? c.Width : c.Height) + _collapsedExtent;
    }

    private void EnsureTrigger()
    {
        if (_trigger is not null || _collapsedExtent <= 0)
            return;
        // PaintOnTop so the rail composites above the content, which must be the last (Fill) child for
        // layout — the content slides UNDER the trigger instead of over it.
        _trigger = new DockPaneTrigger(this) { PaintOnTop = true };
        Add(_trigger);
        EnsureChildOrder();
    }

    // Canonical child order: trigger (inner edge), grip (inner edge), content (Fill). Both dock on the inner
    // edge — the trigger first so it leads there and the content fills toward the screen edge behind it, so the
    // trigger flies in/out and pulls/pushes the content. DockLayout insets a Fill child only when it is the last
    // visible child, so the docked trigger/grip must precede the content.
    private void EnsureChildOrder()
    {
        var inner = Horizontal ? DockPosition.Left : DockPosition.Top;
        if (_trigger is not null)
        {
            Detach(_trigger);
            Add(_trigger);
            _dock.SetDockPosition(_trigger, inner);
        }
        if (_grip is not null)
        {
            Detach(_grip);
            Add(_grip);
            _dock.SetDockPosition(_grip, inner);
        }
        if (_scroll is not null)
        {
            Detach(_scroll);
            Add(_scroll);
            _dock.SetDockPosition(_scroll, DockPosition.Fill);
        }
    }

    private void ApplyCollapsedVisibility()
    {
        bool hasTrigger = _collapsedExtent > 0;
        if (hasTrigger)
            EnsureTrigger();
        if (_trigger is not null)
            _trigger.Visible = hasTrigger; // persistent rail: visible in both states
        if (_scroll is not null)
            _scroll.Visible = _isOpen;
        if (_grip is not null)
            _grip.Visible = _isOpen;
    }

    private int EffectiveExtent(Size available, out int naturalCross)
    {
        int open = System.Math.Clamp(NaturalExtent(available, out naturalCross), MinExtent, ClampMax);
        int collapsed = System.Math.Clamp(_collapsedExtent, 0, open);
        return collapsed + (int)System.MathF.Round((open - collapsed) * _openFraction);
    }

    private int ClampMax => MaxExtent <= 0 ? int.MaxValue : MaxExtent;

    public override Size MeasureOverride(Size available)
    {
        int extent = EffectiveExtent(available, out int naturalCross);
        // The main axis is already clamped by EffectiveExtent; the cross axis still needs its own guard
        // for when this pane sits under an unbounded ancestor (e.g. a horizontal Stack for a Bottom pane).
        bool crossUnbounded = Horizontal ? available.Height >= int.MaxValue / 2 : available.Width >= int.MaxValue / 2;
        int cross =
            crossUnbounded ? naturalCross
            : Horizontal ? available.Height
            : available.Width;
        return Horizontal ? new Size(extent, cross) : new Size(cross, extent);
    }

    protected internal override void OnPaintForeground(IDrawingContext ctx, Rectangle contentArea)
    {
        base.OnPaintForeground(ctx, contentArea);
        // 1px divider on the INNER edge (facing the content): left for a Right pane, top for a Bottom pane.
        if (Horizontal)
            ctx.DrawLine(0.5f, 0, 0.5f, Height, Tokens.Border, 1f);
        else
            ctx.DrawLine(0, 0.5f, Width, 0.5f, Tokens.Border, 1f);
    }
}
