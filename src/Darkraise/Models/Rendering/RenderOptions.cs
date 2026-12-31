namespace Darkraise.Models.Rendering;

/// <summary>How a model is drawn.</summary>
public sealed record RenderOptions
{
    /// <summary>The colour of pixels no surface covers; transparent by default.</summary>
    public RenderColor Background { get; init; }

    /// <summary>How surfaces are coloured.</summary>
    public RenderMode Mode { get; init; } = RenderMode.Shaded;

    /// <summary>
    /// Samples per pixel along each axis: 1, or 2 for 2×2 supersampling. <see cref="SoftwareRenderer"/> also takes 4, for
    /// pictures whose edges have to be as smooth as those of an offline renderer.
    /// </summary>
    public int Supersampling { get; init; } = 1;

    /// <summary>The colour of the edges <see cref="RenderMode.Wireframe"/> and <see cref="RenderMode.ShadedWireframe"/> draw; its alpha is their opacity.</summary>
    public RenderColor WireColor { get; init; } = new(255, 255, 255, 255);

    /// <summary>The floor grid drawn with the model, or null for none.</summary>
    public FloorGrid? Grid { get; init; }

    /// <summary>The lights of <see cref="RenderMode.Shaded"/> and <see cref="RenderMode.ShadedWireframe"/>.</summary>
    public RenderLighting Lighting { get; init; } = RenderLighting.Default;
}

/// <summary>How a renderer colours surfaces.</summary>
public enum RenderMode
{
    /// <summary>Lit by the default light rig with the materials' metallic-roughness model, normal maps, occlusion and emission.</summary>
    Shaded,

    /// <summary>The base colour alone (factor, vertex colour and texture), with no light.</summary>
    Unlit,

    /// <summary>
    /// The edges of the triangles that are seen, one pixel wide in <see cref="RenderOptions.WireColor"/>, over the
    /// background: surfaces hide what is behind them but are not filled.
    /// </summary>
    Wireframe,

    /// <summary><see cref="Shaded"/> with the edges of <see cref="Wireframe"/> drawn over it.</summary>
    ShadedWireframe,

    /// <summary>
    /// The shading normal (normal map included) in model space, each component n stored as the byte (n + 1) / 2 × 255
    /// with no sRGB encoding, so a surface facing +Z reads (128, 128, 255).
    /// </summary>
    Normals,

    /// <summary>
    /// A checker of eight cells per unit of the first UV set, with no light: grey cells alternating with cells tinted
    /// red by U and green by V, so stretching, seams and flips show; the material's alpha still cuts and blends.
    /// </summary>
    UvChecker,
}

/// <summary>An sRGB colour with straight alpha.</summary>
/// <param name="R">Red.</param>
/// <param name="G">Green.</param>
/// <param name="B">Blue.</param>
/// <param name="A">Alpha.</param>
public readonly record struct RenderColor(byte R, byte G, byte B, byte A);
