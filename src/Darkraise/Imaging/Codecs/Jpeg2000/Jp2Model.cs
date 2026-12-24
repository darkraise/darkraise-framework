namespace Darkraise.Imaging.Codecs.Jpeg2000;

// The colour a colr box names. Unspecified: a bare codestream, or a value this codec does not know.
internal enum Jp2ColourSpace
{
    Unspecified,
    Gray,
    Srgb,
    Sycc,
    Eycc,
    Cmyk,
    Lab,

    // Jp2Colour.Profile holds the profile.
    Icc,
}

// The ranges and offsets of a CIELab colr box (ITU-T T.801 table M.24).
internal readonly record struct Jp2LabRange(uint RangeL, uint OffsetL, uint RangeA, uint OffsetA, uint RangeB, uint OffsetB);

// Lab: null where the box states none, and T.801's defaults hold.
internal sealed record Jp2Colour(Jp2ColourSpace Space, byte[]? Profile = null, Jp2LabRange? Lab = null);

// A pclr box: Entries, 1 to 1,024, by Columns, 1 to 255, entry by entry. Columns' depths are 1 to 31 bits.
internal sealed record Jp2Palette(int Entries, IReadOnlyList<CodestreamComponent> Columns, int[] Values);

// One channel of a cmap box: Component of the codestream, looked up in Column of the palette, or taken as it is when
// Column is null.
internal readonly record struct Jp2ChannelSource(int Component, int? Column);

internal enum Jp2ChannelKind
{
    Colour,
    Opacity,
    PremultipliedOpacity,
    Unspecified,
}

// One entry of a cdef box. Colour: 1 for the first colour of the space and so on, 0 for the whole picture, 65535 for none.
internal readonly record struct Jp2ChannelDefinition(int Channel, Jp2ChannelKind Kind, int Colour);

// A JP2 file's boxes, or for a bare codestream the values it leaves open. CodestreamLength: what the box or the source
// holds, which may pass the end of a truncated file.
internal sealed record Jp2File
{
    internal required bool IsContainer { get; init; }

    internal required long CodestreamOffset { get; init; }

    internal required long CodestreamLength { get; init; }

    internal Jp2Colour Colour { get; init; } = new(Jp2ColourSpace.Unspecified);

    // Both or neither.
    internal Jp2Palette? Palette { get; init; }

    internal IReadOnlyList<Jp2ChannelSource>? Channels { get; init; }

    // Empty without a cdef box: then every channel is a colour, in order.
    internal IReadOnlyList<Jp2ChannelDefinition> Definitions { get; init; } = [];

    // The TIFF stream of an EXIF uuid box, and the packet of an XMP one.
    internal byte[]? Exif { get; init; }

    internal byte[]? Xmp { get; init; }
}
