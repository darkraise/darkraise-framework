namespace Darkraise.Imaging.Codecs.Dds;

/// <summary>The kind of resource a DDS file holds.</summary>
public enum DdsDimension
{
    /// <summary>A one-dimensional texture: every sub-image is one row high.</summary>
    Texture1D,

    /// <summary>A two-dimensional texture.</summary>
    Texture2D,

    /// <summary>A volume: each mip level holds a stack of depth slices.</summary>
    Texture3D,

    /// <summary>A cube map: six faces, or the faces a legacy file lists.</summary>
    Cube,
}

/// <summary>One sub-image of a DDS file: the frame <see cref="DdsCodec"/> decodes it as, and where it sits.</summary>
/// <param name="Frame">The frame index to pass in <see cref="DecodeRequest.Frame"/>.</param>
/// <param name="Item">The array item, 0 when the file holds no array.</param>
/// <param name="Face">The cube face, 0 to 5 (+X, -X, +Y, -Y, +Z, -Z); 0 for a texture that is not a cube.</param>
/// <param name="Mip">The mip level, 0 for the full size.</param>
/// <param name="Slice">The depth slice of a volume, 0 otherwise.</param>
/// <param name="Width">The width in pixels.</param>
/// <param name="Height">The height in pixels.</param>
public readonly record struct DdsSubImage(int Frame, int Item, int Face, int Mip, int Slice, int Width, int Height);

/// <summary>What a DDS file holds: its format and every sub-image, in the file's order.</summary>
public sealed record DdsTextureInfo
{
    /// <summary>Creates an empty description, filled in with an object initializer.</summary>
    public DdsTextureInfo() { }

    /// <summary>
    /// The stored format: a DXGI name such as <c>BC7_UNORM_SRGB</c> or <c>B8G8R8A8_UNORM</c>, or for a legacy file
    /// without one its FourCC or bit layout, such as <c>DXT5</c> or <c>A8L8</c>.
    /// </summary>
    public required string FormatName { get; init; }

    /// <summary>Whether the format stores 4x4 blocks (BC1 to BC7).</summary>
    public required bool IsBlockCompressed { get; init; }

    /// <summary>Whether the format declares sRGB-encoded colour.</summary>
    public required bool IsSrgb { get; init; }

    /// <summary>Whether the file has a DX10 header.</summary>
    public required bool HasDx10Header { get; init; }

    /// <summary>The kind of resource.</summary>
    public required DdsDimension Dimension { get; init; }

    /// <summary>The width of mip level 0.</summary>
    public required int Width { get; init; }

    /// <summary>The height of mip level 0.</summary>
    public required int Height { get; init; }

    /// <summary>The depth of mip level 0: the slice count of a volume, 1 otherwise.</summary>
    public required int Depth { get; init; }

    /// <summary>The number of mip levels.</summary>
    public required int MipCount { get; init; }

    /// <summary>The number of cube faces stored, 1 for a texture that is not a cube.</summary>
    public required int FaceCount { get; init; }

    /// <summary>The number of array items, 1 for a texture that is not an array.</summary>
    public required int ArraySize { get; init; }

    /// <summary>Every sub-image, in file order: array item, then face, then mip level, then depth slice.</summary>
    public required IReadOnlyList<DdsSubImage> SubImages { get; init; }

    /// <summary>The sub-image at <paramref name="item"/>, <paramref name="face"/>, <paramref name="mip"/> and <paramref name="slice"/>, or null when there is none.</summary>
    /// <param name="item">The array item.</param>
    /// <param name="face">The cube face, 0 to 5.</param>
    /// <param name="mip">The mip level.</param>
    /// <param name="slice">The depth slice.</param>
    /// <returns>The sub-image, or null.</returns>
    public DdsSubImage? Find(int item, int face, int mip, int slice)
    {
        foreach (var sub in SubImages)
        {
            if (sub.Item == item && sub.Face == face && sub.Mip == mip && sub.Slice == slice)
                return sub;
        }
        return null;
    }
}
