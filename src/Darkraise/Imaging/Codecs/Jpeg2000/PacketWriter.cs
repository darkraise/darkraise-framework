// Origin: https://github.com/uclouvain/openjpeg/blob/v2.5.4/src/lib/openjp2/t2.c
// Version: OpenJPEG 2.5.4, ported to C#.
// Licence: BSD 2-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Numerics;
using System.Runtime.InteropServices;

namespace Darkraise.Imaging.Codecs.Jpeg2000;

// Writes the packets of one tile, or measures them while its layers are still being shared out. A precinct's packets come
// layer by layer from the first, which starts its state anew, so a measurement leaves nothing behind.
internal sealed class PacketWriter
{
    // Every value of a zero bit-plane tree is under it.
    private const int AllBitPlanes = 999;

    private const int PacketsPerCheck = 256;

    // Small pieces go to the output together.
    private const int StagingBytes = 64 * 1024;

    private readonly TileCoding _coding;
    private readonly CodedTile _tile;

    // Both by the number of the precinct's first block, which no other precinct that holds blocks shares.
    private readonly TagTree?[] _inclusion;
    private readonly TagTree?[] _zeroPlanes;

    // For each block, the bits its next segment lengths take (numlenbits).
    private readonly byte[] _lengthBits;

    private readonly List<(PacketPosition Position, int HeaderBytes)> _packets = [];
    private readonly List<int> _lengths = [];
    private byte[] _headers = [];
    private int _headerBytes;
    private int _packetNumber;

    internal PacketWriter(TileCoding coding, CodedTile tile)
    {
        _coding = coding;
        _tile = tile;
        _inclusion = new TagTree?[tile.Blocks.Length];
        _zeroPlanes = new TagTree?[tile.Blocks.Length];
        _lengthBits = new byte[tile.Blocks.Length];
        foreach (TileComponentLayout component in tile.Layout.Components)
        foreach (ResolutionLayout resolution in component.Resolutions)
        foreach (BandLayout band in resolution.Bands)
        foreach (PrecinctLayout precinct in band.Precincts)
            if (precinct.BlocksWide * precinct.BlocksHigh > 0)
            {
                _inclusion[precinct.FirstBlock] = new TagTree(precinct.BlocksWide, precinct.BlocksHigh);
                _zeroPlanes[precinct.FirstBlock] = new TagTree(precinct.BlocksWide, precinct.BlocksHigh);
            }
    }

    // The packets added since the last WriteTo: their bytes and each one's length.
    internal long PendingBytes { get; private set; }

    internal ReadOnlySpan<int> PendingLengths => CollectionsMarshal.AsSpan(_lengths);

    // Whether the packets of the layers up to and with layer take at most limit bytes (THRESH_CALC). Their order does
    // not count.
    internal bool Fits(int layer, long limit, CancellationToken cancellationToken)
    {
        long bytes = 0;
        long measured = 0;
        IReadOnlyList<TileComponentLayout> components = _tile.Layout.Components;
        for (int c = 0; c < components.Count; c++)
        for (int r = 0; r < components[c].Resolutions.Count; r++)
        {
            int precincts = components[c].Resolutions[r].PrecinctsWide * components[c].Resolutions[r].PrecinctsHigh;
            for (int p = 0; p < precincts; p++)
            for (int l = 0; l <= layer; l++)
            {
                if (measured++ % PacketsPerCheck == 0)
                    cancellationToken.ThrowIfCancellationRequested();
                bytes += WriteHeader(new PacketPosition(c, r, p, l), 0, 0, out long bodyBytes) + bodyBytes;
                if (bytes > limit)
                    return false;
            }
        }
        return true;
    }

