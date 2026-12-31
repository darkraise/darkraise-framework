namespace Darkraise.Graphics;

/// <summary>
/// How a colour mixes with what lies under it: the blend modes of PDF 1.7 (11.3.5) and of the W3C's compositing
/// specification, on the colours as they are stored.
/// </summary>
public enum PaintBlend
{
    /// <summary>The colour covers what lies under it.</summary>
    Normal,

    /// <summary>The product of both.</summary>
    Multiply,

    /// <summary>The product of both, taken from white.</summary>
    Screen,

    /// <summary><see cref="Multiply"/> where the lower colour is dark, <see cref="Screen"/> where it is light.</summary>
    Overlay,

    /// <summary>The darker of both, for each part.</summary>
    Darken,

    /// <summary>The lighter of both, for each part.</summary>
    Lighten,

    /// <summary>The lower colour made lighter by the upper one.</summary>
    ColorDodge,

    /// <summary>The lower colour made darker by the upper one.</summary>
    ColorBurn,

    /// <summary><see cref="Multiply"/> where the upper colour is dark, <see cref="Screen"/> where it is light.</summary>
    HardLight,

    /// <summary>The lower colour made a little darker or lighter.</summary>
    SoftLight,

    /// <summary>The distance between both.</summary>
    Difference,

    /// <summary>Like <see cref="Difference"/>, with less contrast.</summary>
    Exclusion,

    /// <summary>The upper colour's hue with the lower one's saturation and luminosity.</summary>
    Hue,

    /// <summary>The upper colour's saturation with the lower one's hue and luminosity.</summary>
    Saturation,

    /// <summary>The upper colour's hue and saturation with the lower one's luminosity.</summary>
    Color,

    /// <summary>The upper colour's luminosity with the lower one's hue and saturation.</summary>
    Luminosity,
}
