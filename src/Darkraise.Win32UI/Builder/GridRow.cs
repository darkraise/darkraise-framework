namespace Darkraise.Win32UI.Builder;

using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>Shorthand factory for <see cref="GridDefinition"/> tracks used with <see cref="GridPanelBuilder"/>.</summary>
public static class GridRow
{
    /// <summary>A track sized to its content.</summary>
    public static GridDefinition Auto => GridDefinition.Auto;

    /// <summary>A track taking a weighted share of the remaining space.</summary>
    [ThemeExempt(
        "analyzer false positive: the parameter is a proportional track weight (1 = equal share of remaining "
            + "space), matched only because it is named 'weight' — layout math, not a font weight"
    )]
    public static GridDefinition Star(float weight = 1f) => GridDefinition.Star(weight);

    /// <summary>A fixed-size track in pixels.</summary>
    public static GridDefinition Pixel(float size) => GridDefinition.Pixel(size);
}
