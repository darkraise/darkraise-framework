namespace Darkraise.Win32UI.Controls.Scrolling;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Shared scrollbar look and interaction math — one thin accent pill for every
/// scrolling control so bars read identically across the framework. Hosts own
/// their scroll model; the painter owns thumb geometry, hover/drag state, and
/// painting. Idle: a minimal pill on a transparent track. Hovered (Visual
/// Studio / Windows Terminal style): a solid track surfaces along the edge with
/// stepper arrows at the ends and the thumb widens. Bars stay visible while
/// content overflows.
/// </summary>
/// <remarks>
/// <para><b>What a host must be.</b> Nothing in particular. The painter takes the whole scroll
/// model as arguments — track rectangle, offset, contentSize, viewportSize — so it neither reads
/// nor mutates host state. A plain <c>Control</c> that keeps its own offset can host it; no
/// <c>IScrollable</c>, no <c>IFrameTickable</c>, no FrameScheduler registration.</para>
/// <para><b>How to drive the hover fade.</b> The fade is wall-clock based and advances only when
/// something repaints it, so the host is responsible for keeping repaints coming until it settles:
/// after calling <see cref="Paint"/>, call <c>Invalidate()</c> while <see cref="IsAnimating"/> is
/// true. That self-sustaining paint loop is the entire contract. <c>IFrameTickable</c> exists for
/// smooth-scroll offset easing, not for this fade — a host that snaps its offset rather than
/// easing it needs no frame ticks at all.</para>
/// <para><b>What outside-the-assembly tests can assert.</b> The clock seam that makes mid-flight
/// fade values reproducible is internal and stays internal, so external consumers cannot pin a
/// partial fade. They do get determinism at both endpoints: a painter that was never hovered
/// reports fade progress 0, and one left hovered or dragging past the fade duration reports 1.
/// Assert on the fade-independent results — thumb position and length from
/// <see cref="ThumbRect"/>, the offsets returned by <see cref="BeginDrag"/> and
/// <see cref="DragTo"/>, and the <see cref="IsHovered"/> / <see cref="IsDragging"/> flags. Thumb
/// thickness and chrome alpha interpolate through the fade and are only assertable at rest.</para>
/// </remarks>
public sealed class ScrollbarPainter(bool horizontal = false, bool showButtons = true)
{
    /// <summary>Strip the bar occupies along the trailing edge — also the gutter
    /// width that space-reserving hosts subtract from content.</summary>
    public const int StripWidth = 14;

    public const int EdgeInset = 2;
    public const int MinThumbLength = 20;
    private const int ThumbIdleWidth = 4;
    private const int ThumbHoverWidth = 8;
    private const int ButtonStep = 48; // matches the wheel's per-detent scroll feel
    private const float ArrowSize = 8f;

    private int _dragStartCoord;
    private int _dragStartOffset;
    private int _hoveredButton; // 0 = none, 1 = decrement (top/left), 2 = increment
    private long _fadeStartTick;
    private float _fadeFrom; // progress when the target last flipped
    private bool _fadeToActive;

    /// <summary>Test seam — overrides the monotonic clock driving the hover fade.</summary>
    internal static Func<long>? ClockForTests;

    private static long Now => ClockForTests?.Invoke() ?? Environment.TickCount64;

    // §6 hover fade — NOT a §7 overlay exit: it keeps an entrance-family curve in both directions
    // (see OverlayMotion.EaseOut), only the duration differs so a slower fade-out absorbs transient
    // pointer passes.
    private static float FadeInMs => ThemeManager.Current.MotionMicroMs;

    private static float FadeOutMs => ThemeManager.Current.HoverOutMs;

    public bool IsHovered { get; private set; }
    public bool IsDragging { get; private set; }

    /// <summary>Eased 0..1 hover-fade progress (1 = fully active chrome).</summary>
    private float HoverProgress
    {
        get
        {
            float target = _fadeToActive ? 1f : 0f;
            float t = (Now - _fadeStartTick) / (_fadeToActive ? FadeInMs : FadeOutMs);
            if (t >= 1f)
                return target;
            return _fadeFrom + (target - _fadeFrom) * OverlayMotion.EaseOut(System.Math.Clamp(t, 0f, 1f));
        }
    }

