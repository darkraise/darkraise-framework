// Origin: https://github.com/uclouvain/openjpeg/blob/v2.5.4/src/lib/openjp2/tgt.c
// Version: OpenJPEG 2.5.4, ported to C#.
// Licence: BSD 2-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Imaging.Codecs.Jpeg2000;

// The two tag trees of one band's precinct as a decoder reads them (ITU-T T.800 B.10.2): the layer each code-block is
// first included in, and its zero bit-planes. A node's value is the least of the blocks under it, at most 4 of the level
// below; level 0 is the blocks. Not thread-safe.
internal sealed class PrecinctTrees
{
    // OpenJPEG's start value of a node, at which it ends the search for a value: what a damaged header counts up to.
    // No block has nearly as many bit-planes.
    private const int MostZeroPlanes = 999;

    // Precincts have at most 2^13 blocks a side.
    private const int MaxLevels = 14;

    private readonly int _wide;
    private readonly int _high;

    // The nodes of the inclusion tree, then as many of the other, level by level: twice the least value the node can still
    // have, and one more when the value is told.
    private readonly int[] _nodes;
    private readonly int _zeroPlanes;

    // wide, high: the precinct's blocks, at least 1. The caller has charged the nodes, at most four a block and 28.
    internal PrecinctTrees(int wide, int high)
    {
        _wide = wide;
        _high = high;
        int count = 1;
        for (int w = wide, h = high; w * h > 1; w = (w + 1) / 2, h = (h + 1) / 2)
            count += w * h;
        _zeroPlanes = count;
        _nodes = new int[2 * count];
    }

    // Reads whether layer is the first to include the block in column x and row y, which no earlier layer did. When not,
    // the same holds for every block with the same x >> level and y >> level, and the layer has no bit more for them;
    // otherwise level is 0.
    internal bool Includes(ref PacketBitReader bits, int x, int y, int layer, out int level)
    {
        Span<int> path = stackalloc int[MaxLevels];
        int later = Descend(ref bits, Path(0, x, y, path), layer + 1);
        level = Math.Max(later, 0);
        return later < 0;
    }

    // Reads the zero bit-planes of a block that is included for the first time.
    internal int ReadZeroPlanes(ref PacketBitReader bits, int x, int y)
    {
        Span<int> path = stackalloc int[MaxLevels];
        return Descend(ref bits, Path(_zeroPlanes, x, y, path), MostZeroPlanes) < 0 ? _nodes[path[0]] >> 1 : MostZeroPlanes;
    }

    // Reads what tells whether a leaf's value is below limit: -1 when it is, otherwise the level of the highest node on
    // its path whose value is not.
    private int Descend(ref PacketBitReader bits, scoped ReadOnlySpan<int> path, int limit)
    {
        int least = 0;
        for (int level = path.Length - 1; level >= 0; level--)
        {
            ref int node = ref _nodes[path[level]];
            least = Math.Max(least, node >> 1);
            bool told = (node & 1) != 0;
            while (!told && least < limit)
            {
                told = bits.ReadBit() != 0;
                if (!told)
                    least++;
            }
            node = least << 1 | (told ? 1 : 0);
            if (least >= limit)
                return level;
        }
        return -1;
    }

    // The nodes from a leaf to the root.
    private Span<int> Path(int tree, int x, int y, Span<int> path)
    {
        int level = 0;
        for (int w = _wide, h = _high; ; w = (w + 1) / 2, h = (h + 1) / 2)
        {
            path[level] = tree + (y >> level) * w + (x >> level);
            level++;
            if (w * h == 1)
                return path[..level];
            tree += w * h;
        }
    }
}
