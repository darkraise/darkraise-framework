// Origin: https://dechifro.org/dcraw/dcraw.c (samsung3_load_raw)
// Version: 9.28, ported to C#.
// Licence: Copyright 1997-2018 Dave Coffin, free for all uses (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;
using Darkraise.Imaging.Formats.Raw.Cameras;
using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Raw.Samsung;

/// <summary>
/// Samsung's third compression (32773): groups of sixteen samples, each group with its own neighbours to predict from and four
/// lengths; the lossy form multiplies the differences. A sample past its bits is the nearest one they hold.
/// </summary>
internal static class SamsungGroupDecoder
{
    private const int GroupSamples = 16;
    private const int HeaderBytes = 14;
    private const int RowAlignment = 16;
    private const int FromTheLeft = 7;

    [Flags]
    private enum Options
    {
        None = 0,

        /// <summary>Every group states its lengths, without a bit that says so.</summary>
        AlwaysLengths = 1,

        /// <summary>A group's bit chooses between two predictions, not between the last one and any.</summary>
        TwoPredictions = 2,

        /// <summary>The differences are the samples' own, not multiples.</summary>
        Lossless = 4,
    }

    /// <summary>Fills every row of <paramref name="frame"/>, on the calling thread: a row follows the two above it.</summary>
    /// <exception cref="MalformedFileException">The stream is damaged.</exception>
    public static void Decode(IByteSource source, RawStream stream, RawFrame frame, RawDecodeContext context)
    {
        Span<byte> header = stackalloc byte[HeaderBytes];
        if (stream.Length < HeaderBytes || source.ReadAt(stream.Offset, header) < HeaderBytes)
            throw new MalformedFileException("The file ends inside the header of the Samsung raw samples.");

        var options = (Options)(header[9] & 7);
        int most = (1 << stream.Bits) - 1;
        int first = BinaryPrimitives.ReadUInt16LittleEndian(header[12..]);
        using var reader = new RawBitReader(source, stream.Offset, stream.Length, RawBitOrder.LittleEndianWords, false, context);
        long end = stream.Offset + HeaderBytes;
        for (int y = 0; y < frame.Height; y++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            reader.Seek(end + (stream.Offset - end & (RowAlignment - 1)));
            DecodeRow(reader, options, first, most, frame, y);
            end = reader.Position;
        }
    }

    private static void DecodeRow(RawBitReader reader, Options options, int first, int most, RawFrame frame, int y)
    {
        const int GroupsPerStep = 4;
        Span<ushort> row = frame.Row(y);
        ReadOnlySpan<ushort> above = y < 2 ? [] : frame.Row(y - 1);
        ReadOnlySpan<ushort> twoAbove = y < 2 ? [] : frame.Row(y - 2);

        // The four lengths a group stated last, which the next ones are told by.
        Span<int> stated = stackalloc int[4];
        stated.Fill(y < 2 ? 7 : 4);
        int step = 0;
        int prediction = FromTheLeft;
        int group = 0;
        for (; group <= row.Length - GroupSamples; group += GroupSamples)
        {
            if (!options.HasFlag(Options.Lossless) && group % (GroupsPerStep * GroupSamples) == 0)
            {
                step = reader.Bits(2) switch
                {
                    0 => step,
                    1 => step - 2,
                    2 => step + 2,
                    _ => (int)reader.Bits(12),
                };
            }

            if (options.HasFlag(Options.TwoPredictions))
                prediction = reader.Bits(1) == 0 ? FromTheLeft : 3;
            else if (reader.Bits(1) == 0)
                prediction = (int)reader.Bits(3);

            // A group that states none has no differences.
            scoped ReadOnlySpan<int> lengths = [0, 0, 0, 0];
            if (options.HasFlag(Options.AlwaysLengths) || reader.Bits(1) == 0)
            {
                ReadLengths(reader, stated);
                lengths = stated;
            }

            Span<ushort> samples = row.Slice(group, GroupSamples);
            if (prediction == FromTheLeft || y < 2)
            {
                int even = group == 0 ? first : row[group - 2];
                int odd = group == 0 ? first : row[group - 1];
                for (int i = 0; i < GroupSamples; i++)
                {
                    int column = ColumnOf(i, y);
                    int value = ((column & 1) == 0 ? even : odd) + Difference(reader, lengths[i >> 2], step);
                    samples[column] = (ushort)Math.Clamp(value, 0, most);
                }
            }
            else
            {
                DecodeFromAbove(reader, lengths, step, prediction, group, y, most, samples, above, twoAbove);
            }
        }

        row[group..].Clear();
    }

    // The mean of two samples of the same colour: of the row two above, or for green of the row above and one column aside.
    private static void DecodeFromAbove(
        RawBitReader reader,
        ReadOnlySpan<int> lengths,
        int step,
        int prediction,
        int group,
        int y,
        int most,
        Span<ushort> samples,
        ReadOnlySpan<ushort> above,
        ReadOnlySpan<ushort> twoAbove
    )
    {
        ReadOnlySpan<sbyte> lefts = [-4, -2, -2, 0, 0, 2, 4];
        ReadOnlySpan<sbyte> rights = [-4, -2, 0, 0, 2, 2, 4];
        int left = group + lefts[prediction];
        int right = group + rights[prediction];
        if (left < 0 || right > above.Length - GroupSamples)
            throw new MalformedFileException("A Samsung raw sample is predicted from outside the picture.");

        int greenColumn = y & 1;
        int aside = 1 - 2 * greenColumn;
        for (int i = 0; i < GroupSamples; i++)
        {
            int column = ColumnOf(i, y);
            int mean =
                (column & 1) == greenColumn
                    ? above[left + column + aside] + above[right + column + aside] + 1 >> 1
                    : twoAbove[left + column] + twoAbove[right + column] + 1 >> 1;
            samples[column] = (ushort)Math.Clamp(mean + Difference(reader, lengths[i >> 2], step), 0, most);
        }
    }

    // Four numbers of two bits: the length stated last in its place, one more, one less, or a new one.
    private static void ReadLengths(RawBitReader reader, Span<int> lengths)
    {
        uint changes = reader.Bits(8);
        for (int i = 0; i < lengths.Length; i++)
        {
            lengths[i] = (changes >> (6 - i * 2) & 3) switch
            {
                0 => lengths[i],
                1 => lengths[i] + 1,
                2 => lengths[i] - 1,
                _ => (int)reader.Bits(4),
            };
            if (lengths[i] is < 0 or > 16)
                throw new MalformedFileException($"A Samsung raw sample has a difference of {lengths[i]} bits.");
        }
    }

    // The eight columns of one colour, then those of the other; green comes first.
    private static int ColumnOf(int index, int y) => (index & 7) << 1 ^ index >> 3 ^ y & 1;

    private static int Difference(RawBitReader reader, int length, int step)
    {
        int difference = (int)reader.Bits(length);
        if (length != 0 && difference >> (length - 1) != 0)
            difference -= 1 << length;
        return difference * (step * 2 + 1) + step;
    }
}