    /// <summary>True while the hover fade is mid-flight — hosts repaint until settled.</summary>
    public bool IsAnimating => HoverProgress != (_fadeToActive ? 1f : 0f);

    private void SetActiveTarget(bool active)
    {
        if (active == _fadeToActive)
            return;
        _fadeFrom = HoverProgress; // mid-flight reversals resume, no snap
        _fadeToActive = active;
        _fadeStartTick = Now;
    }

    /// <summary>Returns true when the visual state changed (caller repaints).</summary>
    public bool UpdateHover(Rectangle track, int x, int y)
    {
        bool hovered = Contains(track, x, y);
        int button = 0;
        if (hovered && ButtonsVisible(track))
        {
            if (Contains(DecrementButtonRect(track), x, y))
                button = 1;
            else if (Contains(IncrementButtonRect(track), x, y))
                button = 2;
        }
        if (hovered == IsHovered && button == _hoveredButton)
            return false;
        IsHovered = hovered;
        _hoveredButton = button;
        SetActiveTarget(IsHovered || IsDragging);
        return true;
    }

    public bool ClearHover()
    {
        if (!IsHovered && _hoveredButton == 0)
            return false;
        IsHovered = false;
        _hoveredButton = 0;
        SetActiveTarget(IsHovered || IsDragging);
        return true;
    }

    /// <summary>
    /// Mouse-down routing: a stepper-arrow click returns the stepped offset
    /// WITHOUT starting a drag; a track click centres the thumb on the click and
    /// a thumb click grabs it in place, both starting a drag. Null when the
    /// point is outside the strip or nothing scrolls.
    /// </summary>
    public int? BeginDrag(Rectangle track, int x, int y, int offset, int contentSize, int viewportSize)
    {
        if (!Contains(track, x, y))
            return null;
        int maxScroll = System.Math.Max(0, contentSize - viewportSize);
        if (maxScroll <= 0)
            return null;

        if (ButtonsVisible(track))
        {
            if (Contains(DecrementButtonRect(track), x, y))
                return System.Math.Max(0, offset - ButtonStep);
            if (Contains(IncrementButtonRect(track), x, y))
                return System.Math.Min(maxScroll, offset + ButtonStep);
        }

        var effective = EffectiveTrack(track);
        var thumb = ThumbRect(track, offset, contentSize, viewportSize);
        int coord = horizontal ? x : y;
        int thumbStart = horizontal ? thumb.X : thumb.Y;
        int thumbLen = horizontal ? thumb.Width : thumb.Height;
        int trackLen = horizontal ? effective.Width : effective.Height;
        int travel = trackLen - thumbLen;
        if (travel <= 0)
            return null;

        int newOffset = offset;
        if (coord < thumbStart || coord >= thumbStart + thumbLen)
        {
            int trackStart = horizontal ? effective.X : effective.Y;
            float ratio = (float)maxScroll / travel;
            newOffset = System.Math.Clamp((int)((coord - trackStart - thumbLen / 2) * ratio), 0, maxScroll);
        }

        IsDragging = true;
        SetActiveTarget(IsHovered || IsDragging);
        _dragStartCoord = coord;
        _dragStartOffset = newOffset;
        return newOffset;
    }

    public int DragTo(Rectangle track, int x, int y, int contentSize, int viewportSize)
    {
        var effective = EffectiveTrack(track);
        int maxScroll = System.Math.Max(0, contentSize - viewportSize);
        int trackLen = horizontal ? effective.Width : effective.Height;
        int thumbLen = ThumbLength(trackLen, contentSize, viewportSize);
        int travel = trackLen - thumbLen;
        if (travel <= 0)
            return _dragStartOffset;
        float ratio = (float)maxScroll / travel;
        int coord = horizontal ? x : y;
        return System.Math.Clamp(_dragStartOffset + (int)((coord - _dragStartCoord) * ratio), 0, maxScroll);
    }

