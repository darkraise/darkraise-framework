// Origin: https://www.libraw.org LibRaw/src/decoders/crx.cpp (crxReadImageHeaders, crxReadSubbandHeaders, crxProcessSubbands)
// Version: 0.22.1, ported to C#.
// Licence: Copyright 2018-2019 Alexey Danilchenko, 2019 Alex Tutubalin, LibRaw LLC, CDDL-1.0 of its two licences (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;
using Darkraise.Imaging.Codecs;
using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Raw.LibRaw;

internal static partial class CrxDecoder
{
    // LibRaw takes 255 by 255; a camera writes one or two. Every tile costs a few kilobytes of tables.
    private const int MostTiles = 1024;

    // What the most tiles can fill; a longer table ends in zeros nobody reads.
    private const int MostTableBytes = MostTiles * (20 + 4 * (12 + 10 * 20));
    private const int SmallestTile = 22;

    /// <summary>The sides on which a tile has a neighbour. There its bands hold samples of the neighbour's edge too.</summary>
    [Flags]
    private enum Sides
    {
        None = 0,
        Right = 1,
        Left = 2,
        Bottom = 4,
        Top = 8,
    }

    /// <summary>A tile, in samples of a plane.</summary>
    private sealed class Tile
    {
        public required int X { get; init; }

        public required int Y { get; init; }

        public required int Width { get; init; }

        public required int Height { get; init; }

        public required Sides Neighbours { get; init; }

        public Plane[] Planes { get; init; } = [];

        /// <summary>The range of the quantiser table in the stream; empty without one.</summary>
        public long StepsOffset { get; set; }

        public long StepsLength { get; set; }

        public StepTable? Steps { get; set; }
    }

    /// <summary>One plane of a tile.</summary>
    /// <param name="UsesLineAbove">Whether the samples of the lowest band are predicted from the line above.</param>
    /// <param name="Rounding">0, or half the step by which those of a lossy picture without wavelets are rounded.</param>
    /// <param name="Bands">The lowest band, then for each level the horizontal, the vertical and the diagonal one.</param>
    private sealed record Plane(bool UsesLineAbove, int Rounding, Band[] Bands);

    private struct Band
    {
        public int Width;
        public int Height;

        /// <summary>The range in the file; an empty band is all zeros.</summary>
        public long Offset;
        public long Length;

        /// <summary>The quantiser of version 1, which the stream may change on every line.</summary>
        public int Quantizer;
        public bool ChangesQuantizer;

        /// <summary>The quantiser of version 2: a base, and what the tile's table is scaled by.</summary>
        public int StepBase;
        public uint StepScale;

        /// <summary>The lines and columns that belong to a neighbour, and the samples one entry of the table stands for.</summary>
        public int LinesAbove;
        public int LinesBelow;
        public int ColumnsLeft;
        public int ColumnsRight;
        public int StepShift;
    }

