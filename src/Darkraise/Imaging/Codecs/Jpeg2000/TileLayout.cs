// Origin: https://github.com/uclouvain/openjpeg/blob/v2.5.4/src/lib/openjp2/tcd.c
// Version: OpenJPEG 2.5.4, ported to C#.
// Licence: BSD 2-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Primitives;
using Darkraise.IO;

namespace Darkraise.Imaging.Codecs.Jpeg2000;

// The bands of a resolution; the value indexes BlockTables.ZeroCoding.
internal enum BandOrientation : byte
{
    LowLow = 0,

    // Horizontally high-pass.
    HighLow = 1,

    // Vertically high-pass.
    LowHigh = 2,

    HighHigh = 3,
}

// One precinct of one band. Area is in the band's coordinates and may be empty, and then holds no block.
// Blocks lie row by row on the code-block grid; FirstBlock is the first one's index among the tile's blocks.
internal readonly record struct PrecinctLayout(RectI Area, int BlocksWide, int BlocksHigh, int FirstBlock);

internal sealed record BandLayout
{
    internal required BandOrientation Orientation { get; init; }

    // In the band's own coordinates (ITU-T T.800 equation B-15).
    internal required RectI Area { get; init; }

    // Where the band's first sample lies in the tile-component's plane, whose layout TileComponentLayout.Plane states.
    internal required int PlaneX { get; init; }

    internal required int PlaneY { get; init; }

    // Mb of equation E-2: guard bits + exponent - 1, before any region-of-interest shift. -1 when a file gives a band
    // neither, or no step at all, which OpenJPEG reads as an exponent of 0.
    internal required int BitPlanes { get; init; }

    // The step of equation E-3 as a float, computed as opj_tcd_init_tile does; 1 for a reversible component. In a decode
    // of an irreversible one the band's gain is left out (log2_gain 0), because OpenJPEG's inverse makes up for it;
    // an encode counts it.
    internal required float StepSize { get; init; }

    // The block grid's exponents in this band: ComponentCoding's, held to the precinct's.
    internal required int BlockWidthLog2 { get; init; }

    internal required int BlockHeightLog2 { get; init; }

    // PrecinctsWide * PrecinctsHigh of the resolution, row by row.
    internal required IReadOnlyList<PrecinctLayout> Precincts { get; init; }

    // The band coordinates of block index (0 to BlocksWide * BlocksHigh - 1) of a precinct, never empty.
    internal RectI BlockArea(in PrecinctLayout precinct, int index)
    {
        int left = precinct.Area.X >> BlockWidthLog2;
        int top = precinct.Area.Y >> BlockHeightLog2;
        long x = (long)(left + index % precinct.BlocksWide) << BlockWidthLog2;
        long y = (long)(top + index / precinct.BlocksWide) << BlockHeightLog2;
        int x0 = (int)Math.Max(x, precinct.Area.X);
        int y0 = (int)Math.Max(y, precinct.Area.Y);
        int x1 = (int)Math.Min(x + (1 << BlockWidthLog2), precinct.Area.Right);
        int y1 = (int)Math.Min(y + (1 << BlockHeightLog2), precinct.Area.Bottom);
        return new RectI(x0, y0, x1 - x0, y1 - y0);
    }
}

internal sealed record ResolutionLayout
{
    // In the resolution's own coordinates (equation B-14).
    internal required RectI Area { get; init; }

    internal required int PrecinctsWide { get; init; }

    internal required int PrecinctsHigh { get; init; }

    // LL alone for the coarsest resolution, then HL, LH and HH.
    internal required IReadOnlyList<BandLayout> Bands { get; init; }
}

internal sealed record TileComponentLayout
{
    internal required ComponentCoding Coding { get; init; }

    // Coarsest first; Coding.Levels + 1 of them, also when a reduced decode uses fewer.
    internal required IReadOnlyList<ResolutionLayout> Resolutions { get; init; }

    // The tile's part of the component, in the component's coordinates: the finest resolution's Area. A plane of
    // coefficients is Width * Height values, row by row; resolution r fills its top left corner, HL to the right of
    // the resolution below, LH under it and HH beside both, as OpenJPEG stores them.
    internal RectI Plane => Resolutions[^1].Area;
}

// Where everything of one tile lies: the geometry both directions share, without any data.
internal sealed record TileLayout
{
    // On the reference grid.
    internal required RectI Area { get; init; }

    internal required IReadOnlyList<TileComponentLayout> Components { get; init; }

    // Code-blocks of all components, and the entries of every band's Precincts, empty ones included.
    internal required int BlockCount { get; init; }

    internal required int PrecinctCount { get; init; }

    // What Create charged its budget; the caller releases it with the tile.
    internal required long ChargedBytes { get; init; }

    // What the records of one resolution and its bands are charged, so that a component of 33 empty ones is not free.
    private const int ResolutionBytes = 384;

    // The precincts laid out between two checks for cancellation; a tile can have millions in one resolution.
    private const int PrecinctsPerCheck = 4096;

