using System.Runtime.CompilerServices;
using Darkraise.Imaging;
using Darkraise.IO.Bits;

namespace Darkraise.IO.Compression;

// Tables are indexed by the code's bits in transmission order, first bit highest, or first bit lowest for Lsb codes. A primary table of up to 10 bits resolves short codes; a longer code's prefix entry points at a secondary
// table for its remaining bits.
internal sealed class HuffmanDecodeTable
{
    private const int MaxCodeLength = 16;
    private const int MaxPrimaryBits = 10;

    // Entry layout: bits 0-4 code length (0 = unassigned) or, with PointerFlag, the secondary table's index width;
    // bits 6 and up the symbol or the secondary table's offset.
    private const uint LengthMask = 0x1F;
    private const uint PointerFlag = 0x20;
    private const int PayloadShift = 6;

    private static readonly byte[] ReversedBytes = BuildReversedBytes();

    private readonly uint[] _entries;
    private readonly int _peekBits;
    private readonly int _primaryBits;
    private readonly int _single;
    private readonly BitOrder _order;

    private HuffmanDecodeTable(uint[] entries, int peekBits, int primaryBits, int single, BitOrder order)
    {
        _order = order;
        _entries = entries;
        _peekBits = peekBits;
        _primaryBits = primaryBits;
        _single = single;
    }

    // Codes in HUFFVAL order, assigned per T.81 Annex C; bits holds the 16 code counts by length.
    public static HuffmanDecodeTable FromJpeg(ReadOnlySpan<byte> bits, ReadOnlySpan<byte> huffval, bool allowIncomplete)
    {
        if (bits.Length != MaxCodeLength)
            throw new ArgumentException($"BITS must hold {MaxCodeLength} counts.", nameof(bits));
        int total = 0;
        foreach (byte count in bits)
            total += count;
        if (total > 256)
            throw new MalformedFileException($"Huffman table declares {total} codes; at most 256 are allowed.");
        if (total != huffval.Length)
            throw new MalformedFileException($"Huffman table declares {total} codes but holds {huffval.Length} values.");

        Span<int> counts = stackalloc int[MaxCodeLength + 1];
        for (int length = 1; length <= MaxCodeLength; length++)
            counts[length] = bits[length - 1];
        CheckCodeSpace(counts, allowIncomplete);

        var symbols = new int[total];
        var lengths = new int[total];
        int index = 0;
        for (int length = 1; length <= MaxCodeLength; length++)
        {
            for (int i = 0; i < counts[length]; i++, index++)
            {
                symbols[index] = huffval[index];
                lengths[index] = length;
            }
        }
        return Build(symbols, lengths, counts, BitOrder.Msb);
    }

    // Canonical codes in symbol order. Exactly one non-zero length is a single-symbol code that consumes no bits.
    public static HuffmanDecodeTable FromLengths(ReadOnlySpan<byte> lengths, BitOrder order, int maxLength, bool allowIncomplete)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxLength, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(maxLength, MaxCodeLength);
        Span<int> counts = stackalloc int[MaxCodeLength + 1];
        int used = 0;
        int lastUsed = -1;
        for (int s = 0; s < lengths.Length; s++)
        {
            int length = lengths[s];
            if (length == 0)
                continue;
            if (length > maxLength)
                throw new MalformedFileException($"Huffman code length {length} exceeds the maximum of {maxLength}.");
            counts[length]++;
            used++;
            lastUsed = s;
        }
        if (used == 1)
            return new HuffmanDecodeTable([(uint)lastUsed << PayloadShift], 0, 0, lastUsed, order);
        CheckCodeSpace(counts, allowIncomplete);

