using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.IO.Containers;

namespace Darkraise.Imaging.Codecs.Heif;

// What HeifImageReader finds for the primary item: its image tree, its alpha (also listed among the auxiliaries), every
// auxiliary item of the primary, its transforms, the colour properties of its colr boxes, and the Exif and XMP items
// that describe it (Exif from its TIFF header on).
internal sealed record HeifImageDescription(
    HeifMeta Meta,
    HeifImageNode Primary,
    HeifAuxiliaryItem? Alpha,
    IReadOnlyList<HeifAuxiliaryItem> Auxiliaries,
    HeifTransforms Transforms,
    CicpColour? Nclx,
    byte[]? IccProfile,
    byte[]? Exif,
    byte[]? Xmp,
    IReadOnlyList<DecodeWarning> Warnings
);

// An image of the tree: Size is the stored size, before its own transforms.
internal abstract record HeifImageNode(uint ItemId, SizeI Size);

// A coded item: its configuration property's payload (av1C, hvcC) and its property associations go to the decoder.
internal sealed record HeifCodedNode(
    uint ItemId,
    SizeI Size,
    HeifItem Item,
    IReadOnlyList<HeifPropertyAssociation> Properties,
    byte[] Configuration
) : HeifImageNode(ItemId, Size);

// A grid: Tiles in dimg order, row after row. An alpha grid the reader assembles from per-tile alpha items has an
// ItemId no item of the file uses.
internal sealed record HeifGridNode(uint ItemId, SizeI Size, HeifGrid Grid, IReadOnlyList<HeifImageNode> Tiles)
    : HeifImageNode(ItemId, Size);

internal sealed record HeifIdentityNode(uint ItemId, SizeI Size, HeifImageNode Source) : HeifImageNode(ItemId, Size);

// An auxiliary image of the primary: its auxC URN and subtype bytes, its stored size, its own transforms, the item it
// belongs to (auxl) and whether the primary is premultiplied by it (prem).
internal sealed record HeifAuxiliaryItem(
    uint ItemId,
    string Urn,
    byte[] Subtype,
    SizeI Size,
    HeifTransforms Transforms,
    uint BelongsTo,
    HeifImageNode Image,
    bool Premultiplied
)
{
    public const string AlphaUrn = "urn:mpeg:mpegB:cicp:systems:auxiliary:alpha";
    public const string HevcAlphaUrn = "urn:mpeg:hevc:2015:auxid:1";

    public bool IsAlpha => IsAlphaUrn(Urn);

    public static bool IsAlphaUrn(string urn) => urn is AlphaUrn or HevcAlphaUrn;
}

// A coded image's geometry and colour, read without decoding its samples.
internal sealed record YuvHeader(
    int Width,
    int Height,
    YuvLayout Layout,
    int LumaDepth,
    int ChromaDepth,
    CicpColour? BitstreamColour,
    bool FullRange
);

// The codec half of a HEIF format: reads and decodes one coded item from the bytes the layer read for it. Every plane
// it allocates is charged to the call's budget.
internal interface IHeifCodedImageDecoder
{
    YuvHeader ReadHeader(
        HeifItem item,
        ReadOnlyMemory<byte> data,
        ReadOnlyMemory<byte> configuration,
        IReadOnlyList<HeifPropertyAssociation> properties,
        HeifDecodeBudget budget,
        CancellationToken cancellationToken
    );

    YuvPlanes Decode(
        HeifItem item,
        ReadOnlyMemory<byte> data,
        ReadOnlyMemory<byte> configuration,
        IReadOnlyList<HeifPropertyAssociation> properties,
        HeifDecodeBudget budget,
        CancellationToken cancellationToken
    );
}

// One auxiliary as ComposeAuxiliary delivered it: StoredSize before its own clean aperture, DeliveredSize after.
internal sealed record AuxiliaryInfo(
    SizeI StoredSize,
    RectI? CleanAperture,
    SizeI DeliveredSize,
    int Depth,
    bool FullRange,
    int Orientation,
    PixelFormat Format
);

// Planes of a region of a node; Origin is the planes' top-left in the node.
internal sealed record ComposedPlanes(YuvPlanes Planes, PointI Origin);
