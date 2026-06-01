namespace Darkraise.Win32UI.Builder;

using Darkraise.Win32UI.Layout;

public static class GridRow
{
    public static GridDefinition Auto => GridDefinition.Auto;

    public static GridDefinition Star(float weight = 1f) => GridDefinition.Star(weight);

    public static GridDefinition Pixel(float size) => GridDefinition.Pixel(size);
}
