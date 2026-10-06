using System.Collections.Immutable;
using Darkraise.Imaging.Adjustments;

namespace Darkraise.Imaging.Editor.Panels;

/// <summary>
/// One control in an adjustment's editor. The renderer (PropertiesPanelView) knows these four shapes and
/// nothing about any particular adjustment, which is what keeps the scrub lifecycle in one place instead
/// of nine.
/// </summary>
public abstract record FieldSpec(string Label);

/// <summary>
/// A continuous value. <paramref name="Get"/> reads it out of a parameter record and
/// <paramref name="Set"/> returns a NEW record with it changed — the records are immutable, so a setter
/// is a `with` expression, never a mutation.
/// </summary>
public sealed record SliderField(
    string Label,
    double Min,
    double Max,
    double Step,
    Func<AdjustmentParameters, double> Get,
    Func<AdjustmentParameters, double, AdjustmentParameters> Set
) : FieldSpec(Label);

public sealed record CheckField(
    string Label,
    Func<AdjustmentParameters, bool> Get,
    Func<AdjustmentParameters, bool, AdjustmentParameters> Set
) : FieldSpec(Label);

/// <summary>The custom curve plot; its state lives in PropertiesPanelViewModel.Curves.</summary>
public sealed record CurveField() : FieldSpec("Curve");

/// <summary>The engine-computed histogram drawn behind the plot or the Levels sliders.</summary>
public sealed record HistogramField() : FieldSpec("Histogram");

/// <summary>
/// Which controls each tier-1 kind gets, in display order.
///
/// <para><b>Every range here is copied from the parameter record's own Validate().</b> A range invented
/// here would be invisible on screen — the slider would stop early, or offer a value the engine rejects
/// when the drag commits. AdjustmentFormSpecTests drives every field to both ends and validates the
/// result, which is the guard that keeps this table honest.</para>
/// </summary>
public static class AdjustmentFormSpec
{
    /// <summary>
    /// The smallest gap Levels keeps between input black and input white. Validate() demands
    /// InputWhite > InputBlack strictly, so the two sliders clamp against each other here rather than
    /// throwing inside a live scrub.
    /// </summary>
    private const double LevelsMinGap = 0.01;

    public static ImmutableArray<FieldSpec> Fields(AdjustmentKind kind) =>
        kind switch
        {
            AdjustmentKind.Curves => [new HistogramField(), new CurveField()],
            AdjustmentKind.Levels => LevelsFields,
            AdjustmentKind.HueSaturation => HueSaturationFields,
            AdjustmentKind.BrightnessContrast => BrightnessContrastFields,
            AdjustmentKind.Exposure => ExposureFields,
            AdjustmentKind.Vibrance => VibranceFields,
            AdjustmentKind.ColorBalance => ColorBalanceFields,
            AdjustmentKind.BlackAndWhite => BlackAndWhiteFields,
            AdjustmentKind.Invert => [],
            _ => [],
        };

    // ── Levels ───────────────────────────────────────────────────────────────

    private static LevelsParameters Levels(AdjustmentParameters p) => (LevelsParameters)p;

    private static AdjustmentParameters WithComposite(
        AdjustmentParameters p,
        LevelsChannel channel
    ) => Levels(p) with { Composite = channel };

    private static readonly ImmutableArray<FieldSpec> LevelsFields =
    [
        new HistogramField(),
        new SliderField(
            "Input black",
            0,
            1 - LevelsMinGap,
            0.005,
            p => Levels(p).Composite.InputBlack,
            (p, v) =>
            {
                var c = Levels(p).Composite;
                return WithComposite(
                    p,
                    c with
                    {
                        InputBlack = Math.Min(v, c.InputWhite - LevelsMinGap),
                    }
                );
            }
        ),
        new SliderField(
            "Input white",
            LevelsMinGap,
            1,
            0.005,
            p => Levels(p).Composite.InputWhite,
            (p, v) =>
            {
                var c = Levels(p).Composite;
                return WithComposite(
                    p,
                    c with
                    {
                        InputWhite = Math.Max(v, c.InputBlack + LevelsMinGap),
                    }
                );
            }
        ),
        new SliderField(
            "Gamma",
            0.01,
            9.99,
            0.01,
            p => Levels(p).Composite.Gamma,
            (p, v) => WithComposite(p, Levels(p).Composite with { Gamma = v })
        ),
        new SliderField(
            "Output black",
            0,
            1,
            0.005,
            p => Levels(p).Composite.OutputBlack,
            (p, v) => WithComposite(p, Levels(p).Composite with { OutputBlack = v })
        ),
        new SliderField(
            "Output white",
            0,
            1,
            0.005,
            p => Levels(p).Composite.OutputWhite,
            (p, v) => WithComposite(p, Levels(p).Composite with { OutputWhite = v })
        ),
    ];

