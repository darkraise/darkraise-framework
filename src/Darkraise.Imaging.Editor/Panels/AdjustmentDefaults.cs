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
                new LevelsChannel(
                    InputBlack: 0,
                    InputWhite: 1,
                    Gamma: 1,
                    OutputBlack: 0,
                    OutputWhite: 1
                ),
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
            AdjustmentKind.Exposure => new ExposureParameters(
                Exposure: 0,
                Offset: 0,
                GammaCorrection: 1
            ),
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

    /// <summary>The conventional warm tint a Black &amp; White layer offers when tinting is switched on.</summary>
    private static ColorRgba SepiaTint => new(225, 211, 179, 255);
}
