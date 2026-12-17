namespace Darkraise.Models;

/// <summary>A texture: an image and how it is sampled.</summary>
/// <param name="Image">The image's index, or null when the file names none the reader can use.</param>
/// <param name="Sampler">The filters and wrap modes.</param>
public sealed record ModelTexture(int? Image, TextureSampler Sampler);

/// <summary>How a texture is filtered and wrapped.</summary>
/// <param name="MagFilter">The filter when a texel covers more than a pixel.</param>
/// <param name="MinFilter">The filter when a texel covers less than a pixel.</param>
/// <param name="WrapS">The wrap mode across U.</param>
/// <param name="WrapT">The wrap mode across V.</param>
public sealed record TextureSampler(TextureFilter MagFilter, TextureMinFilter MinFilter, TextureWrap WrapS, TextureWrap WrapT)
{
    /// <summary>Linear filtering with linear mip blending, repeating both ways: what a texture without a sampler uses.</summary>
    public static TextureSampler Default { get; } =
        new(TextureFilter.Linear, TextureMinFilter.LinearMipmapLinear, TextureWrap.Repeat, TextureWrap.Repeat);
}

/// <summary>A magnification filter.</summary>
public enum TextureFilter
{
    /// <summary>The nearest texel.</summary>
    Nearest,

    /// <summary>The four nearest texels, blended.</summary>
    Linear,
}

/// <summary>A minification filter, within a mip level and between levels.</summary>
public enum TextureMinFilter
{
    /// <summary>The nearest texel of the full image.</summary>
    Nearest,

    /// <summary>Four texels of the full image, blended.</summary>
    Linear,

    /// <summary>The nearest texel of the nearest mip level.</summary>
    NearestMipmapNearest,

    /// <summary>Four texels of the nearest mip level, blended.</summary>
    LinearMipmapNearest,

    /// <summary>The nearest texel of the two nearest mip levels, blended.</summary>
    NearestMipmapLinear,

    /// <summary>Four texels of each of the two nearest mip levels, blended.</summary>
    LinearMipmapLinear,
}

/// <summary>What a texture coordinate outside 0 to 1 samples.</summary>
public enum TextureWrap
{
    /// <summary>The image repeats.</summary>
    Repeat,

    /// <summary>The edge texel.</summary>
    ClampToEdge,

    /// <summary>The image repeats, every other copy mirrored.</summary>
    MirroredRepeat,
}