    // tile: 0 to TilesWide * TilesHigh - 1. encoding decides StepSize alone. budget, null in an encode, is charged
    // BlockBytes for every block, PrecinctBytes for every precinct and ResolutionBytes for every resolution before the
    // layout's arrays are allocated.
    // Throws MalformedFileException for a tile without samples in any component.
    internal static TileLayout Create(
        CodestreamHeader header,
        TileCoding coding,
        int tile,
        bool encoding,
        Jpeg2000Budget? budget,
        CancellationToken cancellationToken = default
    )
    {
        RectI area = header.TileArea(tile);
        long blocks = 0;
        long precincts = 0;
        long resolutions = 0;
        bool empty = true;
        for (int c = 0; c < header.Components.Count; c++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ComponentCoding component = coding.Components[c];
            RectI plane = ComponentArea(area, header.Components[c]);
            empty &= plane.IsEmpty;
            resolutions += component.Levels + 1;
            for (int r = 0; r <= component.Levels; r++)
            {
                var grid = new PrecinctGrid(ResolutionArea(plane, component.Levels - r), component.Precincts[r]);
                for (int b = 0; b < BandCount(r); b++)
                {
                    precincts = Sum(precincts, grid.Wide, grid.High);
                    RectI band = BandArea(plane, OrientationOf(r, b), component.Levels - r);
                    var (width, height) = grid.BlockExponents(component, r);
                    if (!band.IsEmpty)
                        blocks = Sum(blocks, Cells(band.X, band.Right, width), Cells(band.Y, band.Bottom, height));
                }
            }
        }
        if (empty)
            throw new MalformedFileException($"Tile {tile} of the JPEG 2000 codestream holds no sample of any component.");

        long charged =
            blocks * Jpeg2000Budget.BlockBytes + precincts * Jpeg2000Budget.PrecinctBytes + resolutions * ResolutionBytes;
        budget?.Charge(charged);

        var components = new TileComponentLayout[header.Components.Count];
        int firstBlock = 0;
        for (int c = 0; c < components.Length; c++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            components[c] = Component(
                area,
                header.Components[c],
                coding.Components[c],
                encoding,
                ref firstBlock,
                cancellationToken
            );
        }
        return new TileLayout
        {
            Area = area,
            Components = components,
            BlockCount = (int)blocks,
            PrecinctCount = (int)precincts,
            ChargedBytes = charged,
        };
    }

    private static TileComponentLayout Component(
        RectI tile,
        CodestreamComponent component,
        ComponentCoding coding,
        bool encoding,
        ref int firstBlock,
        CancellationToken cancellationToken
    )
    {
        RectI plane = ComponentArea(tile, component);
        var resolutions = new ResolutionLayout[coding.Levels + 1];
        RectI coarser = default;
        for (int r = 0; r < resolutions.Length; r++)
        {
            RectI area = ResolutionArea(plane, coding.Levels - r);
            var grid = new PrecinctGrid(area, coding.Precincts[r]);
            var bands = new BandLayout[BandCount(r)];
            for (int b = 0; b < bands.Length; b++)
            {
                BandOrientation orientation = OrientationOf(r, b);
                QuantizationStep step = coding.Steps[r == 0 ? 0 : 3 * (r - 1) + 1 + b];
                RectI band = BandArea(plane, orientation, coding.Levels - r);
                var (blockWidth, blockHeight) = grid.BlockExponents(coding, r);
                bands[b] = new BandLayout
                {
                    Orientation = orientation,
                    Area = band,
                    PlaneX = orientation is BandOrientation.HighLow or BandOrientation.HighHigh ? coarser.Width : 0,
                    PlaneY = orientation is BandOrientation.LowHigh or BandOrientation.HighHigh ? coarser.Height : 0,
                    BitPlanes = coding.GuardBits + step.Exponent - 1,
                    StepSize = coding.Reversible ? 1 : Step(step, component.Precision, orientation, encoding),
                    BlockWidthLog2 = blockWidth,
                    BlockHeightLog2 = blockHeight,
                    Precincts = Precincts(grid, r, band, blockWidth, blockHeight, ref firstBlock, cancellationToken),
                };
            }
            resolutions[r] = new ResolutionLayout
            {
                Area = area,
                PrecinctsWide = grid.Wide,
                PrecinctsHigh = grid.High,
                Bands = bands,
            };
            coarser = area;
        }
        return new TileComponentLayout { Coding = coding, Resolutions = resolutions };
    }

