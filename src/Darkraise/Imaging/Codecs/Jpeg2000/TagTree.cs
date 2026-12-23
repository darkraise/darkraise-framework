// Origin: https://github.com/uclouvain/openjpeg/blob/v2.5.4/src/lib/openjp2/tgt.c, src/lib/openjp2/bio.c
// Version: OpenJPEG 2.5.4, ported to C#.
// Licence: BSD 2-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Imaging.Codecs.Jpeg2000;

// A packet header's bits, with a zero bit stuffed after every 0xFF byte.
internal ref struct PacketBitReader(ReadOnlySpan<byte> data)
{
    private readonly ReadOnlySpan<byte> _data = data;
    private int _current;
    private int _unread;

    // Bytes read so far, after Align the header's length.
    internal int Position { get; private set; }

    // Set when a read passed the end; such reads give zero bits.
    internal bool Exhausted { get; private set; }

    internal int ReadBit()
    {
        if (_unread == 0)
            NextByte();
        _unread--;
        return (_current >> _unread) & 1;
    }

    // count: 0 to 32, most significant bit first.
    internal uint ReadBits(int count)
    {
        uint value = 0;
        for (int i = 0; i < count; i++)
            value = value << 1 | (uint)ReadBit();
        return value;
    }

    // Ends the header at a byte, past the stuffed bit of a last 0xFF.
    internal void Align()
    {
        if (_current == 0xFF)
            NextByte();
        _current = 0;
        _unread = 0;
    }

    private void NextByte()
    {
        _unread = _current == 0xFF ? 7 : 8;
        if (Position < _data.Length)
        {
            _current = _data[Position++];
        }
        else
        {
            _current = 0;
            Exhausted = true;
        }
    }
}

// The writer of the same bits into a caller's buffer. Overflowed replaces opj_bio's silent drop at the buffer's end.
internal ref struct PacketBitWriter(Span<byte> buffer)
{
    private readonly Span<byte> _buffer = buffer;
    private int _current;
    private int _free = 8;

    internal int Position { get; private set; }

    internal bool Overflowed { get; private set; }

    internal void WriteBit(int bit)
    {
        if (_free == 0)
            NextByte();
        _free--;
        _current |= bit << _free;
    }

    // count: 0 to 32, most significant bit first.
    internal void WriteBits(uint value, int count)
    {
        for (int i = count - 1; i >= 0; i--)
            WriteBit((int)(value >> i & 1));
    }

    // Writes the last byte, and the one that holds the stuffed bit when that byte is 0xFF.
    internal void Align()
    {
        NextByte();
        if (_free == 7)
            NextByte();
    }

    private void NextByte()
    {
        if (Position < _buffer.Length)
            _buffer[Position++] = (byte)_current;
        else
            Overflowed = true;
        _free = _current == 0xFF ? 7 : 8;
        _current = 0;
    }
}

// A tag tree over width by height leaves, row by row, as an encoder writes it; PrecinctTrees reads it. One precinct's band
// owns two; not thread-safe.
internal sealed class TagTree
{
    // A node nothing told the value of yet. No leaf holds more: a tile has at most 65535 layers, so that is over every
    // layer a block can join in, where OpenJPEG's 999 is not.
    private const ushort Unset = ushort.MaxValue;

    private const int MaxLevels = 32;

    private readonly Node[] _nodes;

    // width, height: at least 1. The nodes, under 4/3 of the leaves plus the levels, are allocated here; the caller has
    // charged them.
    internal TagTree(int width, int height)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(width, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(height, 1);
        int count = 1;
        for (int w = width, h = height; w * h > 1; w = (w + 1) / 2, h = (h + 1) / 2)
            count += w * h;
        _nodes = new Node[count];

        int node = 0;
        for (int w = width, h = height; w * h > 1; w = (w + 1) / 2, h = (h + 1) / 2)
        {
            int above = node + w * h;
            for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                _nodes[node++].Parent = above + y / 2 * ((w + 1) / 2) + x / 2;
        }
        _nodes[^1].Parent = -1;
        Reset();
    }

    // Forgets every value and state, for another precinct of the same size.
    internal void Reset()
    {
        foreach (ref Node node in _nodes.AsSpan())
        {
            node.Value = Unset;
            node.Low = 0;
            node.Known = false;
        }
    }

    // Gives a leaf its value, one under 0 counting as 0, and lowers its ancestors to it. All leaves before the
    // first Encode.
    internal void SetValue(int leaf, int value)
    {
        value = Math.Max(value, 0);
        for (int i = leaf; i >= 0 && _nodes[i].Value > value; i = _nodes[i].Parent)
            _nodes[i].Value = (ushort)value;
    }

    internal void Encode(ref PacketBitWriter writer, int leaf, int threshold)
    {
        Span<int> path = stackalloc int[MaxLevels];
        int low = 0;
        for (int depth = PathTo(leaf, path); depth >= 0; depth--)
        {
            ref Node node = ref _nodes[path[depth]];
            low = Math.Max(low, node.Low);
            while (low < threshold)
            {
                if (low >= node.Value)
                {
                    if (!node.Known)
                    {
                        writer.WriteBit(1);
                        node.Known = true;
                    }
                    break;
                }
                writer.WriteBit(0);
                low++;
            }
            node.Low = (ushort)low;
        }
    }

    // Fills path from the leaf to the root and returns the root's place in it.
    private int PathTo(int leaf, Span<int> path)
    {
        int depth = 0;
        path[0] = leaf;
        for (int parent = _nodes[leaf].Parent; parent >= 0; parent = _nodes[parent].Parent)
            path[++depth] = parent;
        return depth;
    }

    private struct Node
    {
        internal int Parent;
        internal ushort Value;
        internal ushort Low;
        internal bool Known;
    }
}
