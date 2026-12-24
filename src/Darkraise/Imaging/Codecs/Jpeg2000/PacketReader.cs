// Origin: https://github.com/uclouvain/openjpeg/blob/v2.5.4/src/lib/openjp2/t2.c
// Version: OpenJPEG 2.5.4, ported to C#.
// Licence: BSD 2-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Numerics;
using System.Runtime.CompilerServices;

namespace Darkraise.Imaging.Codecs.Jpeg2000;

internal enum PacketEnd
{
    Complete,

    // The tile's bytes end behind a packet that is not the last. OpenJPEG takes the missing ones for empty and says
    // nothing.
    Missing,

    // A packet passes the end of the tile's bytes.
    Cut,

    // A packet header contradicts itself.
    Damaged,
}

// What the packets of one tile say about its code-blocks: bit-planes, segments and where their bytes lie. Reads headers
// and steps over bodies, whose bytes stay where they are. Ported from opj_t2_decode_packets and what it calls.
internal sealed class PacketReader
{
    private const int StartMarkerLength = 6;
    private const int EndMarkerLength = 2;

    // The length field of a segment starts at 3 bits and is refused over 32.
    private const int StartLengthBits = 3;
    private const int MaxLengthBits = 32;

    // Coding passes of a segment nothing ends: 37 bit-planes (ITU-T T.800 B.10.6), and no such bound where a region of
    // interest adds its shift to them.
    private const int MaxSegmentPasses = 109;

    // Coding passes ahead of the selective bypass.
    private const int PassesBeforeBypass = 10;

    // The limit of a high throughput block's first segment until its cleanup pass comes.
    private const int CleanupToCome = -1;

    // Between two checks for cancellation. A step is a code-block, or a segment of one, looked at, and as many bytes of a
    // header as StepBytes: a block can take 8 KiB of zero bits to tell the layer it comes in.
    private const int StepsBetweenChecks = 4096;
    private const int StepBytes = 64;

    private readonly TileCoding _coding;
    private readonly TileLayout _layout;
    private readonly TileSelection _selection;
    private readonly PacketSequence _packets;
    private readonly Jpeg2000Budget _budget;
    private readonly CancellationToken _cancellationToken;
    private readonly long _charged;

    // The bytes of the tile's packets: _length of them, then room for what a block decoder writes behind a block.
    private readonly byte[] _data;
    private readonly int _length;
    private int _position;

    // Where PPM or PPT segments hold the headers apart from the bodies.
    private readonly byte[]? _packedHeaders;
    private int _packedPosition;

    private readonly Block[] _blocks;

    // By component and resolution, then for each band of each precinct. A precinct's first packet makes its trees, its
    // last lets them go.
    private readonly PrecinctTrees?[]?[][] _trees;

    // What all blocks keep. Entry 0 is unused, so that 0 ends a block's list.
    private Part[] _parts = [];
    private int _partCount = 1;

    // The packet at hand.
    private Contribution[] _contributions = [];
    private int _contributionCount;
    private bool _cut;

    private long _packetCount;
    private int _steps;

    // data: length bytes of packets and at least BlockDataMargin more. Charges budget what it allocates; Release gives
    // that back.
    internal PacketReader(
        CodestreamHeader header,
        TileIndexEntry tile,
        TileLayout layout,
        TileSelection selection,
        byte[] data,
        int length,
        Jpeg2000Budget budget,
        CancellationToken cancellationToken
    )
    {
        _coding = tile.Coding;
        _layout = layout;
        _selection = selection;
        _data = data;
        _length = length;
        _packedHeaders = tile.PackedHeaders;
        _budget = budget;
        _cancellationToken = cancellationToken;
        _packets = new PacketSequence(header, tile.Coding, layout, budget, cancellationToken);
        _charged = _packets.ChargedBytes;
        // TileLayout charged BlockBytes for each block and PrecinctBytes for each precinct.
        _blocks = new Block[layout.BlockCount];
        _trees = new PrecinctTrees?[]?[layout.Components.Count][];
        for (int c = 0; c < _trees.Length; c++)
            _trees[c] = new PrecinctTrees?[]?[layout.Components[c].Resolutions.Count];
    }

    // What a block decoder may write behind a block's bytes.
    internal const int BlockDataMargin = 2;

    // Reads every packet; one that is damaged ends it, and what the packets before it gave is kept.
    internal PacketEnd Read()
    {
        int headerEnd = _packedHeaders?.Length ?? _length;
        for (; _packets.TryNext(out PacketPosition packet); _packetCount++)
        {
            if (_packetCount % 256 == 0)
                Jpeg2000Checkpoints.Check(Jpeg2000Checkpoint.Packet, _packetCount, _cancellationToken);
            // The least packet takes a byte.
            if ((_packedHeaders is null ? _position : _packedPosition) >= headerEnd)
                return _cut ? PacketEnd.Cut : PacketEnd.Missing;
            if (!TryReadPacket(packet))
                return _cut ? PacketEnd.Cut : PacketEnd.Damaged;
        }
        return _cut ? PacketEnd.Cut : PacketEnd.Complete;
    }

