namespace Darkraise.Imaging.Color;

/// <summary>How a conversion treats colours the target cannot reproduce and the two media's white points.</summary>
public enum RenderingIntent
{
    /// <summary>Compresses the source gamut into the target's, keeping the relations between colours.</summary>
    Perceptual,

    /// <summary>Maps the source's white to the target's and keeps every in-gamut colour.</summary>
    RelativeColorimetric,

    /// <summary>Keeps saturation at the cost of hue and lightness.</summary>
    Saturation,

    /// <summary>Keeps every in-gamut colour as measured, the source's white included.</summary>
    AbsoluteColorimetric,
}
