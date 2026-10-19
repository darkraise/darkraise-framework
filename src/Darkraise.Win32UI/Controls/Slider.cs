namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

public class Slider : Control
{
    public Slider()
    {
        Cursor = CursorType.Hand;
        Focusable = true;
        UsesBoxModel = true;
    }

    private double _value;
    private double? _preDragValue;
    private Orientation _orientation;
    private const int TrackHeight = 4;
    private const int ThumbDiameter = 16;
    private const int ThumbRadius = ThumbDiameter / 2;

    [ThemeExempt(
        "thumb-glyph geometry: the 2px corner rounding on the 12px rotated-square Diamond thumb "
            + "(range-pickers.md:48 defines Diamond as a shape variant with no token'd radius) — RadiusSm would "
            + "blunt the diamond into a blob"
    )]
    private const float DiamondCornerRadius = 2f;
    private const int ThumbStroke = 1;
    private const int ThumbInset = ThumbRadius + ThumbStroke / 2;

    /// <summary>Step-dot diameter — pinned to <see cref="TrackHeight"/> itself so a dot fills the
    /// full 4px rail band (rather than introducing an independent size literal).</summary>
    private const float StepDotDiameter = TrackHeight;

    /// <summary>Above this many reachable step values, <see cref="TickFractions"/> renders nothing —
    /// a 0-100 slider with <see cref="Step"/> 0.1 would otherwise want 1001 dots crammed into one
    /// 4px rail.</summary>
    private const int MaxStepDots = 60;

    /// <summary>Absorbs float round-off in <c>range / Step</c> (e.g. 100/0.1 landing a hair under
    /// 1000) so <see cref="TickFractions"/> doesn't silently drop the last reachable step.</summary>
    private const double TickEpsilon = 1e-9;

    private const int DefaultLength = 200;
    private const int MinLengthHorizontal = 120;
    private const int MinLengthVertical = 96;

    private const int VkLeft = 0x25;
    private const int VkUp = 0x26;
    private const int VkRight = 0x27;
    private const int VkDown = 0x28;
    private const int VkPageUp = 0x21;
    private const int VkPageDown = 0x22;
    private const int VkEnd = 0x23;
    private const int VkHome = 0x24;
    private const int VkEscape = 0x1B;
    private const int VkShift = 0x10;

    public double Value
    {
        get => _value;
        set
        {
            var clamped = Math.Clamp(value, Min, Max);
            if (clamped == _value)
                return;
            _value = clamped;
            ValueChanged?.Invoke(_value);
            Invalidate();
        }
    }

    public double Min { get; set; }
    public double Max { get; set; } = 100;
    public double Step { get; set; } = 1;
    public SliderThumbShape ThumbShape { get; set; } = SliderThumbShape.Circle;

    private double? _fillOrigin;

    /// <summary>
    /// Where the accent fill starts. Null (the default) fills from <see cref="Min"/> to the thumb, as a
    /// one-sided slider should. A two-sided value — an exposure offset, a balance — sets this to its
    /// neutral value so the fill grows from there towards the thumb on either side, and an untouched
    /// slider shows no fill at all. Clamped into [Min, Max] when painted.
    /// </summary>
    public double? FillOrigin
    {
        get => _fillOrigin;
        set
        {
            if (_fillOrigin == value)
                return;
            _fillOrigin = value;
            Invalidate();
        }
    }

    /// <summary>The fill's start as a 0..1 fraction of the track.</summary>
    private float OriginFraction(double range) =>
        _fillOrigin is { } origin && range > 0 ? (float)((Math.Clamp(origin, Min, Max) - Min) / range) : 0f;

    private IReadOnlyList<GradientStop>? _trackStops;
    private GradientStop[]? _trackStopArray;

    /// <summary>
    /// Paints the track as one gradient through these stops (positions 0..1, Min to Max) instead of the rail and the
    /// accent fill, for a scale whose colours say what the value means (temperature, tint, a tone ramp). Null (the
    /// default) keeps the rail and the fill. The stops are copied when set, so editing the list afterwards changes
    /// nothing, and assigning the same list again is ignored: assign a new list to change the track.
    /// </summary>
    public IReadOnlyList<GradientStop>? TrackStops
    {
        get => _trackStops;
        set
        {
            if (ReferenceEquals(_trackStops, value))
                return;
            _trackStops = value;
            _trackStopArray = value is { Count: > 0 } ? [.. value] : null;
            Invalidate();
        }
    }

    private bool _showOriginNotch;

    /// <summary>
    /// Marks <see cref="FillOrigin"/> on the track with a 1 × 10 px notch, so a two-sided slider shows where neutral
    /// is even when the thumb is elsewhere. Has no effect while <see cref="FillOrigin"/> is null.
    /// </summary>
    public bool ShowOriginNotch
    {
        get => _showOriginNotch;
        set
        {
            if (_showOriginNotch == value)
                return;
            _showOriginNotch = value;
            Invalidate();
        }
    }

    private const float NotchLength = 10f;

    /// <summary>range-pickers.md:44 — vertical is "identical anatomy rotated 90°, fill grows upward";
    /// the axis-parameterized painter and hit-mapper below share the single implementation. Keyboard
    /// stepping is orientation-independent (Up/Right always +Step — the pinned 4.5b table).</summary>
    public Orientation Orientation
    {
        get => _orientation;
        set
        {
            if (_orientation == value)
                return;
            _orientation = value;
            Invalidate();
            RequestHostLayout();
        }
    }

    public event Action<double>? ValueChanged;

    /// <summary>
    /// A drag ended with a release, carrying the final value. Callers driving an interactive session —
    /// an adjustment scrub, a transform — commit here, so one drag is one history entry.
    ///
    /// <para>Deliberately silent on a release that ended no drag, and on the Escape path: see
    /// <see cref="DragCancelled"/>.</para>
    /// </summary>
    public event Action<double>? DragCompleted;

    /// <summary>
    /// A drag ended with Escape. <see cref="Value"/> has already been restored to its pre-drag value and
    /// <see cref="ValueChanged"/> has already fired with it. A caller driving an interactive session must
    /// roll back here rather than commit — without this event it could not tell an abandoned drag from a
    /// finished one, and would hold its session open indefinitely.
    /// </summary>
    public event Action? DragCancelled;

    private bool _showValueTooltip;

    /// <summary>
    /// When true, a floating value bubble is painted over the thumb while dragging
    /// (<see cref="Control.IsPressed"/>) or while keyboard focus is visible
    /// (<see cref="Control.IsFocusVisible"/> — arrow/Home/End/PageUp/PageDown changes only take
    /// effect while focus is visible, so gating on that flag alone already scopes the bubble to
    /// keyboard-driven changes without a separate fade timer). Off by default: turning it on
    /// reserves extra cross-axis space in <see cref="MeasureOverride"/> so the bubble always
    /// fits inside this control's own box — an ancestor with <c>ClipChildren</c> would otherwise
    /// clip a bubble painted above/beside the box. Leaving it off costs nothing — measure is
    /// byte-identical to a slider with no tooltip support.
    /// </summary>
    public bool ShowValueTooltip
    {
        get => _showValueTooltip;
        set
        {
            if (_showValueTooltip == value)
                return;
            _showValueTooltip = value;
            Invalidate();
            RequestHostLayout();
        }
    }

    /// <summary>
    /// Formats the value shown in the bubble when <see cref="ShowValueTooltip"/> is on, and every
    /// ruler label when <see cref="ShowTickLabels"/> is on (<see cref="RulerLabelEntries"/> calls the
    /// same <see cref="FormatValue(double)"/> path). Null (the default) shows the value rounded to at
    /// most two decimal places (e.g. <c>50</c>, <c>33.5</c>).
    /// </summary>
    public Func<double, string>? ValueFormat { get; set; }