    internal void Release() =>
        _budget.Release(
            _charged + (long)_parts.Length * Unsafe.SizeOf<Part>() + (long)_contributions.Length * Unsafe.SizeOf<Contribution>()
        );

    // A block's bit-planes less the zero ones, may be negative in a damaged file. False for a block no packet includes, or
    // whose bytes the file ends in: OpenJPEG then drops what earlier packets gave it too.
    internal bool TryGetBlock(int block, out int bitPlanes)
    {
        ref Block entry = ref _blocks[block];
        bitPlanes = entry.BitPlanes;
        return entry.FirstPart != 0 && !entry.Lost;
    }

    // Gives a block TryGetBlock found: its segments, and its bytes in one piece with BlockDataMargin bytes behind them.
    // Both lie in buffers, or data in the tile's own bytes, until the next call.
    internal Span<byte> BlockData(int block, BlockBuffers buffers, out ReadOnlySpan<BlockSegment> segments)
    {
        int count = 0;
        int length = 0;
        int start = -1;
        bool joined = true;
        for (int i = _blocks[block].FirstPart; i != 0; i = _parts[i].Next)
        {
            ref Part part = ref _parts[i];
            if (part.StartsSegment)
                count++;
            if (part.Length == 0)
                continue;
            if (start < 0)
                start = part.Offset;
            joined &= part.Offset == start + length;
            length += part.Length;
        }

        Span<BlockSegment> list = buffers.Segments(count);
        Span<byte> data = joined
            ? _data.AsSpan(Math.Max(start, 0), length + BlockDataMargin)
            : buffers.Bytes(length + BlockDataMargin);
        int segment = -1;
        int at = 0;
        for (int i = _blocks[block].FirstPart; i != 0; i = _parts[i].Next)
        {
            ref Part part = ref _parts[i];
            if (part.StartsSegment)
                list[++segment] = default;
            list[segment] = new BlockSegment(list[segment].Length + part.Length, list[segment].Passes + part.Passes);
            if (!joined)
                _data.AsSpan(part.Offset, part.Length).CopyTo(data[at..]);
            at += part.Length;
        }
        segments = list;
        return data;
    }

    private bool TryReadPacket(in PacketPosition packet)
    {
        if (
            _coding.StartMarkers
            && _length - _position >= StartMarkerLength
            && _data[_position] == 0xFF
            && _data[_position + 1] == 0x91
        )
            _position += StartMarkerLength;

        ref int position = ref _packedHeaders is null ? ref _position : ref _packedPosition;
        ReadOnlySpan<byte> headers = _packedHeaders ?? _data.AsSpan(0, _length);
        var bits = new PacketBitReader(headers[position..]);
        _contributionCount = 0;
        if (bits.ReadBit() != 0 && !TryReadBlocks(packet, ref bits))
        {
            _cut |= bits.Exhausted;
            return false;
        }
        bits.Align();
        _cut |= bits.Exhausted;
        position += bits.Position;
        if (_coding.EndMarkers)
        {
            if (headers.Length - position < EndMarkerLength)
            {
                _cut = true;
                return false;
            }
            if (headers[position] != 0xFF || headers[position + 1] != 0x92)
                return false;
            position += EndMarkerLength;
        }

        if (packet.Layer == _coding.Layers - 1)
            LetTreesGo(packet);
        TakeBodies();
        return true;
    }

    private bool TryReadBlocks(in PacketPosition packet, ref PacketBitReader bits)
    {
        TileComponentLayout component = _layout.Components[packet.Component];
        IReadOnlyList<BandLayout> bands = component.Resolutions[packet.Resolution].Bands;
        for (int b = 0; b < bands.Count; b++)
        {
            PrecinctLayout precinct = bands[b].Precincts[packet.Precinct];
            if (precinct.BlocksWide * precinct.BlocksHigh == 0)
                continue;
            PrecinctTrees trees = TreesOf(packet, bands.Count, b) ??= new PrecinctTrees(precinct.BlocksWide, precinct.BlocksHigh);
            bool wanted = _selection.Includes(packet.Component, packet.Resolution, b, precinct.Area);
            // Blocks a node of the inclusion tree leaves out are stepped over together, in their row and in the rows after
            // it, so that a layer costs what it has bits, not what the precinct has blocks.
            for (int y = 0, nextRow; y < precinct.BlocksHigh; y = nextRow)
            {
                nextRow = precinct.BlocksHigh;
                for (int x = 0, next; x < precinct.BlocksWide; x = next)
                {
                    int start = bits.Position;
                    int index = precinct.FirstBlock + y * precinct.BlocksWide + x;
                    ref Block block = ref _blocks[index];
                    bool known = block.SegmentLimit != 0;
                    int level = 0;
                    bool included = known ? bits.ReadBit() != 0 : trees.Includes(ref bits, x, y, packet.Layer, out level);
                    next = (x >> level) + 1 << level;
                    nextRow = Math.Min(nextRow, (y >> level) + 1 << level);
                    if (included)
                    {
                        if (!known)
                        {
                            block.BitPlanes = (short)(bands[b].BitPlanes - trees.ReadZeroPlanes(ref bits, x, y));
                            block.LengthBits = StartLengthBits;
                        }
                        if (!TryReadSegments(ref bits, ref block, index, component.Coding, wanted))
                            return false;
                    }
                    CheckSteps(1 + (bits.Position - start) / StepBytes);
                    // What a cut header lacks reads as zero bits, which include no block.
                    if (bits.Exhausted)
                        return true;
                }
            }
        }
        return true;
    }

