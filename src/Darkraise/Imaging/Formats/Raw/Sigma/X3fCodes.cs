// Origin: https://github.com/Kalpanika/x3f (src/x3f_io.c)
// Version: commit e8b48cac0de92c1f0e694ac87a9e0fc31d65cbe3, ported to C#.
// Licence: BSD 3-clause, Copyright 2015 Roland Karlsson, Erik Karlsson and Mark Roden (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Raw.Sigma;

/// <summary>One code: its bits, as the lowest of <paramref name="Bits"/>, and what it stands for.</summary>
internal readonly record struct X3fCode(int Length, uint Bits, int Value);

/// <summary>
/// The Huffman table of an X3F stream. Unlike JPEG's, it names each code itself, in no order. Immutable; safe to read from
/// several threads.
/// </summary>
internal sealed class X3fCodes
{
    /// <summary>The most bits of a code.</summary>
    public const int MostLength = 27;

    /// <summary>The codes up to this length are found with one look into <see cref="Direct"/>.</summary>
    public const int DirectBits = 12;

    // A picture's difference has at most 16 bits: its samples wrap there.
    private const int MostDifferenceBits = 16;

    private readonly uint[] _starts;
    private readonly int[] _entries;

    private X3fCodes(int[] direct, uint[] starts, int[] entries, X3fCode[] codes)
    {
        Direct = direct;
        _starts = starts;
        _entries = entries;
        Shortest = codes.Min(code => code.Length);
        Longest = codes.Max(code => code.Length);
        MostWithDifference = codes.Max(code => code.Length + code.Value);
    }

    /// <summary>
    /// An entry for each number of <see cref="DirectBits"/> bits: the length of the code it starts with times 65,536 plus the
    /// code's value, or 0 when it starts none or a longer one.
    /// </summary>
    public int[] Direct { get; }

    /// <summary>The bits of the shortest code, at least 1.</summary>
    public int Shortest { get; }

    /// <summary>The bits of the longest code.</summary>
    public int Longest { get; }

    /// <summary>The most bits of a code and the difference it announces.</summary>
    public int MostWithDifference { get; }

    /// <summary>Makes a table; the values are 0-65535.</summary>
    /// <exception cref="MalformedFileException">There is no code, one is too long, or one starts another.</exception>
    public static X3fCodes Create(IEnumerable<X3fCode> named)
    {
        X3fCode[] codes = [.. named.OrderBy(Start)];
        if (codes.Length == 0)
            throw new MalformedFileException("A Huffman table of the X3F file names no code.");

        int[] direct = AllocationHook.Allocate<int>(1 << DirectBits);
        ulong free = 0;
        foreach (X3fCode code in codes)
        {
            if (code.Length is < 1 or > MostLength || code.Bits >> code.Length != 0)
                throw new MalformedFileException($"A Huffman code of the X3F file has {code.Length} bits.");
            if (Start(code) < free)
                throw new MalformedFileException("A Huffman code of the X3F file starts with another one.");

            free = Start(code) + (1UL << (32 - code.Length));
            if (code.Length <= DirectBits)
                direct.AsSpan((int)(Start(code) >> (32 - DirectBits)), 1 << (DirectBits - code.Length)).Fill(Entry(code));
        }

        X3fCode[] longer = [.. codes.Where(code => code.Length > DirectBits)];
        return new X3fCodes(direct, Array.ConvertAll(longer, Start), Array.ConvertAll(longer, Entry), codes);
    }

    /// <summary>
    /// Reads pairs of a length and a code, whose bits are the highest of its byte, up to a length of 0. A pair's place is its
    /// value: the bits of the difference that follows the code.
    /// </summary>
    /// <param name="pairs">The pairs; what follows the last one is not read.</param>
    /// <param name="bytes">The bytes of the pairs, without the 0 that ends them.</param>
    /// <exception cref="MalformedFileException">As <see cref="Create"/>, or the pairs do not end.</exception>
    public static X3fCodes ReadPairs(ReadOnlySpan<byte> pairs, out int bytes)
    {
        var codes = new List<X3fCode>();
        for (bytes = 0; bytes < pairs.Length && pairs[bytes] != 0; bytes += 2)
        {
            int length = pairs[bytes];
            if (length > 8 || bytes + 1 == pairs.Length || codes.Count > MostDifferenceBits)
                throw new MalformedFileException("A Huffman table of the X3F file is damaged.");
            codes.Add(new X3fCode(length, (uint)pairs[bytes + 1] >> (8 - length), codes.Count));
        }

        if (bytes == pairs.Length)
            throw new MalformedFileException("A Huffman table of the X3F file does not end.");
        return Create(codes);
    }

    /// <summary>The entry, as in <see cref="Direct"/>, of the code that <paramref name="next"/>, 32 bits, starts with.</summary>
    /// <exception cref="MalformedFileException">They start with none.</exception>
    public int Find(uint next)
    {
        int entry = Direct[next >> (32 - DirectBits)];
        if (entry != 0)
            return entry;

        int place = Array.BinarySearch(_starts, next);
        place = place < 0 ? ~place - 1 : place;
        if (place >= 0 && next - _starts[place] < 1UL << (32 - (_entries[place] >> 16)))
            return _entries[place];
        throw new MalformedFileException("The X3F file holds bits that are no code of their Huffman table.");
    }

    private static uint Start(X3fCode code) => (uint)((ulong)code.Bits << (32 - code.Length));

    private static int Entry(X3fCode code) => code.Length << 16 | code.Value;
}
