// Origin: https://github.com/libjpeg-turbo/libjpeg-turbo/blob/3.1.4.1/src/jchuff.c
// Version: 3.1.4.1, ported to C#.
// Licence: IJG License and Modified (3-clause) BSD License (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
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

    // 64 codes of at most 16 bits with 11 more behind each.
    private const int MaxBlockBytes = 64 * 27 / 8;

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

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static void EncodeBlock(MsbBitWriter writer, ReadOnlySpan<short> block, int lastDc, DerivedTable dc, DerivedTable ac)
    {
        ulong held;
        int count;
        int at = 0;
        ref byte stage = ref writer.Take(MaxBlockBytes, out held, out count);

        int diff = block[0] - lastDc;
        int bits = Magnitude(diff);
        MsbBitWriter.Put(ref stage, ref at, ref held, ref count, Code(dc, bits, Additional(diff), bits, out int size), size);

        ReadOnlySpan<byte> naturalOrder = HuffmanScanDecoder.NaturalOrder;
        int last = 0;
        for (ulong left = NonZeroAc(block, 0); left != 0; left &= left - 1)
        {
            int k = BitOperations.TrailingZeroCount(left);
            int run = k - last - 1;
            last = k;
            for (; run > 15; run -= 16)
                MsbBitWriter.Put(ref stage, ref at, ref held, ref count, Code(ac, 0xF0, 0, 0, out size), size);
            int value = block[naturalOrder[k]];
            bits = Magnitude(value);
            if (bits > MaxCoefficientBits)
                ThrowCoefficient();
            ulong code = Code(ac, (run << 4) + bits, Additional(value), bits, out size);
            MsbBitWriter.Put(ref stage, ref at, ref held, ref count, code, size);
        }
        if (last < 63)
            MsbBitWriter.Put(ref stage, ref at, ref held, ref count, Code(ac, 0, 0, 0, out size), size);
        writer.PutBack(at, held, count);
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
                ThrowCoefficient();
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
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    internal static ulong NonZeroAc(ReadOnlySpan<short> block, int lowBits)
    {
        ulong natural = NonZero(block, lowBits);
        ulong zigzag = 0;
        ref ulong positions = ref MemoryMarshal.GetArrayDataReference(ZigzagBits);
        for (int i = 0; i < 64; i += 4, natural >>= 4)
            zigzag |= Unsafe.Add(ref positions, (i * 4) + (int)(natural & 15));
        return zigzag & ~1UL;
    }

    // For each four coefficients in natural order, the zigzag bits of their 16 combinations.
    private static readonly ulong[] ZigzagBits = BuildZigzagBits();

    private static ulong[] BuildZigzagBits()
    {
        ulong[] table = new ulong[256];
        for (int i = 0; i < 64; i++)
        for (int set = 0; set < 16; set++)
            if ((set >> (i & 3) & 1) != 0)
                table[((i >> 2) * 16) + set] |= 1UL << ZigzagOrder[i];
        return table;
    }

    // The same by the block's own order, the first coefficient too.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ulong NonZero(ReadOnlySpan<short> block, int lowBits)
    {
        block = block[..64];
        ulong found = 0;
        for (int i = 0; i < 64; i += 16)
        {
            Vector128<sbyte> sixteen = Vector128.NarrowWithSaturation(
                Vector128.Abs(Vector128.Create(block.Slice(i, 8))) >>> lowBits,
                Vector128.Abs(Vector128.Create(block.Slice(i + 8, 8))) >>> lowBits
            );
            found |= (ulong)(ushort)~Vector128.Equals(sixteen, Vector128<sbyte>.Zero).ExtractMostSignificantBits() << i;
        }
        return found;
    }

    /// <summary>A block in natural order, put into zigzag order.</summary>
    public static void ToZigzag(Span<short> block)
    {
        Span<short> natural = stackalloc short[64];
        block[..64].CopyTo(natural);
        ReadOnlySpan<byte> naturalOrder = HuffmanScanDecoder.NaturalOrder;
        for (int k = 0; k < 64; k++)
            block[k] = natural[naturalOrder[k] & 63];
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
        uint code = Code(table, symbol, additional, bits, out int size);
        writer.Write(code, size);
    }

    // The symbol's code and the low bits of additional behind it, 31 bits at most.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint Code(DerivedTable table, int symbol, uint additional, int bits, out int size)
    {
        int length = table.Sizes[symbol];
        if (length == 0)
            ThrowNoCode(symbol);
        size = length + bits;
        return (table.Codes[symbol] << bits) | (additional & ((1u << bits) - 1));
    }

    [DoesNotReturn]
    private static void ThrowCoefficient() => throw new InvalidOperationException("A DCT coefficient is out of range.");

    [DoesNotReturn]
    private static void ThrowNoCode(int symbol) =>
        throw new InvalidOperationException($"The Huffman table has no code for symbol 0x{symbol:X2}.");
}