    /// <summary>Goes through the table at the start of a stream: tiles, their planes and their bands.</summary>
    private ref struct LayoutReader(Header header, ReadOnlySpan<byte> table, RawStreamRange range)
    {
        private const int TileMark = 1;
        private const int PlaneMark = 2;
        private const int BandMark = 3;

        private readonly Header _header = header;
        private readonly RawStreamRange _range = range;
        private ReadOnlySpan<byte> _table = table;

        // The bytes of the range that no part has taken.
        private long _left = range.Length;

        public Tile[] Read(CancellationToken cancellationToken)
        {
            int scale = _header.Planes == 4 ? 2 : 1;
            (int columns, int[] widths) = Split(_header.Width / scale, _header.TileWidth / scale);
            (int rows, int[] heights) = Split(_header.Height / scale, _header.TileHeight / scale);
            if (columns * rows > MostTiles)
                throw new ImageLimitExceededException($"The CRX picture has {columns}x{rows} tiles; the most is {MostTiles}.");

            var tiles = new Tile[columns * rows];
            long offset = 0;
            for (int index = 0; index < tiles.Length; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int column = index % columns;
                int row = index / columns;
                Sides neighbours =
                    (column > 0 ? Sides.Left : 0)
                    | (column < columns - 1 ? Sides.Right : 0)
                    | (row > 0 ? Sides.Top : 0)
                    | (row < rows - 1 ? Sides.Bottom : 0);
                var tile = new Tile
                {
                    X = column * widths[0],
                    Y = row * heights[0],
                    Width = widths[column],
                    Height = heights[row],
                    Neighbours = neighbours,
                    Planes = new Plane[_header.Planes],
                };
                offset += ReadTile(tile, index, offset);
                tiles[index] = tile;
            }

            return tiles;
        }

        private static (int Count, int[] Sizes) Split(int whole, int part)
        {
            int count = part < SmallestTile ? 0 : (whole + part - 1) / part;
            int last = whole - part * (count - 1);
            if (count == 0 || last < SmallestTile)
                throw new MalformedFileException($"A CRX plane of {whole} samples cannot be split into tiles of {part}.");
            if (count > MostTiles)
                throw new ImageLimitExceededException($"The CRX picture has {count} tiles in a row; the most is {MostTiles}.");

            int[] sizes = new int[count];
            Array.Fill(sizes, part);
            sizes[^1] = last;
            return (count, sizes);
        }

        // Returns the bytes the tile takes.
        private long ReadTile(Tile tile, int index, long offset)
        {
            ReadOnlySpan<byte> entry = Next(TileMark, out bool isNewer);
            int tail = BinaryPrimitives.ReadUInt16BigEndian(entry[10..]);
            if (BinaryPrimitives.ReadUInt16BigEndian(entry[8..]) != index)
                throw Damaged("tile", index);

            long at = offset;
            if (entry.Length == 12)
            {
                if (tail != 0)
                    throw Damaged("tile", index);
            }
            else
            {
                if (!isNewer || tail != 0x4000 || BinaryPrimitives.ReadUInt16BigEndian(entry[18..]) != 0)
                    throw Damaged("tile", index);
                tile.StepsLength = BinaryPrimitives.ReadUInt32BigEndian(entry[12..]);
                tile.StepsOffset = Take(offset, tile.StepsLength);
                at += tile.StepsLength + BinaryPrimitives.ReadUInt16BigEndian(entry[16..]);
            }

            for (int plane = 0; plane < tile.Planes.Length; plane++)
                tile.Planes[plane] = ReadPlane(tile, plane, ref at);
            return BinaryPrimitives.ReadUInt32BigEndian(entry[4..]);
        }

        private Plane ReadPlane(Tile tile, int index, ref long offset)
        {
            ReadOnlySpan<byte> entry = Next(PlaneMark, out _);
            int flags = entry[8];
            if (entry.Length != 12 || flags >> 4 != index || (entry[9] | entry[10] | entry[11]) != 0)
                throw Damaged("plane", index);

            bool usesLineAbove = (flags & 8) != 0;
            int roundedBits = flags >> 1 & 3;
            if (roundedBits != 0 && (_header.Levels != 0 || !usesLineAbove))
                throw Damaged("plane", index);

            var bands = new Band[_header.Bands];
            SetSizes(tile, bands);
            long at = offset;
            for (int band = 0; band < bands.Length; band++)
                at += ReadBand(ref bands[band], band, at, tile.StepsLength > 0);
            offset += BinaryPrimitives.ReadUInt32BigEndian(entry[4..]);
            return new Plane(usesLineAbove, roundedBits == 0 ? 0 : 1 << (roundedBits - 1), bands);
        }

        private long ReadBand(ref Band band, int index, long offset, bool hasTable)
        {
            ReadOnlySpan<byte> entry = Next(BandMark, out bool isNewer);
            if (entry.Length != (isNewer ? 20 : 12) || entry[8] >> 4 != index)
                throw Damaged("band", index);

            if (isNewer && _header.Levels > 0 && !(hasTable && _header.Version == Header.QuantizerVersion))
                throw new MalformedFileException("A CRX tile has no quantiser table, and its bands need one.");

            uint size = BinaryPrimitives.ReadUInt32BigEndian(entry[4..]);
            uint unused;
            if (isNewer)
            {
                if (
                    (BinaryPrimitives.ReadUInt16BigEndian(entry[8..]) & 0xFFF | BinaryPrimitives.ReadUInt16BigEndian(entry[18..]))
                    != 0
                )
                    throw Damaged("band", index);
                band.StepScale = BinaryPrimitives.ReadUInt16BigEndian(entry[10..]);
                band.StepBase = BinaryPrimitives.ReadInt32BigEndian(entry[12..]);
                unused = BinaryPrimitives.ReadUInt16BigEndian(entry[16..]);
            }
            else
            {
                uint bits = BinaryPrimitives.ReadUInt32BigEndian(entry[8..]);
                band.ChangesQuantizer = (bits >> 27 & 1) != 0;
                band.Quantizer = (int)(bits >> 19 & 0xFF);
                unused = bits & 0x7FFFF;
            }

            if (unused > size)
                throw Damaged("band", index);
            band.Length = size - unused;
            band.Offset = Take(offset, band.Length);
            return size;
        }

        // The place in the file of a band or a quantiser table. Each byte of the range belongs to one of them: parts that named
        // the same bytes would have a small file read thousands of times.
        private long Take(long offset, long length)
        {
            long place = _range.Locate(offset, length);
            _left -= length;
            if (_left < 0)
                throw new MalformedFileException($"The parts of a CRX stream take more than its {_range.Length} bytes.");
            return place;
        }

        // The entry of the table that comes next: a mark, the bytes that follow the first four, and those.
        private ReadOnlySpan<byte> Next(int kind, out bool isNewer)
        {
            if (_table.Length >= 12)
            {
                int mark = BinaryPrimitives.ReadUInt16BigEndian(_table);
                int length = BinaryPrimitives.ReadUInt16BigEndian(_table[2..]) + 4;
                isNewer = mark == (0xFF10 | kind);
                if ((isNewer || mark == (0xFF00 | kind)) && length is 12 or 20 && length <= _table.Length)
                {
                    ReadOnlySpan<byte> entry = _table[..length];
                    _table = _table[length..];
                    return entry;
                }
            }

            throw new MalformedFileException("The table of a CRX stream is damaged or ends early.");
        }

        private static MalformedFileException Damaged(string part, int index) =>
            new($"The entry of {part} {index} in the table of a CRX stream is damaged.");

        // A band is half as large as the picture it was split from, rounded up for a low half and down for a high one, and
        // takes in the neighbours' samples that the filter reaches.
        private readonly void SetSizes(Tile tile, Band[] bands)
        {
            int levels = _header.Levels;
            bool hasLeft = (tile.Neighbours & Sides.Left) != 0;
            bool hasTop = (tile.Neighbours & Sides.Top) != 0;
            ReadOnlySpan<byte> moreColumns = OverlapOf(tile.Width, (tile.Neighbours & Sides.Right) != 0);
            ReadOnlySpan<byte> moreRows = OverlapOf(tile.Height, (tile.Neighbours & Sides.Bottom) != 0);
            int width = tile.Width;
            int height = tile.Height;
            int last = bands.Length - 1;
            for (int level = 0; level < levels; level++, last -= 3)
            {
                int highWidth = width >> 1;
                int highHeight = height >> 1;
                width = (width + 1) >> 1;
                height = (height + 1) >> 1;
                int shift = 2 - level;
                int right = moreColumns[2 * level];
                int below = moreRows[2 * level];
                int lowRight = moreColumns[2 * level + 1];
                int lowBelow = moreRows[2 * level + 1];
                Set(ref bands[last], highWidth, hasLeft ? 1 : 0, right, highHeight, hasTop ? 1 : 0, below, shift);
                Set(ref bands[last - 1], width, 0, lowRight, highHeight, hasTop ? 1 : 0, below, shift);
                Set(ref bands[last - 2], highWidth, hasLeft ? 1 : 0, right, height, 0, lowBelow, shift);
            }

            int coarsest = 2 * levels - 1;
            Set(
                ref bands[0],
                width,
                0,
                levels == 0 ? 0 : moreColumns[coarsest],
                height,
                0,
                levels == 0 ? 0 : moreRows[coarsest],
                3 - levels
            );
        }

        private static void Set(ref Band band, int width, int left, int right, int height, int above, int below, int shift)
        {
            band.Width = width + left + right;
            band.ColumnsLeft = left;
            band.ColumnsRight = right;
            band.Height = height + above + below;
            band.LinesAbove = above;
            band.LinesBelow = below;
            band.StepShift = shift;
        }

        // For each level, finest first: the samples beyond the tile's end in its high half and in its low half.
        private readonly ReadOnlySpan<byte> OverlapOf(int size, bool hasNeighbour) =>
            hasNeighbour && _header.Levels > 0 ? Overlaps.Slice(48 * (_header.Levels - 1) + 6 * (size & 7), 6) : NoOverlap;

        private static ReadOnlySpan<byte> NoOverlap => [0, 0, 0, 0, 0, 0];

        // By the number of levels, then by the size's last three bits.
        private static ReadOnlySpan<byte> Overlaps =>
            [
                1,
                1,
                0,
                0,
                0,
                0,
                1,
                0,
                0,
                0,
                0,
                0,
                1,
                1,
                0,
                0,
                0,
                0,
                1,
                0,
                0,
                0,
                0,
                0,
                1,
                1,
                0,
                0,
                0,
                0,
                1,
                0,
                0,
                0,
                0,
                0,
                1,
                1,
                0,
                0,
                0,
                0,
                1,
                0,
                0,
                0,
                0,
                0,
                1,
                1,
                1,
                1,
                0,
                0,
                1,
                0,
                1,
                0,
                0,
                0,
                1,
                2,
                2,
                1,
                0,
                0,
                1,
                1,
                1,
                1,
                0,
                0,
                1,
                1,
                1,
                1,
                0,
                0,
                1,
                0,
                1,
                0,
                0,
                0,
                1,
                2,
                2,
                1,
                0,
                0,
                1,
                1,
                1,
                1,
                0,
                0,
                1,
                1,
                1,
                1,
                1,
                1,
                1,
                0,
                1,
                0,
                1,
                0,
                1,
                2,
                2,
                2,
                2,
                1,
                1,
                1,
                1,
                2,
                2,
                1,
                1,
                1,
                1,
                2,
                2,
                1,
                1,
                0,
                1,
                1,
                1,
                1,
                1,
                2,
                2,
                1,
                1,
                1,
                1,
                1,
                1,
                1,
                1,
                1,
            ];
    }

    /// <summary>The part of a stream behind its table, where the bands lie.</summary>
    /// <param name="Offset">Its first byte in the file.</param>
    /// <param name="Length">Its bytes.</param>
    private readonly record struct RawStreamRange(long Offset, long Length)
    {
        /// <summary>The place in the file of a part of the stream.</summary>
        /// <exception cref="MalformedFileException">The part passes the stream's end.</exception>
        public long Locate(long offset, long length)
        {
            if (length > Length || offset > Length - length)
                throw new MalformedFileException($"A CRX part of {length} bytes at {offset} passes the stream's {Length} bytes.");
            return Offset + offset;
        }
    }
}
