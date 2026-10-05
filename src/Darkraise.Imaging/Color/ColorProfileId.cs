namespace Darkraise.Imaging.Color;

public readonly record struct ColorProfileId(string Name)
{
    public static ColorProfileId SRgb => new("sRGB");
}
