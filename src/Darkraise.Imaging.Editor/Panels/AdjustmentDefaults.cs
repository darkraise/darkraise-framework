using System.Collections.Immutable;
using Darkraise.Imaging.Adjustments;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Editor.Panels;

/// <summary>
/// What a newly created adjustment layer starts from, and what a field resets to. One source of truth for
/// both: a layer created with one set of defaults and reset to another would read as a bug in the
/// adjustment maths rather than as two tables that drifted.
///
/// <para>Every value here is the identity for its kind — creating an adjustment and touching nothing
/// leaves the picture exactly as it was — with one deliberate exception. Black &amp; White defaults to the
/// standard channel weights, because a Black &amp; White layer that changed nothing would be the surprise.
/// </para>
/// </summary>
public static class AdjustmentDefaults
{
    /// <summary>The FR-DOC-06 tier-1 kinds, in the order the menu and the Adjustments panel show them.</summary>
    public static readonly ImmutableArray<AdjustmentKind> Tier1 =
    [
        AdjustmentKind.Curves,
        AdjustmentKind.Levels,
        AdjustmentKind.HueSaturation,
        AdjustmentKind.BrightnessContrast,
        AdjustmentKind.Exposure,
        AdjustmentKind.Vibrance,
        AdjustmentKind.ColorBalance,
        AdjustmentKind.BlackAndWhite,
        AdjustmentKind.Invert,
    ];

    /// <summary>The name a new layer of this kind is created under, shown in the Layers panel.</summary>
    public static string NameFor(AdjustmentKind kind) =>
        kind switch
        {
            AdjustmentKind.Curves => "Curves",
            AdjustmentKind.Levels => "Levels",
            AdjustmentKind.HueSaturation => "Hue/Saturation",
            AdjustmentKind.BrightnessContrast => "Brightness/Contrast",
            AdjustmentKind.Exposure => "Exposure",
            AdjustmentKind.Vibrance => "Vibrance",
            AdjustmentKind.ColorBalance => "Color Balance",
            AdjustmentKind.BlackAndWhite => "Black & White",
            AdjustmentKind.Invert => "Invert",
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Not a tier-1 kind."),
        };

    public static AdjustmentParameters For(AdjustmentKind kind) =>
        kind switch
        {
            // All four slots null: CurvesEditorState already spells "no curve here" as null, and an
            // all-null CurvesParameters is exactly the identity transform.
            AdjustmentKind.Curves => new CurvesParameters(null, null, null, null),
            AdjustmentKind.Levels => new LevelsParameters(
                new LevelsChannel(InputBlack: 0, InputWhite: 1, Gamma: 1, OutputBlack: 0, OutputWhite: 1),
                null,
                null,
                null
            ),
            // Colorize is off, but its three values still persist and still validate, so they start at a
            // usable place rather than at zero saturation — checking the box would otherwise appear to do
            // nothing at all.
            AdjustmentKind.HueSaturation => new HueSaturationParameters(
                Hue: 0,
                Saturation: 0,
                Lightness: 0,
                Colorize: false,
                ColorizeHue: 0,
                ColorizeSaturation: 25,
                ColorizeLightness: 0
            ),
            AdjustmentKind.BrightnessContrast => new BrightnessContrastParameters(0, 0),
            AdjustmentKind.Exposure => new ExposureParameters(Exposure: 0, Offset: 0, GammaCorrection: 1),
            AdjustmentKind.Vibrance => new VibranceParameters(0, 0),
            AdjustmentKind.ColorBalance => new ColorBalanceParameters(
                Shadows: default,
                Midtones: default,
                Highlights: default,
                PreserveLuminosity: true
            ),
            AdjustmentKind.BlackAndWhite => new BlackAndWhiteParameters(
                Reds: 40,
                Yellows: 60,
                Greens: 40,
                Cyans: 60,
                Blues: 20,
                Magentas: 80,
                Tint: false,
                TintColor: SepiaTint
            ),
            AdjustmentKind.Invert => new InvertParameters(),
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Not a tier-1 kind."),
        };

