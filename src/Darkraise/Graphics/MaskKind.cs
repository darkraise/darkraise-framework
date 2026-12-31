namespace Darkraise.Graphics;

/// <summary>What of a group's picture a <see cref="Mask"/> is made from.</summary>
public enum MaskKind
{
    /// <summary>Its alpha.</summary>
    Alpha,

    /// <summary>The luminosity of its colours over a backdrop.</summary>
    Luminosity,
}
