namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Single-pane slideshow with animated navigation — mirrors the web template's
/// <c>&lt;Carousel&gt;</c>. Each child is a slide; only one is shown at rest, and
/// navigating to another slide plays a <see cref="CarouselTransition"/>. The
/// viewport corners follow the theme <see cref="ThemeTokens"/> radius axis via
/// <see cref="Rounded"/>, so flipping the global radius reshapes every carousel.
/// </summary>
public class Carousel : ContainerControl, IFrameTickable
{
    /// <summary>How a navigation between slides is animated.</summary>
    public enum CarouselTransition
    {
        /// <summary>No animation — the new slide appears instantly.</summary>
        None,

        /// <summary>The slides slide horizontally (incoming from the side, outgoing off the other edge).</summary>
        Slide,

        /// <summary>The outgoing slide cross-fades into the incoming one.</summary>
        Fade,
    }

    /// <summary>Corner-radius scale, resolved from the theme radius axis.</summary>
    public enum CarouselRounded
    {
        None,
        Sm,
        Md,
        Lg,
        Full,
    }

    public Carousel()
    {
        UsesBoxModel = true;
    }

    private int _activeIndex;

    // Animation state. _previousIndex is the outgoing slide (>= 0 only while a
    // transition is running); _direction is +1 for forward (slide left) / -1 for
    // backward; _progress eases 0 -> 1 across the transition.
    private int _previousIndex = -1;
    private int _direction = 1;
    private float _progress = 1f;
    private bool _animating;
    private FrameScheduler? _scheduler;

    private CarouselRounded _rounded = CarouselRounded.Lg;

    /// <summary>Active slide. Assigning animates via the current <see cref="Transition"/>.</summary>
    public int ActiveIndex
    {
        get => _activeIndex;
        set => GoTo(value, directionHint: 0);
    }

    /// <summary>Animation style used when navigating between slides. Defaults to <see cref="CarouselTransition.Slide"/>.</summary>
    public CarouselTransition Transition { get; set; } = CarouselTransition.Slide;

    /// <summary>Duration of a slide-to-slide transition.</summary>
    public System.TimeSpan TransitionDuration { get; set; } = System.TimeSpan.FromMilliseconds(350);

    /// <summary>
    /// Wrap from the last slide back to the first (and vice versa). Defaults to
    /// true; when false, <see cref="Next"/> and <see cref="Prev"/> stop at the
    /// ends. Direct navigation (<see cref="ActiveIndex"/>, indicator clicks) is
    /// unaffected.
    /// </summary>
    public bool Loop { get; set; } = true;

    /// <summary>Raised after the active slide actually changes — navigation, indicator click, or assignment.</summary>
    public event System.Action<int>? ActiveIndexChanged;

    private bool _showArrows = true;

    /// <summary>
    /// Edge chevron buttons overlaid on the slides (the web template's
    /// CarouselPrevious/CarouselNext). On by default; they grey out at the ends
    /// when <see cref="Loop"/> is false.
    /// </summary>
    public bool ShowArrows
    {
        get => _showArrows;
        set
        {
            if (_showArrows == value)
                return;
            _showArrows = value;
            Invalidate();
        }
    }

    /// <summary>
    /// Viewport corner-radius scale. Resolves through theme tokens so the global
    /// radius axis reshapes the carousel live. Defaults to <see cref="CarouselRounded.Lg"/>.
    /// </summary>
    public CarouselRounded Rounded
    {
        get => _rounded;
        set
        {
            if (_rounded == value)
                return;
            _rounded = value;
            InvalidateBoxStyle();
        }
    }

    public void Next()
    {
        int count = System.Math.Max(Children.Count, 1);
        if (!Loop && _activeIndex >= count - 1)
            return;
        GoTo((_activeIndex + 1) % count, directionHint: 1);
    }

    public void Prev()
    {
        int count = System.Math.Max(Children.Count, 1);
        if (!Loop && _activeIndex <= 0)
            return;
        GoTo((_activeIndex - 1 + count) % count, directionHint: -1);
    }