    protected override BoxStyle ComputeBoxStyle() => new BoxStyle();

    // range-pickers.md: "1px BorderFocus outline plus the 3px 25%-alpha accent halo drawn around
    // the thumb circle only, not the whole row" (DR-10) — painted here around the thumb instead of
    // through BoxStyle.FocusRing, which would ring the entire track row. OnPaintForeground runs
    // after the child clip is released, so the outside halo isn't clipped.
    protected internal override void OnPaintForeground(IDrawingContext ctx, Layout.Rectangle contentArea)
    {
        base.OnPaintForeground(ctx, contentArea);

        var (cx, cy) = ThumbCenter(contentArea);

        if (IsFocusVisible)
        {
            var ring = FocusRing.Default(Tokens);
            VisualTreeRenderer.PaintFocusRingAt(
                ctx,
                cx - ThumbRadius,
                cy - ThumbRadius,
                ThumbDiameter,
                ThumbDiameter,
                new CornerRadius(ThumbRadius),
                ring,
                ring.Width
            );
        }

        if (ShowValueTooltip && (IsPressed || IsFocusVisible))
            PaintValueBubble(ctx, cx, cy);
    }

    /// <summary>Thumb center in <paramref name="contentArea"/> space — the same fraction math
    /// <see cref="PaintTrackAndThumbHorizontal"/>/<see cref="PaintTrackAndThumbVertical"/> use to
    /// place the thumb, shared here by the focus ring and the value-tooltip bubble (both painted
    /// in <see cref="OnPaintForeground"/>, after the content clip is released).</summary>
    private (float X, float Y) ThumbCenter(Layout.Rectangle contentArea)
    {
        var range = Max - Min;
        var fraction = range > 0 ? (float)((_value - Min) / range) : 0f;
        if (Orientation == Orientation.Vertical)
        {
            var trackTop = contentArea.Y + ThumbInset;
            var trackBottom = contentArea.Y + contentArea.Height - ThumbInset;
            var cy = trackBottom - MathF.Max(trackBottom - trackTop, 0f) * fraction;
            var cx = contentArea.X + contentArea.Width / 2f;
            return (cx, cy);
        }
        else
        {
            var trackLeft = contentArea.X + ThumbInset;
            var trackRight = contentArea.X + contentArea.Width - ThumbInset;
            var cx = trackLeft + MathF.Max(trackRight - trackLeft, 0f) * fraction;
            var cy = contentArea.Y + contentArea.Height / 2f;
            return (cx, cy);
        }
    }

    /// <summary>
    /// Bubble content height — one line of <see cref="ThemeTokens.FontSizeSm"/> text plus
    /// <see cref="ThemeTokens.SpacingXs"/> padding top and bottom. Independent of the bubble text
    /// itself (unlike its width), so <see cref="MeasureOverride"/> can reserve room for it without
    /// a live <see cref="IDrawingContext"/> or knowing the formatted value in advance.
    /// </summary>
    private static float TooltipBubbleHeight => Tokens.FontSizeSm + 2 * Tokens.SpacingXs;

    /// <summary>Breathing room between the thumb's edge and the bubble's nearest edge.</summary>
    private static float TooltipGap => Tokens.SpacingXs;

    /// <summary>
    /// Extra HEIGHT <see cref="MeasureOverride"/> adds for <see cref="Orientation.Horizontal"/> when
    /// <see cref="ShowValueTooltip"/> is on. The bubble sits directly above the thumb there
    /// (<see cref="PaintValueBubble"/>), so only its own height needs reserving — its width grows
    /// sideways from the thumb's X, which this axis doesn't constrain. <see cref="OnPaintContent"/>
    /// is untouched, so the thumb stays dead-centered in whatever height <see cref="MeasureOverride"/>
    /// returns — doubling the reservation (rather than adding it once) is what guarantees a full
    /// <see cref="TooltipBubbleHeight"/> of room actually lands above the thumb, not split evenly
    /// above and below, without having to also shift where the track paints.
    /// </summary>
    private static int HorizontalTooltipReserve => (int)MathF.Ceiling(2 * (TooltipBubbleHeight + TooltipGap));

    /// <summary>
    /// Extra WIDTH <see cref="MeasureOverride"/> adds for <see cref="Orientation.Vertical"/> when
    /// <see cref="ShowValueTooltip"/> is on. Unlike the horizontal case, <see cref="PaintValueBubble"/>
    /// offsets the bubble SIDEWAYS from the thumb (<c>thumbCx + ThumbRadius + TooltipGap</c>), so what
    /// must fit on this axis is the bubble's own WIDTH — which depends on the formatted text, unlike
    /// <see cref="TooltipBubbleHeight"/> — plus that <see cref="ThumbRadius"/>/<see cref="TooltipGap"/>
    /// offset. Measured from the worst case of <see cref="Min"/>/<see cref="Max"/> (the widest text this
    /// slider can ever show, not just whatever <see cref="Value"/> happens to be at measure time) via
    /// the ctx-less <see cref="ThemeRenderer.MeasureText(string, float?, int, float, bool, bool)"/> overload,
    /// which exists precisely for measuring outside the paint pass — <see cref="MeasureOverride"/> has
    /// no live <see cref="IDrawingContext"/> to measure through. Doubled for the same dead-centering
    /// reason <see cref="HorizontalTooltipReserve"/> is.
    /// </summary>
    private int VerticalTooltipReserve
    {
        get
        {
            var minWidth = ThemeRenderer.MeasureText(FormatValue(Min), Tokens.FontSizeSm).Width;
            var maxWidth = ThemeRenderer.MeasureText(FormatValue(Max), Tokens.FontSizeSm).Width;
            var bubbleWidth = MathF.Max(minWidth, maxWidth) + 2 * Tokens.SpacingSm;
            return (int)MathF.Ceiling(2 * (bubbleWidth + ThumbRadius + TooltipGap));
        }
    }

    private bool _showStepDots;

    /// <summary>
    /// When true, small dots are painted directly on the 4px rail at every INTERIOR reachable
    /// <see cref="Step"/> value between <see cref="Min"/> and <see cref="Max"/> (see
    /// <see cref="TickFractions"/>); the track endpoints never carry dots — a dot sitting on the
    /// rail's own rounded end cap reads as a smudge, not a step marker. Interior dots are
    /// colour-split at the current value: <c>Primary.Foreground</c> over the filled segment and
    /// <c>ForegroundMuted</c> over the rest. Purely decorative — dots sit IN the existing 4px
    /// track and, unlike <see cref="ShowValueTooltip"/>, never change <see cref="MeasureOverride"/>.
    /// Off by default.
    /// </summary>
    public bool ShowStepDots
    {
        get => _showStepDots;
        set
        {
            if (_showStepDots == value)
                return;
            _showStepDots = value;
            Invalidate();
        }
    }

    private bool _showTicks;

