namespace Darkraise.Imaging.Codecs.Dds;

/// <summary>The stored format of an encoded DDS texture.</summary>
public enum DdsTextureFormat
{
    /// <summary>Uncompressed 8-bit red, green, blue, alpha: 32 bits a pixel, lossless.</summary>
    Rgba8,

    /// <summary>Uncompressed 8-bit blue, green, red, alpha: 32 bits a pixel, lossless.</summary>
    Bgra8,

    /// <summary>BC1 (DXT1): 4 bits a pixel, 5:6:5 colour, opaque or with one-bit alpha (<see cref="DdsAlphaHandling.Cutout"/>).</summary>
    Bc1,

    /// <summary>BC3 (DXT5): 8 bits a pixel, BC1 colour and an interpolated 8-bit alpha channel.</summary>
    Bc3,

    /// <summary>BC4: 4 bits a pixel, one channel (the red channel): heights, masks, roughness.</summary>
    Bc4,

    /// <summary>BC5: 8 bits a pixel, two channels (red and green): tangent-space normal maps.</summary>
    Bc5,

    /// <summary>BC7: 8 bits a pixel, high quality colour with or without alpha.</summary>
    Bc7,
}

/// <summary>Which mip levels an encoded DDS texture gets.</summary>
public enum DdsMipmaps
{
    /// <summary>The image alone.</summary>
    None,

    /// <summary>The full chain down to 1x1.</summary>
    Full,

    /// <summary><see cref="DdsEncoderOptions.MipCount"/> levels, the image included, or the full chain when that is shorter.</summary>
    Count,
}

/// <summary>How hard the block encoders search; uncompressed formats ignore it.</summary>
public enum DdsQuality
{
    /// <summary>One fit and one refinement per block; BC7 writes mode 6 only.</summary>
    Fast,

    /// <summary>
    /// More refinement; BC7 also tries two-subset mode 1 on the three best partitions of an opaque block, and mode 5
    /// (separate alpha) on a block with alpha.
    /// </summary>
    Normal,

    /// <summary>The most refinement; BC7 tries modes 1 and 3 on eight partitions and every parity-bit choice.</summary>
    Slow,
}

/// <summary>What the encoder does with the alpha channel before it stores the pixels.</summary>
public enum DdsAlphaHandling
{
    /// <summary>Alpha is stored as it is. BC1, which has no alpha channel, is written opaque.</summary>
    Straight,

    /// <summary>Alpha is ignored and written as fully opaque.</summary>
    Opaque,

    /// <summary>
    /// Colour is multiplied by alpha before it is stored, and the DX10 header says premultiplied. A generated mip level
    /// is the average of the multiplied pixels above it; a supplied one is multiplied by its own alpha.
    /// </summary>
    Premultiplied,

    /// <summary>
    /// Alpha is cut to fully transparent below <see cref="DdsEncoderOptions.AlphaCutoff"/> and fully opaque from it up.
    /// BC1 stores the result as its one-bit alpha.
    /// </summary>
    Cutout,
}

/// <summary>What several frames given to the DDS encoder are.</summary>
public enum DdsFrameLayout
{
    /// <summary>Each frame is one item of a texture array; a single frame is a plain 2D texture. All frames have one size.</summary>
    ArrayItems,

    /// <summary>
    /// The frames are the mip chain of one texture, largest first, each max(1, size / 2) of the one before, as
    /// <c>Darkraise.Imaging.Textures.MipChain.Generate</c> returns them. No levels are generated.
    /// </summary>
    MipLevels,

    /// <summary>
    /// The frames are the faces of a cube map in the order +X, −X, +Y, −Y, +Z, −Z: six square frames of one size, or a
    /// multiple of six for a cube array.
    /// </summary>
    CubeFaces,
}

/// <summary>Options for DDS encoding, through <see cref="DdsCodec"/> or <see cref="DdsEncoder"/>. A DDS file holds no metadata block, so none is written.</summary>
public sealed record DdsEncoderOptions : EncoderOptions
{
    /// <summary>Creates the default options: BC7, linear, no mip levels, normal quality, alpha stored as it is, a DX10 header.</summary>
    public DdsEncoderOptions() { }

    /// <summary>The stored format. The default is <see cref="DdsTextureFormat.Bc7"/>.</summary>
    public DdsTextureFormat Format { get; init; } = DdsTextureFormat.Bc7;

    /// <summary>
    /// Whether the file declares its colour sRGB-encoded (the <c>_SRGB</c> DXGI formats), which makes a GPU decode it to
    /// linear light when sampling. The flag describes the pixels and changes none of them, but generated mip levels of
    /// an sRGB texture are averaged in linear light. BC4, BC5 and a legacy header have no sRGB form and ignore it. The
    /// default is false.
    /// </summary>
    public bool Srgb { get; init; }

    /// <summary>
    /// Which mip levels are generated and stored. Levels are made with a box filter, in linear light when
    /// <see cref="Srgb"/> is set; for another filter, alpha coverage or a normal map, supply the levels
    /// (<see cref="DdsFrameLayout.MipLevels"/>). The default is <see cref="DdsMipmaps.None"/>.
    /// </summary>
    public DdsMipmaps Mipmaps { get; init; } = DdsMipmaps.None;

    /// <summary>The number of levels <see cref="DdsMipmaps.Count"/> stores, the image included; at least 1. The default is 1.</summary>
    public int MipCount { get; init; } = 1;

    /// <summary>The block encoders' effort. The default is <see cref="DdsQuality.Normal"/>.</summary>
    public DdsQuality Quality { get; init; } = DdsQuality.Normal;

    /// <summary>What happens to alpha. The default is <see cref="DdsAlphaHandling.Straight"/>.</summary>
    public DdsAlphaHandling Alpha { get; init; } = DdsAlphaHandling.Straight;

    /// <summary>The alpha, 0 to 255, from which <see cref="DdsAlphaHandling.Cutout"/> keeps a pixel opaque. The default is 128.</summary>
    public byte AlphaCutoff { get; init; } = 128;

    /// <summary>
    /// Whether the file is written with the legacy header and no DX10 extension, for tools that predate it: FourCC
    /// <c>DXT1</c>, <c>DXT5</c>, <c>ATI1</c> and <c>ATI2</c> for BC1, BC3, BC4 and BC5, and channel masks for the
    /// uncompressed formats. BC7 and texture arrays need the DX10 header and are refused. The default is false.
    /// </summary>
    public bool LegacyHeader { get; init; }

    /// <summary>What several frames are. The default is <see cref="DdsFrameLayout.ArrayItems"/>.</summary>
    public DdsFrameLayout Layout { get; init; } = DdsFrameLayout.ArrayItems;
}
