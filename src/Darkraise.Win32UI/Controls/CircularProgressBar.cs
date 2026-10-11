namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// A circular progress meter. Use it for DETERMINATE progress: a 0–100 <see cref="Value"/> with an
/// optional percentage <see cref="Label"/>, a ring or 270° <see cref="CircularProgressShape.Gauge"/>,
/// and a completion checkmark (<see cref="CheckmarkOnComplete"/>). It also has an indeterminate spinning
/// mode (<see cref="IsIndeterminate"/>) for larger contexts, drawn with the shared <c>SpinnerArc</c>.
/// <para>For a small inline loading cue (next to text, inside a button), prefer the lighter
/// <see cref="Spinner"/> — both share the same indeterminate arc renderer.</para>
/// </summary>
public class CircularProgressBar : Control, IFrameTickable
{
    public enum CircularProgressShape
    {
        Ring,
        Gauge,
    }

    public enum CircularProgressSize
    {
        Sm,
        Md,
        Lg,
    }

    public CircularProgressBar()
    {
        UsesBoxModel = true;
    }

    private double _value;
    private bool _isIndeterminate;
    private float _drawnFraction;
    private bool _animatingValue;
    private bool _initialized;
    private float _spin;

    // Geometry / animation constants.
    private const float RingStartDeg = -90f; // 0° = east; −90° = top
    private const float RingSweepDeg = 360f;
    private const float GaugeStartDeg = 135f; // 270° arc, 90° gap centered at the bottom
    private const float GaugeSweepDeg = 270f;
    private const float SpinPeriodMs = 1000f;
    private const float TweenMs = 350f;

    public double Value
    {
        get => _value;
        set
        {
            var clamped = Math.Clamp(value, Min, Max);
            if (clamped == _value)
                return;
            _value = clamped;
            if (_initialized && IsVisualNode && OwnerWindow?.FrameScheduler is not null)
            {
                _animatingValue = true; // _drawnFraction already holds the displayed start
                EnsureRegistered();
            }
            else
            {
                _animatingValue = false;
                _drawnFraction = TargetFraction;
            }
            Invalidate();
        }
    }

    private double _min;
    private double _max = 100;

    public double Min
    {
        get => _min;
        set
        {
            if (_min == value)
                return;
            _min = value;
            Invalidate(); // TargetFraction derives from the range
        }
    }

    public double Max
    {
        get => _max;
        set
        {
            if (_max == value)
                return;
            _max = value;
            Invalidate();
        }
    }

    public bool IsIndeterminate
    {
        get => _isIndeterminate;
        set
        {
            if (_isIndeterminate == value)
                return;
            _isIndeterminate = value;
            UpdateAnimationState();
            Invalidate();
        }
    }

    private CircularProgressShape _shape = CircularProgressShape.Ring;
    private SemanticVariant _variant = SemanticVariant.Default;
    private CircularProgressSize _size = CircularProgressSize.Md;
    private int _thickness;
    private bool _showLabel = true;
    private string? _label;
    private bool _checkmarkOnComplete = true;

    public CircularProgressShape Shape
    {
        get => _shape;
        set
        {
            if (_shape == value)
                return;
            _shape = value;
            Invalidate();
        }
    }

    public SemanticVariant Variant
    {
        get => _variant;
        set
        {
            if (_variant == value)
                return;
            _variant = value;
            Invalidate();
        }
    }

    public CircularProgressSize Size
    {
        get => _size;
        set
        {
            if (_size == value)
                return;
            _size = value;
            Invalidate();
            RequestHostLayout(); // the size step drives the measured diameter
        }
    }

    public int Thickness
    {
        get => _thickness;
        set
        {
            if (_thickness == value)
                return;
            _thickness = value;
            Invalidate();
        }
    }

    public bool ShowLabel
    {
        get => _showLabel;
        set
        {
            if (_showLabel == value)
                return;
            _showLabel = value;
            Invalidate();
        }
    }

    public string? Label
    {
        get => _label;
        set
        {
            if (_label == value)
                return;
            _label = value;
            Invalidate();
        }
    }

    public bool CheckmarkOnComplete
    {
        get => _checkmarkOnComplete;
        set
        {
            if (_checkmarkOnComplete == value)
                return;
            _checkmarkOnComplete = value;
            Invalidate();
        }
    }

