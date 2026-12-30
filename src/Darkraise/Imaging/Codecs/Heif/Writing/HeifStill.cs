// Origin: https://github.com/AOMediaCodec/libavif/blob/v1.4.2/src/write.c
// Version: libavif 1.4.2, ported to C#.
// Licence: BSD 2-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Codecs.Heif.Writing;

// What a still HEIF file is written from. The arrays are the caller's and are only read.
internal sealed record HeifStill
{
    // The major brand, then the compatible ones, among which it stands again; four characters each.
    internal required IReadOnlyList<string> Brands { get; init; }

    internal required HeifCodedImage Colour { get; init; }

    internal HeifCodedImage? Alpha { get; init; }

    // The auxC type of Alpha: HeifAuxiliaryItem.HevcAlphaUrn for HEVC, as libheif writes, and its AlphaUrn for AV1.
    internal required string AlphaUrn { get; init; }

    internal required HeifColourBox Nclx { get; init; }

    internal byte[]? Icc { get; init; }

    // A TIFF block without the item's four offset bytes, which the writer adds.
    internal byte[]? Exif { get; init; }

    internal byte[]? Xmp { get; init; }

    // The EXIF orientation, 1 to 8, written as irot and imir.
    internal int Orientation { get; init; } = 1;
}

// One coded image. ItemType is the item's type ("av01", "hvc1") and ConfigurationType the property holding Configuration
// ("av1C", "hvcC"). Tiles holds each tile's sample in raster order; with more than one, the image is a grid item of
// Columns tiles a row, whose tiles all have CodedSize. Size is what a reader shows. A single item gets a clean aperture of
// Size at its top left where Size is smaller than CodedSize. A grid's output size is Size rounded up to even, because
// readers refuse an odd one over 4:2:0 tiles; where Size is odd the grid item gets the clean aperture. MIAF's tiles are
// 64 samples or more a side.
internal sealed record HeifCodedImage(
    string ItemType,
    string ConfigurationType,
    byte[] Configuration,
    IReadOnlyList<byte[]> Tiles,
    int Columns,
    SizeI CodedSize,
    SizeI Size,
    int Depth,
    int Channels
);

// The colr property of type nclx: CICP colour primaries, transfer characteristics, matrix coefficients and range.
internal readonly record struct HeifColourBox(int Primaries, int Transfer, int Matrix, bool FullRange);