    // ── Hue/Saturation ───────────────────────────────────────────────────────

    private static HueSaturationParameters Hs(AdjustmentParameters p) => (HueSaturationParameters)p;

    private static readonly ImmutableArray<FieldSpec> HueSaturationFields =
    [
        new SliderField("Hue", -180, 180, 1, p => Hs(p).Hue, (p, v) => Hs(p) with { Hue = v }),
        new SliderField(
            "Saturation",
            -100,
            100,
            1,
            p => Hs(p).Saturation,
            (p, v) => Hs(p) with { Saturation = v }
        ),
        new SliderField(
            "Lightness",
            -100,
            100,
            1,
            p => Hs(p).Lightness,
            (p, v) => Hs(p) with { Lightness = v }
        ),
        new CheckField("Colorize", p => Hs(p).Colorize, (p, v) => Hs(p) with { Colorize = v }),
        new SliderField(
            "Colorize hue",
            0,
            360,
            1,
            p => Hs(p).ColorizeHue,
            (p, v) => Hs(p) with { ColorizeHue = v }
        ),
        new SliderField(
            "Colorize saturation",
            0,
            100,
            1,
            p => Hs(p).ColorizeSaturation,
            (p, v) => Hs(p) with { ColorizeSaturation = v }
        ),
        new SliderField(
            "Colorize lightness",
            -100,
            100,
            1,
            p => Hs(p).ColorizeLightness,
            (p, v) => Hs(p) with { ColorizeLightness = v }
        ),
    ];

    // ── Brightness/Contrast, Exposure, Vibrance ──────────────────────────────

    private static BrightnessContrastParameters Bc(AdjustmentParameters p) =>
        (BrightnessContrastParameters)p;

    private static readonly ImmutableArray<FieldSpec> BrightnessContrastFields =
    [
        new SliderField(
            "Brightness",
            -150,
            150,
            1,
            p => Bc(p).Brightness,
            (p, v) => Bc(p) with { Brightness = v }
        ),
        new SliderField(
            "Contrast",
            -50,
            100,
            1,
            p => Bc(p).Contrast,
            (p, v) => Bc(p) with { Contrast = v }
        ),
    ];

    private static ExposureParameters Ex(AdjustmentParameters p) => (ExposureParameters)p;

    private static readonly ImmutableArray<FieldSpec> ExposureFields =
    [
        new SliderField(
            "Exposure",
            -20,
            20,
            0.01,
            p => Ex(p).Exposure,
            (p, v) => Ex(p) with { Exposure = v }
        ),
        new SliderField(
            "Offset",
            -0.5,
            0.5,
            0.001,
            p => Ex(p).Offset,
            (p, v) => Ex(p) with { Offset = v }
        ),
        new SliderField(
            "Gamma",
            0.01,
            9.99,
            0.01,
            p => Ex(p).GammaCorrection,
            (p, v) => Ex(p) with { GammaCorrection = v }
        ),
    ];

    private static VibranceParameters Vib(AdjustmentParameters p) => (VibranceParameters)p;

    private static readonly ImmutableArray<FieldSpec> VibranceFields =
    [
        new SliderField(
            "Vibrance",
            -100,
            100,
            1,
            p => Vib(p).Vibrance,
            (p, v) => Vib(p) with { Vibrance = v }
        ),
        new SliderField(
            "Saturation",
            -100,
            100,
            1,
            p => Vib(p).Saturation,
            (p, v) => Vib(p) with { Saturation = v }
        ),
    ];

    // ── Color Balance ────────────────────────────────────────────────────────

    private static ColorBalanceParameters Cb(AdjustmentParameters p) => (ColorBalanceParameters)p;

