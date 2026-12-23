// Origin: https://dechifro.org/dcraw/dcraw.c (xtrans_interpolate)
// Version: 9.28, ported to C#.
// Licence: Copyright 1997-2018 Dave Coffin, free for all uses (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Imaging.Formats.Raw.Demosaic;

// Where an X-Trans pattern has its samples. The green ones repeat every three rows and columns: one stands alone between
// four samples of other colours and four form a block. A place is named by its distance from the solitary green, 0 to 2 rows
// down and 0 to 2 columns right. Red and blue change places from one 3x3 cell to the next.
internal sealed class XTransLayout
{
    private const int Side = 6;

    // Steps to the four neighbours in turn, and the hexagon around a place that is not green and one that is.
    private static readonly sbyte[] s_turns = [1, 0, 0, 1, -1, 0, 0, -1, 1, 0, 0, 1];
    private static readonly sbyte[] s_aroundOther = [0, 1, 0, -1, 2, 0, -1, 0, 1, 1, 1, -1, 0, 0, 0, 0];
    private static readonly sbyte[] s_aroundGreen = [0, 1, 0, -2, 1, 0, -2, 0, 1, 1, -2, -2, 1, -1, -1, 1];

    private readonly (int Rows, int Columns)[] _hexagons = new (int, int)[3 * 3 * 8];

    private XTransLayout() { }

    // The first solitary green.
    public int SolitaryRow { get; private set; }

    public int SolitaryColumn { get; private set; }

    // Step number index of the hexagon around a place.
    public (int Rows, int Columns) Step(int down, int right, int index) => _hexagons[(down * 3 + right) * 8 + index];

    // Null for a pattern the search does not know, where the steps would point at samples of other colours.
    public static XTransLayout? TryCreate(RawMosaic mosaic)
    {
        if (mosaic.Columns != Side || mosaic.Rows != Side)
            return null;

        var layout = new XTransLayout();
        var hexagons = new (int, int)[3 * 3 * 8];
        int found = 0;
        int solitary = 0;
        for (int row = 0; row < 3; row++)
        {
            for (int column = 0; column < 3; column++)
            {
                bool green = mosaic.ColorAt(column, row) == 1;
                ReadOnlySpan<sbyte> around = green ? s_aroundGreen : s_aroundOther;
                int others = 0;
                for (int turn = 0; turn < 10; turn += 2)
                {
                    ReadOnlySpan<sbyte> axes = s_turns.AsSpan(turn);
                    others = mosaic.ColorAt(column + axes[2], row + axes[0]) == 1 ? 0 : others + 1;
                    if (others == 4)
                    {
                        layout.SolitaryRow = row;
                        layout.SolitaryColumn = column;
                        solitary++;
                    }

                    if (others != (green ? 2 : 1))
                        continue;

                    found |= 1 << (row * 3 + column);
                    for (int i = 0; i < 8; i++)
                    {
                        int down = axes[0] * around[i * 2] + axes[1] * around[i * 2 + 1];
                        int right = axes[2] * around[i * 2] + axes[3] * around[i * 2 + 1];
                        hexagons[(row * 3 + column) * 8 + (green ? i ^ (turn & 2) : i)] = (down, right);
                    }
                }
            }
        }

        if (found != 0x1FF || solitary != 1 || !layout.Repeats(mosaic))
            return null;

        for (int down = 0; down < 3; down++)
        {
            for (int right = 0; right < 3; right++)
            {
                int from = (layout.SolitaryRow + down) % 3 * 3 + (layout.SolitaryColumn + right) % 3;
                Array.Copy(hexagons, from * 8, layout._hexagons, (down * 3 + right) * 8, 8);
            }
        }

        return layout;
    }

    // Whether green repeats from cell to cell, and red and blue change places from each cell to the next.
    private bool Repeats(RawMosaic mosaic)
    {
        int beside = mosaic.ColorAt(SolitaryColumn + 1, SolitaryRow);
        for (int y = 0; y < Side; y++)
        {
            for (int x = 0; x < Side; x++)
            {
                int down = (y - SolitaryRow + Side) % Side;
                int right = (x - SolitaryColumn + Side) % Side;
                // The cell a sample's solitary green is the middle of.
                bool odd = ((down + 1) / 3 + (right + 1) / 3) % 2 != 0;
                int expected =
                    down % 3 == 0 && right % 3 == 0 ? 1
                    : down % 3 == 0 ? beside
                    : right % 3 == 0 ? 2 - beside
                    : 1;
                if (odd && expected != 1)
                    expected = 2 - expected;
                if (mosaic.ColorAt(x, y) != expected)
                    return false;
            }
        }

        return true;
    }
}
