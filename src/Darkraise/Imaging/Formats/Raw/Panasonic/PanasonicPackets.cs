// Origin: https://dechifro.org/dcraw/dcraw.c (pana_bits, panasonic_load_raw)
// Version: 9.28, ported to C#.
// Licence: Copyright 1997-2018 Dave Coffin, free for all uses (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Formats.Raw.Cameras;
using Darkraise.Imaging.Formats.Raw.Demosaic;
using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Raw.Panasonic;

/// <summary>
/// Panasonic's samples of 12 bits in packets: 14 samples in 16 bytes, read from a packet's last bit to its first. The
/// packets lie in blocks, each turned by a fixed number of bytes.
/// </summary>
internal static class PanasonicPackets
{
    private const int BlockBytes = 0x4000;
    private const int PacketBytes = 16;
    private const int SamplesPerPacket = 14;
    private const int PacketsPerBlock = BlockBytes / PacketBytes;
    private const int RowsPerBand = 16;

    /// <summary>The bytes of the packets that hold a picture.</summary>
    /// <exception cref="MalformedFileException">The width is not a multiple of 14.</exception>
    public static long StoredBytes(int width, int height)
    {
        if (width % SamplesPerPacket != 0)
        {
            throw new MalformedFileException(
                $"A Panasonic raw picture {width} samples wide is not whole packets of {SamplesPerPacket} samples."
            );
        }

        return (long)(width / SamplesPerPacket) * height * PacketBytes;
    }

    /// <summary>Fills every row of <paramref name="frame"/>, each on one of the context's workers.</summary>
    /// <param name="source">The file.</param>
    /// <param name="offset">The first block.</param>
    /// <param name="turn">
    /// Where in a block its first stored byte belongs, 0 to 0x3FFF; the bytes past the block's end belong at its start.
    /// </param>
    /// <param name="frame">A frame of one channel, a multiple of 14 samples wide.</param>
    /// <param name="context">The decode.</param>
    /// <exception cref="MalformedFileException">The file ends before its samples do.</exception>
    public static void Decode(IByteSource source, long offset, int turn, RawFrame frame, RawDecodeContext context)
    {
        int bands = (frame.Height + RowsPerBand - 1) / RowsPerBand;
        var blocks = new Block[context.WorkersBeside(frame, 0, BlockBytes, bands)];
        int ready = 0;
        try
        {
            for (; ready < blocks.Length; ready++)
                blocks[ready] = new Block(source, offset, turn);

            var runner = new BandRunner(bands, context.CancellationToken);
            runner.Run(blocks, (block, band) => Decode(block, runner, frame, band), (_, _) => { });
        }
        finally
        {
            for (int i = 0; i < ready; i++)
                blocks[i].Dispose();
        }
    }

    private static bool Decode(Block block, BandRunner runner, RawFrame frame, int band)
    {
        int packets = frame.Width / SamplesPerPacket;
        int end = Math.Min((band + 1) * RowsPerBand, frame.Height);
        for (int y = band * RowsPerBand; y < end; y++)
        {
            if (!runner.Continue())
                return false;

            Span<ushort> row = frame.Row(y);
            for (int packet = 0; packet < packets; packet++)
                Decode(block.Packet((long)y * packets + packet), row.Slice(packet * SamplesPerPacket, SamplesPerPacket));
        }

        return true;
    }

    // Two colours alternate. A colour's first sample that is not small has 12 bits; every later one is a difference of 8 bits
    // times a power of two that three samples share.
    private static void Decode(ReadOnlySpan<byte> packet, Span<ushort> samples)
    {
        var bits = new PacketBits(packet);
        Span<int> values = stackalloc int[2];
        Span<int> started = stackalloc int[2];
        values.Clear();
        started.Clear();
        int shift = 0;
        for (int i = 0; i < samples.Length; i++)
        {
            if (i % 3 == 2)
                shift = 4 >> (3 - bits.Take(2));

            int color = i & 1;
            int stored = bits.Take(8);
            if (started[color] == 0)
            {
                started[color] = stored;
                if (stored != 0 || i >= SamplesPerPacket - 2)
                    values[color] = stored << 4 | bits.Take(4);
            }
            else if (stored != 0)
            {
                int low = values[color] - (0x80 << shift);
                if (low < 0 || shift == 4)
                    low &= (1 << shift) - 1;
                values[color] = low + (stored << shift);
            }

            samples[i] = (ushort)values[color];
        }
    }

    private ref struct PacketBits(ReadOnlySpan<byte> packet)
    {
        private ulong _high = BinaryPrimitives.ReadUInt64LittleEndian(packet[sizeof(ulong)..]);
        private ulong _low = BinaryPrimitives.ReadUInt64LittleEndian(packet);

        // 1-8 bits.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int Take(int count)
        {
            int value = (int)(_high >> (64 - count));
            _high = _high << count | _low >> (64 - count);
            _low <<= count;
            return value;
        }
    }

    // One block of the file, with its bytes in their places. The last one of an older file ends with its last packet.
    private sealed class Block(IByteSource source, long offset, int turn) : IDisposable
    {
        private readonly byte[] _bytes = CodecBuffers.Rent(BlockBytes);
        private long _held = -1;
        private int _there;

        public ReadOnlySpan<byte> Packet(long index)
        {
            long block = index / PacketsPerBlock;
            if (block != _held)
                Read(block);

            int at = (int)(index % PacketsPerBlock) * PacketBytes;
            if (_there < BlockBytes && Math.Max(StoredAt(at), StoredAt(at + PacketBytes - 1)) >= _there)
                throw new MalformedFileException($"The file ends inside its raw samples, {_there} bytes into a block of them.");
            return _bytes.AsSpan(at, PacketBytes);
        }

        public void Dispose() => CodecBuffers.Return(_bytes);

        private int StoredAt(int place) => (place - turn) & (BlockBytes - 1);

        private void Read(long block)
        {
            long start = offset + block * BlockBytes;
            int first = BlockBytes - turn;
            _there = start < source.Length ? source.ReadAt(start, _bytes.AsSpan(turn, first)) : 0;
            if (_there == first)
                _there += source.ReadAt(start + first, _bytes.AsSpan(0, turn));
            _held = block;
        }
    }
}
