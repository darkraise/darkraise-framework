namespace Darkraise.Models.Rendering;

/// <summary>How a model is drawn.</summary>
public sealed record RenderOptions
{
    /// <summary>The colour of pixels no surface covers; transparent by default.</summary>
    public RenderColor Background { get; init; }

    /// <summary>Samples per pixel along each axis: 1, or 2 for 2×2 supersampling.</summary>
    public int Supersampling { get; init; } = 1;
}

/// <summary>An sRGB colour with straight alpha.</summary>
/// <param name="R">Red.</param>
/// <param name="G">Green.</param>
/// <param name="B">Blue.</param>
/// <param name="A">Alpha.</param>
public readonly record struct RenderColor(byte R, byte G, byte B, byte A);