    // ── Fraction ──
    private float TargetFraction
    {
        get
        {
            var range = Max - Min;
            if (range <= 0)
                return 0f;
            return (float)Math.Clamp((_value - Min) / range, 0.0, 1.0);
        }
    }

    private float CurrentFraction() => _animatingValue ? _drawnFraction : TargetFraction;

    // ── Style helpers ──
    private Color VariantColor => Variant.Colors(Tokens)?.Base ?? Tokens.Primary.Base;

    [ThemeExempt(
        "spec-fixed intrinsic diameters — status.md CircularProgressBar anatomy: 'Sizes: Sm 32 (Cell) / Md 48 / "
            + "Lg 64px outer diameter'; only Sm is annotated with a token, the 48/64 literals are pinned by the spec"
    )]
    private int DiameterDefault =>
        Size switch
        {
            CircularProgressSize.Sm => Tokens.Cell,
            CircularProgressSize.Lg => 64,
            _ => 48,
        };

    private int ThicknessDefault =>
        Size switch
        {
            CircularProgressSize.Sm => 3,
            CircularProgressSize.Lg => 5,
            _ => 4,
        };

    private float StrokeWidth => Thickness > 0 ? Thickness : ThicknessDefault;

    private float LabelFontSize =>
        Size switch
        {
            CircularProgressSize.Sm => Tokens.FontSizeSm,
            CircularProgressSize.Lg => Tokens.FontSizeLg,
            _ => Tokens.FontSizeMd,
        };

    public override Layout.Size MeasureOverride(Layout.Size available)
    {
        if (HasExplicitWidth && HasExplicitHeight)
            return new Layout.Size(AuthoredWidth, AuthoredHeight);
        int d = DiameterDefault;
        return new Layout.Size(HasExplicitWidth ? AuthoredWidth : d, HasExplicitHeight ? AuthoredHeight : d);
    }

    private float TotalSweep => Shape == CircularProgressShape.Gauge ? GaugeSweepDeg : RingSweepDeg;
    private float StartAngle => Shape == CircularProgressShape.Gauge ? GaugeStartDeg : RingStartDeg;

    protected internal override void OnPaintContent(IDrawingContext ctx, Layout.Rectangle contentArea)
    {
        float d = MathF.Min(contentArea.Width, contentArea.Height);
        float t = StrokeWidth;
        float dia = d - t;
        if (dia <= 0f)
            return;
        float cx = contentArea.X + contentArea.Width / 2f;
        float cy = contentArea.Y + contentArea.Height / 2f;
        float x = cx - dia / 2f;
        float y = cy - dia / 2f;

        var color = VariantColor;

        if (_isIndeterminate)
        {
            SpinnerArc.Draw(ctx, x, y, dia, t, RingStartDeg + _spin * 360f, color);
            DrawLabel(ctx, cx, cy, dia, color, indeterminate: true);
            return;
        }

        // Determinate: full-sweep track + a progress arc clipped to the current fraction. Track is
        // Surface3, not Surface2 — "a ring floats on the card, so it needs the visible step, not
        // the sunken well" (status.md anatomy); Surface2 vanished on overlay hosts in dark (SF-19).
        ArcPainter.DrawArc(ctx, x, y, dia, t, StartAngle, TotalSweep, Tokens.Surface3);
        float progressSweep = CurrentFraction() * TotalSweep;
        if (progressSweep > 0.01f)
            ArcPainter.DrawArc(ctx, x, y, dia, t, StartAngle, progressSweep, color);
        DrawLabel(ctx, cx, cy, dia, color, indeterminate: false);
    }

    private int PercentValue
    {
        get
        {
            var range = Max - Min;
            if (range <= 0)
                return 0;
            return (int)Math.Round((_value - Min) / range * 100.0);
        }
    }

    private void DrawLabel(IDrawingContext ctx, float cx, float cy, float dia, Color color, bool indeterminate)
    {
        if (indeterminate)
        {
            if (!string.IsNullOrEmpty(Label))
                DrawCenterText(ctx, Label!, cx, cy, dia);
            return;
        }

        if (CheckmarkOnComplete && Max > Min && _value >= Max)
        {
            DrawCheck(ctx, cx, cy, dia, color);
            return;
        }

        if (!ShowLabel)
            return;

        DrawCenterText(ctx, Label ?? $"{PercentValue}%", cx, cy, dia);
    }