    /// <summary>
    /// Switch to <paramref name="target"/>, animating with the current transition.
    /// <paramref name="directionHint"/> (+1/-1) wins over the index delta so wrap-around
    /// (last → first via <see cref="Next"/>) still slides forward.
    /// </summary>
    private void GoTo(int target, int directionHint)
    {
        int count = Children.Count;
        if (count == 0)
        {
            _activeIndex = 0;
            return;
        }

        target = System.Math.Clamp(target, 0, count - 1);
        if (target == _activeIndex)
        {
            if (!_animating)
                UpdateVisibility();
            return;
        }

        int dir = directionHint != 0 ? directionHint : (target > _activeIndex ? 1 : -1);

        bool canAnimate =
            Transition != CarouselTransition.None
            && IsVisualNode
            && OwnerWindow?.FrameScheduler is not null
            && Width > 0
            && Height > 0;

        // Settle any in-flight transition to its end state before starting the next,
        // so rapid Next/Prev clicks don't strand a half-shown outgoing slide.
        if (_animating)
            FinishAnimation();

        _previousIndex = _activeIndex;
        _activeIndex = target;
        _direction = dir;
        ActiveIndexChanged?.Invoke(_activeIndex);

        if (!canAnimate)
        {
            _previousIndex = -1;
            _progress = 1f;
            UpdateVisibility();
            Invalidate();
            return;
        }

        _progress = 0f;
        _animating = true;
        Children[_previousIndex].Visible = true;
        Children[_activeIndex].Visible = true;
        ApplyFramePositions();
        StartTicking();
    }

    protected override BoxStyle ComputeBoxStyle() =>
        new()
        {
            BorderColor = Tokens.Border,
            BorderWidth = 1f,
            Radius = new CornerRadius(ResolveRadius()),
            // Slides fill the viewport and are clipped to the rounded box — this is
            // also what trims a sliding slide to the frame during a transition.
            ClipChildren = true,
        };

    private int ResolveRadius() =>
        _rounded switch
        {
            CarouselRounded.None => 0,
            CarouselRounded.Sm => Tokens.RadiusSm,
            CarouselRounded.Md => Tokens.RadiusMd,
            CarouselRounded.Lg => Tokens.RadiusLg,
            CarouselRounded.Full => 9999,
            _ => Tokens.RadiusLg,
        };

    public override void PerformLayout()
    {
        if (IsVisualNode)
        {
            if (Width <= 0 || Height <= 0)
                return;
        }
        else if (Handle == System.IntPtr.Zero)
        {
            return;
        }

        // The dot row lives below the viewport (containers.md), so slides fill the control's
        // height minus the reserved strip — never the full control height.
        var slot = new Rectangle(0, 0, Width, System.Math.Max(0, Height - DotRowReserve));
        for (int i = 0; i < Children.Count; i++)
        {
            Children[i].IsVisualNode = true;
            ArrangeFill(Children[i], slot);
            Children[i].Visible = i == _activeIndex || (_animating && i == _previousIndex);
        }

        // ArrangeFill resets each slide to the slot origin; re-apply the in-flight
        // frame offsets so a resize mid-transition doesn't snap the slides back.
        if (_animating)
            ApplyFramePositions();
    }

    // ── Animation ──

    void IFrameTickable.OnFrameTick(float deltaMs)
    {
        float dur = MotionSettings.Clamp((float)TransitionDuration.TotalMilliseconds);
        _progress = dur <= 0f ? 1f : System.MathF.Min(1f, _progress + deltaMs / dur);
        ApplyFramePositions();
        if (_progress >= 1f)
            FinishAnimation();
        // FrameScheduler invalidates the owning window once per frame.
    }

    /// <summary>Position / fade the incoming and outgoing slides for the current eased progress.</summary>
    private void ApplyFramePositions()
    {
        if (_previousIndex < 0 || _previousIndex >= Children.Count || _activeIndex >= Children.Count)
            return;

        var incoming = Children[_activeIndex];
        var outgoing = Children[_previousIndex];
        float e = Eased(_progress);

        if (Transition == CarouselTransition.Fade)
        {
            incoming.SetPositionOnly(0, 0);
            outgoing.SetPositionOnly(0, 0);
            incoming.Opacity = e;
            outgoing.Opacity = 1f - e;
        }
        else
        {
            int w = Width;
            // Incoming starts one viewport off on the entry side and settles at 0;
            // outgoing starts at 0 and exits the opposite edge.
            incoming.SetPositionOnly((int)(_direction * (1f - e) * w), 0);
            outgoing.SetPositionOnly((int)(-_direction * e * w), 0);
            incoming.Opacity = 1f;
            outgoing.Opacity = 1f;
        }
    }

