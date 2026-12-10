namespace Darkraise.Imaging.Color;

/// <summary>The identity of a colour profile: two profiles with equal ids are the same profile.</summary>
/// <param name="Name">The id's name: a built-in's name, such as "sRGB", or for a parsed profile one derived from its content.</param>
public readonly record struct ColorProfileId(string Name)
{
    /// <summary>The id of the built-in sRGB profile.</summary>
    public static ColorProfileId SRgb => new("sRGB");
}
