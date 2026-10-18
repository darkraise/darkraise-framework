namespace Darkraise.Win32UI.Controls;

using System.Globalization;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>Row height, thumb and rail size of a <see cref="RangeSlider"/>.</summary>
public enum RangeSliderSize
{
    /// <summary>The compact size.</summary>
    Sm,

    /// <summary>The default size.</summary>
    Md,

    /// <summary>The large size.</summary>
    Lg,
}

/// <summary>
/// A two-thumb slider selecting a low–high band on one track. A press grabs the nearer thumb; the
/// thumbs may meet but never cross; each thumb is its own tab stop.
/// </summary>
public sealed class RangeSlider : Control, IFrameTickable
{
    private enum Thumb
    {
        None,
        Low,
        High,
    }

    private const int MinLength = 140;
    private const int MinLengthVertical = 96;

    private double _low;
    private double _high = 100;
    private double _min;
    private double _max = 100;
    private double _step = 1;
    private double _minGap;
    private Orientation _orientation = Orientation.Horizontal;
    private RangeSliderSize _size = RangeSliderSize.Md;
    private bool _showTicks;
    private bool _showValueTooltip;
    private string _valueFormat = "0";

    private Thumb _focus = Thumb.Low;
    private Thumb _active = Thumb.None;
    private Thumb _hover = Thumb.None;
    private double _preDrag;
    private Thumb _easeThumb = Thumb.None;
    private double _easeFrom;
    private double _easeTo;
    private float _easeMs;
    private float _mergeT;
    private bool _mergeTarget;

    /// <summary>Creates a focusable range slider spanning 0 to 100.</summary>
    public RangeSlider() => Focusable = true;

    /// <summary>Raised when <see cref="Low"/> or <see cref="High"/> changes.</summary>
    public event Action? ValueChanged;

    /// <summary>
    /// Raised when a pointer drag or click on a thumb ends with the button released. Not raised for
    /// keyboard changes or a cancelled drag.
    /// </summary>
    public event Action? DragCompleted;

    /// <summary>
    /// Raised on Escape or loss of mouse capture during a drag, after the grabbed thumb's pre-drag value
    /// is restored. <see cref="ValueChanged"/> has already fired by then, if the restore changed the value.
    /// </summary>
    public event Action? DragCancelled;

    /// <summary>The lower end of the band; clamped to Min and to High minus MinGap, and setting it never moves High.</summary>
    public double Low
    {
        get => _low;
        set => SetEnd(Thumb.Low, value);
    }

    /// <summary>The upper end of the band; clamped to Max and to at least Low plus MinGap, and setting it never moves Low.</summary>
    public double High
    {
        get => _high;
        set => SetEnd(Thumb.High, value);
    }

    /// <summary>The smallest value the track represents.</summary>
    public double Min
    {
        get => _min;
        set
        {
            _min = value;
            Normalize();
            RequestHostLayout();
        }
    }

    /// <summary>The largest value the track represents.</summary>
    public double Max
    {
        get => _max;
        set
        {
            _max = value;
            Normalize();
            RequestHostLayout();
        }
    }

    /// <summary>The snapping increment of both ends; 0 allows continuous values.</summary>
    public double Step
    {
        get => _step;
        set
        {
            _step = Math.Max(0, value);
            Normalize();
        }
    }

    /// <summary>The least distance kept between the two ends; 0 lets the thumbs touch.</summary>
    public double MinGap
    {
        get => _minGap;
        set
        {
            _minGap = Math.Max(0, value);
            Normalize();
        }
    }

    /// <summary>Whether the track runs horizontally or vertically.</summary>
    public Orientation Orientation
    {
        get => _orientation;
        set
        {
            _orientation = value;
            RequestHostLayout();
            Invalidate();
        }
    }

    /// <summary>The row height, thumb and rail size.</summary>
    public RangeSliderSize Size
    {
        get => _size;
        set
        {
            _size = value;
            RequestHostLayout();
            Invalidate();
        }
    }

    /// <summary>Whether a dot is drawn at each step along the track.</summary>
    public bool ShowTicks
    {
        get => _showTicks;
        set
        {
            _showTicks = value;
            Invalidate();
        }
    }

    /// <summary>Whether value bubbles are shown above (or beside) the thumbs while dragging, or for the focused thumb.</summary>
    public bool ShowValueTooltip
    {
        get => _showValueTooltip;
        set
        {
            _showValueTooltip = value;
            RequestHostLayout();
            Invalidate();
        }
    }