    private void FinishAnimation()
    {
        if (_previousIndex >= 0 && _previousIndex < Children.Count)
        {
            var outgoing = Children[_previousIndex];
            outgoing.Visible = false;
            outgoing.SetPositionOnly(0, 0);
            outgoing.Opacity = 1f;
        }
        if (_activeIndex < Children.Count)
        {
            var incoming = Children[_activeIndex];
            incoming.Visible = true;
            incoming.SetPositionOnly(0, 0);
            incoming.Opacity = 1f;
        }

        _previousIndex = -1;
        _progress = 1f;
        _animating = false;
        StopTicking();
        Invalidate();
    }

    private void UpdateVisibility()
    {
        for (int i = 0; i < Children.Count; i++)
        {
            Children[i].SetPositionOnly(0, 0);
            Children[i].Opacity = 1f;
            Children[i].Visible = i == _activeIndex;
        }
    }

    private void StartTicking()
    {
        _scheduler = OwnerWindow?.FrameScheduler;
        _scheduler?.RegisterContinuous(this);
    }

    private void StopTicking()
    {
        _scheduler?.UnregisterContinuous(this);
        _scheduler = null;
    }

    protected override void OnDisposing()
    {
        StopTicking();
        base.OnDisposing();
    }

    // Smoothstep ease-in-out so the slide accelerates and settles smoothly.
    private static float Eased(float p)
    {
        p = System.Math.Clamp(p, 0f, 1f);
        return p * p * (3f - 2f * p);
    }

    // ── Test seams (drive a transition without a live FrameScheduler) ──

    internal bool IsAnimatingForTests => _animating;

    internal int PreviousIndexForTests => _previousIndex;

    internal void BeginTransitionForTests(int target, int direction)
    {
        int count = Children.Count;
        if (count == 0)
            return;
        if (_animating)
            FinishAnimation();
        _previousIndex = _activeIndex;
        _activeIndex = System.Math.Clamp(target, 0, count - 1);
        _direction = direction;
        _progress = 0f;
        _animating = true;
        Children[_previousIndex].Visible = true;
        Children[_activeIndex].Visible = true;
        ApplyFramePositions();
    }

    internal void TickForTests(float deltaMs) => ((IFrameTickable)this).OnFrameTick(deltaMs);

    // ── Dot indicators (painted below the viewport, clickable) ──

    // containers.md Carousel anatomy: inactive dot diameter / active pill height, and the active
    // pill's width. Dot gap and the gap below the viewport ride the SpacingSm/SpacingMd tokens
    // directly (both cited by name in the spec) rather than duplicating their pixel values here.
    private const int DotSize = 6;
    private const int ActiveDotWidth = 16;

    private const int ArrowSize = 28;
    private const int ArrowInset = 8;

    private int _hoveredDot = -1;
    private int _hoveredArrow = -1; // 0 = left, 1 = right

    private bool ArrowsVisible => _showArrows && Children.Count > 1;

    private bool CanGoPrev => Loop || _activeIndex > 0;

    private bool CanGoNext => Loop || _activeIndex < Children.Count - 1;

    /// <summary>
    /// Height reserved below the slide viewport for the dot row — its own height plus the
    /// SpacingMd gap above it (containers.md: "centered SpacingMd below the viewport"). Zero with
    /// a single slide, matching <see cref="ArrowsVisible"/>'s same Children.Count > 1 gate — there
    /// is nothing to indicate.
    /// </summary>
    private int DotRowReserve => Children.Count > 1 ? DotSize + Tokens.SpacingMd : 0;

    /// <summary>
    /// The slide viewport: the content area minus the reserved dot row. Arrows overlay the
    /// viewport only, so they stay centred on the media even though the control's own footprint
    /// now includes the strip below it.
    /// </summary>
    private Rectangle GetViewportArea(Rectangle contentArea) =>
        new(contentArea.X, contentArea.Y, contentArea.Width, System.Math.Max(0, contentArea.Height - DotRowReserve));

