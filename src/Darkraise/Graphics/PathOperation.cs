namespace Darkraise.Graphics;

/// <summary>What <see cref="GraphicsPath.Combine"/> keeps of two shapes.</summary>
public enum PathOperation
{
    /// <summary>What lies in either.</summary>
    Union,

    /// <summary>What lies in both.</summary>
    Intersection,

    /// <summary>What lies in the first and not in the second.</summary>
    Difference,

    /// <summary>What lies in exactly one.</summary>
    Exclusion,
}