    /// <summary>The numeric format of the tooltips, as for <see cref="double.ToString(string)"/>.</summary>
    public string ValueFormat
    {
        get => _valueFormat;
        set
        {
            _valueFormat = value ?? "0";
            RequestHostLayout();
            Invalidate();
        }
    }

    protected internal override bool WantsTabKey => _focus == Thumb.Low;

    protected internal override bool WantsShiftTabKey => _focus == Thumb.High;

    private double KeyStep => _step > 0 ? _step : (_max - _min) / 100;

    private double Snap(double value)
    {
        if (_step > 0)
            value = _min + Math.Round((value - _min) / _step) * _step;
        return Math.Clamp(value, _min, Math.Max(_min, _max));
    }

    private void SetEnd(Thumb thumb, double value)
    {
        double next =
            thumb == Thumb.Low
                ? Math.Clamp(Snap(value), _min, Math.Max(_min, _high - _minGap))
                : Math.Clamp(Snap(value), Math.Min(_max, _low + _minGap), _max);
        if (thumb == Thumb.Low)
        {
            if (_low == next)
                return;
            _low = next;
        }
        else
        {
            if (_high == next)
                return;
            _high = next;
        }
        Invalidate();
        ValueChanged?.Invoke();
    }

    private double GetEnd(Thumb thumb) => thumb == Thumb.Low ? _low : _high;

    private void Normalize()
    {
        double upper = Math.Max(_min, _max);
        double low = Math.Clamp(Snap(_low), _min, upper);
        double high = Math.Clamp(Snap(_high), _min, upper);
        if (high - low < _minGap)
        {
            high = Math.Min(upper, low + _minGap);
            low = Math.Max(_min, high - _minGap);
        }
        bool changed = low != _low || high != _high;
        _low = low;
        _high = high;
        Invalidate();
        if (changed)
            ValueChanged?.Invoke();
    }

    protected internal override void OnGotFocus()
    {
        _focus = InputState.IsKeyDown(0x10) ? Thumb.High : Thumb.Low;
        Invalidate();
        base.OnGotFocus();
    }

    protected internal override bool OnKeyDown(int keyCode)
    {
        if (!Enabled)
            return false;
        if (keyCode == VirtualKeys.Escape && _active != Thumb.None)
        {
            CancelDrag();
            return true;
        }

        bool shift = InputState.IsKeyDown(0x10);
        double value = GetEnd(_focus);
        double other = GetEnd(_focus == Thumb.Low ? Thumb.High : Thumb.Low);
        switch (keyCode)
        {
            case VirtualKeys.Tab:
                _focus = _focus == Thumb.Low ? Thumb.High : Thumb.Low;
                Invalidate();
                return true;
            case VirtualKeys.Left:
            case VirtualKeys.Down:
                SetEnd(_focus, value - KeyStep * (shift ? 10 : 1));
                return true;
            case VirtualKeys.Right:
            case VirtualKeys.Up:
                SetEnd(_focus, value + KeyStep * (shift ? 10 : 1));
                return true;
            case VirtualKeys.Prior:
                SetEnd(_focus, value + KeyStep * 10);
                return true;
            case VirtualKeys.Next:
                SetEnd(_focus, value - KeyStep * 10);
                return true;
            case VirtualKeys.Home:
                SetEnd(_focus, _focus == Thumb.Low ? _min : other + _minGap);
                return true;
            case VirtualKeys.End:
                SetEnd(_focus, _focus == Thumb.Low ? other - _minGap : _max);
                return true;
        }
        return base.OnKeyDown(keyCode);
    }

    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        base.OnMouseDown(button, x, y);
        if (button != MouseButton.Left || !Enabled)
            return;
        float p = AxisPosition(x, y);
        float lowPos = PositionOf(_low);
        float highPos = PositionOf(_high);
        Thumb grabbed;
        if (Math.Abs(lowPos - highPos) < 0.5f)
            grabbed = ValueAt(p) > _low ? Thumb.High : Thumb.Low;
        else
            grabbed = Math.Abs(p - lowPos) <= Math.Abs(p - highPos) ? Thumb.Low : Thumb.High;

        _active = grabbed;
        _focus = grabbed;
        _preDrag = GetEnd(grabbed);
        (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.Capture(this);

        bool onThumb = Math.Abs(p - PositionOf(GetEnd(grabbed))) <= ThumbDiameter / 2f;
        var scheduler = OwnerWindow?.FrameScheduler;
        if (!onThumb && scheduler is not null && ThemeTokens.MotionStateMs > 0f)
        {
            _easeThumb = grabbed;
            _easeFrom = GetEnd(grabbed);
            _easeTo = ValueAt(p);
            _easeMs = 0f;
            TickScheduler = scheduler;
            scheduler.RegisterContinuous(this);
        }
        else
        {
            SetEnd(grabbed, ValueAt(p));
        }
        Invalidate();
    }