    /// <summary>
    /// When true, small tick marks are painted OUTSIDE the rail at every reachable <see cref="Step"/>
    /// value (the same <see cref="TickFractions"/> fractions <see cref="ShowStepDots"/> consumes) —
    /// below the rail for <see cref="Orientation.Horizontal"/>, to the right of it for
    /// <see cref="Orientation.Vertical"/> (range-pickers.md's "rotated 90°" anatomy, the same axis
    /// split <see cref="ShowValueTooltip"/> uses). Unlike <see cref="ShowStepDots"/> (painted IN the
    /// existing 4px rail, no measure impact), a ruler mark needs its OWN strip of room outside the
    /// control's core box, so <see cref="MeasureOverride"/> reserves extra cross-axis space while
    /// this (or <see cref="ShowTickLabels"/>) is on. Off by default: measure stays byte-identical to
    /// a slider with no ruler.
    /// </summary>
    public bool ShowTicks
    {
        get => _showTicks;
        set
        {
            if (_showTicks == value)
                return;
            _showTicks = value;
            Invalidate();
            RequestHostLayout();
        }
    }

    private bool _showTickLabels;

    /// <summary>
    /// When true, text labels paint alongside the ruler strip (see <see cref="ShowTicks"/> for its
    /// placement): <see cref="Min"/> and <see cref="Max"/> ALWAYS label the track's two ends, plus as
    /// many of the interior <see cref="TickFractions"/> step values as fit without crowding —
    /// <see cref="RulerLabelEntries"/> thins them by the widest interior label's own measured width
    /// rather than rendering one label per reachable step on a dense slider. Independent of
    /// <see cref="ShowTicks"/> — labels can render with or without the tick marks themselves. Off by
    /// default: measure stays byte-identical to a slider with no ruler.
    /// </summary>
    public bool ShowTickLabels
    {
        get => _showTickLabels;
        set
        {
            if (_showTickLabels == value)
                return;
            _showTickLabels = value;
            Invalidate();
            RequestHostLayout();
        }
    }

    /// <summary>Perpendicular length of each ruler tick mark, flush against the rail's outer edge —
    /// reuses <see cref="ThemeTokens.SpacingXs"/> rather than introducing an independent geometry
    /// literal.</summary>
    private static float TickMarkLength => Tokens.SpacingXs;

    /// <summary>Gap between the ruler strip's tick marks (or the rail itself, when <see
    /// cref="ShowTicks"/> is off) and its text labels.</summary>
    private static float TickLabelGap => Tokens.SpacingXs;

    /// <summary>
    /// The ONE line-height source for a ruler label at <see cref="ThemeTokens.FontSizeSm"/> —
    /// consumed by both paint rects (<see cref="PaintRulerHorizontal"/>, <see cref="PaintRulerVertical"/>)
    /// and both reserves (<see cref="HorizontalRulerReserve"/>, <see cref="AlongTrackLabelExtent"/> for
    /// <see cref="Orientation.Vertical"/>) so none of the four can drift apart. All four previously used
    /// the bare <see cref="ThemeTokens.FontSizeSm"/> constant directly — a FONT SIZE, not the LINE HEIGHT
    /// DirectWrite actually lays a run out at (ascent + descent + line gap, always taller than the em
    /// size) — so a paint rect exactly <see cref="ThemeTokens.FontSizeSm"/> tall clipped descenders on
    /// glyphs like "g"/"y" (the Direct2D backend always draws text with the clip-to-layout-box option
    /// set). The placeholder text measured is irrelevant to the result — a single-line layout's height
    /// depends only on the font/size, not the glyphs drawn — so any non-empty string works.
    /// <paramref name="ctx"/> mirrors <see cref="AlongTrackLabelExtent"/>'s null-ctx convention: paint
    /// has a live context to measure through; <see cref="MeasureOverride"/> (and this control's own
    /// reserve properties) do not, so they fall back to the ctx-less
    /// <see cref="ThemeRenderer.MeasureText(string, float?, int, float, bool, bool)"/> overload — a process-wide
    /// DirectWrite singleton (the <c>Field</c> auto-width precedent) that lazily creates its own
    /// factories on first use, so it needs no window or live device and is safe to call from headless
    /// layout.
    /// </summary>
    private static float TickLabelLineHeight(IDrawingContext? ctx) =>
        ctx is not null
            ? ThemeRenderer.MeasureText(ctx, "0", Tokens.FontSizeSm).Height
            : ThemeRenderer.MeasureText("0", Tokens.FontSizeSm).Height;

    /// <summary>
    /// Extra HEIGHT <see cref="MeasureOverride"/> adds for <see cref="Orientation.Horizontal"/> when
    /// <see cref="ShowTicks"/> and/or <see cref="ShowTickLabels"/> are on — the ruler strip sits
    /// directly below the rail. Height-only, unlike <see cref="VerticalRulerReserve"/>: labels lay
    /// out ALONG the same horizontal axis as the rail, so their text WIDTH never enters this axis,
    /// only the label's <see cref="TickLabelLineHeight(IDrawingContext?)"/> does. Doubled for the same dead-centering
    /// reason <see cref="HorizontalTooltipReserve"/> is — <see cref="OnPaintContent"/> still centers
    /// the rail at <c>h/2</c>, so only half of a single reservation would actually land below it.
    /// </summary>
    private int HorizontalRulerReserve
    {
        get
        {
            float strip = 0f;
            if (ShowTicks)
                strip += TickMarkLength;
            if (ShowTickLabels)
                strip += TickLabelGap + TickLabelLineHeight(null);
            return (int)MathF.Ceiling(2 * strip);
        }
    }

    /// <summary>
    /// Extra WIDTH <see cref="MeasureOverride"/> adds for <see cref="Orientation.Vertical"/> when
    /// <see cref="ShowTicks"/> and/or <see cref="ShowTickLabels"/> are on — the ruler strip sits to
    /// the RIGHT of the rail. Unlike <see cref="HorizontalRulerReserve"/>, label WIDTH does enter
    /// this axis. UNLIKE <see cref="VerticalTooltipReserve"/> (which only ever shows ONE value at a
    /// time, so Min/Max are a safe worst case), the ruler paints its WHOLE rendered label set into
    /// this strip at once — an interior label can measure wider than either endpoint (e.g. "87.5" at
    /// Step 12.5 is wider than "100"), and reserving only for Min/Max would let it paint past the
    /// box and get clipped by an ancestor's <c>ClipChildren</c>. So this re-derives the ACTUAL
    /// rendered label set via <see cref="RulerLabelEntries"/> (passing <paramref
    /// name="resolvedHeight"/>'s track length, so the same thinning/collision rules that decide what
    /// paints also decide what gets reserved for) and measures the widest of THOSE. Doubled for the
    /// same reason <see cref="HorizontalRulerReserve"/> is.
    /// </summary>
    private int VerticalRulerReserve(int resolvedHeight)
    {
        float strip = 0f;
        if (ShowTicks)
            strip += TickMarkLength;
        if (ShowTickLabels)
        {
            var trackLength = MathF.Max(resolvedHeight - 2 * ThumbInset, 0f);
            var widest = 0f;
            foreach (var (_, text) in RulerLabelEntries(null, trackLength))
                widest = MathF.Max(widest, ThemeRenderer.MeasureText(text, Tokens.FontSizeSm).Width);
            strip += TickLabelGap + widest;
        }
        return (int)MathF.Ceiling(2 * strip);
    }

    private string FormatValue() => FormatValue(_value);

    private string FormatValue(double value) =>
        ValueFormat?.Invoke(value) ?? value.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>
    /// Paints the floating value bubble anchored at the thumb centre: above the thumb for
    /// <see cref="Orientation.Horizontal"/> (the room <see cref="MeasureOverride"/> reserves as
    /// extra height), beside it for <see cref="Orientation.Vertical"/> (reserved as extra width —
    /// range-pickers.md's "rotated 90°" anatomy applied to the tooltip too).
    /// </summary>
    private void PaintValueBubble(IDrawingContext ctx, float thumbCx, float thumbCy)
    {
        SliderPainter.PaintBubble(
            ctx,
            FormatValue(),
            thumbCx,
            thumbCy,
            Orientation == Orientation.Vertical,
            ThumbRadius,
            Tokens.Foreground,
            1f
        );
    }

