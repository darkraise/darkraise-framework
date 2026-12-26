// Origin: https://dechifro.org/dcraw/dcraw.c (make_decoder_ref)
// Version: 9.28, ported to C#.
// Licence: Copyright 1997-2018 Dave Coffin, free for all uses (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Raw.Cameras;

/// <summary>A Huffman table of values 0-255 in dcraw's form. Immutable; safe to read from several threads.</summary>
internal sealed class RawHuffmanTable
{
    /// <summary>The most bits of a code.</summary>
    public const int MaxBits = 16;

    private RawHuffmanTable(int longest, ushort[] entries)
    {
        Longest = longest;
        Entries = entries;
    }

    /// <summary>The bits of the longest code, 1-16: what a reader looks at for each symbol.</summary>
    public int Longest { get; }

    /// <summary>
    /// One entry for each number of <see cref="Longest"/> bits: the length of the code it starts with times 256, plus the
    /// code's value; 0 when no code starts it.
    /// </summary>
    public ushort[] Entries { get; }

    /// <summary>The memory the table takes, which a decoder counts beside its frame.</summary>
    public int Bytes => Entries.Length * sizeof(ushort);

    /// <summary>
    /// Reads sixteen counts, of the codes of 1-16 bits, then the codes' values in the order of the codes. dcraw's tables hold
    /// zeros after their values; bytes past the last value are not read.
    /// </summary>
    /// <exception cref="MalformedFileException">
    /// The counts name more codes than their lengths allow, no code, or more values than <paramref name="counted"/> holds.
    /// </exception>
    public static RawHuffmanTable Create(ReadOnlySpan<byte> counted)
    {
        if (counted.Length < MaxBits)
            throw new MalformedFileException($"A Huffman table of {counted.Length} bytes does not hold its {MaxBits} counts.");

        ReadOnlySpan<byte> counts = counted[..MaxBits];
        ReadOnlySpan<byte> values = counted[MaxBits..];
        int codes = 0;
        foreach (byte count in counts)
            codes += count;
        if (codes > values.Length)
            throw new MalformedFileException($"A Huffman table names {codes} codes and holds {values.Length} values.");

        ushort[] entries = Allocate(counts.LastIndexOfAnyExcept((byte)0) + 1);
        int at = 0;
        int code = 0;
        for (int bits = 1; bits <= MaxBits; bits++)
        {
            for (int i = 0; i < counts[bits - 1]; i++)
                at = Fill(entries, at, bits, values[code++]);
        }

        return Of(entries);
    }

    /// <summary>Reads pairs of a length, 1-16, and a value, in the order of the codes, as Samsung and Pentax store them.</summary>
    /// <exception cref="MalformedFileException">As <see cref="Create"/>.</exception>
    public static RawHuffmanTable FromLengths(ReadOnlySpan<byte> lengths, ReadOnlySpan<byte> values)
    {
        if (lengths.Length > values.Length)
            throw new MalformedFileException($"A Huffman table names {lengths.Length} codes and holds {values.Length} values.");

        int longest = 0;
        foreach (byte length in lengths)
        {
            if (length is 0 or > MaxBits)
                throw new MalformedFileException($"A Huffman code has {length} bits; the most is {MaxBits}.");
            longest = Math.Max(longest, length);
        }

        ushort[] entries = Allocate(longest);
        int at = 0;
        for (int i = 0; i < lengths.Length; i++)
            at = Fill(entries, at, lengths[i], values[i]);
        return Of(entries);
    }

    private static ushort[] Allocate(int longest) =>
        longest == 0
            ? throw new MalformedFileException("A Huffman table names no code.")
            : AllocationHook.Allocate<ushort>(1 << longest);

    private static RawHuffmanTable Of(ushort[] entries) => new(int.Log2(entries.Length), entries);

    // A code that does not start at a multiple of its share would not be one code but the ends of two.
    private static int Fill(ushort[] entries, int at, int bits, byte value)
    {
        int share = entries.Length >> bits;
        if (at % share != 0 || share > entries.Length - at)
            throw new MalformedFileException("A Huffman table names more codes than their lengths allow.");

        entries.AsSpan(at, share).Fill((ushort)(bits << 8 | value));
        return at + share;
    }
}
