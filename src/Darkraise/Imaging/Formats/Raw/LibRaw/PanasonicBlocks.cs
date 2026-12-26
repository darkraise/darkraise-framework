// Origin: https://www.libraw.org LibRaw/src/decoders/decoders_dcraw.cpp (pana_data, panasonic_load_raw) and decoders/decoders_libraw.cpp (panasonicC6_load_raw, panasonicC7_load_raw)
// Version: 0.22.1, ported to C#.
// Licence: Copyright 2008-2025 LibRaw LLC, CDDL-1.0 of its two licences (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;
using Darkraise.Imaging.Formats.Raw.Cameras;
using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Raw.LibRaw;

/// <summary>
/// Panasonic's raw formats 5, 6 and 7: blocks of 16 bytes that stand alone and hold a few samples next to each other, as they
/// are (5 and 7) or most of them in fewer bits (6). Format 5 also turns every 16 KB, as its forerunners do.
/// </summary>
internal static class PanasonicBlocks
{
    private const int BlockBytes = 16;

    /// <summary>Fills the frame, its rows on the context's workers.</summary>
    /// <param name="source">The file.</param>
    /// <param name="stream">The samples.</param>
    /// <param name="format">5, 6 or 7.</param>
    /// <param name="frame">A frame of one channel.</param>
    /// <param name="context">The decode.</param>
    /// <exception cref="UnsupportedFormatException">The samples have neither 12 nor 14 bits.</exception>
    /// <exception cref="MalformedFileException">The rows are not whole blocks, or the stream is too short.</exception>
    /// <exception cref="ImageLimitExceededException">The samples take more than MaxInputBytes.</exception>
    public static void Decode(IByteSource source, RawStream stream, int format, RawFrame frame, RawDecodeContext context)
    {
        bool isPlain = format != 6;
        if (stream.Bits is not (12 or 14))
            throw new UnsupportedFormatException($"Panasonic raw format {format} of {stream.Bits} bits is not supported.");

        int samples = (isPlain, stream.Bits) switch
        {
            (true, 12) => 10,
            (true, _) => 9,
            (false, 12) => 14,
            _ => 11,
        };
        if (frame.Width % samples != 0)
        {
            throw new MalformedFileException(
                $"A Panasonic raw picture {frame.Width} samples wide is not whole blocks of {samples} samples."
            );
        }

        int rowBytes = frame.Width / samples * BlockBytes;
        long stored = (long)rowBytes * frame.Height;
        if (stored > context.Limits.MaxInputBytes)
        {
            throw new ImageLimitExceededException(
                $"The raw samples take {stored} bytes; a decode may read {context.Limits.MaxInputBytes}."
            );
        }

        BufferedRows.Run(
            frame,
            rowBytes * BufferedRows.RowsPerBand,
            context,
            (buffer, first, end) =>
            {
                Span<byte> bytes = buffer.AsSpan(0, rowBytes * (end - first));
                if (format == 5)
                    ReadTurned(source, stream, (long)rowBytes * first, bytes, context.CancellationToken);
                else
                    Read(source, stream, (long)rowBytes * first, bytes, context.CancellationToken);
                for (int y = first; y < end; y++)
                {
                    context.CancellationToken.ThrowIfCancellationRequested();
                    ReadOnlySpan<byte> blocks = bytes.Slice((y - first) * rowBytes, rowBytes);
                    if (isPlain)
                        Unpack(blocks, frame.Row(y), stream.Bits, samples);
                    else
                        Expand(blocks, frame.Row(y), stream.Bits, samples);
                }
            }
        );
    }

    // The samples follow each other from the lowest bit of a block on.
    private static void Unpack(ReadOnlySpan<byte> blocks, Span<ushort> row, int bits, int samples)
    {
        ushort mask = (ushort)((1 << bits) - 1);
        for (int x = 0; x < row.Length; x += samples, blocks = blocks[BlockBytes..])
        {
            UInt128 block = BinaryPrimitives.ReadUInt128LittleEndian(blocks);
            for (int i = 0; i < samples; i++)
            {
                row[x + i] = (ushort)((ushort)block & mask);
                block >>= bits;
            }
        }
    }

    // From the highest bit of a block on: two samples whole, then groups of a scale and three samples in four bits fewer. Every
    // second sample shares a base, the last one of its kind.
    private static void Expand(ReadOnlySpan<byte> blocks, Span<ushort> row, int bits, int samples)
    {
        const int BlackBelow = 15;
        const int GroupSamples = 3;
        int shortBits = bits - 4;
        int smallestBase = 1 << (shortBits - 1);
        int largestBase = 1 << (bits - 1);
        for (int x = 0; x < row.Length; x += samples, blocks = blocks[BlockBytes..])
        {
            ulong high = BinaryPrimitives.ReadUInt64LittleEndian(blocks[sizeof(ulong)..]);
            ulong low = BinaryPrimitives.ReadUInt64LittleEndian(blocks);
            Span<int> started = [0, 0];
            Span<int> last = [0, 0];
            int scale = 0;
            int center = 0;
            for (int i = 0; i < samples; i++)
            {
                if (i % GroupSamples == 2)
                {
                    scale = Take(ref high, ref low, 2);
                    if (scale == 3)
                        scale = 4;
                    center = smallestBase << scale;
                }

                int value = Take(ref high, ref low, i < 2 ? bits : shortBits);
                int side = i & 1;
                if (started[side] != 0)
                {
                    value <<= scale;
                    if (center < largestBase && last[side] > center)
                        value += last[side] - center;
                    last[side] = value;
                }
                else
                {
                    started[side] = value;
                    if (value != 0)
                        last[side] = value;
                }

                row[x + i] = (ushort)Math.Max(value - BlackBelow, 0);
            }
        }
    }

    private static int Take(ref ulong high, ref ulong low, int bits)
    {
        int value = (int)(high >> (64 - bits));
        high = high << bits | low >> (64 - bits);
        low <<= bits;
        return value;
    }

    // In each 16 KB the first stored byte belongs at Turn, and the bytes past the end at the start.
    private static void ReadTurned(
        IByteSource source,
        RawStream stream,
        long offset,
        Span<byte> bytes,
        CancellationToken cancellationToken
    )
    {
        const int Turned = 0x4000;
        const int Turn = 0x2008;
        while (!bytes.IsEmpty)
        {
            int at = (int)(offset % Turned);
            (int stored, int end) = at < Turn ? (at + Turned - Turn, Turn) : (at - Turn, Turned);
            int count = Math.Min(end - at, bytes.Length);
            Read(source, stream, offset - at + stored, bytes[..count], cancellationToken);
            offset += count;
            bytes = bytes[count..];
        }
    }

    private static void Read(
        IByteSource source,
        RawStream stream,
        long offset,
        Span<byte> bytes,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (offset + bytes.Length > stream.Length || source.ReadAt(stream.Offset + offset, bytes) != bytes.Length)
            throw new MalformedFileException("The Panasonic file ends before its samples do.");
    }
}