    private static SliderField ToneField(
        string label,
        Func<ColorBalanceParameters, ToneRangeShift> read,
        Func<ColorBalanceParameters, ToneRangeShift, ColorBalanceParameters> write,
        Func<ToneRangeShift, double> get,
        Func<ToneRangeShift, double, ToneRangeShift> set
    ) =>
        new(
            label,
            -100,
            100,
            1,
            p => get(read(Cb(p))),
            (p, v) =>
            {
                var parameters = Cb(p);
                return write(parameters, set(read(parameters), v));
            }
        );

    private static readonly ImmutableArray<FieldSpec> ColorBalanceFields =
    [
        ToneField(
            "Shadows cyan/red",
            p => p.Shadows,
            (p, s) => p with { Shadows = s },
            s => s.CyanRed,
            (s, v) => s with { CyanRed = v }
        ),
        ToneField(
            "Shadows magenta/green",
            p => p.Shadows,
            (p, s) => p with { Shadows = s },
            s => s.MagentaGreen,
            (s, v) => s with { MagentaGreen = v }
        ),
        ToneField(
            "Shadows yellow/blue",
            p => p.Shadows,
            (p, s) => p with { Shadows = s },
            s => s.YellowBlue,
            (s, v) => s with { YellowBlue = v }
        ),
        ToneField(
            "Midtones cyan/red",
            p => p.Midtones,
            (p, s) => p with { Midtones = s },
            s => s.CyanRed,
            (s, v) => s with { CyanRed = v }
        ),
        ToneField(
            "Midtones magenta/green",
            p => p.Midtones,
            (p, s) => p with { Midtones = s },
            s => s.MagentaGreen,
            (s, v) => s with { MagentaGreen = v }
        ),
        ToneField(
            "Midtones yellow/blue",
            p => p.Midtones,
            (p, s) => p with { Midtones = s },
            s => s.YellowBlue,
            (s, v) => s with { YellowBlue = v }
        ),
        ToneField(
            "Highlights cyan/red",
            p => p.Highlights,
            (p, s) => p with { Highlights = s },
            s => s.CyanRed,
            (s, v) => s with { CyanRed = v }
        ),
        ToneField(
            "Highlights magenta/green",
            p => p.Highlights,
            (p, s) => p with { Highlights = s },
            s => s.MagentaGreen,
            (s, v) => s with { MagentaGreen = v }
        ),
        ToneField(
            "Highlights yellow/blue",
            p => p.Highlights,
            (p, s) => p with { Highlights = s },
            s => s.YellowBlue,
            (s, v) => s with { YellowBlue = v }
        ),
        new CheckField(
            "Preserve luminosity",
            p => Cb(p).PreserveLuminosity,
            (p, v) => Cb(p) with { PreserveLuminosity = v }
        ),
    ];

    // ── Black & White ────────────────────────────────────────────────────────

    private static BlackAndWhiteParameters Bw(AdjustmentParameters p) => (BlackAndWhiteParameters)p;

    private static readonly ImmutableArray<FieldSpec> BlackAndWhiteFields =
    [
        new SliderField("Reds", -200, 300, 1, p => Bw(p).Reds, (p, v) => Bw(p) with { Reds = v }),
        new SliderField(
            "Yellows",
            -200,
            300,
            1,
            p => Bw(p).Yellows,
            (p, v) => Bw(p) with { Yellows = v }
        ),
        new SliderField(
            "Greens",
            -200,
            300,
            1,
            p => Bw(p).Greens,
            (p, v) => Bw(p) with { Greens = v }
        ),
        new SliderField(
            "Cyans",
            -200,
            300,
            1,
            p => Bw(p).Cyans,
            (p, v) => Bw(p) with { Cyans = v }
        ),
        new SliderField(
            "Blues",
            -200,
            300,
            1,
            p => Bw(p).Blues,
            (p, v) => Bw(p) with { Blues = v }
        ),
        new SliderField(
            "Magentas",
            -200,
            300,
            1,
            p => Bw(p).Magentas,
            (p, v) => Bw(p) with { Magentas = v }
        ),
        new CheckField("Tint", p => Bw(p).Tint, (p, v) => Bw(p) with { Tint = v }),
    ];
}