        var symbols = new int[used];
        var codeLengths = new int[used];
        int index = 0;
        for (int length = 1; length <= MaxCodeLength; length++)
        {
            for (int s = 0; s < lengths.Length; s++)
            {
                if (lengths[s] == length)
                {
                    symbols[index] = s;
                    codeLengths[index++] = length;
                }
            }
        }
        return Build(symbols, codeLengths, counts, order);
    }

    public int Decode(ref MsbBitReader reader)
    {
        if (_order != BitOrder.Msb)
            throw new InvalidOperationException("This table decodes least-significant-bit-first codes.");
        if (_single >= 0)
            return _single;
        uint entry = Lookup(reader.Peek(_peekBits));
        reader.Skip((int)(entry & LengthMask));
        return (int)(entry >> PayloadShift);
    }

    public int Decode(ref LsbBitReader reader)
    {
        if (_order != BitOrder.Lsb)
            throw new InvalidOperationException("This table decodes most-significant-bit-first codes.");
        if (_single >= 0)
            return _single;
        uint bits = reader.PeekUnchecked(_peekBits);
        uint[] entries = _entries;
        uint entry = entries[bits & ((1u << _primaryBits) - 1)];
        if ((entry & PointerFlag) != 0)
        {
            uint suffix = (bits >> _primaryBits) & ((1u << (int)(entry & LengthMask)) - 1);
            entry = entries[(entry >> PayloadShift) + suffix];
        }
        if ((entry & LengthMask) == 0)
            ThrowUnassigned(Reverse(bits, _peekBits));
        reader.Consume((int)(entry & LengthMask));
        return (int)(entry >> PayloadShift);
    }

    // The only symbol of a code with one, which takes no bits, or -1.
    internal int Single => _single;

    // Decodes a symbol of a complete code, least significant bit first, from a window with as many valid bits as its longest.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal int Decode(ref LsbBitReader.Window window)
    {
        uint[] entries = _entries;
        uint entry = entries[(uint)window.Bits & ((1u << _primaryBits) - 1)];
        if ((entry & PointerFlag) != 0)
        {
            uint suffix = (uint)(window.Bits >> _primaryBits) & ((1u << (int)(entry & LengthMask)) - 1);
            entry = entries[(entry >> PayloadShift) + suffix];
        }

        int length = (int)(entry & LengthMask);
        window.Bits >>= length;
        window.Count -= length;
        return (int)(entry >> PayloadShift);
    }

    private uint Lookup(uint bits)
    {
        uint entry = _entries[bits >> (_peekBits - _primaryBits)];
        if ((entry & PointerFlag) != 0)
        {
            int width = (int)(entry & LengthMask);
            uint suffix = (bits >> (_peekBits - _primaryBits - width)) & ((1u << width) - 1);
            entry = _entries[(entry >> PayloadShift) + suffix];
        }
        if ((entry & LengthMask) == 0)
            ThrowUnassigned(bits);
        return entry;
    }

    private void ThrowUnassigned(uint bits) =>
        throw new MalformedFileException($"Huffman code {Convert.ToString(bits, 2).PadLeft(_peekBits, '0')} is not assigned.");

    private static void CheckCodeSpace(ReadOnlySpan<int> counts, bool allowIncomplete)
    {
        long space = 1;
        for (int length = 1; length <= MaxCodeLength; length++)
        {
            space = space * 2 - counts[length];
            if (space < 0)
                throw new MalformedFileException($"Huffman code lengths over-subscribe length {length}.");
        }
        if (space != 0 && !allowIncomplete)
            throw new MalformedFileException("Huffman code set is incomplete.");
    }

    // symbols and lengths are in code order: increasing length, codes consecutive within a length.
    private static HuffmanDecodeTable Build(int[] symbols, int[] lengths, ReadOnlySpan<int> counts, BitOrder order)
    {
        int longest = 0;
        for (int length = MaxCodeLength; length >= 1 && longest == 0; length--)
            if (counts[length] > 0)
                longest = length;
        if (longest == 0)
            return new HuffmanDecodeTable(new uint[2], 1, 1, -1, order);

        int primaryBits = Math.Min(longest, MaxPrimaryBits);
        var codes = new uint[symbols.Length];
        uint code = 0;
        int previous = lengths.Length > 0 ? lengths[0] : 0;
        for (int i = 0; i < symbols.Length; i++)
        {
            code <<= lengths[i] - previous;
            previous = lengths[i];
            codes[i] = code++;
        }

        // Each long prefix gets a secondary table wide enough for its longest code.
        var widths = new int[1 << primaryBits];
        for (int i = 0; i < symbols.Length; i++)
        {
            if (lengths[i] > primaryBits)
            {
                uint prefix = codes[i] >> (lengths[i] - primaryBits);
                widths[prefix] = Math.Max(widths[prefix], lengths[i] - primaryBits);
            }
        }
        var offsets = new int[1 << primaryBits];
        int size = 1 << primaryBits;
        for (int prefix = 0; prefix < widths.Length; prefix++)
        {
            if (widths[prefix] > 0)
            {
                offsets[prefix] = size;
                size += 1 << widths[prefix];
            }
        }

        var entries = new uint[size];
        for (int prefix = 0; prefix < widths.Length; prefix++)
            if (widths[prefix] > 0)
                entries[prefix] = ((uint)offsets[prefix] << PayloadShift) | PointerFlag | (uint)widths[prefix];
        for (int i = 0; i < symbols.Length; i++)
        {
            int length = lengths[i];
            uint entry = ((uint)symbols[i] << PayloadShift) | (uint)length;
            if (length <= primaryBits)
            {
                int start = (int)(codes[i] << (primaryBits - length));
                entries.AsSpan(start, 1 << (primaryBits - length)).Fill(entry);
            }
            else
            {
                uint prefix = codes[i] >> (length - primaryBits);
                int width = widths[prefix];
                int extra = length - primaryBits;
                uint suffix = codes[i] & ((1u << extra) - 1);
                int start = offsets[prefix] + (int)(suffix << (width - extra));
                entries.AsSpan(start, 1 << (width - extra)).Fill(entry);
            }
        }
        if (order == BitOrder.Lsb)
        {
            ReverseIndexes(entries.AsSpan(0, 1 << primaryBits), primaryBits);
            for (int prefix = 0; prefix < widths.Length; prefix++)
                if (widths[prefix] > 0)
                    ReverseIndexes(entries.AsSpan(offsets[prefix], 1 << widths[prefix]), widths[prefix]);
        }
        return new HuffmanDecodeTable(entries, longest, primaryBits, -1, order);
    }

    private static void ReverseIndexes(Span<uint> table, int width)
    {
        for (uint i = 0; i < table.Length; i++)
        {
            uint other = Reverse(i, width);
            if (i < other)
                (table[(int)i], table[(int)other]) = (table[(int)other], table[(int)i]);
        }
    }

    // The low bits of value, at most 16, in the other order.
    private static uint Reverse(uint value, int width) =>
        (uint)((ReversedBytes[value & 0xFF] << 8) | ReversedBytes[(value >> 8) & 0xFF]) >> (16 - width);

    private static byte[] BuildReversedBytes()
    {
        var reversed = new byte[256];
        for (int value = 0; value < 256; value++)
        {
            int r = 0;
            for (int bit = 0; bit < 8; bit++)
                if ((value & (1 << bit)) != 0)
                    r |= 0x80 >> bit;
            reversed[value] = (byte)r;
        }
        return reversed;
    }
}
