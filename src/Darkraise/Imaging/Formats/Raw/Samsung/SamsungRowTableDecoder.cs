// Origin: https://dechifro.org/dcraw/dcraw.c (samsung_load_raw)
// Version: 9.28, ported to C#.
// Licence: Copyright 1997-2018 Dave Coffin, free for all uses (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Formats.Raw.Cameras;
using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Raw.Samsung;

/// <summary>
/// Samsung's first compression (32770 with a table of rows): groups of sixteen samples, each predicted from the rows above or
/// from the group before it, with four lengths a group that change step by step.
/// </summary>
internal static class SamsungRowTableDecoder
{
    private const int GroupSamples = 16;

    /// <summary>Fills every row of <paramref name="frame"/>, on the calling thread: a row follows the two above it.</summary>
    /// <param name="source">The file.</param>
    /// <param name="stream">The rows.</param>
    /// <param name="table">The offset in the file of the rows' starts, 32-bit little-endian, counted from the stream.</param>
    /// <param name="frame">A frame of one channel.</param>
    /// <param name="context">The decode.</param>
    /// <exception cref="MalformedFileException">The table or a row is damaged.</exception>
    public static void Decode(IByteSource source, RawStream stream, long table, RawFrame frame, RawDecodeContext context)
    {
        int tableBytes = frame.Height * sizeof(uint);
        if (table <= 0 || table > source.Length - tableBytes)
            throw new MalformedFileException($"The Samsung raw file's table of rows at {table} is not in the file.");

        context.WorkersBeside(frame, tableBytes, RawBitReader.WindowBytes, 1);
        byte[] starts = CodecBuffers.Rent(tableBytes);
        try
        {
            if (source.ReadAt(table, starts.AsSpan(0, tableBytes)) < tableBytes)
                throw new MalformedFileException("The file ends inside the Samsung table of rows.");

            using var reader = new RawBitReader(
                source,
                stream.Offset,
                stream.Length,
                RawBitOrder.LittleEndianWords,
                false,
                context
            );
            for (int y = 0; y < frame.Height; y++)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                reader.Seek(stream.Offset + BinaryPrimitives.ReadUInt32LittleEndian(starts.AsSpan(y * sizeof(uint))));
                DecodeRow(reader, frame, y);
            }
        }
        finally
        {
            CodecBuffers.Return(starts);
        }

        SwapGreens(frame, context.CancellationToken);
    }

    private static void DecodeRow(RawBitReader reader, RawFrame frame, int y)
    {
        const int First = 128;
        Span<ushort> row = frame.Row(y);
        ReadOnlySpan<ushort> above = y < 2 ? [] : frame.Row(y - 1);
        ReadOnlySpan<ushort> twoAbove = y < 2 ? [] : frame.Row(y - 2);

        // The eight even columns of a group and then its odd ones, in halves.
        Span<int> lengths = stackalloc int[4];
        lengths.Fill(y < 2 ? 7 : 4);
        for (int group = 0; group < row.Length; group += GroupSamples)
        {
            bool isFromAbove = reader.Bits(1) != 0;
            uint changes = reader.Bits(8);
            for (int i = 0; i < lengths.Length; i++)
            {
                lengths[i] = (changes >> (6 - i * 2) & 3) switch
                {
                    3 => (int)reader.Bits(4),
                    2 => lengths[i] - 1,
                    1 => lengths[i] + 1,
                    _ => lengths[i],
                };
                if (lengths[i] is < 0 or > 16)
                    throw new MalformedFileException($"A Samsung raw sample has a difference of {lengths[i]} bits.");
            }

            if (isFromAbove && y < 2)
                throw new MalformedFileException("A Samsung raw sample is predicted from a row above the picture.");

            // The last group may reach past the row; its samples there are read and dropped.
            int count = Math.Min(GroupSamples, row.Length - group);
            for (int odd = 0; odd < 2; odd++)
            {
                ReadOnlySpan<ushort> from = odd == 0 ? above : twoAbove;
                int before = group == 0 ? First : row[group - 2 + odd];
                for (int i = odd; i < GroupSamples; i += 2)
                {
                    int difference = Signed(reader, lengths[odd << 1 | i >> 3]);
                    if (i < count)
                        row[group + i] = (ushort)(difference + (isFromAbove ? from[group + i] : before));
                }
            }
        }
    }

    private static int Signed(RawBitReader reader, int length) =>
        length == 0 ? 0 : (int)(reader.Bits(length) << (32 - length)) >> (32 - length);

    // The stream has the two greens of a cell in one row.
    private static void SwapGreens(RawFrame frame, CancellationToken cancellationToken)
    {
        for (int y = 0; y < frame.Height - 1; y += 2)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Span<ushort> row = frame.Row(y);
            Span<ushort> next = frame.Row(y + 1);
            for (int x = 0; x < row.Length - 1; x += 2)
                (row[x + 1], next[x]) = (next[x], row[x + 1]);
        }
    }
}