    protected internal override void OnPaintContent(IDrawingContext ctx, Layout.Rectangle contentArea)
    {
        if (Orientation == Orientation.Vertical)
            PaintTrackAndThumbVertical(ctx, contentArea.X, contentArea.Y, contentArea.Width, contentArea.Height);
        else
            PaintTrackAndThumbHorizontal(ctx, contentArea.X, contentArea.Y, contentArea.Width, contentArea.Height);
    }

    internal void PaintContentForTest(IDrawingContext ctx, Layout.Rectangle contentArea) => OnPaintContent(ctx, contentArea);

    // The rail is the host's visible step, the same step an overlay hover fill takes. A recessed SurfaceSunken
    // groove vanishes in dark mode: on the Neutral page it is 1.05:1 against Background, and on a Sidebar it is the
    // host's own colour.
    private Color TrackColor => Tokens.HoverStepFor(HostSurface);

    private void PaintTrackAndThumbHorizontal(IDrawingContext ctx, float ox, float oy, float w, float h)
    {
        // Track — centered vertically; pixel-snap the rail's Y so the 4px band doesn't straddle
        // half-pixels and blur (range-pickers.md D2D notes).
        var trackY = MathF.Round(oy + (h - TrackHeight) / 2f);
        var trackLeft = ox + ThumbInset;
        var trackRight = ox + w - ThumbInset;
        var trackWidth = trackRight - trackLeft;
        var trackRadius = TrackHeight / 2f;

        var range = Max - Min;
        var fraction = range > 0 ? (float)((_value - Min) / range) : 0f;

        if (_trackStopArray is { } stops)
        {
            // The gradient IS the track's meaning, so it replaces both the rail and the accent fill.
            ctx.FillRoundedRectGradient(
                trackLeft,
                trackY,
                trackWidth,
                TrackHeight,
                new CornerRadius(trackRadius),
                new LinearGradient((0f, 0.5f), (1f, 0.5f), stops)
            );
            PaintStopsHairline(ctx, trackLeft, trackY, trackWidth, TrackHeight, trackRadius);
        }
        else
        {
            SliderPainter.FillRail(ctx, trackLeft, trackY, trackWidth, TrackHeight, TrackColor);

            // Fill spans origin..thumb (origin = Min unless FillOrigin is set). Round only an end that sits
            // on the track's own end; the thumb covers the other seam, and a mid-track origin is square.
            if (trackWidth > 0)
            {
                var originFraction = OriginFraction(range);
                var from = MathF.Min(originFraction, fraction);
                var to = MathF.Max(originFraction, fraction);
                var fillX = trackLeft + trackWidth * from;
                var fillW = trackWidth * (to - from);
                if (fillW > 0)
                    ctx.FillRoundedRectSides(
                        fillX,
                        trackY,
                        fillW,
                        TrackHeight,
                        trackRadius,
                        Tokens.Primary.Base,
                        roundLeft: from <= 0f,
                        roundRight: to >= 1f && _fillOrigin is not null
                    );
            }
        }

        if (ShowStepDots)
            PaintStepDotsHorizontal(ctx, trackLeft, trackY, trackWidth, fraction, OriginFraction(range));

        if (ShowTicks || ShowTickLabels)
            PaintRulerHorizontal(ctx, trackLeft, trackWidth, trackY);

        if (_showOriginNotch && _fillOrigin is not null && trackWidth > 0)
            ctx.FillRectangle(
                MathF.Round(trackLeft + trackWidth * OriginFraction(range)),
                MathF.Round(oy + (h - NotchLength) / 2f),
                1f,
                NotchLength,
                Tokens.BorderHover
            );

        var thumbCenterX = trackLeft + (trackWidth > 0 ? trackWidth * fraction : 0f);
        var thumbCenterY = oy + h / 2f;

        PaintThumb(ctx, thumbCenterX, thumbCenterY, ThumbColors());
    }

    private void PaintTrackAndThumbVertical(IDrawingContext ctx, float ox, float oy, float w, float h)
    {
        // Track — centered horizontally; pixel-snap the rail's X (the vertical counterpart of the
        // horizontal Y-snap above).
        var trackX = MathF.Round(ox + (w - TrackHeight) / 2f);
        var trackTop = oy + ThumbInset;
        var trackBottom = oy + h - ThumbInset;
        var trackLength = trackBottom - trackTop;
        var trackRadius = TrackHeight / 2f;

        var range = Max - Min;
        var fraction = range > 0 ? (float)((_value - Min) / range) : 0f;

        if (_trackStopArray is { } stops)
        {
            // Bottom is Min, so the gradient runs upward.
            ctx.FillRoundedRectGradient(
                trackX,
                trackTop,
                TrackHeight,
                trackLength,
                new CornerRadius(trackRadius),
                new LinearGradient((0.5f, 1f), (0.5f, 0f), stops)
            );
            PaintStopsHairline(ctx, trackX, trackTop, TrackHeight, trackLength, trackRadius);
        }
        else
        {
            SliderPainter.FillRail(ctx, trackX, trackTop, TrackHeight, trackLength, TrackColor);

            // Fill spans origin..thumb, measured up from the bottom (bottom = Min).
            if (trackLength > 0)
            {
                var originFraction = OriginFraction(range);
                var from = MathF.Min(originFraction, fraction);
                var to = MathF.Max(originFraction, fraction);
                var fillH = trackLength * (to - from);
                if (fillH > 0)
                    ctx.FillRoundedRectTopBottom(
                        trackX,
                        trackBottom - trackLength * to,
                        TrackHeight,
                        fillH,
                        trackRadius,
                        Tokens.Primary.Base,
                        roundTop: to >= 1f && _fillOrigin is not null,
                        roundBottom: from <= 0f
                    );
            }
        }

        if (ShowStepDots)
            PaintStepDotsVertical(ctx, trackX, trackBottom, trackLength, fraction, OriginFraction(range));

        if (ShowTicks || ShowTickLabels)
            PaintRulerVertical(ctx, trackX, trackBottom, trackLength);

        if (_showOriginNotch && _fillOrigin is not null && trackLength > 0)
            ctx.FillRectangle(
                MathF.Round(ox + (w - NotchLength) / 2f),
                MathF.Round(trackBottom - trackLength * OriginFraction(range)),
                NotchLength,
                1f,
                Tokens.BorderHover
            );

        var thumbCenterY = trackBottom - (trackLength > 0 ? trackLength * fraction : 0f);
        var thumbCenterX = ox + w / 2f;

        PaintThumb(ctx, thumbCenterX, thumbCenterY, ThumbColors());
    }

    // The rail needs no border because its host-step fill always clears 3:1 against the host. A ramp may end on the
    // host's own colour (white on a light surface), so a stops track is ringed instead. DrawRoundedRect strokes inside
    // its bounds, so the bounds grow by one pixel to put the ring just outside the gradient.
    private static void PaintStopsHairline(IDrawingContext ctx, float x, float y, float w, float h, float radius) =>
        ctx.DrawRoundedRect(x - 1f, y - 1f, w + 2f, h + 2f, radius + 1f, Tokens.BorderSubtle, 1f);

