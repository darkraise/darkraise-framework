using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Codecs.Jpeg2000;

// One component of the SIZ segment. Dx and Dy: 1 to 255, the reference grid's steps between two samples. Precision: 1 to
// 31 bits; a signed component's samples run from -2^(Precision-1).
internal readonly record struct CodestreamComponent(int Dx, int Dy, int Precision, bool Signed);

// What the SIZ segment says. Coordinates are the reference grid's, 0 to int.MaxValue: Image is the picture's area
// (XOsiz, YOsiz, to Xsiz, Ysiz), Tile the first tile's origin and the nominal tile size, which may pass the picture.
internal sealed record CodestreamHeader(RectI Image, RectI Tile, IReadOnlyList<CodestreamComponent> Components)
{
    // Tiles across and down; their product is 1 to 65535.
    internal int TilesWide => (int)(((long)Image.Right - Tile.X + Tile.Width - 1) / Tile.Width);

    internal int TilesHigh => (int)(((long)Image.Bottom - Tile.Y + Tile.Height - 1) / Tile.Height);

    // The part of the picture tile index covers, on the reference grid. index: 0 to TilesWide * TilesHigh - 1.
    internal RectI TileArea(int index)
    {
        long left = Tile.X + (long)(index % TilesWide) * Tile.Width;
        long top = Tile.Y + (long)(index / TilesWide) * Tile.Height;
        int x0 = (int)Math.Max(left, Image.X);
        int y0 = (int)Math.Max(top, Image.Y);
        int x1 = (int)Math.Min(left + Tile.Width, Image.Right);
        int y1 = (int)Math.Min(top + Tile.Height, Image.Bottom);
        return new RectI(x0, y0, x1 - x0, y1 - y0);
    }
}

// The code-block style bits of SPcod and SPcoc (ITU-T T.800 table A.19, T.814 for the last two).
[Flags]
internal enum BlockStyle : byte
{
    None = 0,
    SelectiveBypass = 1,
    ResetContexts = 2,
    TerminateEachPass = 4,
    VerticallyCausal = 8,
    PredictableTermination = 16,
    SegmentationSymbols = 32,

    // High throughput block coding. HighThroughputMixed, on its own or with it, says that both coders occur.
    HighThroughput = 64,
    HighThroughputMixed = 128,
}

internal enum QuantizationStyle : byte
{
    // Reversible: a step's exponent only.
    None = 0,

    // One step for the LL band; the others follow from it.
    ScalarDerived = 1,

    ScalarExpounded = 2,
}

// One band's step: Exponent 0 to 31, Mantissa 0 to 2047.
internal readonly record struct QuantizationStep(int Exponent, int Mantissa);

// How a tile codes one component: COD or COC, QCD or QCC, and RGN. The largest accepted Levels is 32.
internal sealed record ComponentCoding
{
    internal required int Levels { get; init; }

    // 2 to 10, their sum at most 12.
    internal required int BlockWidthLog2 { get; init; }

    internal required int BlockHeightLog2 { get; init; }

    internal required BlockStyle Style { get; init; }

    internal required bool Reversible { get; init; }

    // The precinct size exponents of each resolution, coarsest first, Levels + 1 of them, 0 to 15 (15 where the file
    // names none).
    internal required IReadOnlyList<(int Width, int Height)> Precincts { get; init; }

    // Whether the header spells Precincts out also where all of them are 15, as OpenJPEG does when it is given them.
    internal bool WritesPrecincts { get; init; }

    internal required QuantizationStyle Quantization { get; init; }

    // 0 to 7.
    internal required int GuardBits { get; init; }

    // The LL band, then HL, LH and HH of each resolution from the second, 3 * Levels + 1 of them. A derived style is
    // expanded by the reader.
    internal required IReadOnlyList<QuantizationStep> Steps { get; init; }

    // The bit-planes a region of interest is shifted up by, 0 to 255; 0 means none.
    internal int RoiShift { get; init; }
}

// One change of a POC segment. Ends are exclusive and are clamped to what the tile has.
internal readonly record struct ProgressionChange(
    int ResolutionStart,
    int ComponentStart,
    int LayerEnd,
    int ResolutionEnd,
    int ComponentEnd,
    Jpeg2000Progression Progression
);

// A tile's coding. Tiles without segments of their own share the main header's instance.
internal sealed record TileCoding
{
    internal required Jpeg2000Progression Progression { get; init; }

    // 1 to 65535.
    internal required int Layers { get; init; }

    // Whether the first three components are transformed together (RCT or ICT).
    internal required bool MultiComponentTransform { get; init; }

    internal bool StartMarkers { get; init; }

    internal bool EndMarkers { get; init; }

    // In file order; empty when the tile keeps Progression throughout.
    internal IReadOnlyList<ProgressionChange> Changes { get; init; } = [];

    // One a component.
    internal required IReadOnlyList<ComponentCoding> Components { get; init; }
}

// The packet bytes of one tile-part: Offset is from the start of the source, Length may be 0.
internal readonly record struct TilePart(long Offset, long Length);

// One tile as the codestream holds it. A tile the file never mentions has no Parts.
internal sealed class TileIndexEntry(TileCoding coding)
{
    internal TileCoding Coding { get; set; } = coding;

    internal List<TilePart> Parts { get; } = [];

    // The packet headers of PPM or PPT segments joined in order, or null when they stand with the packets.
    internal byte[]? PackedHeaders { get; set; }
}

// A codestream's headers, read before any packet.
internal sealed record CodestreamIndex(
    CodestreamHeader Header,
    TileCoding MainCoding,
    IReadOnlyList<TileIndexEntry> Tiles,
    bool Truncated
)
{
    // The fewest Levels of any component of any tile: the most halvings a reduced decode can ask for.
    internal int LeastLevels { get; init; }
}