    private Rectangle GetArrowRect(bool right, Rectangle viewportArea)
    {
        int y = viewportArea.Y + (viewportArea.Height - ArrowSize) / 2;
        int x = right ? viewportArea.X + viewportArea.Width - ArrowInset - ArrowSize : viewportArea.X + ArrowInset;
        return new Rectangle(x, y, ArrowSize, ArrowSize);
    }

    private int HitTestArrow(int x, int y)
    {
        if (!ArrowsVisible || Width <= 0 || Height <= 0)
            return -1;
        var viewport = GetViewportArea(GetContentAreaLocal());
        if (Contains(GetArrowRect(right: false, viewport), x, y))
            return 0;
        if (Contains(GetArrowRect(right: true, viewport), x, y))
            return 1;
        return -1;
    }

    /// <summary>
    /// Per-dot "active" fraction. The active dot's pill width and primary tint
    /// ride the slide transition's eased progress, so during a transition the
    /// outgoing dot shrinks exactly as the incoming one grows — activities sum
    /// to 1, keeping the indicator row's total width constant (no jitter).
    /// </summary>
    private float DotActivity(int i)
    {
        if (!_animating)
            return i == _activeIndex ? 1f : 0f;
        float e = Eased(_progress);
        if (i == _activeIndex)
            return e;
        if (i == _previousIndex)
            return 1f - e;
        return 0f;
    }

    private Rectangle GetIndicatorStripRect(Rectangle contentArea)
    {
        int count = Children.Count;
        if (count <= 1)
            return default;
        int totalW = (count - 1) * DotSize + ActiveDotWidth + (count - 1) * Tokens.SpacingSm;
        int x = contentArea.X + (contentArea.Width - totalW) / 2;
        int y = contentArea.Y + contentArea.Height - DotSize;
        return new Rectangle(x, y, totalW, DotSize);
    }

    private Rectangle[] ComputeDotRects(Rectangle contentArea)
    {
        int count = Children.Count;
        var rects = new Rectangle[count];
        if (count <= 1)
            return rects;

        float totalW = (count - 1) * DotSize + ActiveDotWidth + (count - 1) * Tokens.SpacingSm;
        float x = contentArea.X + (contentArea.Width - totalW) / 2f;
        int y = contentArea.Y + contentArea.Height - DotSize;
        for (int i = 0; i < count; i++)
        {
            float w = DotSize + (ActiveDotWidth - DotSize) * DotActivity(i);
            rects[i] = new Rectangle((int)System.MathF.Round(x), y, (int)System.MathF.Round(w), DotSize);
            x += w + Tokens.SpacingSm;
        }
        return rects;
    }

    /// <summary>Mirror of the renderer's content area (border 1, padding 0) for local mouse coords.</summary>
    private Rectangle GetContentAreaLocal() => new(1, 1, Width - 2, Height - 2);

    private static bool Contains(Rectangle r, int x, int y) => x >= r.X && x < r.X + r.Width && y >= r.Y && y < r.Y + r.Height;

    /// <summary>
    /// Forgiving hit-test target for the dot row: the whole reserved strip below the viewport
    /// (not just the painted 6px glyphs), horizontally centred to the dot row's own width. Shared
    /// by <see cref="HitTestDot"/> and <see cref="ClaimsHitTestPoint"/> so the claimed region and
    /// the actually-hittable region never drift apart.
    /// </summary>
    private Rectangle GetDotHitStripRect(Rectangle contentArea)
    {
        if (Children.Count <= 1)
            return default;
        var strip = GetIndicatorStripRect(contentArea);
        return new Rectangle(strip.X, contentArea.Y + contentArea.Height - DotRowReserve, strip.Width, DotRowReserve);
    }

    private int HitTestDot(int x, int y)
    {
        if (Children.Count <= 1 || Width <= 0 || Height <= 0)
            return -1;
        var ca = GetContentAreaLocal();
        if (!Contains(GetDotHitStripRect(ca), x, y))
            return -1;
        var rects = ComputeDotRects(ca);
        for (int i = 0; i < rects.Length; i++)
        {
            // Vertical forgiveness already covered by the strip gate above; pad sideways only,
            // half the inter-dot gap on each side (matches the strip's own gap token).
            int left = rects[i].X - Tokens.SpacingSm / 2;
            int right = rects[i].X + rects[i].Width + Tokens.SpacingSm / 2;
            if (x >= left && x < right)
                return i;
        }
        return -1;
    }

