// Origin: https://github.com/libjpeg-turbo/libjpeg-turbo/blob/3.1.4.1/src/jchuff.c
// Version: 3.1.4.1, ported to C#.
// Licence: IJG License and Modified (3-clause) BSD License (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Numerics;
using Darkraise.IO.Bits;

namespace Darkraise.Imaging.Codecs.Jpeg;

// jchuff.c's sequential Huffman encoder: jpeg_make_c_derived_tbl, encode_one_block (DC difference, AC run/size symbols
// in zigzag order, ZRL for runs past 15, EOB after trailing zeros), htest_one_block for the statistics pass, and
// flush_bits, which pads the last byte with ones. Coefficient blocks are in natural order.
internal static partial class HuffmanScanEncoder
{
    // A coefficient of an 8-bit image needs at most data_precision + 2 = 10 bits; a DC difference one more.
    private const int MaxCoefficientBits = 10;

    internal sealed class DerivedTable
    {
        public uint[] Codes { get; } = new uint[256];
        public byte[] Sizes { get; } = new byte[256];
    }

    public static DerivedTable Derive(JpegHuffmanTable table, bool dc)
    {
        Span<byte> sizes = stackalloc byte[257];
        int count = 0;
        for (int length = 1; length <= 16; length++)
        {
            int n = table.Bits[length];
            if (count + n > 256)
                throw new InvalidOperationException("A Huffman table holds more than 256 codes.");
            for (; n > 0; n--)
                sizes[count++] = (byte)length;
        }
        sizes[count] = 0;

        var derived = new DerivedTable();
        int maxSymbol = dc ? 15 : 255;
        uint code = 0;
        int size = sizes[0];
        for (int p = 0; sizes[p] != 0; )
        {
            while (sizes[p] == size)
            {
                int symbol = table.Values[p];
                if (symbol > maxSymbol || derived.Sizes[symbol] != 0)
                    throw new InvalidOperationException("A Huffman table names a symbol twice or out of range.");
                derived.Codes[symbol] = code++;
                derived.Sizes[symbol] = (byte)size;
                p++;
            }
            if (code >= 1u << size)
                throw new InvalidOperationException("A Huffman table's counts do not form a code.");
            code <<= 1;
            size++;
        }
        return derived;
    }

    public static void EncodeBlock(MsbBitWriter writer, ReadOnlySpan<short> block, int lastDc, DerivedTable dc, DerivedTable ac)
    {
        int diff = block[0] - lastDc;
        int bits = Magnitude(diff);
        Put(writer, dc, bits);
        if (bits != 0)
            writer.Write(Additional(diff), bits);

        ReadOnlySpan<byte> naturalOrder = HuffmanScanDecoder.NaturalOrder;
        int run = 0;
        for (int k = 1; k < 64; k++)
        {
            int value = block[naturalOrder[k]];
            if (value == 0)
            {
                run++;
                continue;
            }
            while (run > 15)
            {
                Put(writer, ac, 0xF0);
                run -= 16;
            }
            bits = Magnitude(value);
            if (bits > MaxCoefficientBits)
                throw new InvalidOperationException("A DCT coefficient is out of range.");
            Put(writer, ac, (run << 4) + bits);
            writer.Write(Additional(value), bits);
            run = 0;
        }
        if (run > 0)
            Put(writer, ac, 0);
    }

    public static void CountBlock(ReadOnlySpan<short> block, int lastDc, Span<long> dcCounts, Span<long> acCounts)
    {
        dcCounts[Magnitude(block[0] - lastDc)]++;

        ReadOnlySpan<byte> naturalOrder = HuffmanScanDecoder.NaturalOrder;
        int run = 0;
        for (int k = 1; k < 64; k++)
        {
            int value = block[naturalOrder[k]];
            if (value == 0)
            {
                run++;
                continue;
            }
            while (run > 15)
            {
                acCounts[0xF0]++;
                run -= 16;
            }
            int bits = Magnitude(value);
            if (bits > MaxCoefficientBits)
                throw new InvalidOperationException("A DCT coefficient is out of range.");
            acCounts[(run << 4) + bits]++;
            run = 0;
        }
        if (run > 0)
            acCounts[0]++;
    }

    public static void Finish(MsbBitWriter writer)
    {
        writer.PadToByte(ones: true);
        writer.Flush();
    }

    private static int Magnitude(int value)
    {
        int bits = 32 - BitOperations.LeadingZeroCount((uint)Math.Abs(value));
        if (bits > MaxCoefficientBits + 1)
            throw new InvalidOperationException("A DC difference is out of range.");
        return bits;
    }

    // The value's low bits when positive, the complement of its magnitude when negative; Write keeps the low bits.
    private static uint Additional(int value) => (uint)(value < 0 ? value - 1 : value);

    private static void Put(MsbBitWriter writer, DerivedTable table, int symbol)
    {
        int size = table.Sizes[symbol];
        if (size == 0)
            throw new InvalidOperationException($"The Huffman table has no code for symbol 0x{symbol:X2}.");
        writer.Write(table.Codes[symbol], size);
    }
}