    // Codes the header of the tile's next packet; WriteTo writes it.
    internal void Add(in PacketPosition position, CancellationToken cancellationToken)
    {
        if (_packetNumber % PacketsPerCheck == 0)
            Jpeg2000Checkpoints.Check(Jpeg2000Checkpoint.Packet, _packetNumber, cancellationToken);
        int headerBytes = WriteHeader(position, _packetNumber, _headerBytes, out long bodyBytes);
        _packetNumber++;
        _headerBytes += headerBytes;
        _packets.Add((position, headerBytes));
        _lengths.Add(checked((int)(headerBytes + bodyBytes)));
        PendingBytes += headerBytes + bodyBytes;
    }

    // Writes the added packets and forgets them.
    internal void WriteTo(Stream output)
    {
        byte[] staging = CodecBuffers.Rent(StagingBytes);
        try
        {
            int staged = 0;
            int header = 0;
            foreach (var (position, headerBytes) in _packets)
            {
                Put(_headers.AsSpan(header, headerBytes));
                header += headerBytes;
                foreach (BandLayout band in BandsOf(position))
                {
                    PrecinctLayout precinct = band.Precincts[position.Precinct];
                    for (int i = 0; i < precinct.BlocksWide * precinct.BlocksHigh; i++)
                    {
                        int number = precinct.FirstBlock + i;
                        CodedBlock block = _tile.Blocks[number];
                        int start = block.BytesOf(_tile.PassesBefore(position.Layer, number));
                        Put(block.Data.AsSpan(start, block.BytesOf(_tile.PassesThrough(position.Layer)[number]) - start));
                    }
                }
            }
            output.Write(staging, 0, staged);

            void Put(ReadOnlySpan<byte> bytes)
            {
                if (bytes.Length > StagingBytes - staged)
                {
                    output.Write(staging, 0, staged);
                    staged = 0;
                }
                if (bytes.Length > StagingBytes)
                {
                    output.Write(bytes);
                    return;
                }
                bytes.CopyTo(staging.AsSpan(staged));
                staged += bytes.Length;
            }
        }
        finally
        {
            CodecBuffers.Return(staging);
        }
        _packets.Clear();
        _lengths.Clear();
        _headerBytes = 0;
        PendingBytes = 0;
    }

    private IReadOnlyList<BandLayout> BandsOf(in PacketPosition position) =>
        _tile.Layout.Components[position.Component].Resolutions[position.Resolution].Bands;

    // Codes one packet's header into _headers from offset on, SOP and EPH included, and returns its length. packet: its
    // number in the tile. bodyBytes: what the packet's blocks add behind it.
    private int WriteHeader(in PacketPosition position, int packet, int offset, out long bodyBytes)
    {
        int layer = position.Layer;
        IReadOnlyList<BandLayout> bands = BandsOf(position);
        Reserve(bands, position, offset);
        Span<byte> header = _headers.AsSpan(offset);
        int length = 0;
        if (_coding.StartMarkers)
        {
            ReadOnlySpan<byte> marker = [0xFF, 0x91, 0, 4, (byte)(packet >> 8), (byte)packet];
            marker.CopyTo(header);
            length = marker.Length;
        }

        var writer = new PacketBitWriter(header[length..]);
        writer.WriteBit(1);
        bodyBytes = 0;
        ReadOnlySpan<byte> ends = _tile.PassesThrough(layer);
        foreach (BandLayout band in bands)
        {
            PrecinctLayout precinct = band.Precincts[position.Precinct];
            int blocks = precinct.BlocksWide * precinct.BlocksHigh;
            if (blocks == 0)
                continue;
            TagTree inclusion = _inclusion[precinct.FirstBlock]!;
            TagTree zeroPlanes = _zeroPlanes[precinct.FirstBlock]!;
            if (layer == 0)
            {
                inclusion.Reset();
                zeroPlanes.Reset();
                for (int i = 0; i < blocks; i++)
                    zeroPlanes.SetValue(i, band.BitPlanes - _tile.Blocks[precinct.FirstBlock + i].BitPlanes);
            }

            for (int i = 0; i < blocks; i++)
                if (_tile.PassesBefore(layer, precinct.FirstBlock + i) == 0 && ends[precinct.FirstBlock + i] > 0)
                    inclusion.SetValue(i, layer);

            for (int i = 0; i < blocks; i++)
            {
                int number = precinct.FirstBlock + i;
                int start = _tile.PassesBefore(layer, number);
                int end = ends[number];
                if (start == 0)
                    inclusion.Encode(ref writer, i, layer + 1);
                else
                    writer.WriteBit(end > start ? 1 : 0);
                if (end == start)
                    continue;
                if (start == 0)
                {
                    _lengthBits[number] = 3;
                    zeroPlanes.Encode(ref writer, i, AllBitPlanes);
                }
                WritePassCount(ref writer, end - start);
                bodyBytes += WriteSegmentLengths(ref writer, number, start, end);
            }
        }

        writer.Align();
        length += writer.Position;
        if (_coding.EndMarkers)
        {
            header[length] = 0xFF;
            header[length + 1] = 0x92;
            length += 2;
        }
        return length;
    }