    protected internal override void OnMouseMove(int x, int y)
    {
        base.OnMouseMove(x, y);
        float p = AxisPosition(x, y);
        if (_active != Thumb.None)
        {
            _easeThumb = Thumb.None;
            SetEnd(_active, ValueAt(p));
            return;
        }
        var hover = Math.Abs(p - PositionOf(_low)) <= Math.Abs(p - PositionOf(_high)) ? Thumb.Low : Thumb.High;
        if (hover != _hover)
        {
            _hover = hover;
            Invalidate();
        }
    }

    protected internal override void OnMouseUp(MouseButton button, int x, int y)
    {
        base.OnMouseUp(button, x, y);
        if (_active == Thumb.None)
            return;
        if (_easeThumb != Thumb.None)
            SetEnd(_easeThumb, _easeTo);
        _easeThumb = Thumb.None;
        _active = Thumb.None;
        (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.ReleaseCapture();
        Invalidate();
        DragCompleted?.Invoke();
    }

    protected internal override void OnMouseCaptureLost()
    {
        base.OnMouseCaptureLost();
        if (_active != Thumb.None)
            CancelDrag();
    }

    protected internal override void OnMouseLeave()
    {
        base.OnMouseLeave();
        _hover = Thumb.None;
        Invalidate();
    }

    protected override void OnDisabled()
    {
        if (_active != Thumb.None)
            CancelDrag();
    }

    private void CancelDrag()
    {
        var thumb = _active;
        _easeThumb = Thumb.None;
        _active = Thumb.None;
        SetEnd(thumb, _preDrag);
        (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.ReleaseCapture();
        Invalidate();
        DragCancelled?.Invoke();
    }

    void IFrameTickable.OnFrameTick(float deltaMs)
    {
        bool busy = false;
        if (_easeThumb != Thumb.None)
        {
            _easeMs += deltaMs;
            float duration = ThemeTokens.MotionStateMs;
            float t = duration <= 0f ? 1f : MathF.Min(1f, _easeMs / duration);
            SetEnd(_easeThumb, _easeFrom + (_easeTo - _easeFrom) * Easing.Entrance(t));
            if (t >= 1f)
                _easeThumb = Thumb.None;
            else
                busy = true;
        }
        float target = _mergeTarget ? 1f : 0f;
        if (_mergeT != target)
        {
            float step = ThemeTokens.MotionMicroMs <= 0f ? 1f : deltaMs / ThemeTokens.MotionMicroMs;
            _mergeT = _mergeT < target ? MathF.Min(target, _mergeT + step) : MathF.Max(target, _mergeT - step);
            busy |= _mergeT != target;
            Invalidate();
        }
        if (!busy)
        {
            TickScheduler?.UnregisterContinuous(this);
            TickScheduler = null;
        }
    }

    internal float ThumbPositionForTest(bool high) => PositionOf(high ? _high : _low);

    internal int PositionForValueForTest(double value) => (int)MathF.Round(PositionOf(value));

    internal bool TooltipsMergedForTest => TooltipsOverlap();

    internal string MergedTooltipTextForTest => MergedText();

    private int ThumbDiameter => _size == RangeSliderSize.Sm ? 12 : 16;

    private int RailThickness => _size == RangeSliderSize.Sm ? 3 : 4;

    private int RowHeight =>
        _size switch
        {
            RangeSliderSize.Sm => Tokens.CellSm,
            RangeSliderSize.Lg => Tokens.CellLg,
            _ => Tokens.Cell,
        };

    private static float TooltipBubbleHeight => Tokens.FontSizeSm + 2 * Tokens.SpacingXs;

    private float TooltipReserve => _showValueTooltip ? TooltipBubbleHeight + Tokens.SpacingXs : 0f;

    private float Inset => ThumbDiameter / 2f;

    private float TrackLength => Math.Max(0f, (_orientation == Orientation.Vertical ? Height : Width) - 2 * Inset);

    private float CrossCentre => _orientation == Orientation.Vertical ? RowHeight / 2f : TooltipReserve + RowHeight / 2f;

    private float Fraction(double value) => _max > _min ? (float)((value - _min) / (_max - _min)) : 0f;

    private float PositionOf(double value) =>
        _orientation == Orientation.Vertical
            ? Inset + TrackLength * (1f - Fraction(value))
            : Inset + TrackLength * Fraction(value);

    private float AxisPosition(int x, int y) => _orientation == Orientation.Vertical ? y : x;

    private double ValueAt(float position)
    {
        float t = TrackLength <= 0f ? 0f : Math.Clamp((position - Inset) / TrackLength, 0f, 1f);
        if (_orientation == Orientation.Vertical)
            t = 1f - t;
        return Snap(_min + t * (_max - _min));
    }

    private string Format(double value) => value.ToString(_valueFormat, CultureInfo.CurrentCulture);

    private string WidestReadout()
    {
        string a = Format(_min),
            b = Format(_max);
        string w = BubbleWidth(a) >= BubbleWidth(b) ? a : b;
        return $"{w} – {w}";
    }

    private string MergedText() => $"{Format(_low)} – {Format(_high)}";

    private static float BubbleWidth(string text) =>
        ThemeRenderer.MeasureText(text, Tokens.FontSizeSm).Width + 2 * Tokens.SpacingSm;

    private bool TooltipsOverlap()
    {
        float lowPos = PositionOf(_low);
        float highPos = PositionOf(_high);
        if (_orientation == Orientation.Vertical)
            return Math.Abs(lowPos - highPos) < TooltipBubbleHeight + Tokens.SpacingXs;
        float halfLow = BubbleWidth(Format(_low)) / 2f;
        float halfHigh = BubbleWidth(Format(_high)) / 2f;
        return highPos - halfHigh - (lowPos + halfLow) < Tokens.SpacingXs;
    }

    public override Size MeasureOverride(Size available)
    {
        if (_orientation == Orientation.Vertical)
        {
            int side = _showValueTooltip ? (int)MathF.Ceiling(BubbleWidth(WidestReadout()) + Tokens.SpacingXs) : 0;
            return new Size(
                HasExplicitWidth ? AuthoredWidth : RowHeight + side,
                HasExplicitHeight ? AuthoredHeight : MinLengthVertical
            );
        }
        return new Size(
            HasExplicitWidth ? AuthoredWidth : MinLength,
            HasExplicitHeight ? AuthoredHeight : RowHeight + (int)MathF.Ceiling(TooltipReserve)
        );
    }

    private static void PaintRail(IDrawingContext ctx, float x, float y, float w, float h, Color color) =>
        ctx.FillRoundedRect(x, y, w, h, Math.Min(w, h) / 2f, color);

    private static void PaintDisc(IDrawingContext ctx, float cx, float cy, float diameter, float stroke, Color fill, Color border)
    {
        float x = cx - diameter / 2f;
        float y = cy - diameter / 2f;
        ctx.FillEllipse(x, y, diameter, diameter, border);
        ctx.FillEllipse(x + stroke, y + stroke, diameter - 2 * stroke, diameter - 2 * stroke, fill);
    }

    private static void PaintBubble(
        IDrawingContext ctx,
        string text,
        float anchorX,
        float anchorY,
        bool vertical,
        float thumbRadius,
        Color textColor,
        float alpha
    )
    {
        var tokens = ThemeManager.Current;
        float fontSize = tokens.FontSizeSm;
        float bubbleW = ThemeRenderer.MeasureText(ctx, text, fontSize).Width + 2 * tokens.SpacingSm;
        float bubbleH = fontSize + 2 * tokens.SpacingXs;
        float gap = tokens.SpacingXs;
        float bx = vertical ? anchorX + thumbRadius + gap : anchorX - bubbleW / 2f;
        float by = vertical ? anchorY - bubbleH / 2f : anchorY - thumbRadius - gap - bubbleH;
        var fill = alpha >= 1f ? tokens.SurfaceOverlay : tokens.SurfaceOverlay.WithAlpha((byte)(255 * alpha));
        var ink = alpha >= 1f ? textColor : textColor.WithAlpha((byte)(255 * alpha));
        ctx.FillRoundedRect(bx, by, bubbleW, bubbleH, tokens.RadiusSm, fill);
        ThemeRenderer.DrawText(ctx, text, ink, bx, by, bubbleW, bubbleH, fontSize, hAlign: 1, vAlign: 1);
    }

    protected internal override void OnPaintContent(IDrawingContext ctx, Layout.Rectangle contentArea)
    {
        bool vertical = _orientation == Orientation.Vertical;
        float cross = MathF.Round(CrossCentre - RailThickness / 2f);
        float centre = cross + RailThickness / 2f;
        float lowPos = PositionOf(_low);
        float highPos = PositionOf(_high);

        if (vertical)
            PaintRail(ctx, cross, Inset, RailThickness, TrackLength, Tokens.HoverStepFor(HostSurface));
        else
            PaintRail(ctx, Inset, cross, TrackLength, RailThickness, Tokens.HoverStepFor(HostSurface));

        if (_showTicks && _step > 0 && (_max - _min) / _step <= 60)
        {
            double count = Math.Round((_max - _min) / _step);
            for (int i = 1; i < count; i++)
            {
                double value = _min + i * _step;
                float at = PositionOf(value);
                bool inBand = value >= _low && value <= _high;
                var dot = inBand ? Tokens.Primary.Foreground : Tokens.ForegroundMuted;
                if (vertical)
                    ctx.FillEllipse(cross, at - RailThickness / 2f, RailThickness, RailThickness, dot);
                else
                    ctx.FillEllipse(at - RailThickness / 2f, cross, RailThickness, RailThickness, dot);
            }
        }

        var band = Tokens.Primary.Base;
        if (vertical)
            ctx.FillRectangle(cross, MathF.Min(lowPos, highPos), RailThickness, MathF.Abs(lowPos - highPos), band);
        else
            ctx.FillRectangle(MathF.Min(lowPos, highPos), cross, MathF.Abs(highPos - lowPos), RailThickness, band);

        foreach (var thumb in new[] { Thumb.Low, Thumb.High })
        {
            float at = thumb == Thumb.Low ? lowPos : highPos;
            var fill =
                _active == thumb ? Tokens.Primary.Pressed
                : _hover == thumb ? Tokens.Primary.Hover
                : Tokens.Primary.Base;
            float cx = vertical ? centre : at;
            float cy = vertical ? at : centre;
            PaintDisc(ctx, cx, cy, ThumbDiameter, 1f, fill, Tokens.Border);
        }
    }

    protected internal override void OnPaintForeground(IDrawingContext ctx, Layout.Rectangle contentArea)
    {
        base.OnPaintForeground(ctx, contentArea);
        bool vertical = _orientation == Orientation.Vertical;
        float centre = CrossCentre;
        float radius = ThumbDiameter / 2f;

        if (IsFocusVisible)
        {
            float at = PositionOf(GetEnd(_focus));
            float cx = vertical ? centre : at;
            float cy = vertical ? at : centre;
            var ring = FocusRing.Default(Tokens);
            VisualTreeRenderer.PaintFocusRingAt(
                ctx,
                cx - radius,
                cy - radius,
                ThumbDiameter,
                ThumbDiameter,
                new CornerRadius(radius),
                ring,
                ring.Width
            );
        }

        if (!_showValueTooltip)
            return;
        bool dragging = _active != Thumb.None;
        if (!dragging && !IsFocusVisible)
            return;

        float lowPos = PositionOf(_low);
        float highPos = PositionOf(_high);
        float lowX = vertical ? centre : lowPos;
        float lowY = vertical ? lowPos : centre;
        float highX = vertical ? centre : highPos;
        float highY = vertical ? highPos : centre;

        if (!dragging)
        {
            bool onHigh = _focus == Thumb.High;
            PaintBubble(
                ctx,
                Format(GetEnd(_focus)),
                onHigh ? highX : lowX,
                onHigh ? highY : lowY,
                vertical,
                radius,
                Tokens.Foreground,
                1f
            );
            return;
        }

        SetMergeTarget(TooltipsOverlap());
        if (_mergeT < 1f)
        {
            float alpha = 1f - _mergeT;
            PaintBubble(ctx, Format(_low), lowX, lowY, vertical, radius, Tokens.Foreground, alpha);
            PaintBubble(ctx, Format(_high), highX, highY, vertical, radius, Tokens.Foreground, alpha);
        }
        if (_mergeT > 0f)
        {
            float midX = vertical ? centre : (lowPos + highPos) / 2f;
            float midY = vertical ? (lowPos + highPos) / 2f : centre;
            PaintBubble(ctx, MergedText(), midX, midY, vertical, radius, Tokens.Foreground, _mergeT);
        }
    }

    private void SetMergeTarget(bool merged)
    {
        _mergeTarget = merged;
        float target = merged ? 1f : 0f;
        if (_mergeT == target)
            return;
        var scheduler = OwnerWindow?.FrameScheduler;
        if (scheduler is null || ThemeTokens.MotionMicroMs <= 0f)
        {
            _mergeT = target;
            return;
        }
        if (TickScheduler is null)
        {
            TickScheduler = scheduler;
            scheduler.RegisterContinuous(this);
        }
    }
}
