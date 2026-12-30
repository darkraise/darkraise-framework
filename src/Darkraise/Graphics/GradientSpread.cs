namespace Darkraise.Graphics;

/// <summary>What a gradient paints before its start and after its end.</summary>
public enum GradientSpread
{
    /// <summary>The first colour before the start and the last one after the end.</summary>
    Pad,

    /// <summary>The gradient again and again.</summary>
    Repeat,

    /// <summary>The gradient again and again, every other time backwards.</summary>
    Reflect,

    /// <summary>Nothing.</summary>
    None,

    /// <summary>The first colour before the start, nothing after the end.</summary>
    PadStart,

    /// <summary>Nothing before the start, the last colour after the end.</summary>
    PadEnd,
}
