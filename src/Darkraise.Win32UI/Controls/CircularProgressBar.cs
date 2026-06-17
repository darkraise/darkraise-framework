namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;

public class CircularProgressBar : Control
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

    // Geometry / animation constants.
    private const float RingStartDeg = -90f; // 0° = east; −90° = top
    private const float RingSweepDeg = 360f;
    private const float GaugeStartDeg = 135f; // 270° arc, 90° gap centered at the bottom
    private const float GaugeSweepDeg = 270f;

    public double Value
    {
        get => _value;
        set
        {
            var clamped = Math.Clamp(value, Min, Max);
            if (clamped == _value)
                return;
            _value = clamped;
            Invalidate();
        }
    }

    public double Min { get; set; }
    public double Max { get; set; } = 100;
    public bool IsIndeterminate
    {
        get => _isIndeterminate;
        set
        {
            if (_isIndeterminate == value)
                return;
            _isIndeterminate = value;
            Invalidate();
        }
    }

    public CircularProgressShape Shape { get; set; } = CircularProgressShape.Ring;
    public SemanticVariant Variant { get; set; } = SemanticVariant.Default;
    public CircularProgressSize Size { get; set; } = CircularProgressSize.Md;
    public int Thickness { get; set; }

    public bool ShowLabel { get; set; } = true;
    public string? Label { get; set; }
    public bool CheckmarkOnComplete { get; set; } = true;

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

    // The displayed fraction. Without the value tween (added later) this is just the target.
    private float CurrentFraction() => TargetFraction;

    // ── Style helpers ──
    private Color VariantColor => Variant.Colors(Tokens)?.Base ?? Tokens.Primary.Base;

    private int DiameterDefault =>
        Size switch
        {
            CircularProgressSize.Sm => 32,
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
            return new Layout.Size(Width, Height);
        int d = DiameterDefault;
        return new Layout.Size(HasExplicitWidth ? Width : d, HasExplicitHeight ? Height : d);
    }
}
