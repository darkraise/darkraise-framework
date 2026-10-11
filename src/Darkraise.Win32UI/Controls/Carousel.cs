namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>Where a <see cref="Carousel"/>'s dot indicators sit relative to the slide viewport.</summary>
public enum DotPlacement
{
    /// <summary>Centred in a reserved band below the viewport, on the control's own background (default).</summary>
    Below,

    /// <summary>Painted inside the viewport over the media, behind a legibility scrim; slides fill the whole box.</summary>
    Overlay,
}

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
        // CL-20 (containers.md): one tab stop (the viewport); Left/Right navigate slides,
        // Home/End jump to first/last.
        Focusable = true;
    }

    private const int VkEnd = 0x23;
    private const int VkHome = 0x24;
    private const int VkLeft = 0x25;
    private const int VkRight = 0x27;

    protected internal override bool OnKeyDown(int keyCode)
    {
        base.OnKeyDown(keyCode);
        int count = System.Math.Max(Children.Count, 1);
        switch (keyCode)
        {
            case VkLeft:
                Prev();
                return true;
            case VkRight:
                Next();
                return true;
            case VkHome:
                GoTo(0, directionHint: -1);
                return true;
            case VkEnd:
                GoTo(count - 1, directionHint: 1);
                return true;
        }
        return false;
    }

    private int _activeIndex;

    // Animation state. _previousIndex is the outgoing slide (>= 0 only while a
    // transition is running); _direction is +1 for forward (slide left) / -1 for
    // backward; _progress eases 0 -> 1 across the transition.
    private int _previousIndex = -1;
    private int _direction = 1;
    private float _progress = 1f;
    private bool _animating;

    // CL-17 dot cross-fade: its own progress clock, independent of the slide's _progress/duration
    // above. _dotFadeFromIndex is the dot fading OUT (>= 0 only while the 90ms micro fade is in
    // flight); -1 means settled — the active dot reads as full Primary with no further computation.
    private int _dotFadeFromIndex = -1;
    private float _dotFadeElapsed;

    private CarouselRounded _rounded = CarouselRounded.Lg;
    private DotPlacement _dotPlacement = DotPlacement.Below;

    /// <summary>Active slide. Assigning animates via the current <see cref="Transition"/>.</summary>
    public int ActiveIndex
    {
        get => _activeIndex;
        set => GoTo(value, directionHint: 0);
    }

    /// <summary>Animation style used when navigating between slides. Defaults to <see cref="CarouselTransition.Slide"/>.</summary>
    public CarouselTransition Transition { get; set; } = CarouselTransition.Slide;

    private float? _transitionDurationMsOverride;

    /// <summary>
    /// Duration of a slide-to-slide transition. Defaults live to the §7 expressive tempo
    /// (<c>ThemeTokens.MotionExpressiveMs</c>, 240ms) until a consumer sets it explicitly, which then
    /// wins. containers.md specs Fade at 180ms, but the control has one duration for both
    /// transitions rather than a per-mode default — a consumer wanting the spec'd Fade tempo sets
    /// this directly.
    /// </summary>
    public System.TimeSpan TransitionDuration
    {
        get => System.TimeSpan.FromMilliseconds(_transitionDurationMsOverride ?? ThemeTokens.MotionExpressiveMs);
        set => _transitionDurationMsOverride = (float)value.TotalMilliseconds;
    }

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

    /// <summary>
    /// Whether the dot row sits below the viewport (default) or overlays the media inside it.
    /// <see cref="DotPlacement.Overlay"/> lets the slides fill the whole content box and paints the
    /// dots over a shared media scrim; <see cref="DotPlacement.Below"/> reserves a band beneath the
    /// viewport and paints the dots on the control's own background.
    /// </summary>
    public DotPlacement DotPlacement
    {
        get => _dotPlacement;
        set
        {
            if (_dotPlacement == value)
                return;
            _dotPlacement = value;
            PerformLayout();
            Invalidate();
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

        int previousActive = _activeIndex;
        _previousIndex = previousActive;
        _activeIndex = target;
        _direction = dir;
        ActiveIndexChanged?.Invoke(_activeIndex);

        if (!canAnimate)
        {
            _previousIndex = -1;
            _progress = 1f;
            _dotFadeFromIndex = -1; // no live ticking to drive a fade — the pill jumps
            UpdateVisibility();
            Invalidate();
            return;
        }

        _progress = 0f;
        _animating = true;
        StartDotFade(previousActive);
        Children[_previousIndex].Visible = true;
        Children[_activeIndex].Visible = true;
        ApplyFramePositions();
        StartTicking();
    }

    private void StartDotFade(int previousActive)
    {
        _dotFadeFromIndex = previousActive;
        _dotFadeElapsed = 0f;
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
            FocusRing = IsFocusVisible ? FocusRing.Default(Tokens) : null,
        };

    [ThemeExempt(
        "CarouselRounded.None is definitionally zero radius — 0 encodes the absence of rounding (same pattern "
            + "as Box's BoxRounded.None); every other arm resolves a Radius* token"
    )]
    private int ResolveRadius() =>
        _rounded switch
        {
            CarouselRounded.None => 0,
            CarouselRounded.Sm => Tokens.RadiusSm,
            CarouselRounded.Md => Tokens.RadiusMd,
            CarouselRounded.Lg => Tokens.RadiusLg,
            CarouselRounded.Full => ThemeTokens.RadiusPill,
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

        // Below the dot row reserves a strip, so slides fill the control's height minus it; Overlay
        // reserves nothing (DotRowReserve == 0) and the slides fill the whole control height.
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
        TickDotFade(deltaMs);
        ApplyFramePositions();
        if (_progress >= 1f)
            FinishAnimation();
        // FrameScheduler invalidates the owning window once per frame.
    }

    // CL-17: the dot cross-fade runs its own 90ms clock off ThemeTokens.MotionMicroMs — independent of
    // the slide's TransitionDuration/_progress above, so it settles on its own schedule even while
    // a much longer slide is still running.
    private void TickDotFade(float deltaMs)
    {
        if (_dotFadeFromIndex < 0)
            return;
        float dotDur = ThemeTokens.MotionMicroMs;
        if (dotDur <= 0f)
        {
            _dotFadeFromIndex = -1; // reduced motion — jump straight to settled
            return;
        }
        _dotFadeElapsed += deltaMs;
        if (_dotFadeElapsed >= dotDur)
            _dotFadeFromIndex = -1;
    }

    /// <summary>Position / fade the incoming and outgoing slides for the current eased progress.</summary>
    private void ApplyFramePositions()
    {
        if (_previousIndex < 0 || _previousIndex >= Children.Count || _activeIndex >= Children.Count)
            return;

        var incoming = Children[_activeIndex];
        var outgoing = Children[_previousIndex];

        if (Transition == CarouselTransition.Fade)
        {
            float e = Easing.Movement(_progress);
            incoming.SetPositionOnly(0, 0);
            outgoing.SetPositionOnly(0, 0);
            incoming.Opacity = e;
            outgoing.Opacity = 1f - e;
        }
        else
        {
            // containers.md:334 — "240ms ease-in-out translate (§7 expressive, movement easing)".
            float e = Easing.Movement(_progress);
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
        // The slide has settled — no more ticks will follow to finish a lagging dot fade
        // (e.g. a consumer-set TransitionDuration shorter than the 90ms micro fade).
        _dotFadeFromIndex = -1;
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
        TickScheduler = OwnerWindow?.FrameScheduler;
        TickScheduler?.RegisterContinuous(this);
    }

    private void StopTicking()
    {
        TickScheduler?.UnregisterContinuous(this);
        TickScheduler = null;
    }

    protected override void OnDisposing()
    {
        StopTicking();
        base.OnDisposing();
    }

    // ── Test seams (drive a transition without a live FrameScheduler) ──

    internal bool IsAnimatingForTests => _animating;

    internal int PreviousIndexForTests => _previousIndex;

    internal Rectangle DotHitStripRectForTests => GetDotHitStripRect(GetContentAreaLocal());

    // Settled (fade=1) — this seam represents HIT geometry, which never tweens (see HitTestDot).
    internal Rectangle[] DotRectsForTests => ComputeDotRects(GetContentAreaLocal(), 1f);

    internal void BeginTransitionForTests(int target, int direction)
    {
        int count = Children.Count;
        if (count == 0)
            return;
        if (_animating)
            FinishAnimation();
        int previousActive = _activeIndex;
        _previousIndex = previousActive;
        _activeIndex = System.Math.Clamp(target, 0, count - 1);
        _direction = direction;
        _progress = 0f;
        _animating = true;
        StartDotFade(previousActive);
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
    /// SpacingMd gap above AND below it, so the strip sits centred in its own breathing room
    /// rather than flush against the control's bottom edge. Zero with a single slide, matching
    /// <see cref="ArrowsVisible"/>'s same Children.Count > 1 gate — there is nothing to indicate.
    /// Also zero in <see cref="DotPlacement.Overlay"/>: the dots paint over the media instead of a
    /// reserved band, so the slides fill the whole content box.
    /// </summary>
    private int DotRowReserve => _dotPlacement == DotPlacement.Below && Children.Count > 1 ? DotSize + 2 * Tokens.SpacingMd : 0;

    /// <summary>
    /// The slide viewport: the content area minus the reserved dot row. Arrows overlay the
    /// viewport only, so they stay centred on the media even though the control's own footprint
    /// now includes the strip below it.
    /// </summary>
    private Rectangle GetViewportArea(Rectangle contentArea) =>
        new(contentArea.X, contentArea.Y, contentArea.Width, System.Math.Max(0, contentArea.Height - DotRowReserve));

    private static Rectangle GetArrowRect(bool right, Rectangle viewportArea)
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
    /// Eased progress (0 → 1) of the in-place pill cross-fade — <see cref="Easing.Entrance"/> over
    /// <c>ThemeTokens.MotionMicroMs</c> (90ms), driven by its own clock (<see cref="TickDotFade"/>),
    /// independent of the slide transition's own duration/progress. 1 (fully settled, incoming dot
    /// at full <see cref="ThemeTokens.Primary"/>) whenever no fade is in flight, so callers never
    /// special-case the steady state.
    /// </summary>
    private float DotFadeEasedProgress
    {
        get
        {
            if (_dotFadeFromIndex < 0)
                return 1f;
            float dur = ThemeTokens.MotionMicroMs;
            if (dur <= 0f)
                return 1f;
            return Easing.Entrance(System.Math.Clamp(_dotFadeElapsed / dur, 0f, 1f));
        }
    }

    /// <summary>
    /// Top of the painted dot row: the control's bottom edge, lifted by the dot's own height plus
    /// a SpacingMd gap below it. Shared by <see cref="GetIndicatorStripRect"/> and
    /// <see cref="ComputeDotRects"/> so their y-coordinate can never drift apart.
    /// </summary>
    private static int DotRowTop(Rectangle contentArea) => contentArea.Y + contentArea.Height - DotSize - Tokens.SpacingMd;

    private Rectangle GetIndicatorStripRect(Rectangle contentArea)
    {
        int count = Children.Count;
        if (count <= 1)
            return default;
        int totalW = (count - 1) * DotSize + ActiveDotWidth + (count - 1) * Tokens.SpacingSm;
        int x = contentArea.X + (contentArea.Width - totalW) / 2;
        return new Rectangle(x, DotRowTop(contentArea), totalW, DotSize);
    }

    // CL-17 grew up: the target slot now widens circle→pill in place (and the outgoing slot narrows
    // pill→circle) over the same 90ms micro fade that drives the colour cross-fade — never a pill
    // sliding between siblings. Conservation is what rules out travel: the outgoing loses exactly
    // what the incoming gains (their widths always sum to DotSize + ActiveDotWidth), so `totalW`
    // below — and therefore the row's centred start x — stays invariant across the whole tween.
    private Rectangle[] ComputeDotRects(Rectangle contentArea, float fade)
    {
        int count = Children.Count;
        var rects = new Rectangle[count];
        if (count <= 1)
            return rects;

        float totalW = (count - 1) * DotSize + ActiveDotWidth + (count - 1) * Tokens.SpacingSm;
        float x = contentArea.X + (contentArea.Width - totalW) / 2f;
        int y = DotRowTop(contentArea);
        for (int i = 0; i < count; i++)
        {
            float w =
                i == _activeIndex ? DotSize + (ActiveDotWidth - DotSize) * fade
                : i == _dotFadeFromIndex ? ActiveDotWidth - (ActiveDotWidth - DotSize) * fade
                : DotSize;
            rects[i] = new Rectangle((int)System.MathF.Round(x), y, (int)System.MathF.Round(w), DotSize);
            x += w + Tokens.SpacingSm;
        }
        return rects;
    }

    /// <summary>Mirror of the renderer's content area (border 1, padding 0) for local mouse coords.</summary>
    private Rectangle GetContentAreaLocal() => new(1, 1, Width - 2, Height - 2);

    private static bool Contains(Rectangle r, int x, int y) => x >= r.X && x < r.X + r.Width && y >= r.Y && y < r.Y + r.Height;

    /// <summary>
    /// Forgiving hit-test target for the dot row: a band covering the painted glyphs (not just the
    /// 6px marks), horizontally centred to the dot row's own width. Shared by <see cref="HitTestDot"/>
    /// and <see cref="ClaimsHitTestPoint"/> so the claimed region and the actually-hittable region
    /// never drift apart. Below borrows the reserved band verbatim; Overlay has no reserve to borrow,
    /// so it mirrors that band's SpacingMd forgiveness above the painted dots down to the content
    /// bottom (identical geometry — the reserved band was exactly the dots padded by SpacingMd).
    /// </summary>
    private Rectangle GetDotHitStripRect(Rectangle contentArea)
    {
        if (Children.Count <= 1)
            return default;
        var strip = GetIndicatorStripRect(contentArea);
        if (_dotPlacement == DotPlacement.Overlay)
        {
            int top = DotRowTop(contentArea) - Tokens.SpacingMd;
            return new Rectangle(strip.X, top, strip.Width, contentArea.Y + contentArea.Height - top);
        }
        return new Rectangle(strip.X, contentArea.Y + contentArea.Height - DotRowReserve, strip.Width, DotRowReserve);
    }

    private int HitTestDot(int x, int y)
    {
        if (Children.Count <= 1 || Width <= 0 || Height <= 0)
            return -1;
        var ca = GetContentAreaLocal();
        if (!Contains(GetDotHitStripRect(ca), x, y))
            return -1;
        // Settled geometry (fade=1), not the live tween — the click target must not jump around
        // mid-fade; the divergence from the painted rect is bounded to the 90ms micro fade.
        var rects = ComputeDotRects(ca, 1f);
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

    // The arrows always overlay the viewport, and in DotPlacement.Overlay the dot strip overlaps a
    // full-bleed slide too, so without a claim the deepest slide child would swallow every arrow /
    // dot click (the overlay-scrollbar-strip pattern). GetDotHitStripRect is placement-aware, so the
    // claimed band tracks the painted dots whether they sit below the viewport or over the media.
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
            PaintArrow(ctx, GetArrowRect(right: false, viewport), IconKind.ChevronLeft, CanGoPrev, _hoveredArrow == 0, Tokens);
            PaintArrow(ctx, GetArrowRect(right: true, viewport), IconKind.ChevronRight, CanGoNext, _hoveredArrow == 1, Tokens);
        }

        // Below dots sit on the control's own background — theme-token colours, no scrim. Overlay
        // dots sit over the slide media, so they borrow the arrows' recipe exactly: a rest scrim
        // plate behind the row (ThemeTokens.ScrimMediaRest, the arrows' rest plate) plus the fixed-white
        // MediaScrimGlyph family for the dots (full white active, DisabledOpacity-dimmed inactive —
        // the same two on-scrim tints the arrows use). No third over-media treatment is introduced.
        bool overlay = _dotPlacement == DotPlacement.Overlay;
        if (overlay)
        {
            var strip = GetIndicatorStripRect(contentArea);
            int pad = Tokens.SpacingSm;
            int ph = strip.Height + 2 * pad;
            ctx.FillRoundedRect(strip.X - pad, strip.Y - pad, strip.Width + 2 * pad, ph, ph / 2f, ThemeTokens.ScrimMediaRest);
        }

        var dimmedGlyph = MediaScrimGlyph.WithAlpha((byte)(MediaScrimGlyph.A * ThemeTokens.DisabledOpacity));
        var activeColor = overlay ? MediaScrimGlyph : Tokens.Primary.Base;
        var restTint = overlay ? dimmedGlyph : Tokens.ForegroundSubtle;
        var hoverTint = overlay ? MediaScrimGlyph : Tokens.ForegroundMuted;

        float fade = DotFadeEasedProgress;
        var rects = ComputeDotRects(contentArea, fade);
        for (int i = 0; i < count; i++)
        {
            // Width (rects[i]) and fill colour tween together off the same fade — the incoming slot
            // grows toward the active tint, the outgoing one shrinks back toward rest, in lockstep.
            float a =
                i == _activeIndex ? fade
                : i == _dotFadeFromIndex ? 1f - fade
                : 0f;
            var restColor = i == _hoveredDot && a < 1f ? hoverTint : restTint;
            var color = a <= 0f ? restColor : Color.Lerp(restColor, activeColor, a);
            var r = rects[i];
            ctx.FillRoundedRect(r.X, r.Y, r.Width, r.Height, DotSize / 2f, color);
        }
    }

    [ThemeExempt(
        "fixed white on-scrim glyph over the theme-independent black media scrim — theme foreground tokens "
            + "invert with mode and would break contrast over dark media"
    )]
    private static readonly Color MediaScrimGlyph = new(255, 255, 255, 230);

    private static void PaintArrow(
        IDrawingContext ctx,
        Rectangle r,
        IconKind chevron,
        bool enabled,
        bool hovered,
        ThemeTokens tokens
    )
    {
        // Arrows still overlay the slide media (unlike the dot row, which moved below the
        // viewport), so they keep their solid scrim plate for legibility over arbitrary media —
        // CL-19 owns any further arrow redesign. A disabled end (Loop = false) mutes the glyph.
        var bg = enabled && hovered ? ThemeTokens.ScrimMediaHover : ThemeTokens.ScrimMediaRest;
        ctx.FillEllipse(r.X, r.Y, r.Width, r.Height, bg);

        const float iconSize = 16f;
        var fg = enabled ? MediaScrimGlyph : MediaScrimGlyph.WithAlpha((byte)(MediaScrimGlyph.A * ThemeTokens.DisabledOpacity));
        IconPainter.Stroke(ctx, chevron, r.X + (r.Width - iconSize) / 2f, r.Y + (r.Height - iconSize) / 2f, iconSize, fg);
    }
}
