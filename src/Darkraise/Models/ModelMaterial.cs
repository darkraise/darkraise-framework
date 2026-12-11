using System.Numerics;

namespace Darkraise.Models;

/// <summary>A metallic-roughness material. Colour factors are linear; a texture slot's texture multiplies its factor.</summary>
public sealed record ModelMaterial
{
    /// <summary>The material's name, or null when it has none.</summary>
    public string? Name { get; init; }

    /// <summary>The base colour, linear RGBA.</summary>
    public Vector4 BaseColorFactor { get; init; } = Vector4.One;

    /// <summary>The base colour texture (sRGB), or null.</summary>
    public TextureSlot? BaseColorTexture { get; init; }

    /// <summary>The metalness, 0 to 1.</summary>
    public float MetallicFactor { get; init; } = 1;

    /// <summary>The roughness, 0 to 1.</summary>
    public float RoughnessFactor { get; init; } = 1;

    /// <summary>The texture whose blue channel is metalness and green roughness, or null.</summary>
    public TextureSlot? MetallicRoughnessTexture { get; init; }

    /// <summary>The tangent-space normal texture, or null.</summary>
    public TextureSlot? NormalTexture { get; init; }

    /// <summary>The scale of the normal texture's X and Y.</summary>
    public float NormalScale { get; init; } = 1;

    /// <summary>The texture whose red channel is ambient occlusion, or null.</summary>
    public TextureSlot? OcclusionTexture { get; init; }

    /// <summary>How much of the occlusion applies, 0 to 1.</summary>
    public float OcclusionStrength { get; init; } = 1;

    /// <summary>The emissive texture (sRGB), or null.</summary>
    public TextureSlot? EmissiveTexture { get; init; }

    /// <summary>The emitted colour, linear RGB.</summary>
    public Vector3 EmissiveFactor { get; init; } = Vector3.Zero;

    /// <summary>How the base colour's alpha is used.</summary>
    public AlphaMode AlphaMode { get; init; } = AlphaMode.Opaque;

    /// <summary>The alpha below which <see cref="AlphaMode.Mask"/> discards a pixel.</summary>
    public float AlphaCutoff { get; init; } = 0.5f;

    /// <summary>Whether back faces are drawn.</summary>
    public bool DoubleSided { get; init; }

    /// <summary>
    /// Where the material was read from when not from the model's own file, such as a Unity <c>.mat</c> file's path
    /// below its project, or a description such as "Unity default material"; null for the model's own.
    /// </summary>
    public string? Source { get; init; }
}

/// <summary>A material's use of a texture.</summary>
/// <param name="Texture">The texture's index.</param>
/// <param name="TexCoord">The texture coordinate set it is sampled with.</param>
public readonly record struct TextureSlot(int Texture, int TexCoord);

/// <summary>How a material's alpha is used.</summary>
public enum AlphaMode
{
    /// <summary>Alpha is ignored.</summary>
    Opaque,

    /// <summary>A pixel is drawn opaque when its alpha reaches the cutoff and discarded otherwise.</summary>
    Mask,

    /// <summary>A pixel is blended over what is behind it.</summary>
    Blend,
}