    private static PrecinctLayout[] Precincts(
        in PrecinctGrid grid,
        int resolution,
        RectI band,
        int blockWidth,
        int blockHeight,
        ref int firstBlock,
        CancellationToken cancellationToken
    )
    {
        if (grid.Wide * grid.High == 0)
            return [];
        var precincts = new PrecinctLayout[grid.Wide * grid.High];
        // Above the coarsest resolution a precinct covers half its size in each band.
        int halving = resolution == 0 ? 0 : 1;
        int width = grid.WidthLog2 - halving;
        int height = grid.HeightLog2 - halving;
        for (int i = 0; i < precincts.Length; i++)
        {
            if (i % PrecinctsPerCheck == 0)
                cancellationToken.ThrowIfCancellationRequested();
            long left = (long)(grid.Left + i % grid.Wide) << width;
            long top = (long)(grid.Top + i / grid.Wide) << height;
            int x0 = (int)Math.Clamp(left, band.X, band.Right);
            int y0 = (int)Math.Clamp(top, band.Y, band.Bottom);
            int x1 = (int)Math.Clamp(left + (1L << width), band.X, band.Right);
            int y1 = (int)Math.Clamp(top + (1L << height), band.Y, band.Bottom);
            var area = new RectI(x0, y0, x1 - x0, y1 - y0);
            int wide = area.IsEmpty ? 0 : (int)Cells(x0, x1, blockWidth);
            int high = area.IsEmpty ? 0 : (int)Cells(y0, y1, blockHeight);
            precincts[i] = new PrecinctLayout(area, wide, high, firstBlock);
            firstBlock += wide * high;
        }
        return precincts;
    }

    private static float Step(QuantizationStep step, int precision, BandOrientation orientation, bool encoding)
    {
        int gain =
            !encoding || orientation == BandOrientation.LowLow ? 0
            : orientation == BandOrientation.HighHigh ? 2
            : 1;
        return (float)((1.0 + step.Mantissa / 2048.0) * Math.ScaleB(1.0, precision + gain - step.Exponent));
    }

    private static int BandCount(int resolution) => resolution == 0 ? 1 : 3;

    private static BandOrientation OrientationOf(int resolution, int band) => (BandOrientation)(resolution == 0 ? 0 : band + 1);

    // The samples of a component that lie in an area of the reference grid.
    internal static RectI ComponentArea(RectI tile, CodestreamComponent component) =>
        Between(
            Ceiling(tile.X, component.Dx),
            Ceiling(tile.Y, component.Dy),
            Ceiling(tile.Right, component.Dx),
            Ceiling(tile.Bottom, component.Dy)
        );

    // halvings: how many separate the resolution from the component's own size.
    internal static RectI ResolutionArea(RectI plane, int halvings) =>
        Between(
            CeilingShift(plane.X, halvings),
            CeilingShift(plane.Y, halvings),
            CeilingShift(plane.Right, halvings),
            CeilingShift(plane.Bottom, halvings)
        );

    // halvings: those of the resolution the band completes.
    internal static RectI BandArea(RectI plane, BandOrientation orientation, int halvings)
    {
        if (orientation == BandOrientation.LowLow)
            return ResolutionArea(plane, halvings);
        long x = orientation is BandOrientation.HighLow or BandOrientation.HighHigh ? 1L << halvings : 0;
        long y = orientation is BandOrientation.LowHigh or BandOrientation.HighHigh ? 1L << halvings : 0;
        return Between(
            CeilingShift(plane.X - x, halvings + 1),
            CeilingShift(plane.Y - y, halvings + 1),
            CeilingShift(plane.Right - x, halvings + 1),
            CeilingShift(plane.Bottom - y, halvings + 1)
        );
    }

    private static RectI Between(int x0, int y0, int x1, int y1) => new(x0, y0, x1 - x0, y1 - y0);

    private static int Ceiling(int value, int divisor) => (int)(((long)value + divisor - 1) / divisor);

    private static int CeilingShift(long value, int shift) => (int)((value + (1L << shift) - 1) >> shift);

    // How many cells of 1 << shift the range from start to end touches; end is over start.
    private static long Cells(int start, int end, int shift) => CeilingShift(end, shift) - (start >> shift);

    // The three counts of a layout are ints and its bytes a long, whatever the caller's limits are.
    private static long Sum(long total, long wide, long high)
    {
        if (wide * high > int.MaxValue - total)
            throw new LimitExceededException(
                "A tile of the JPEG 2000 codestream is cut into more than 2147483647 code-blocks or precincts."
            );
        return total + wide * high;
    }

    // The precincts of one resolution: Left and Top count whole ones from the origin.
    private readonly struct PrecinctGrid
    {
        internal PrecinctGrid(RectI resolution, (int Width, int Height) exponents)
        {
            (WidthLog2, HeightLog2) = exponents;
            Left = resolution.X >> WidthLog2;
            Top = resolution.Y >> HeightLog2;
            Wide = resolution.IsEmpty ? 0 : (int)Cells(resolution.X, resolution.Right, WidthLog2);
            High = resolution.IsEmpty ? 0 : (int)Cells(resolution.Y, resolution.Bottom, HeightLog2);
        }

        internal int WidthLog2 { get; }

        internal int HeightLog2 { get; }

        internal int Left { get; }

        internal int Top { get; }

        internal int Wide { get; }

        internal int High { get; }

        internal (int Width, int Height) BlockExponents(ComponentCoding coding, int resolution)
        {
            int halving = resolution == 0 ? 0 : 1;
            return (Math.Min(coding.BlockWidthLog2, WidthLog2 - halving), Math.Min(coding.BlockHeightLog2, HeightLog2 - halving));
        }
    }
}