    // The slides fill the viewport above the dot row; the reserved strip below it has no slide
    // content to conflict with, but the arrows still overlay the viewport, so without a claim the
    // deepest slide child would swallow every arrow click (the overlay-scrollbar-strip pattern).
    internal override bool ClaimsHitTestPoint(int x, int y)
    {
        if (Children.Count <= 1 || Width <= 0 || Height <= 0)
            return false;
        if (Contains(GetDotHitStripRect(GetContentAreaLocal()), x, y))
            return true;
        return HitTestArrow(x, y) >= 0;
    }

    protected internal override void OnMouseMove(int x, int y)
    {
        base.OnMouseMove(x, y);
        int dot = HitTestDot(x, y);
        // Dots paint on top of the arrows, so they win overlapping hit-tests
        // (only relevant for very small carousels where the regions meet).
        int arrow = dot >= 0 ? -1 : HitTestArrow(x, y);
        if (dot != _hoveredDot || arrow != _hoveredArrow)
        {
            _hoveredDot = dot;
            _hoveredArrow = arrow;
            Invalidate();
        }
        bool arrowEnabled = arrow == 0 ? CanGoPrev : arrow == 1 && CanGoNext;
        Cursor = dot >= 0 || (arrow >= 0 && arrowEnabled) ? CursorType.Hand : CursorType.Arrow;
    }

    protected internal override void OnMouseLeave()
    {
        base.OnMouseLeave();
        if (_hoveredDot != -1 || _hoveredArrow != -1)
        {
            _hoveredDot = -1;
            _hoveredArrow = -1;
            Invalidate();
        }
    }

    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        base.OnMouseDown(button, x, y);
        if (button != MouseButton.Left)
            return;
        int dot = HitTestDot(x, y);
        if (dot >= 0)
        {
            GoTo(dot, directionHint: 0);
            return;
        }
        int arrow = HitTestArrow(x, y);
        if (arrow == 0)
            Prev();
        else if (arrow == 1)
            Next();
    }

    protected internal override void OnPaintForeground(IDrawingContext ctx, Rectangle contentArea)
    {
        int count = Children.Count;
        if (count <= 1)
            return;

        if (ArrowsVisible)
        {
            var viewport = GetViewportArea(contentArea);
            PaintArrow(ctx, GetArrowRect(right: false, viewport), IconKind.ChevronLeft, CanGoPrev, _hoveredArrow == 0);
            PaintArrow(ctx, GetArrowRect(right: true, viewport), IconKind.ChevronRight, CanGoNext, _hoveredArrow == 1);
        }

        // Dots now sit below the viewport (containers.md), on the control's own background — no
        // slide media is ever behind them, so no scrim pill is needed to keep them legible.
        var rects = ComputeDotRects(contentArea);
        for (int i = 0; i < count; i++)
        {
            float a = DotActivity(i);
            var restColor = i == _hoveredDot && a < 1f ? Tokens.ForegroundMuted : Tokens.ForegroundSubtle;
            var color = a <= 0f ? restColor : Color.Lerp(restColor, Tokens.Primary.Base, a);
            var r = rects[i];
            ctx.FillRoundedRect(r.X, r.Y, r.Width, r.Height, DotSize / 2f, color);
        }
    }

    private static void PaintArrow(IDrawingContext ctx, Rectangle r, IconKind chevron, bool enabled, bool hovered)
    {
        // Arrows still overlay the slide media (unlike the dot row, which moved below the
        // viewport), so they keep their solid scrim plate for legibility over arbitrary media —
        // CL-19 owns any further arrow redesign. A disabled end (Loop = false) mutes the glyph.
        var bg = enabled && hovered ? new Color(0, 0, 0, 120) : new Color(0, 0, 0, 70);
        ctx.FillEllipse(r.X, r.Y, r.Width, r.Height, bg);

        const float iconSize = 16f;
        var fg = enabled ? new Color(255, 255, 255, 230) : new Color(255, 255, 255, 90);
        IconPainter.Stroke(ctx, chevron, r.X + (r.Width - iconSize) / 2f, r.Y + (r.Height - iconSize) / 2f, iconSize, fg);
    }
}