    /// <summary>range-pickers.md States table (DR-9 absorbed): thumb stroke is <c>Border</c> in every
    /// interactive state and drops to <c>BorderSubtle</c> only when disabled — fill itself is left to
    /// the ordinary Rest/Hover/Pressed ladder, since a disabled control never carries IsHovered/IsPressed
    /// (G3: the renderer's opacity layer is the only disabled treatment for fills).</summary>
    private (Color Fill, Color Border) ThumbColors()
    {
        var fill =
            IsPressed ? Tokens.Primary.Pressed
            : IsHovered ? Tokens.Primary.Hover
            : Tokens.Primary.Base;
        var border = Enabled ? Tokens.Border : Tokens.BorderSubtle;
        return (fill, border);
    }

    private void PaintThumb(IDrawingContext ctx, float cx, float cy, (Color Fill, Color Border) colors) =>
        PaintThumb(ctx, cx, cy, colors.Fill, colors.Border);

    private void PaintThumb(IDrawingContext ctx, float cx, float cy, Color fill, Color border)
    {
        switch (ThumbShape)
        {
            case SliderThumbShape.Circle:
            {
                SliderPainter.PaintDisc(ctx, cx, cy, ThumbDiameter, ThumbStroke, fill, border);
                break;
            }

            case SliderThumbShape.RoundedRect:
            {
                const float tw = 20f,
                    th = 14f,
                    r = 4f;
                float x = cx - tw / 2f;
                float y = cy - th / 2f;
                ctx.FillRoundedRectWithBorder(x, y, tw, th, r, fill, border, ThumbStroke);
                break;
            }

            case SliderThumbShape.Square:
            {
                const float s = 14f,
                    r = 2f;
                float x = cx - s / 2f;
                float y = cy - s / 2f;
                ctx.FillRoundedRectWithBorder(x, y, s, s, r, fill, border, ThumbStroke);
                break;
            }

            case SliderThumbShape.Diamond:
            {
                const float s = 12f;

                // #12/DR-8 fix: pivot about the thumb's WORLD-space center via TransformPoint —
                // transforms post-multiply onto the CURRENT transform (which already carries every
                // ancestor Translate/Scale/Rotate the renderer applied to reach this paint call), so
                // Translate(-w) → Rotate → Translate(+w) rotates the diamond in place regardless of
                // where — or under what ancestor effect — this control sits. The old ResetTransform +
                // manual `ax/ay` parent-chain walk only summed layout X/Y and went blind the moment a
                // real transform (Transition, Animate, a scaled ancestor) was in play.
                var (wx, wy) = ctx.TransformPoint(cx, cy);
                var state = ctx.SaveState();
                ctx.Translate(-wx, -wy);
                ctx.Rotate(45f);
                ctx.Translate(wx, wy);
                ctx.FillRoundedRectWithBorder(cx - s / 2f, cy - s / 2f, s, s, DiamondCornerRadius, fill, border, ThumbStroke);
                ctx.RestoreState(state);
                break;
            }

            case SliderThumbShape.Line:
            {
                const float tw = 6f,
                    th = 20f,
                    r = 3f;
                float x = cx - tw / 2f;
                float y = cy - th / 2f;
                ctx.FillRoundedRectWithBorder(x, y, tw, th, r, fill, border, ThumbStroke);
                break;
            }
        }
    }

    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        base.OnMouseDown(button, x, y);
        if (button == MouseButton.Left && Enabled)
        {
            _preDragValue = _value; // range-pickers.md:90-91 — Esc during this drag restores this
            if (IsVisualNode)
                (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.Capture(this);
            else
                NativeMethods.SetCapture(Handle);
            UpdateValueFromPoint(x, y);
        }
        InvalidateBoxStyle();
    }

    protected internal override void OnMouseMove(int x, int y)
    {
        base.OnMouseMove(x, y);
        if (IsPressed && Enabled)
            UpdateValueFromPoint(x, y);
    }