    public void EndDrag()
    {
        IsDragging = false;
        SetActiveTarget(IsHovered || IsDragging);
    }

    /// <summary>For hosts that keep their own drag/hover tracking (CodeDisplay,
    /// HWND overlays). Returns true when the visual state changed (caller repaints).</summary>
    public bool SyncState(bool hovered, bool dragging)
    {
        if (IsHovered == hovered && IsDragging == dragging)
            return false;
        IsHovered = hovered;
        IsDragging = dragging;
        if (!hovered)
            _hoveredButton = 0;
        SetActiveTarget(IsHovered || IsDragging);
        return true;
    }

    public void Paint(IDrawingContext ctx, Rectangle track, int offset, int contentSize, int viewportSize, ThemeTokens tokens)
    {
        if (contentSize <= viewportSize)
            return;

        float p = HoverProgress;
        if (p > 0f)
            PaintTrackChrome(ctx, track, tokens, p);

        var thumb = ThumbRect(track, offset, contentSize, viewportSize);
        float radius = (horizontal ? thumb.Height : thumb.Width) / 2f;
        ctx.FillRoundedRect(thumb.X, thumb.Y, thumb.Width, thumb.Height, radius, ThumbColor(tokens));
    }

    // VS/Terminal hover chrome: a solid track panel along the edge with stepper
    // arrows at the ends; idle stays a bare pill on a transparent track.
    private void PaintTrackChrome(IDrawingContext ctx, Rectangle track, ThemeTokens tokens, float progress)
    {
        // Surface3, not Surface2 (§M #8): scrollbars are shared across SurfaceOverlay-family hosts
        // (dropdown/menu lists), where Surface2 sinks to a near-invisible ~1.1-1.4:1 against the
        // panel behind it. Surface3 is the framework's established overlay-hover step.
        var panel = tokens.Surface3;
        ctx.FillRectangle(track.X, track.Y, track.Width, track.Height, panel.WithAlpha((byte)(panel.A * progress)));
        // Hairline on the inner edge so the track reads as a panel, not a smear.
        var hairline = tokens.Border.WithAlpha((byte)(tokens.Border.A * progress));
        if (horizontal)
            ctx.DrawLine(track.X, track.Y + 0.5f, track.Right, track.Y + 0.5f, hairline, 1f);
        else
            ctx.DrawLine(track.X + 0.5f, track.Y, track.X + 0.5f, track.Bottom, hairline, 1f);

        if (!ButtonsVisible(track))
            return;
        PaintButton(ctx, DecrementButtonRect(track), _hoveredButton == 1, increment: false, tokens, progress);
        PaintButton(ctx, IncrementButtonRect(track), _hoveredButton == 2, increment: true, tokens, progress);
    }

    private void PaintButton(
        IDrawingContext ctx,
        Rectangle rect,
        bool hovered,
        bool increment,
        ThemeTokens tokens,
        float progress
    )
    {
        if (hovered)
        {
            // A flat Surface3 fill here collided with the track panel behind it (also Surface3, §M
            // #8), so the hovered stepper vanished at full hover. SubtleHoverFill (§3.6: Foreground
            // @10%) painted on top instead -- the framework's ghost-hover recipe for a chip on a
            // surface it doesn't own. BorderHover-as-fill (the alternative top-of-ladder press step)
            // was measured and rejected: it equals Surface3 exactly (a dead-invisible collision, the
            // very bug being fixed) in 11 of 12 light palettes, where SubtleHoverFill never collides.
            var fill = tokens.SubtleHoverFill;
            ctx.FillRectangle(rect.X, rect.Y, rect.Width, rect.Height, fill.WithAlpha((byte)(fill.A * progress)));
        }
        var kind = horizontal
            ? (increment ? IconKind.ChevronRight : IconKind.ChevronLeft)
            : (increment ? IconKind.ChevronDown : IconKind.ChevronUp);
        var glyph = hovered ? tokens.Foreground : tokens.ForegroundMuted;
        IconPainter.Stroke(
            ctx,
            kind,
            rect.X + (rect.Width - ArrowSize) / 2f,
            rect.Y + (rect.Height - ArrowSize) / 2f,
            ArrowSize,
            glyph.WithAlpha((byte)(glyph.A * progress))
        );
    }