    /// <summary>
    /// The built-in presets for a tier-1 kind (spec §6.4, R9): Default first, then three looks. A small
    /// table, not a file format. Invert has no parameters to vary, so it offers Default alone.
    /// </summary>
    public static ImmutableArray<AdjustmentPreset> PresetsFor(AdjustmentKind kind) =>
        kind switch
        {
            AdjustmentKind.Curves =>
            [
                Default(kind),
                new("Medium Contrast", Composite((0, 0), (0.25, 0.21), (0.75, 0.79), (1, 1))),
                new("Strong Contrast", Composite((0, 0), (0.25, 0.16), (0.75, 0.84), (1, 1))),
                new("Lighter", Composite((0, 0), (0.5, 0.6), (1, 1))),
            ],
            AdjustmentKind.Levels =>
            [
                Default(kind),
                new("Brighten Midtones", Levels(inputBlack: 0, inputWhite: 1, gamma: 1.3)),
                new("Darken Midtones", Levels(inputBlack: 0, inputWhite: 1, gamma: 0.75)),
                new("Increase Contrast", Levels(inputBlack: 0.06, inputWhite: 0.94, gamma: 1)),
            ],
            AdjustmentKind.HueSaturation =>
            [
                Default(kind),
                new("Boost Saturation", HueSaturationDefault with { Saturation = 30 }),
                new("Desaturate", HueSaturationDefault with { Saturation = -100 }),
                new("Sepia", HueSaturationDefault with { Colorize = true, ColorizeHue = 35, ColorizeSaturation = 25 }),
            ],
            AdjustmentKind.BrightnessContrast =>
            [
                Default(kind),
                new("Brighter", new BrightnessContrastParameters(30, 0)),
                new("Darker", new BrightnessContrastParameters(-30, 0)),
                new("More Contrast", new BrightnessContrastParameters(0, 40)),
            ],
            AdjustmentKind.Exposure =>
            [
                Default(kind),
                new("+1 Stop", new ExposureParameters(Exposure: 1, Offset: 0, GammaCorrection: 1)),
                new("-1 Stop", new ExposureParameters(Exposure: -1, Offset: 0, GammaCorrection: 1)),
                new("Lift Blacks", new ExposureParameters(Exposure: 0, Offset: 0.03, GammaCorrection: 1)),
            ],
            AdjustmentKind.Vibrance =>
            [
                Default(kind),
                new("Subtle", new VibranceParameters(25, 0)),
                new("Vivid", new VibranceParameters(50, 10)),
                new("Muted", new VibranceParameters(-40, 0)),
            ],
            AdjustmentKind.ColorBalance =>
            [
                Default(kind),
                new("Warm", Balance(shadows: default, midtones: new(15, 0, -15), highlights: default)),
                new("Cool", Balance(shadows: default, midtones: new(-15, 0, 15), highlights: default)),
                new("Teal and Orange", Balance(shadows: new(-15, 0, 15), midtones: default, highlights: new(10, 0, -10))),
            ],
            AdjustmentKind.BlackAndWhite =>
            [
                Default(kind),
                new("Red Filter", Mono(reds: 120, yellows: 110, greens: -10, cyans: -50, blues: -50, magentas: 120)),
                new("Green Filter", Mono(reds: -40, yellows: 40, greens: 200, cyans: 60, blues: -40, magentas: -40)),
                new("Sepia", (BlackAndWhiteParameters)For(kind) with { Tint = true }),
            ],
            AdjustmentKind.Invert => [Default(kind)],
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Not a tier-1 kind."),
        };

    /// <summary>A kind's Default preset: its <see cref="For"/> parameters under the name every preset row starts with.</summary>
    internal static AdjustmentPreset Default(AdjustmentKind kind) => new("Default", For(kind));

    private static HueSaturationParameters HueSaturationDefault => (HueSaturationParameters)For(AdjustmentKind.HueSaturation);

    private static CurvesParameters Composite(params (double X, double Y)[] points) =>
        new(new CurveDefinition([.. points.Select(p => new PointD(p.X, p.Y))]), null, null, null);

    private static LevelsParameters Levels(double inputBlack, double inputWhite, double gamma) =>
        new(new LevelsChannel(inputBlack, inputWhite, gamma, OutputBlack: 0, OutputWhite: 1), null, null, null);

    private static ColorBalanceParameters Balance(ToneRangeShift shadows, ToneRangeShift midtones, ToneRangeShift highlights) =>
        new(shadows, midtones, highlights, PreserveLuminosity: true);

    private static BlackAndWhiteParameters Mono(
        double reds,
        double yellows,
        double greens,
        double cyans,
        double blues,
        double magentas
    ) => new(reds, yellows, greens, cyans, blues, magentas, Tint: false, TintColor: SepiaTint);

    /// <summary>The conventional warm tint a Black &amp; White layer offers when tinting is switched on.</summary>
    private static ColorRgba SepiaTint => new(225, 211, 179, 255);
}

/// <summary>One built-in adjustment preset (spec §6.4): what the tile's preset row calls it and the
/// parameters a new layer of that kind is created with.</summary>
public sealed record AdjustmentPreset(string Name, AdjustmentParameters Parameters);
