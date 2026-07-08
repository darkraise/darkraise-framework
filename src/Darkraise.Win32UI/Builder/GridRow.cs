namespace Darkraise.Win32UI.Builder;

using Darkraise.Win32UI.Layout;

/// <summary>Shorthand factory for <see cref="GridDefinition"/> tracks used with <see cref="GridPanelBuilder"/>.</summary>
public static class GridRow
{
    /// <summary>A track sized to its content.</summary>
    public static GridDefinition Auto => GridDefinition.Auto;

    /// <summary>A track taking a weighted share of the remaining space.</summary>
    public static GridDefinition Star(float weight = 1f) => GridDefinition.Star(weight);

    /// <summary>A fixed-size track in pixels.</summary>
    public static GridDefinition Pixel(float size) => GridDefinition.Pixel(size);
}