    public Rectangle ThumbRect(Rectangle track, int offset, int contentSize, int viewportSize)
    {
        var effective = EffectiveTrack(track);
        int maxScroll = System.Math.Max(0, contentSize - viewportSize);
        int trackLen = horizontal ? effective.Width : effective.Height;
        int thumbLen = ThumbLength(trackLen, contentSize, viewportSize);
        int travel = trackLen - thumbLen;
        int pos = maxScroll > 0 && travel > 0 ? System.Math.Clamp((int)((double)offset / maxScroll * travel), 0, travel) : 0;
        // Clamp to the lane so hosts with a narrower track than StripWidth can't overflow,
        // then centre the pill in the lane with an even gap to both edges.
        int lane = horizontal ? track.Height : track.Width;
        int thickness = System.Math.Min(
            (int)System.MathF.Round(ThumbIdleWidth + (ThumbHoverWidth - ThumbIdleWidth) * HoverProgress),
            lane - EdgeInset
        );
        int laneInset = (lane - thickness) / 2;

        return horizontal
            ? new Rectangle(effective.X + pos, track.Y + laneInset, thumbLen, thickness)
            : new Rectangle(track.X + laneInset, effective.Y + pos, thickness, thumbLen);
    }

    // The thumb always travels between the stepper-button squares (when enabled),
    // so hovering changes only chrome and thickness — the thumb never jumps.
    private Rectangle EffectiveTrack(Rectangle track)
    {
        if (!ButtonsVisible(track))
            return track;
        int btn = ButtonLength(track);
        return horizontal
            ? new Rectangle(track.X + btn, track.Y, track.Width - btn * 2, track.Height)
            : new Rectangle(track.X, track.Y + btn, track.Width, track.Height - btn * 2);
    }

    private int ButtonLength(Rectangle track) => horizontal ? track.Height : track.Width;

    private bool ButtonsVisible(Rectangle track)
    {
        if (!showButtons)
            return false;
        int trackLen = horizontal ? track.Width : track.Height;
        return trackLen >= ButtonLength(track) * 2 + MinThumbLength + 8;
    }

    private Rectangle DecrementButtonRect(Rectangle track)
    {
        int btn = ButtonLength(track);
        return horizontal
            ? new Rectangle(track.X, track.Y, btn, track.Height)
            : new Rectangle(track.X, track.Y, track.Width, btn);
    }

    private Rectangle IncrementButtonRect(Rectangle track)
    {
        int btn = ButtonLength(track);
        return horizontal
            ? new Rectangle(track.Right - btn, track.Y, btn, track.Height)
            : new Rectangle(track.X, track.Bottom - btn, track.Width, btn);
    }

    private static int ThumbLength(int trackLen, int contentSize, int viewportSize) =>
        System.Math.Clamp(
            (int)((double)trackLen * viewportSize / System.Math.Max(1, contentSize)),
            MinThumbLength,
            System.Math.Max(MinThumbLength, trackLen)
        );

    private static bool Contains(Rectangle r, int x, int y) => x >= r.X && x < r.Right && y >= r.Y && y < r.Bottom;

    private Color ThumbColor(ThemeTokens tokens)
    {
        // Subtle accent: neutral nudged toward the live primary — enough accent
        // identity without the web template's full-vibrancy 60% primary fill.
        var idle = Color.Lerp(tokens.ForegroundMuted, tokens.Primary.Base, 0.30f);
        var active = Color.Lerp(tokens.ForegroundMuted, tokens.Primary.Base, 0.45f);
        float p = HoverProgress;
        var blend = Color.Lerp(idle, active, p);
        byte alpha = IsDragging ? (byte)255 : (byte)System.MathF.Round(150 + (220 - 150) * p);
        return new Color(blend.R, blend.G, blend.B, alpha);
    }
}