    private void DrawCenterText(IDrawingContext ctx, string text, float cx, float cy, float dia)
    {
        float boxW = dia;
        float boxH = LabelFontSize * 1.6f;
        ThemeRenderer.DrawText(
            ctx,
            text,
            Tokens.Foreground,
            cx - boxW / 2f,
            cy - boxH / 2f,
            boxW,
            boxH,
            LabelFontSize,
            Tokens.FontWeightBold,
            hAlign: 1,
            vAlign: 1
        );
    }

    // Checkmark built from two line segments in an 18×18 reference box (the MultiSelect
    // check geometry), scaled to ~55% of the ring and centered.
    private void DrawCheck(IDrawingContext ctx, float cx, float cy, float dia, Color color)
    {
        float cs = dia * 0.55f;
        float bx = cx - cs / 2f;
        float by = cy - cs / 2f;
        float sc = cs / 18f;
        float lw = MathF.Max(2f, StrokeWidth * 0.6f);
        ctx.DrawLine(bx + 4 * sc, by + 9 * sc, bx + 7 * sc, by + 12 * sc, color, lw);
        ctx.DrawLine(bx + 7 * sc, by + 12 * sc, bx + 13 * sc, by + 6 * sc, color, lw);
    }

    internal float TotalSweepDegreesForTest => TotalSweep;
    internal float ProgressSweepDegreesForTest => CurrentFraction() * TotalSweep;

    internal void PaintContentForTest(IDrawingContext ctx, Layout.Rectangle contentArea) => OnPaintContent(ctx, contentArea);

    public override void ArrangeOverride(Layout.Rectangle bounds)
    {
        base.ArrangeOverride(bounds);
        if (!_initialized)
        {
            _drawnFraction = TargetFraction; // the first frame is not animated
            _initialized = true;
        }
        UpdateAnimationState();
    }

    void IFrameTickable.OnFrameTick(float deltaMs)
    {
        if (_isIndeterminate)
        {
            _spin += deltaMs / SpinPeriodMs;
            if (_spin > 1f)
                _spin -= 1f;
            return; // stay registered while spinning
        }

        if (_animatingValue)
        {
            float target = TargetFraction;
            // A zeroed TweenMs yields step = +Infinity (float division, not a throw), which the
            // Min/Max clamp below immediately snaps to target.
            float step = deltaMs / MotionSettings.Clamp(TweenMs);
            if (MathF.Abs(target - _drawnFraction) <= step)
            {
                _drawnFraction = target;
                _animatingValue = false;
            }
            else
            {
                _drawnFraction += MathF.Sign(target - _drawnFraction) * step;
            }
        }

        if (!_isIndeterminate && !_animatingValue)
        {
            TickScheduler?.UnregisterContinuous(this);
            TickScheduler = null;
        }
    }

    private void UpdateAnimationState()
    {
        if (_isIndeterminate || _animatingValue)
            EnsureRegistered();
        else if (TickScheduler is not null)
        {
            TickScheduler.UnregisterContinuous(this);
            TickScheduler = null;
        }
    }

    private void EnsureRegistered()
    {
        if (TickScheduler is null && IsVisualNode && OwnerWindow?.FrameScheduler is { } fs)
        {
            TickScheduler = fs;
            TickScheduler.RegisterContinuous(this);
        }
    }

    protected override void OnDisposing()
    {
        TickScheduler?.UnregisterContinuous(this);
        TickScheduler = null;
        base.OnDisposing();
    }

    internal float SpinDegreesForTest => _spin * 360f;
    internal float DrawnFractionForTest => CurrentFraction();

    // Test-only: start a value tween without the live-scheduler gate so OnFrameTick easing
    // can be exercised headlessly. Freezes the current displayed fraction as the start.
    internal void AnimateToForTest(double value)
    {
        _drawnFraction = CurrentFraction();
        _value = Math.Clamp(value, Min, Max);
        _animatingValue = true;
    }
}
