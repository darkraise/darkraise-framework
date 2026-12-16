namespace Darkraise.IO.Containers;

internal sealed record HeifItem(
    uint Id,
    string Type,
    string Name,
    string? ContentType,
    string? UriType,
    bool Hidden,
    IReadOnlyList<HeifExtent> Extents,
    int ConstructionMethod,
    long BaseOffset,
    IReadOnlyList<HeifReference> References,
    IReadOnlyList<HeifPropertyAssociation> Properties,
    bool Located
);

internal readonly record struct HeifExtent(long Offset, long Length, ulong Index);

internal sealed record HeifReference(string Type, IReadOnlyList<uint> To);

internal sealed record HeifPropertyAssociation(int Index, bool Essential, HeifProperty Property);

internal abstract record HeifProperty;

internal sealed record HeifIspe(uint Width, uint Height) : HeifProperty;

internal sealed record HeifPixi(IReadOnlyList<byte> BitsPerChannel) : HeifProperty;

internal sealed record HeifColrNclx(ushort Primaries, ushort Transfer, ushort Matrix, bool FullRange) : HeifProperty;

internal sealed record HeifColrIcc(string Type, byte[] Profile) : HeifProperty;

internal sealed record HeifIrot(int Angle) : HeifProperty;

internal sealed record HeifImir(int Axis) : HeifProperty;

internal sealed record HeifClap(
    uint WidthN,
    uint WidthD,
    uint HeightN,
    uint HeightD,
    int HorizOffN,
    uint HorizOffD,
    int VertOffN,
    uint VertOffD
) : HeifProperty;

// Subtype holds the bytes after the type's terminator, empty when there are none.
internal sealed record HeifAuxC(string AuxType, byte[] Subtype) : HeifProperty;

// Payload holds the box's payload for the coded-image configurations a decoder needs (av1C, hvcC), else null.
internal sealed record HeifOtherProperty(IsoBox Box) : HeifProperty
{
    public byte[]? Payload { get; init; }
}

internal readonly record struct HeifGrid(int Rows, int Columns, uint OutputWidth, uint OutputHeight);
