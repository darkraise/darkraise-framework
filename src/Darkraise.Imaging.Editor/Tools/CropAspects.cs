using System.Collections.Immutable;

namespace Darkraise.Imaging.Editor.Tools;

/// <summary>D140's one aspect list, shared by the editor's Crop tool and Develop's crop, in the order both show it.</summary>
public static class CropAspects
{
    public static ImmutableArray<AspectPreset> Order { get; } =
    [
        AspectPreset.Original,
        AspectPreset.Free,
        AspectPreset.Square,
        AspectPreset.FourFive,
        AspectPreset.ThreeTwo,
        AspectPreset.SixteenNine,
        AspectPreset.Custom,
    ];

    public static string Label(AspectPreset preset) =>
        preset switch
        {
            AspectPreset.Original => "Original",
            AspectPreset.Free => "Free",
            AspectPreset.Square => "1:1",
            AspectPreset.FourFive => "4:5",
            AspectPreset.ThreeTwo => "3:2",
            AspectPreset.SixteenNine => "16:9",
            AspectPreset.Custom => "Custom",
            _ => throw new ArgumentOutOfRangeException(nameof(preset), preset, null),
        };

    /// <summary>Width over height as the label reads it, or null for Original, Free and Custom, which only a crop can resolve.</summary>
    public static double? FixedRatio(AspectPreset preset) =>
        preset switch
        {
            AspectPreset.Square => 1.0,
            AspectPreset.FourFive => 4.0 / 5.0,
            AspectPreset.ThreeTwo => 3.0 / 2.0,
            AspectPreset.SixteenNine => 16.0 / 9.0,
            _ => null,
        };
}