    // Over any number of packets, so that neither one large packet nor many small ones run on.
    private void CheckSteps(int steps)
    {
        _steps += steps;
        if (_steps < StepsBetweenChecks)
            return;
        _steps = 0;
        Jpeg2000Checkpoints.Check(Jpeg2000Checkpoint.Packet, _packetCount, _cancellationToken);
    }

    private bool TryReadSegments(ref PacketBitReader bits, ref Block block, int index, ComponentCoding coding, bool wanted)
    {
        int passes = ReadPassCount(ref bits);
        while (bits.ReadBit() != 0)
            if (++block.LengthBits > MaxLengthBits)
                return false;
        if (
            (coding.Style & BlockStyle.HighThroughput) != 0
            && block.SegmentLimit is 0 or CleanupToCome
            && !TryReadCleanupSegment(ref bits, ref block, index, wanted, ref passes)
        )
            return false;
        while (passes > 0)
        {
            bool starts = block.SegmentPasses == block.SegmentLimit;
            if (starts)
            {
                block.SegmentLimit = SegmentLimit(coding, block.SegmentLimit);
                block.SegmentPasses = 0;
            }
            int taken = Math.Min(block.SegmentLimit - block.SegmentPasses, passes);
            int lengthBits = block.LengthBits + BitOperations.Log2((uint)taken);
            if (lengthBits > MaxLengthBits)
                return false;
            uint length = bits.ReadBits(lengthBits);
            block.SegmentPasses += taken;
            passes -= taken;
            Contribute(new Contribution(index, length, taken, starts, wanted));
        }
        return true;
    }

    // The first segment of a high throughput block: placeholder passes, a multiple of three without a byte, which may fill
    // packets of their own, then the cleanup pass (ITU-T T.814 B.1 to B.3). The packet's first length stands for its passes
    // up to the cleanup pass or, when that has not come, for all of them, and is 0 then. OpenJPEG takes a block's first
    // pass for the cleanup pass.
    private bool TryReadCleanupSegment(ref PacketBitReader bits, ref Block block, int index, bool wanted, ref int passes)
    {
        bool starts = block.SegmentLimit == 0;
        int cleanup = (block.SegmentPasses + passes - 1) / 3 * 3;
        bool comes = cleanup >= block.SegmentPasses;
        int taken = comes ? cleanup + 1 - block.SegmentPasses : passes;
        int lengthBits = block.LengthBits + BitOperations.Log2((uint)taken);
        if (lengthBits > MaxLengthBits)
            return false;
        uint length = bits.ReadBits(lengthBits);
        if (length == 0)
        {
            if (bits.ReadBits(BitOperations.Log2((uint)passes) - BitOperations.Log2((uint)taken)) != 0)
                return false;
            taken = passes;
        }
        else if (!comes)
            return false;
        block.SegmentPasses += taken;
        block.SegmentLimit = length == 0 ? CleanupToCome : block.SegmentPasses;
        passes -= taken;
        Contribute(new Contribution(index, length, taken, starts, wanted));
        return true;
    }

    private void Contribute(in Contribution contribution)
    {
        if (_contributionCount == _contributions.Length)
            Grow(ref _contributions);
        _contributions[_contributionCount++] = contribution;
    }

    // The coding passes the segment after one of previous passes at most may hold; previous is 0 for a block's first.
    private static int SegmentLimit(ComponentCoding coding, int previous)
    {
        BlockStyle style = coding.Style;
        // After a cleanup pass one segment for at most two passes of refinement, then the next set's cleanup pass (ITU-T T.814
        // B.2); the first cleanup segment, with placeholder passes, never holds two. OpenJPEG takes every pass after the
        // first for refinement, and adds the first pass of a later layer to the cleanup segment.
        if ((style & BlockStyle.HighThroughput) != 0)
            return previous == 2 ? 1 : 2;
        if ((style & BlockStyle.TerminateEachPass) != 0)
            return 1;
        if ((style & BlockStyle.SelectiveBypass) == 0)
            return coding.RoiShift == 0 ? MaxSegmentPasses : int.MaxValue;
        return previous switch
        {
            0 => PassesBeforeBypass,
            1 or PassesBeforeBypass => 2,
            _ => 1,
        };
    }