    // The lengths of the segments a block's passes from start to end lie in: a segment stops at a terminated pass and at
    // the layer's last one. Returns their sum.
    private int WriteSegmentLengths(ref PacketBitWriter writer, int number, int start, int end)
    {
        CodedBlock block = _tile.Blocks[number];
        int increment = 0;
        int first = start;
        for (int pass = start; pass < end; pass++)
            if (block.Passes[pass].Terminated || pass == end - 1)
            {
                int bytes = block.BytesOf(pass + 1) - block.BytesOf(first);
                increment = Math.Max(increment, Log2(bytes) + 1 - (_lengthBits[number] + Log2(pass + 1 - first)));
                first = pass + 1;
            }
        for (int i = 0; i < increment; i++)
            writer.WriteBit(1);
        writer.WriteBit(0);
        _lengthBits[number] += (byte)increment;

        first = start;
        for (int pass = start; pass < end; pass++)
            if (block.Passes[pass].Terminated || pass == end - 1)
            {
                int bytes = block.BytesOf(pass + 1) - block.BytesOf(first);
                writer.WriteBits((uint)bytes, _lengthBits[number] + Log2(pass + 1 - first));
                first = pass + 1;
            }
        return block.BytesOf(end) - block.BytesOf(start);
    }

    private static void WritePassCount(ref PacketBitWriter writer, int count)
    {
        if (count == 1)
            writer.WriteBit(0);
        else if (count == 2)
            writer.WriteBits(2, 2);
        else if (count <= 5)
            writer.WriteBits(0xCu | (uint)(count - 3), 4);
        else if (count <= 36)
            writer.WriteBits(0x1E0u | (uint)(count - 6), 9);
        else
            writer.WriteBits(0xFF80u | (uint)(count - 37), 16);
    }

    // Room for any header the packet can have. A tree has under two nodes a block and one a level; a node takes at most 2
    // bits of inclusion and 50 of zero bit-planes, a block 50 bits for itself and 32 for each pass that ends a segment.
    // One byte in eight bits' place holds seven.
    private void Reserve(IReadOnlyList<BandLayout> bands, in PacketPosition position, int offset)
    {
        long bits = 0;
        ReadOnlySpan<byte> ends = _tile.PassesThrough(position.Layer);
        foreach (BandLayout band in bands)
        {
            PrecinctLayout precinct = band.Precincts[position.Precinct];
            int blocks = precinct.BlocksWide * precinct.BlocksHigh;
            bits += 52 * (2L * blocks + 32) + 50L * blocks;
            for (int i = precinct.FirstBlock; i < precinct.FirstBlock + blocks; i++)
                bits += 32 * (ends[i] - _tile.PassesBefore(position.Layer, i));
        }
        int needed = checked((int)(offset + bits / 7 + 16));
        if (needed > _headers.Length)
            Array.Resize(ref _headers, (int)Math.Min(Array.MaxLength, Math.Max(needed, _headers.Length * 2L)));
    }

    // opj_int_floorlog2, 0 for 0.
    private static int Log2(int value) => BitOperations.Log2((uint)value);
}
