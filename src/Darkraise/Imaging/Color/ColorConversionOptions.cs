using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Color;

/// <summary>
/// How a colour conversion is carried out. <see cref="ColorTransform.Create"/> reads <see cref="Intent"/> and
/// <see cref="BlackPointCompensation"/>; the other members are for a conversion that resolves the profile and the
/// format of its pixels itself.
/// </summary>
public sealed record ColorConversionOptions
{
    internal static ColorConversionOptions Default { get; } = new();

    /// <summary>Creates the default options, changed with an object initializer.</summary>
    public ColorConversionOptions() { }

    /// <summary>The rendering intent. The default is <see cref="RenderingIntent.RelativeColorimetric"/>.</summary>
    public RenderingIntent Intent { get; init; } = RenderingIntent.RelativeColorimetric;

    /// <summary>
    /// Whether the source's black is mapped to the target's, so shadows keep their detail. The default is true. The
    /// absolute colorimetric intent never compensates, and the perceptual and saturation intents always do when the
    /// target is a version 4 profile.
    /// </summary>
    public bool BlackPointCompensation { get; init; } = true;

    /// <summary>The pixel format to convert to; null derives it from the source's format.</summary>
    public PixelFormat? TargetFormat { get; init; }

    /// <summary>
    /// The profile CMYK pixels without a usable embedded profile are taken to be in; null converts them with the ink
    /// formula.
    /// </summary>
    public ColorProfile? DefaultCmykProfile { get; init; }

    /// <summary>
    /// Whether an embedded profile that cannot be used fails the conversion. The default is false: the profile is
    /// treated as absent and the conversion reports it.
    /// </summary>
    public bool StrictProfiles { get; init; }

    /// <summary>The limits an embedded profile is parsed under.</summary>
    public ColorProfileLimits Limits { get; init; } = new();
}