    protected internal override void OnMouseUp(MouseButton button, int x, int y)
    {
        base.OnMouseUp(button, x, y);
        if (button == MouseButton.Left)
        {
            // Read before clearing: _preDragValue being non-null is the only record that a drag began,
            // and a release that ended no drag must not look like a completed gesture.
            bool wasDragging = _preDragValue is not null;
            _preDragValue = null;
            if (IsVisualNode)
                (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.ReleaseCapture();
            else
                NativeMethods.ReleaseCapture();
            if (wasDragging)
                DragCompleted?.Invoke(_value);
        }
        InvalidateBoxStyle();
    }

    /// <summary>
    /// <c>WM_CAPTURECHANGED</c> — capture was taken by something else (alt-tab, a popup opening
    /// over this slider) while a drag was in progress. Without this handler, an interrupted drag
    /// left <see cref="_preDragValue"/> set forever: no further <see cref="OnMouseMove"/> or
    /// <see cref="OnMouseUp"/> for that button press can ever reach a control that no longer holds
    /// capture, so neither <see cref="DragCompleted"/> nor <see cref="DragCancelled"/> would
    /// otherwise fire. Never releases capture itself — by the time this message arrives capture
    /// already belongs to whoever just took it, and calling <c>ReleaseCapture</c> here would tear
    /// that new capture away instead of the drag this control lost.
    /// </summary>
    internal override IntPtr HandleMessage(uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (msg == NativeConstants.WM_CAPTURECHANGED)
        {
            CancelInterruptedDrag(releaseCapture: false);
            return IntPtr.Zero;
        }
        return base.HandleMessage(msg, wParam, lParam);
    }

    /// <summary>
    /// <see cref="Control.Enabled"/> flipping to <c>false</c> mid-drag: <see cref="OnMouseMove"/> already
    /// gates on <see cref="Control.Enabled"/>, so this control can no longer update
    /// <see cref="Value"/> from further pointer input, yet it still HOLDS capture — unlike the
    /// <c>WM_CAPTURECHANGED</c> case above, nothing has taken it away, so every mouse event in the
    /// window would otherwise keep routing to this now-disabled slider forever.
    /// </summary>
    protected override void OnDisabled()
    {
        base.OnDisabled();
        CancelInterruptedDrag(releaseCapture: true);
    }

    /// <summary>
    /// Disposal mid-drag — same reasoning as <see cref="OnDisabled"/>: this control still owns
    /// capture and must give it up before it goes away, or every subsequent mouse event in the
    /// window routes to a control that no longer exists.
    /// </summary>
    protected override void OnDisposing()
    {
        CancelInterruptedDrag(releaseCapture: true);
        base.OnDisposing();
    }

    /// <summary>
    /// Shared ending for a drag interrupted by something other than a normal release or Escape
    /// (<see cref="OnMouseUp"/> and the Escape branch of <see cref="OnKeyDown(int,bool)"/> each stay
    /// on their own separate, pre-existing paths). Mirrors Escape exactly: <see cref="Value"/> rolls
    /// back to the pre-drag value and <see cref="DragCancelled"/> fires exactly once — both gated on
    /// the same <c>_preDragValue is not null</c> record every drag-ending path already reads (see the
    /// comment in <see cref="OnMouseUp"/>) — so calling this after the drag already ended by any path,
    /// including a second time for the same interruption, is always a safe no-op, and a real mouse-up
    /// delivered afterward finds <see cref="_preDragValue"/> already null and cannot fire
    /// <see cref="DragCompleted"/> for a drag this method already cancelled.
    /// </summary>
    private void CancelInterruptedDrag(bool releaseCapture)
    {
        if (_preDragValue is not { } preDrag)
            return;
        _preDragValue = null;
        if (releaseCapture)
        {
            if (IsVisualNode)
                (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.ReleaseCapture();
            else
                NativeMethods.ReleaseCapture();
        }
        Value = preDrag;
        IsPressed = false;
        InvalidateBoxStyle();
        DragCancelled?.Invoke();
    }

    protected internal override void OnMouseEnter()
    {
        base.OnMouseEnter();
        InvalidateBoxStyle();
    }

    protected internal override void OnMouseLeave()
    {
        base.OnMouseLeave();
        InvalidateBoxStyle();
    }

    protected internal override void OnGotFocus()
    {
        base.OnGotFocus();
        InvalidateBoxStyle();
    }

    protected internal override void OnLostFocus()
    {
        base.OnLostFocus();
        InvalidateBoxStyle();
    }

    /// <summary>range-pickers.md:84-91 — Left/Down = −Step, Right/Up = +Step, Shift+arrow and
    /// PageUp/PageDown = 10×Step, Home/End = Min/Max; Esc during a drag restores the pre-drag
    /// value. Reads the live Shift state and forwards to the explicit-shift overload below.
    /// Orientation-independent — Up/Right is always +Step, in both axes.</summary>
    protected internal override bool OnKeyDown(int keyCode) => OnKeyDown(keyCode, InputState.IsKeyDown(VkShift));

    /// <summary>
    /// Test seam mirroring <see cref="Core.InputRouter.HandleTabKey"/>: <c>GetKeyState</c> reads
    /// the live keyboard and isn't settable from a test, so the actual key logic takes an
    /// explicit <paramref name="shift"/> instead of reading it itself.
    /// </summary>
    internal bool OnKeyDown(int keyCode, bool shift)
    {
        if (keyCode == VkEscape)
        {
            if (_preDragValue is not { } preDrag)
                return base.OnKeyDown(keyCode);

            Value = preDrag;
            _preDragValue = null;
            IsPressed = false;
            if (IsVisualNode)
                (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.ReleaseCapture();
            else
                NativeMethods.ReleaseCapture();
            InvalidateBoxStyle();
            DragCancelled?.Invoke();
            return true;
        }

        double step = Step > 0 ? Step : 1;
        double bigStep = step * 10;

        switch (keyCode)
        {
            case VkLeft:
            case VkDown:
                Value -= shift ? bigStep : step;
                return true;
            case VkRight:
            case VkUp:
                Value += shift ? bigStep : step;
                return true;
            case VkPageUp:
                Value += bigStep;
                return true;
            case VkPageDown:
                Value -= bigStep;
                return true;
            case VkHome:
                Value = Min;
                return true;
            case VkEnd:
                Value = Max;
                return true;
        }

        return base.OnKeyDown(keyCode);
    }

    /// <summary>
    /// Fractions (0..1) of every reachable <see cref="Step"/>-aligned value between <see cref="Min"/>
    /// (fraction 0) and the largest <c>Min + i * Step</c> that does not exceed <see cref="Max"/> —
    /// <c>Max</c> itself lands exactly only when <c>Step</c> evenly divides the range. Each fraction is
    /// <c>i * Step / (Max - Min)</c>, the same value <see cref="UpdateValueFromPoint"/> derives in
    /// reverse when it rounds a dragged pixel to that step, so a dot painted at
    /// <c>trackLeft + trackWidth * fraction</c> — the identical expression
    /// <see cref="PaintTrackAndThumbHorizontal"/>/<see cref="PaintTrackAndThumbVertical"/> already use
    /// to place the thumb — always lands exactly where a drag would snap <see cref="Value"/> to.
    /// Empty when <see cref="Step"/> is non-positive, the range is degenerate (<c>Max &lt;= Min</c>),
    /// or the tick count would exceed <see cref="MaxStepDots"/>.
    /// </summary>
    private IEnumerable<float> TickFractions()
    {
        var range = Max - Min;
        if (Step <= 0 || range <= 0)
            yield break;

        var stepCount = (int)Math.Floor(range / Step + TickEpsilon);
        if (stepCount + 1 > MaxStepDots)
            yield break;

        for (var i = 0; i <= stepCount; i++)
            yield return (float)(i * Step / range);
    }

    internal IEnumerable<float> TickFractionsForTest() => TickFractions();

    /// <summary>Colour for a step dot at <paramref name="tickFraction"/>: <c>Primary.Foreground</c>
    /// (legible against the accent-filled rail) while inside the filled origin..thumb segment,
    /// <c>ForegroundMuted</c> (legible against the track) past it.</summary>
    private static Color StepDotColor(float tickFraction, float valueFraction, float originFraction) =>
        tickFraction >= MathF.Min(originFraction, valueFraction) && tickFraction <= MathF.Max(originFraction, valueFraction)
            ? Tokens.Primary.Foreground
            : Tokens.ForegroundMuted;

    private void PaintStepDotsHorizontal(
        IDrawingContext ctx,
        float trackLeft,
        float trackY,
        float trackWidth,
        float valueFraction,
        float originFraction
    )
    {
        if (trackWidth <= 0)
            return;

        foreach (var tickFraction in TickFractions())
        {
            // Endpoints sit ON the rounded rail caps, where a dot reads as a smudge rather than a
            // step marker — suppress here (not inside TickFractions()) so the ruler's end tick
            // marks and Min/Max labels, which share the same fractions, are untouched.
            if (tickFraction <= 0f || tickFraction >= 1f)
                continue;

            var cx = trackLeft + trackWidth * tickFraction;
            ctx.FillEllipse(
                cx - StepDotDiameter / 2f,
                trackY,
                StepDotDiameter,
                StepDotDiameter,
                StepDotColor(tickFraction, valueFraction, originFraction)
            );
        }
    }

    private void PaintStepDotsVertical(
        IDrawingContext ctx,
        float trackX,
        float trackBottom,
        float trackLength,
        float valueFraction,
        float originFraction
    )
    {
        if (trackLength <= 0)
            return;

        foreach (var tickFraction in TickFractions())
        {
            // See the horizontal counterpart above: endpoints suppressed here, not in
            // TickFractions(), so the ruler tick marks/labels sharing this helper stay intact.
            if (tickFraction <= 0f || tickFraction >= 1f)
                continue;

            var cy = trackBottom - trackLength * tickFraction;
            ctx.FillEllipse(
                trackX,
                cy - StepDotDiameter / 2f,
                StepDotDiameter,
                StepDotDiameter,
                StepDotColor(tickFraction, valueFraction, originFraction)
            );
        }
    }

    /// <summary>
    /// Paints the horizontal ruler strip BELOW the rail: <see cref="ShowTicks"/> marks flush against
    /// the rail's bottom edge at every <see cref="TickFractions"/> fraction, then <see
    /// cref="ShowTickLabels"/> text below those (or below the rail directly, when ticks are off) —
    /// see <see cref="RulerLabelEntries"/> for which labels actually render. Consumes the SAME
    /// <c>trackLeft + trackWidth * fraction</c> pixel mapping <see cref="PaintStepDotsHorizontal"/>
    /// and the thumb painter use, so a tick lands exactly where the thumb would center at that step.
    /// </summary>
    private void PaintRulerHorizontal(IDrawingContext ctx, float trackLeft, float trackWidth, float trackY)
    {
        if (trackWidth <= 0)
            return;

        var stripTop = trackY + TrackHeight;
        if (ShowTicks)
        {
            foreach (var tickFraction in TickFractions())
            {
                var x = trackLeft + trackWidth * tickFraction;
                ctx.DrawLine(x, stripTop, x, stripTop + TickMarkLength, Tokens.Border);
            }
            stripTop += TickMarkLength;
        }

        if (!ShowTickLabels)
            return;

        var labelY = stripTop + TickLabelGap;
        var lineHeight = TickLabelLineHeight(ctx);
        foreach (var (fraction, text) in RulerLabelEntries(ctx, trackWidth))
        {
            var textWidth = ThemeRenderer.MeasureText(ctx, text, Tokens.FontSizeSm).Width;
            var x = trackLeft + trackWidth * fraction;
            ThemeRenderer.DrawText(
                ctx,
                text,
                Tokens.ForegroundMuted,
                x - textWidth / 2f,
                labelY,
                textWidth,
                lineHeight,
                Tokens.FontSizeSm
            );
        }
    }

    /// <summary>Vertical counterpart of <see cref="PaintRulerHorizontal"/>: the ruler strip sits to
    /// the RIGHT of the rail instead of below it, mirroring how <see cref="PaintStepDotsVertical"/>
    /// maps <see cref="TickFractions"/> to a Y position (bottom = <see cref="Min"/>).</summary>
    private void PaintRulerVertical(IDrawingContext ctx, float trackX, float trackBottom, float trackLength)
    {
        if (trackLength <= 0)
            return;

        var stripLeft = trackX + TrackHeight;
        if (ShowTicks)
        {
            foreach (var tickFraction in TickFractions())
            {
                var y = trackBottom - trackLength * tickFraction;
                ctx.DrawLine(stripLeft, y, stripLeft + TickMarkLength, y, Tokens.Border);
            }
            stripLeft += TickMarkLength;
        }

        if (!ShowTickLabels)
            return;

        var labelX = stripLeft + TickLabelGap;
        var lineHeight = TickLabelLineHeight(ctx);

        // T-3.8 review finding #1: a naive "y - lineHeight/2" centres the Min/Max label boxes ON
        // the track's own endpoints (trackBottom/trackTop = ThumbInset away from the control's own
        // [contentTop, contentBottom] bounds) — but ThumbInset is a density-invariant constant while
        // the real line height scales with density, so once half the line height exceeds ThumbInset
        // (measured true at Spacious: 8.65px > 8px) the box overhangs those bounds. Re-derive
        // contentTop/contentBottom from the same trackBottom/trackLength this method already has
        // (contentTop = trackTop - ThumbInset, contentBottom = trackBottom + ThumbInset) rather than
        // widening this method's own signature, then clamp each label's box into them — this fixes
        // the geometry rather than reserving extra room, so an explicit Height is still honored
        // exactly; only the label centring nudges inward on the rare fixture where it would
        // otherwise overhang.
        var contentTop = trackBottom - trackLength - ThumbInset;
        var contentBottom = trackBottom + ThumbInset;
        foreach (var (fraction, text) in RulerLabelEntries(ctx, trackLength))
        {
            var textWidth = ThemeRenderer.MeasureText(ctx, text, Tokens.FontSizeSm).Width;
            var y = trackBottom - trackLength * fraction;
            var labelY = MathF.Max(contentTop, MathF.Min(y - lineHeight / 2f, contentBottom - lineHeight));
            ThemeRenderer.DrawText(ctx, text, Tokens.ForegroundMuted, labelX, labelY, textWidth, lineHeight, Tokens.FontSizeSm);
        }
    }

    /// <summary>
    /// The label's extent ALONG the axis <see cref="TickFractions"/> spaces run over — the axis that
    /// governs whether two rendered labels crowd each other. For <see
    /// cref="Orientation.Horizontal"/> that's each label's own rendered TEXT WIDTH (labels sit
    /// side-by-side). For <see cref="Orientation.Vertical"/> it's <see
    /// cref="TickLabelLineHeight(IDrawingContext?)"/> instead (labels stack top-to-bottom; every label
    /// is single-line at the same font size, so height — never each label's own text width — is what
    /// governs crowding there). Using text width for both orientations made dense VERTICAL sliders
    /// over-thin, dropping labels that would have fit perfectly well stacked by height.
    /// <paramref name="ctx"/> may be null (measuring for <see cref="MeasureOverride"/>, which has no
    /// live render target), in which case the ctx-less
    /// <see cref="ThemeRenderer.MeasureText(string, float?, int, float, bool, bool)"/> overload is used instead
    /// (forwarded through <see cref="TickLabelLineHeight(IDrawingContext?)"/> for the vertical branch).
    /// </summary>
    private float AlongTrackLabelExtent(IDrawingContext? ctx, string text) =>
        Orientation == Orientation.Vertical ? TickLabelLineHeight(ctx)
        : ctx is not null ? ThemeRenderer.MeasureText(ctx, text, Tokens.FontSizeSm).Width
        : ThemeRenderer.MeasureText(text, Tokens.FontSizeSm).Width;

    /// <summary>
    /// Candidate interior-label strides, in ascending order — every value is Step's own decade
    /// ladder scaled by 1×/2×/5× (<c>Darkraise.Win32UI.Controls.Slider-3</c>: the backlog wants
    /// round "milestone" survivors, never an arbitrary stride like 3 or 7). <see
    /// cref="RulerLabelEntries"/> snaps its raw crowding ratio (widest label extent ÷ per-step pixel
    /// budget) UP to the smallest member of this ladder that still fits, so a 0–100/Step-5 slider
    /// that needs roughly 3 steps of breathing room lands on stride 5 (values 25/50/75), never the
    /// un-round stride 3 (values 15/45/75/... offset from a clean anchor). This is orientation-
    /// neutral — <see cref="RulerLabelEntries"/> doesn't branch on <see cref="Orientation"/> for the
    /// stride/anchor logic itself, only <see cref="AlongTrackLabelExtent"/>'s extent SOURCE differs
    /// (vertical: line height; horizontal: each candidate's own text width) — so both orientations
    /// get round milestones, not just the vertical case this control's fix was framed around.
    ///
    /// <see cref="SnapStrideToMilestoneLadder"/>'s fallback (the ladder's own largest member, 1000,
    /// once the ratio exceeds every rung) IS reachable, not provably impossible: the ratio is a
    /// PIXEL-measurement ratio, not bounded by <see cref="MaxStepDots"/>'s cap on step COUNT, so a
    /// pathologically small track (per-step budget near zero) can push it past 1000. The outcome
    /// stays correct when that happens: 1000 still comfortably exceeds the largest step index any
    /// interior candidate can ever carry (at most 59 — <see cref="MaxStepDots"/> caps <see
    /// cref="TickFractions"/> at 60 reachable step values, indices 0..59, and interior always
    /// excludes index 0), so no interior candidate can spuriously pass the stride filter even at the
    /// fallback value — it degrades to "render only Min/Max," the same outcome a legitimately huge
    /// stride would produce, not a silent miscount.
    /// </summary>
    private static readonly int[] MilestoneStrideLadder = [1, 2, 5, 10, 20, 50, 100, 200, 500, 1000];

    /// <summary>Smallest <see cref="MilestoneStrideLadder"/> member that is <c>&gt;= rawStride</c> —
    /// the "round up to a nice number" half of the milestone-snapping fix.</summary>
    private static int SnapStrideToMilestoneLadder(float rawStride)
    {
        foreach (var candidate in MilestoneStrideLadder)
            if (candidate >= rawStride)
                return candidate;
        return MilestoneStrideLadder[^1];
    }

    /// <summary>
    /// (fraction, text) pairs for <see cref="ShowTickLabels"/>: <see cref="Min"/> (fraction 0) and
    /// <see cref="Max"/> (fraction 1) ALWAYS render, plus a THINNED subset of the interior <see
    /// cref="TickFractions"/> step values — thinning avoids stacking one label per reachable step
    /// into illegibility on a dense slider (e.g. <see cref="Step"/> 1 over a 300px track). Each
    /// label's VALUE is derived from the tick's own INDEX times <see cref="Step"/> rather than
    /// back-solved from the fraction, since <c>fraction * (Max - Min)</c> would reintroduce the exact
    /// float round-off <see cref="TickEpsilon"/> exists to absorb elsewhere (e.g. landing on
    /// 24.999999999999996 instead of 25).
    ///
    /// Vertical measurement is hoisted once here rather than re-measured per candidate:
    /// <see cref="AlongTrackLabelExtent"/>'s vertical branch ignores its <c>text</c> argument
    /// entirely (every label is single-line at the same font size, so height — not each label's own
    /// text — governs vertical crowding), so calling it once for the Min label's text and reusing
    /// that result for every other candidate saves up to ~2×interior.Count redundant DirectWrite
    /// calls on the ctx-less measure path (the process-wide DirectWrite measurer this control's
    /// ctx-less <see cref="TickLabelLineHeight(IDrawingContext?)"/> path reaches caches text formats,
    /// never measurements). For horizontal, each call still measures its own candidate's text width,
    /// unchanged.
    ///
    /// The stride itself is picked by <see cref="AlongTrackLabelExtent"/> measuring the widest
    /// interior candidate against the per-step pixel budget (<paramref name="trackLength"/> spread
    /// evenly across the reachable steps, via the constant <c>Step / (Max - Min)</c> fraction delta
    /// <see cref="TickFractions"/> itself advances by), then <see
    /// cref="SnapStrideToMilestoneLadder"/> rounds that raw crowding ratio UP to the nearest
    /// 1×/2×/5×-of-a-decade stride — never an arbitrary integer — so survivors land on round
    /// multiples of <see cref="Step"/> (e.g. a 0–100/Step-5 slider shows 0/25/50/75/100 or 0/50/100,
    /// never 0/35/70/100). The stride is applied against each candidate's own STEP INDEX (its
    /// position counted from <see cref="Min"/>, index 0), not its position within the interior list —
    /// anchoring at Min (rather than at the first interior candidate) is what makes the survivors
    /// land on clean multiples of Step instead of an arbitrary offset. That anchor only guarantees
    /// INTERIOR-to-interior spacing, though — it says nothing about the always-rendered Min/Max
    /// labels at the two ends, so each surviving candidate is additionally checked for clearance from
    /// both: dropped unless its distance from Min (and separately, from Max) is at least half the sum
    /// of its own extent and that endpoint's — otherwise a milestone one stride-hop from an end can
    /// still overlap the endpoint even though the stride kept it clear of its interior neighbours.
    /// </summary>
    private IEnumerable<(float Fraction, string Text)> RulerLabelEntries(IDrawingContext? ctx, float trackLength)
    {
        var minText = FormatValue(Min);
        var maxText = FormatValue(Max);
        yield return (0f, minText);
        yield return (1f, maxText);

        if (trackLength <= 0)
            yield break;

        var steps = TickFractions().Select((fraction, i) => (Fraction: fraction, Value: Min + i * Step)).ToList();
        if (steps.Count <= 2)
            yield break; // only Min/Max reachable as steps — nothing interior to thin

        var reachesMax = steps[^1].Fraction >= 1f - TickEpsilon;
        var interior = steps.Skip(1).Take(steps.Count - (reachesMax ? 2 : 1)).ToList();
        if (interior.Count == 0)
            yield break;

        var isVertical = Orientation == Orientation.Vertical;
        var minExtent = AlongTrackLabelExtent(ctx, minText);
        var maxExtent = isVertical ? minExtent : AlongTrackLabelExtent(ctx, maxText);
        var widest = isVertical ? minExtent : interior.Max(s => AlongTrackLabelExtent(ctx, FormatValue(s.Value)));
        var perStepBudget = trackLength * (float)(Step / (Max - Min));
        var stride = SnapStrideToMilestoneLadder(widest / perStepBudget);

        for (var i = 0; i < interior.Count; i++)
        {
            var stepIndex = i + 1; // interior[i] is the (i+1)th reachable step counted from Min (index 0)
            if (stepIndex % stride != 0)
                continue;

            var (fraction, value) = interior[i];
            var text = FormatValue(value);
            var extent = isVertical ? minExtent : AlongTrackLabelExtent(ctx, text);

            var pixelsFromMin = fraction * trackLength;
            var pixelsFromMax = (1f - fraction) * trackLength;
            if (pixelsFromMin < (extent + minExtent) / 2f || pixelsFromMax < (extent + maxExtent) / 2f)
                continue; // would collide with the always-rendered Min or Max label

            yield return (fraction, text);
        }
    }

    /// <summary>Shared axis-parameterized hit mapper (replaces the old X-only UpdateValueFromX):
    /// horizontal maps left→right, vertical maps bottom→top (bottom = Min, range-pickers.md:44).
    /// The track spans the content box exactly as the paint pass lays it out.</summary>
    private void UpdateValueFromPoint(int x, int y)
    {
        var box = LocalContentBox();
        double fraction;
        if (Orientation == Orientation.Vertical)
        {
            var trackTop = box.Y + ThumbInset;
            var trackBottom = box.Y + box.Height - ThumbInset;
            var trackLength = trackBottom - trackTop;
            if (trackLength <= 0)
                return;
            fraction = Math.Clamp((double)(trackBottom - y) / trackLength, 0, 1);
        }
        else
        {
            var trackLeft = box.X + ThumbInset;
            var trackRight = box.X + box.Width - ThumbInset;
            var trackWidth = trackRight - trackLeft;
            if (trackWidth <= 0)
                return;
            fraction = Math.Clamp((double)(x - trackLeft) / trackWidth, 0, 1);
        }

        var rawValue = Min + fraction * (Max - Min);
        var stepped = Step > 0 ? Math.Round(rawValue / Step) * Step : rawValue;
        Value = Math.Clamp(stepped, Min, Max);
    }

    public override Size MeasureOverride(Size available)
    {
        // The length axis takes the offer as it stands; only its floor and its unbounded fallback are
        // content lengths that the insets sit outside of.
        var insets = InflateByBoxInsets(Size.Empty);
        if (Orientation == Orientation.Vertical)
        {
            var h =
                HasExplicitHeight ? AuthoredHeight
                : available.Height < int.MaxValue / 2 ? Math.Max(available.Height, MinLengthVertical + insets.Height)
                : DefaultLength + insets.Height;
            var w = HasExplicitWidth ? AuthoredWidth : Tokens.ControlHeight + insets.Width;
            if (ShowValueTooltip)
                w += VerticalTooltipReserve; // the bubble sits beside the thumb — cross axis is width here
            if (ShowTicks || ShowTickLabels)
                w += VerticalRulerReserve(h - insets.Height); // the ruler strip sits beside the rail too — cross axis is width here
            return new Size(w, h);
        }
        else
        {
            var w =
                HasExplicitWidth ? AuthoredWidth
                : available.Width < int.MaxValue / 2 ? Math.Max(available.Width, MinLengthHorizontal + insets.Width)
                : DefaultLength + insets.Width;
            var h = HasExplicitHeight ? AuthoredHeight : Tokens.ControlHeight + insets.Height;
            if (ShowValueTooltip)
                h += HorizontalTooltipReserve; // the bubble sits above the thumb — cross axis is height here
            if (ShowTicks || ShowTickLabels)
                h += HorizontalRulerReserve; // the ruler strip sits below the rail — cross axis is height here
            return new Size(w, h);
        }
    }
}
