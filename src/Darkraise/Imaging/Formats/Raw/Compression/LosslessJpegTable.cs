// Origin: https://dechifro.org/dcraw/dcraw.c (make_decoder_ref, ljpeg_diff)
// Version: 9.28, ported to C#.
// Licence: Copyright 1997-2018 Dave Coffin, free for all uses (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Imaging.Formats.Raw.Compression;

/// <summary>
/// One Huffman table of a lossless JPEG stream: a lookup for codes of up to <see cref="LookupBits"/> bits, which holds the
/// whole difference where its bits fit too, and the canonical ranges of the longer ones.
/// </summary>
internal sealed class LosslessJpegTable
{
    public const int LookupBits = 11;
    public const int LongestCode = 16;
    public const int LargestCategory = 16;

    // The parts of a lookup entry. An entry of 0 is a longer code or none. A table may list a category over 16, which the
    // format does not have: only a stream that uses it is damaged.
    public const int LengthMask = 31;
    public const int CategoryShift = 5;
    public const int WholeDifference = 1 << 10;
    public const int DifferenceShift = 16;

    private readonly byte[] _values;

    // By code length: the 16 bits that follow the last code of the length, left-aligned, and what turns the first one into
    // the index of its value.
    private readonly int[] _ends = new int[LongestCode + 1];
    private readonly int[] _shifts = new int[LongestCode + 1];

    private LosslessJpegTable(byte[] values) => _values = values;

    /// <summary>
    /// By the next <see cref="LookupBits"/> bits: the length of the code in <see cref="LengthMask"/> and its category above
    /// that, or, with <see cref="WholeDifference"/> set, the length of the code and its difference together and the
    /// difference in the upper half.
    /// </summary>
    public int[] Lookup { get; } = new int[1 << LookupBits];

    /// <summary>Builds the table from the number of codes of each length, 1 to 16, and their values.</summary>
    /// <returns>Null when the counts ask for more codes than their lengths have.</returns>
    public static LosslessJpegTable? Create(ReadOnlySpan<byte> counts, byte[] values)
    {
        var table = new LosslessJpegTable(values);
        int code = 0;
        int index = 0;
        for (int length = 1; length <= LongestCode; length++)
        {
            table._shifts[length] = index - code;
            for (int i = 0; i < counts[length - 1]; i++, code++, index++)
            {
                if (code >> length != 0)
                    return null;
                table.Fill(code, length, values[index]);
            }

            table._ends[length] = code << (LongestCode - length);
            code <<= 1;
        }

        return table;
    }

    /// <summary>Finds the code, longer than <see cref="LookupBits"/>, that the next 16 bits start with.</summary>
    /// <returns>False when there is none.</returns>
    public bool TryFindLong(int bits, out int length, out int category)
    {
        for (length = LookupBits + 1; length <= LongestCode; length++)
        {
            if (bits < _ends[length])
            {
                category = _values[(bits >> (LongestCode - length)) + _shifts[length]];
                return true;
            }
        }

        category = 0;
        return false;
    }

    /// <summary>The difference of <paramref name="category"/> bits, whose first bit is 0 for the negative ones.</summary>
    public static int Extend(int bits, int category) =>
        category != 0 && bits >> (category - 1) == 0 ? bits - (1 << category) + 1 : bits;

    private void Fill(int code, int length, int category)
    {
        if (length > LookupBits)
            return;

        int free = LookupBits - length;
        Span<int> entries = Lookup.AsSpan(code << free, 1 << free);
        if (category > free)
        {
            entries.Fill(Math.Min(category, LengthMask) << CategoryShift | length);
            return;
        }

        for (int rest = 0; rest < entries.Length; rest++)
        {
            int difference = Extend(rest >> (free - category), category);
            entries[rest] = difference << DifferenceShift | WholeDifference | (length + category);
        }
    }
}
