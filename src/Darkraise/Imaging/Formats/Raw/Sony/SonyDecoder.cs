// Origin: https://dechifro.org/dcraw/dcraw.c (sony_arw_load_raw, sony_arw2_load_raw)
// Version: 9.28, ported to C#.
// Licence: Copyright 1997-2018 Dave Coffin, free for all uses (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Formats.Raw.Cameras;
using Darkraise.Imaging.Formats.Raw.Demosaic;
using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Raw.Sony;

/// <summary>The two compressions of Sony's ARW files that are no JPEG.</summary>
internal static class SonyDecoder
{
    private const int NumberCount = 0x800;
    private const int BlockBytes = 16;
    private const int BlockSamples = 16;

    // The lengths and the values of the first compression's code; a value is the bits of a difference.
    private static ReadOnlySpan<byte> Lengths => [15, 15, 14, 13, 12, 11, 10, 9, 8, 7, 6, 5, 4, 3, 3, 3, 2, 2];

    private static ReadOnlySpan<byte> Values => [17, 16, 15, 14, 13, 12, 11, 10, 9, 8, 7, 6, 5, 4, 3, 0, 2, 1];

    /// <summary>
    /// ARW 1: 12-bit samples as differences to the one before, column by column from the last to the first, the even rows of a
    /// column before the odd ones. On the calling thread.
    /// </summary>
    /// <param name="source">The file.</param>
    /// <param name="stream">The stream.</param>
    /// <param name="litRows">The rows of the sensor; the stream has the others too, which become 0.</param>
    /// <param name="frame">The frame.</param>
    /// <param name="context">The decode.</param>
    /// <exception cref="MalformedFileException">The stream is damaged or ends early.</exception>
    public static void DecodeColumns(IByteSource source, RawStream stream, int litRows, RawFrame frame, RawDecodeContext context)
    {
        const int MostBits = 13;
        RawHuffmanTable codes = RawHuffmanTable.FromLengths(Lengths, Values);
        context.WorkersBeside(frame, codes.Bytes, RawBitReader.WindowBytes, 1);
        using var bits = new RawBitReader(source, stream.Offset, stream.Length, RawBitOrder.Bytes, false, context);
        int sample = 0;
        for (int x = frame.Width - 1; x >= 0; x--)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            for (int first = 0; first < 2; first++)
            {
                for (int y = first; y < frame.Height; y += 2)
                {
                    int length = bits.Symbol(codes);
                    if (length <= MostBits)
                        sample += bits.Difference(length);
                    if (length > MostBits || (uint)sample >= 1 << 12)
                        throw new MalformedFileException($"The Sony raw samples leave their 12 bits at column {x}, row {y}.");
                    frame.Row(y)[x] = y < litRows ? (ushort)sample : (ushort)0;
                }
            }
        }
    }

    /// <summary>
    /// ARW 2: a byte a sample. Sixteen bytes hold the sixteen samples of one parity in 32 columns, as the largest and the
    /// smallest of them and seven bits for each other one. Rows are decoded on the context's workers.
    /// </summary>
    /// <param name="source">The file.</param>
    /// <param name="stream">The rows, each of as many bytes as the frame has columns.</param>
    /// <param name="curve">The sample of each stored number, as <see cref="Curve"/> gives it.</param>
    /// <param name="frame">The frame; columns after the last whole block become 0.</param>
    /// <param name="context">The decode.</param>
    /// <exception cref="MalformedFileException">The file ends inside the rows.</exception>
    public static void DecodeBlocks(
        IByteSource source,
        RawStream stream,
        ushort[] curve,
        RawFrame frame,
        RawDecodeContext context
    )
    {
        const int RowsPerBand = 16;

        // A block whose largest and smallest sample share a place reads one byte of the next.
        const int Slack = 2;
        int bands = (frame.Height + RowsPerBand - 1) / RowsPerBand;
        int bufferBytes = frame.Width + Slack;
        byte[][] buffers = new byte[context.WorkersBeside(frame, curve.Length * sizeof(ushort), bufferBytes, bands)][];
        int ready = 0;
        try
        {
            for (; ready < buffers.Length; ready++)
                buffers[ready] = CodecBuffers.Rent(bufferBytes);

            var runner = new BandRunner(bands, context.CancellationToken);
            runner.Run(buffers, Decode, (_, _) => { });

            bool Decode(byte[] buffer, int band)
            {
                int end = Math.Min((band + 1) * RowsPerBand, frame.Height);
                Span<byte> bytes = buffer.AsSpan(0, bufferBytes);
                for (int y = band * RowsPerBand; y < end; y++)
                {
                    if (!runner.Continue())
                        return false;
                    if (source.ReadAt(stream.Offset + (long)y * frame.Width, bytes[..frame.Width]) < frame.Width)
                        throw new MalformedFileException($"The file ends inside row {y} of the Sony raw samples.");
                    bytes[frame.Width..].Clear();
                    DecodeRow(bytes, curve, frame.Row(y));
                }

                return true;
            }
        }
        finally
        {
            for (int i = 0; i < ready; i++)
                CodecBuffers.Return(buffers[i]);
        }
    }

    /// <summary>
    /// The sample of each number of 11 bits: a line whose slope doubles at each of the four places that
    /// <paramref name="places"/> names in quarters; a straight one when it does not name four.
    /// </summary>
    public static ushort[] Curve(ReadOnlySpan<ulong> places)
    {
        const int Entries = 0x1000;
        Span<ushort> line = stackalloc ushort[Entries];
        for (int i = 0; i < Entries; i++)
            line[i] = (ushort)i;

        if (places.Length == 4)
        {
            Span<int> ends = [(int)(places[0] >> 2) & 0xFFF, 0, 0, 0, Entries - 1];
            for (int i = 1; i < places.Length; i++)
                ends[i] = (int)(places[i] >> 2) & 0xFFF;

            int at = 0;
            for (int slope = 0; slope < ends.Length; slope++)
            {
                for (int i = at + 1; i <= ends[slope]; i++)
                    line[i] = (ushort)(line[i - 1] + (1 << slope));
                at = ends[slope];
            }
        }

        ushort[] samples = AllocationHook.Allocate<ushort>(NumberCount);
        for (int i = 0; i < samples.Length; i++)
            samples[i] = line[i * 2];
        return samples;
    }

    private static void DecodeRow(ReadOnlySpan<byte> bytes, ReadOnlySpan<ushort> curve, Span<ushort> row)
    {
        const int PairColumns = 32;
        const int LastStart = 30;
        if (row.Length % PairColumns != 0)
            row.Clear();
        for (int x = 0; x < row.Length - LastStart; x += PairColumns)
        {
            for (int parity = 0; parity < 2 && x + parity < row.Length - LastStart; parity++)
            {
                DecodeBlock(bytes, curve, row.Slice(x + parity, PairColumns - 1));
                bytes = bytes[BlockBytes..];
            }
        }
    }

    private static void DecodeBlock(ReadOnlySpan<byte> bytes, ReadOnlySpan<ushort> curve, Span<ushort> samples)
    {
        const uint Number = NumberCount - 1;
        const int DifferenceBits = 7;
        uint head = BinaryPrimitives.ReadUInt32LittleEndian(bytes);
        int most = (int)(head & Number);
        int least = (int)(head >> 11 & Number);
        int mostAt = (int)(head >> 22 & 15);
        int leastAt = (int)(head >> 26 & 15);
        int shift = 0;
        while (shift < 4 && 0x80 << shift <= most - least)
            shift++;

        int bit = 30;
        for (int i = 0; i < BlockSamples; i++)
        {
            int number;
            if (i == mostAt)
            {
                number = most;
            }
            else if (i == leastAt)
            {
                number = least;
            }
            else
            {
                int stored = BinaryPrimitives.ReadUInt16LittleEndian(bytes[(bit >> 3)..]) >> (bit & 7) & 0x7F;
                number = Math.Min((stored << shift) + least, (int)Number);
                bit += DifferenceBits;
            }

            samples[i * 2] = curve[number];
        }
    }
}
