namespace Darkraise.Models.Rendering;

/// <summary>How a model is drawn.</summary>
public sealed record RenderOptions
{
    /// <summary>The colour of pixels no surface covers; transparent by default.</summary>
    public RenderColor Background { get; init; }

    /// <summary>How surfaces are coloured.</summary>
    public RenderMode Mode { get; init; } = RenderMode.Shaded;

    /// <summary>Samples per pixel along each axis: 1, or 2 for 2×2 supersampling.</summary>
    public int Supersampling { get; init; } = 1;
}

/// <summary>How a renderer colours surfaces.</summary>
public enum RenderMode
{
    /// <summary>Lit by the default light rig with the materials' metallic-roughness model, normal maps, occlusion and emission.</summary>
    Shaded,

    /// <summary>The base colour alone (factor, vertex colour and texture), with no light.</summary>
    Unlit,
}

/// <summary>An sRGB colour with straight alpha.</summary>
/// <param name="R">Red.</param>
/// <param name="G">Green.</param>
/// <param name="B">Blue.</param>
/// <param name="A">Alpha.</param>
public readonly record struct RenderColor(byte R, byte G, byte B, byte A);
