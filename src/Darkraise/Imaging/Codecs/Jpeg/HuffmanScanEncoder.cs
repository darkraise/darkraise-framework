// Origin: https://github.com/libjpeg-turbo/libjpeg-turbo/blob/3.1.4.1/src/jchuff.c
// Version: 3.1.4.1, ported to C#.
// Licence: IJG License and Modified (3-clause) BSD License (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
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
        PutRaw(writer, dc, bits, Additional(diff), bits);

        ReadOnlySpan<byte> naturalOrder = HuffmanScanDecoder.NaturalOrder;
        int last = 0;
        writer.Take(out ulong held, out int count);
        for (ulong left = NonZeroAc(block, 0); left != 0; left &= left - 1)
        {
            int k = BitOperations.TrailingZeroCount(left);
            int run = k - last - 1;
            last = k;
            for (; run > 15; run -= 16)
                Put(writer, ac, 0xF0, 0, 0, ref held, ref count);
            int value = block[naturalOrder[k]];
            bits = Magnitude(value);
            if (bits > MaxCoefficientBits)
                throw new InvalidOperationException("A DCT coefficient is out of range.");
            Put(writer, ac, (run << 4) + bits, Additional(value), bits, ref held, ref count);
        }
        if (last < 63)
            Put(writer, ac, 0, 0, 0, ref held, ref count);
        writer.PutBack(held, count);
    }

    public static void CountBlock(ReadOnlySpan<short> block, int lastDc, Span<long> dcCounts, Span<long> acCounts)
    {
        dcCounts[Magnitude(block[0] - lastDc)]++;

        ReadOnlySpan<byte> naturalOrder = HuffmanScanDecoder.NaturalOrder;
        int last = 0;
        for (ulong left = NonZeroAc(block, 0); left != 0; left &= left - 1)
        {
            int k = BitOperations.TrailingZeroCount(left);
            int run = k - last - 1;
            last = k;
            for (; run > 15; run -= 16)
                acCounts[0xF0]++;
            int bits = Magnitude(block[naturalOrder[k]]);
            if (bits > MaxCoefficientBits)
                throw new InvalidOperationException("A DCT coefficient is out of range.");
            acCounts[(run << 4) + bits]++;
        }
        if (last < 63)
            acCounts[0]++;
    }

    // The zigzag position of each natural one.
    private static ReadOnlySpan<byte> ZigzagOrder =>
        [
            0,
            1,
            5,
            6,
            14,
            15,
            27,
            28,
            2,
            4,
            7,
            13,
            16,
            26,
            29,
            42,
            3,
            8,
            12,
            17,
            25,
            30,
            41,
            43,
            9,
            11,
            18,
            24,
            31,
            40,
            44,
            53,
            10,
            19,
            23,
            32,
            39,
            45,
            52,
            54,
            20,
            22,
            33,
            38,
            46,
            51,
            55,
            60,
            21,
            34,
            37,
            47,
            50,
            56,
            59,
            61,
            35,
            36,
            48,
            49,
            57,
            58,
            62,
            63,
        ];

    // A bit for each AC coefficient whose magnitude is not zero without its lowest bits, by its zigzag position.
    internal static ulong NonZeroAc(ReadOnlySpan<short> block, int lowBits)
    {
        block = block[..64];
        ulong natural = 0;
        for (int i = 0; i < 64; i += 16)
        {
            Vector128<sbyte> sixteen = Vector128.NarrowWithSaturation(
                Vector128.Abs(Vector128.Create(block.Slice(i, 8))) >>> lowBits,
                Vector128.Abs(Vector128.Create(block.Slice(i + 8, 8))) >>> lowBits
            );
            natural |= (ulong)(ushort)~Vector128.Equals(sixteen, Vector128<sbyte>.Zero).ExtractMostSignificantBits() << i;
        }

        ReadOnlySpan<byte> zigzagOrder = ZigzagOrder;
        ulong zigzag = 0;
        for (natural &= ~1UL; natural != 0; natural &= natural - 1)
            zigzag |= 1UL << zigzagOrder[BitOperations.TrailingZeroCount(natural)];
        return zigzag;
    }

    public static void Finish(MsbBitWriter writer)
    {
        writer.PadToByte(ones: true);
        writer.Flush();
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int Magnitude(int value)
    {
        int sign = value >> 31;
        int bits = 32 - BitOperations.LeadingZeroCount((uint)((value ^ sign) - sign));
        if (bits > MaxCoefficientBits + 1)
            ThrowDifference();
        return bits;
    }

    [DoesNotReturn]
    private static void ThrowDifference() => throw new InvalidOperationException("A DC difference is out of range.");

    // The value's low bits when positive, the complement of its magnitude when negative; the writer keeps the low
    // bits. No branch here or in Magnitude, since a coefficient's sign cannot be predicted.
    private static uint Additional(int value) => (uint)(value + (value >> 31));

    private static void PutRaw(MsbBitWriter writer, DerivedTable table, int symbol, uint additional, int bits)
    {
        writer.Take(out ulong held, out int count);
        Put(writer, table, symbol, additional, bits, ref held, ref count);
        writer.PutBack(held, count);
    }

    // The symbol's code and the low bits of additional behind it, 31 bits at most, into the bits taken from the writer.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Put(
        MsbBitWriter writer,
        DerivedTable table,
        int symbol,
        uint additional,
        int bits,
        ref ulong held,
        ref int count
    )
    {
        int size = table.Sizes[symbol];
        if (size == 0)
            ThrowNoCode(symbol);
        uint code = (table.Codes[symbol] << bits) | (additional & ((1u << bits) - 1));
        held = (held << (size + bits)) | code;
        count += size + bits;
        if (count >= 32)
        {
            writer.PutBack(held, count);
            writer.Take(out held, out count);
        }
    }

    [DoesNotReturn]
    private static void ThrowNoCode(int symbol) =>
        throw new InvalidOperationException($"The Huffman table has no code for symbol 0x{symbol:X2}.");
}
