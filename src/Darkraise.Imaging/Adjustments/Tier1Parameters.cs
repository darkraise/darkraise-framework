using System.Collections.Immutable;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Adjustments;

public sealed record CurveDefinition(ImmutableArray<PointD> Points)
{
    public void Validate()
    {
        if (Points.Length is < 2 or > 16)
            throw new AdjustmentParameterException(
                $"Curve needs 2..16 points (was {Points.Length})"
            );
        for (int i = 0; i < Points.Length; i++)
        {
            AdjustmentParameters.Range("curve.x", Points[i].X, 0, 1);
            AdjustmentParameters.Range("curve.y", Points[i].Y, 0, 1);
            if (i > 0 && Points[i].X <= Points[i - 1].X)
                throw new AdjustmentParameterException(
                    "Curve x values must be strictly increasing"
                );
        }
    }
}

public sealed record CurvesParameters(
    CurveDefinition? Composite,
    CurveDefinition? Red,
    CurveDefinition? Green,
    CurveDefinition? Blue
) : AdjustmentParameters
{
    public override AdjustmentKind Kind => AdjustmentKind.Curves;

    public override void Validate()
    {
        Composite?.Validate();
        Red?.Validate();
        Green?.Validate();
        Blue?.Validate();
    }
}

public sealed record LevelsChannel(
    double InputBlack,
    double InputWhite,
    double Gamma,
    double OutputBlack,
    double OutputWhite
);

public sealed record LevelsParameters(
    LevelsChannel Composite,
    LevelsChannel? Red,
    LevelsChannel? Green,
    LevelsChannel? Blue
) : AdjustmentParameters
{
    public override AdjustmentKind Kind => AdjustmentKind.Levels;

    public override void Validate()
    {
        foreach (var ch in new[] { Composite, Red, Green, Blue })
        {
            if (ch is null)
                continue;
            Range("levels.inputBlack", ch.InputBlack, 0, 1);
            Range("levels.inputWhite", ch.InputWhite, 0, 1);
            Range("levels.gamma", ch.Gamma, 0.01, 9.99);
            Range("levels.outputBlack", ch.OutputBlack, 0, 1);
            Range("levels.outputWhite", ch.OutputWhite, 0, 1);
            if (ch.InputWhite <= ch.InputBlack)
                throw new AdjustmentParameterException("levels.inputWhite must exceed inputBlack");
        }
    }
}

public sealed record HueSaturationParameters(
    double Hue,
    double Saturation,
    double Lightness,
    bool Colorize,
    double ColorizeHue,
    double ColorizeSaturation,
    double ColorizeLightness
) : AdjustmentParameters
{
    public override AdjustmentKind Kind => AdjustmentKind.HueSaturation;

    public override void Validate()
    {
        Range("hue", Hue, -180, 180);
        Range("saturation", Saturation, -100, 100);
        Range("lightness", Lightness, -100, 100);
        // Checked regardless of the Colorize flag: all three persist to .dfp either way. The hue bound is
        // [0,360] rather than a wrap because HslMath.Hue rotates its parameter exactly once, so a hue
        // outside one turn falls through to p instead of wrapping.
        Range("colorizeHue", ColorizeHue, 0, 360);
        Range("colorizeSaturation", ColorizeSaturation, 0, 100);
        Range("colorizeLightness", ColorizeLightness, -100, 100);
    }
}

public sealed record BrightnessContrastParameters(double Brightness, double Contrast)
    : AdjustmentParameters
{
    public override AdjustmentKind Kind => AdjustmentKind.BrightnessContrast;

    public override void Validate()
    {
        Range("brightness", Brightness, -150, 150);
        Range("contrast", Contrast, -50, 100);
    }
}

public sealed record ExposureParameters(double Exposure, double Offset, double GammaCorrection)
    : AdjustmentParameters
{
    public override AdjustmentKind Kind => AdjustmentKind.Exposure;

    public override void Validate()
    {
        Range("exposure", Exposure, -20, 20);
        Range("offset", Offset, -0.5, 0.5);
        Range("gammaCorrection", GammaCorrection, 0.01, 9.99);
    }
}

public sealed record VibranceParameters(double Vibrance, double Saturation) : AdjustmentParameters
{
    public override AdjustmentKind Kind => AdjustmentKind.Vibrance;

    public override void Validate()
    {
        Range("vibrance", Vibrance, -100, 100);
        Range("saturation", Saturation, -100, 100);
    }
}

public readonly record struct ToneRangeShift(
    double CyanRed,
    double MagentaGreen,
    double YellowBlue
);

public sealed record ColorBalanceParameters(
    ToneRangeShift Shadows,
    ToneRangeShift Midtones,
    ToneRangeShift Highlights,
    bool PreserveLuminosity
) : AdjustmentParameters
{
    public override AdjustmentKind Kind => AdjustmentKind.ColorBalance;

    public override void Validate()
    {
        foreach (
            var (n, s) in new[]
            {
                ("shadows", Shadows),
                ("midtones", Midtones),
                ("highlights", Highlights),
            }
        )
        {
            Range($"{n}.cr", s.CyanRed, -100, 100);
            Range($"{n}.mg", s.MagentaGreen, -100, 100);
            Range($"{n}.yb", s.YellowBlue, -100, 100);
        }
    }
}

public sealed record BlackAndWhiteParameters(
    double Reds,
    double Yellows,
    double Greens,
    double Cyans,
    double Blues,
    double Magentas,
    bool Tint,
    ColorRgba TintColor
) : AdjustmentParameters
{
    public override AdjustmentKind Kind => AdjustmentKind.BlackAndWhite;

    public override void Validate()
    {
        foreach (
            var (n, v) in new[]
            {
                ("reds", Reds),
                ("yellows", Yellows),
                ("greens", Greens),
                ("cyans", Cyans),
                ("blues", Blues),
                ("magentas", Magentas),
            }
        )
            Range(n, v, -200, 300);
    }
}

public sealed record InvertParameters : AdjustmentParameters
{
    public override AdjustmentKind Kind => AdjustmentKind.Invert;

    public override void Validate() { }
}
