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

internal sealed record HeifAuxC(string AuxType) : HeifProperty;

internal sealed record HeifOtherProperty(IsoBox Box) : HeifProperty;

internal readonly record struct HeifGrid(int Rows, int Columns, uint OutputWidth, uint OutputHeight);
