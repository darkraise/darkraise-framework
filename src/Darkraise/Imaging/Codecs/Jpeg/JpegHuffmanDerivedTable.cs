// Origin: https://github.com/libjpeg-turbo/libjpeg-turbo/blob/3.1.4.1/src/jdhuff.c
// Version: 3.1.4.1, ported to C#.
// Licence: IJG License and Modified (3-clause) BSD License (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.CompilerServices;
using Darkraise.IO.Bits;

namespace Darkraise.Imaging.Codecs.Jpeg;

/// <summary>
/// A Huffman table expanded for decoding (<c>d_derived_tbl</c>): an 8-bit lookahead table for short codes and the
/// <c>maxcode</c>/<c>valoffset</c> arrays of Figure F.16 for the rest.
/// </summary>
internal sealed class JpegHuffmanDerivedTable
{
    private const int Lookahead = 8;

    private readonly byte[] _values;

    // Indexed by code length 1..17; entry 17 is the sentinel that ends jpeg_huff_decode on garbage.
    private readonly int[] _maxcode = new int[18];
    private readonly int[] _valoffset = new int[18];

    // (length << 8) | symbol for every 8-bit prefix starting with a code of at most 8 bits; (9 << 8) otherwise.
    private readonly int[] _lookup = new int[1 << Lookahead];

    /// <summary>The bits of the window that index <see cref="Fast"/>.</summary>
    public const int FastBits = 10;

    // For every prefix that starts with a code of at most FastBits bits, the bits of its code and value together, its code's
    // length and its symbol, a byte each from the lowest up, and above them the value when the prefix holds all of it, else
    // 0. An entry is 0 for the other prefixes.
    private readonly ulong[] _fast = new ulong[1 << FastBits];

    private JpegHuffmanDerivedTable(byte[] values) => _values = values;

    /// <summary>
    /// <c>jpeg_make_d_derived_tbl</c>: refuses counts that overrun 256 symbols or do not form a code tree, and, for a
    /// DC table, symbols above 15 (16 in a lossless frame).
    /// </summary>
    /// <param name="table">The table as the DHT segment stored it.</param>
    /// <param name="isDc">Whether the table decodes DC differences (or lossless differences).</param>
    /// <param name="lossless">Whether the frame is lossless.</param>
    /// <param name="slot">The table's slot, 0-3.</param>
    /// <param name="sosOffset">The offset of the SOS whose scan uses the table, reported in an error.</param>
    /// <exception cref="MalformedFileException">The table is invalid.</exception>
    public static JpegHuffmanDerivedTable Create(JpegHuffmanTable table, bool isDc, bool lossless, int slot, long sosOffset)
    {
        ArgumentNullException.ThrowIfNull(table);
        string name = $"SOS at offset {sosOffset}: the DHT {(isDc ? "DC" : "AC")} table {slot} is invalid";
        var derived = new JpegHuffmanDerivedTable(table.Values);
        Span<byte> huffsize = stackalloc byte[257];
        Span<int> huffcode = stackalloc int[257];

        int p = 0;
        for (int l = 1; l <= 16; l++)
        {
            int count = table.Bits[l];
            if (p + count > 256)
                throw Bad(name, "its code counts pass 256 symbols");
            for (int i = 0; i < count; i++)
                huffsize[p++] = (byte)l;
        }
        huffsize[p] = 0;
        int symbols = p;
        if (table.Values.Length < symbols)
            throw Bad(name, $"it lists {table.Values.Length} symbols for {symbols} codes");

        int code = 0;
        int si = huffsize[0];
        p = 0;
        while (huffsize[p] != 0)
        {
            while (huffsize[p] == si)
            {
                huffcode[p++] = code;
                code++;
            }
            // The next code must still fit in si bits: no code may be all ones.
            if (code >= 1L << si)
                throw Bad(name, "its code counts do not form a Huffman code");
            code <<= 1;
            si++;
        }

        p = 0;
        for (int l = 1; l <= 16; l++)
        {
            if (table.Bits[l] != 0)
            {
                derived._valoffset[l] = p - huffcode[p];
                p += table.Bits[l];
                derived._maxcode[l] = huffcode[p - 1];
            }
            else
            {
                derived._maxcode[l] = -1;
            }
        }
        derived._valoffset[17] = 0;
        derived._maxcode[17] = 0xFFFFF;

        derived._lookup.AsSpan().Fill((Lookahead + 1) << Lookahead);
        p = 0;
        for (int l = 1; l <= Lookahead; l++)
        {
            for (int i = 1; i <= table.Bits[l]; i++, p++)
            {
                int lookbits = huffcode[p] << (Lookahead - l);
                for (int ctr = 1 << (Lookahead - l); ctr > 0; ctr--)
                    derived._lookup[lookbits++] = (l << Lookahead) | table.Values[p];
            }
        }

        p = 0;
        for (int l = 1; l <= FastBits; l++)
        {
            for (int i = 1; i <= table.Bits[l]; i++, p++)
            {
                uint symbol = table.Values[p];
                uint entry = (symbol << 16) | ((uint)l << 8) | ((uint)l + (symbol & 15));
                Span<ulong> entries = derived._fast.AsSpan(huffcode[p] << (FastBits - l), 1 << (FastBits - l));
                entries.Fill(entry);
                int size = (int)symbol & 15;
                int rest = FastBits - l - size;
                if (size != 0 && rest >= 0)
                    for (int at = 0; at < entries.Length; at++)
                        entries[at] |= (ulong)(uint)HuffmanScanDecoder.Extend(at >> rest, size) << 32;
            }
        }

        if (isDc)
        {
            int largest = lossless ? 16 : 15;
            for (int i = 0; i < symbols; i++)
                if (table.Values[i] > largest)
                    throw Bad(name, $"DC symbol {table.Values[i]} is over {largest}");
        }
        return derived;
    }

    /// <summary>
    /// The symbol a 32-bit window starts with: the bits of its code and value together in the low byte, its code's
    /// length in the next, the symbol in the third, and in the upper half the value, or 0 when it is too long. 0 when the code is longer than <see cref="FastBits"/>, or none.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ulong Fast(uint window) => _fast[window >> (32 - FastBits)];

    /// <summary>
    /// Set when <see cref="Decode"/> met a code no symbol has, or a scan decoder a symbol its pass cannot hold
    /// (libjpeg's <c>JWRN_HUFF_BAD_CODE</c>); the scan decoder reports and clears it.
    /// </summary>
    public bool BadCode { get; set; }

    /// <summary>
    /// <c>HUFF_DECODE</c>: one symbol, through the lookahead table when the code has at most 8 bits, else bit by bit as
    /// <c>jpeg_huff_decode</c> does. A code no symbol has, which only garbage reaches at the 17-bit sentinel, gives 0 and
    /// sets <see cref="BadCode"/>.
    /// </summary>
    public int Decode(ref MsbBitReader reader)
    {
        int entry = _lookup[(int)reader.Peek(Lookahead)];
        int length = entry >> Lookahead;
        if (length <= Lookahead)
        {
            reader.Skip(length);
            return entry & 0xFF;
        }

        int code = (int)reader.Read(length);
        while (code > _maxcode[length])
        {
            code = (code << 1) | (int)reader.Read(1);
            length++;
        }
        if (length > 16)
        {
            BadCode = true;
            return 0;
        }
        return _values[code + _valoffset[length]];
    }

    private static MalformedFileException Bad(string name, string reason) => new($"{name}: {reason}.");
}