    // ITU-T T.800 table B.4.
    private static int ReadPassCount(ref PacketBitReader bits)
    {
        if (bits.ReadBit() == 0)
            return 1;
        if (bits.ReadBit() == 0)
            return 2;
        int count = (int)bits.ReadBits(2);
        if (count != 3)
            return 3 + count;
        count = (int)bits.ReadBits(5);
        return count != 31 ? 6 + count : 37 + (int)bits.ReadBits(7);
    }

    // The bodies follow the headers in the same order. One that passes the end takes all that is left; its block and those
    // after it in the packet are lost.
    private void TakeBodies()
    {
        bool cut = false;
        for (int i = 0; i < _contributionCount; i++)
        {
            CheckSteps(1);
            ref Contribution contribution = ref _contributions[i];
            ref Block block = ref _blocks[contribution.Block];
            cut |= !block.Lost && contribution.Length > _length - _position;
            block.Lost |= cut;
            if (block.Lost)
                continue;
            if (contribution.Wanted)
                Keep(ref block, contribution);
            _position += (int)contribution.Length;
        }
        if (cut)
        {
            _cut = true;
            _position = _length;
        }
    }

    private void Keep(ref Block block, in Contribution contribution)
    {
        if (_partCount >= _parts.Length)
            Grow(ref _parts);
        _parts[_partCount] = new Part
        {
            Offset = _position,
            Length = (int)contribution.Length,
            Passes = contribution.Passes,
            StartsSegment = contribution.StartsSegment,
        };
        if (block.FirstPart == 0)
            block.FirstPart = _partCount;
        else
            _parts[block.LastPart].Next = _partCount;
        block.LastPart = _partCount++;
    }

    private void Grow<T>(ref T[] items)
    {
        long length = Math.Min(Math.Max(items.Length * 2L, 64), Array.MaxLength);
        _budget.Charge(length * Unsafe.SizeOf<T>());
        int before = items.Length;
        Array.Resize(ref items, (int)length);
        _budget.Release((long)before * Unsafe.SizeOf<T>());
    }

    private ref PrecinctTrees? TreesOf(in PacketPosition packet, int bands, int band)
    {
        ref PrecinctTrees?[]? trees = ref _trees[packet.Component][packet.Resolution];
        if (trees is null)
        {
            ResolutionLayout resolution = _layout.Components[packet.Component].Resolutions[packet.Resolution];
            trees = new PrecinctTrees[resolution.PrecinctsWide * resolution.PrecinctsHigh * bands];
        }
        return ref trees[packet.Precinct * bands + band];
    }

    private void LetTreesGo(in PacketPosition packet)
    {
        int bands = _layout.Components[packet.Component].Resolutions[packet.Resolution].Bands.Count;
        _trees[packet.Component][packet.Resolution]?.AsSpan(packet.Precinct * bands, bands).Clear();
    }

    // SegmentPasses of the current segment's SegmentLimit are read; a limit of 0 is a block no packet has included.
    private struct Block
    {
        internal int FirstPart;
        internal int LastPart;
        internal int SegmentPasses;
        internal int SegmentLimit;
        internal int LengthBits;
        internal short BitPlanes;
        internal bool Lost;
    }

    // What one packet adds to one segment of a block.
    private struct Part
    {
        internal int Offset;
        internal int Length;
        internal int Next;
        internal int Passes;
        internal bool StartsSegment;
    }

    private readonly record struct Contribution(int Block, uint Length, int Passes, bool StartsSegment, bool Wanted);
}

// What a block is put together in, kept from one to the next. Its arrays are charged to the budget.
internal sealed class BlockBuffers(Jpeg2000Budget budget)
{
    private BlockSegment[] _segments = [];
    private byte[] _bytes = [];

    internal Span<BlockSegment> Segments(int count) => Take(ref _segments, count);

    internal Span<byte> Bytes(int length) => Take(ref _bytes, length);

    private Span<T> Take<T>(ref T[] array, int length)
    {
        if (array.Length < length)
        {
            long size = Math.Min(Math.Max(length, array.Length * 2L), Array.MaxLength);
            budget.Release((long)array.Length * Unsafe.SizeOf<T>());
            array = [];
            budget.Charge(size * Unsafe.SizeOf<T>());
            array = new T[(int)size];
        }
        return array.AsSpan(0, length);
    }
}
