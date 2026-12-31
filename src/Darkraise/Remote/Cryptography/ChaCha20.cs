using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Security.Cryptography;

namespace Darkraise.Remote.Cryptography;

// The ChaCha20 stream cipher (RFC 8439 section 2) over a state of sixteen words that the caller owns: words 0 to 3 hold
// the constants and 4 to 11 the key, both written by SetKey, 12 and 13 the block counter with its low word first, and 14
// and 15 the nonce, as OpenSSH's cipher has them. The RFC's own layout, a 32-bit counter in word 12 and its nonce in words
// 13 to 15, is the same state as long as that counter does not wrap.
// Every path adds, exclusive-ors and moves whole words and loops on the length alone, so its time says nothing about the
// key or the text. The scalar path's one other branch is on the block counter, which is public.
internal static class ChaCha20
{
    internal const int KeySize = 32;
    internal const int BlockSize = 64;
    internal const int StateWords = 16;

    private const int DoubleRounds = 10;
    private const int RunV128 = 4 * BlockSize;
    private const int RunV256 = 8 * BlockSize;

    // Writes the constants and the key; the counter and the nonce stay as they are.
    internal static void SetKey(Span<uint> state, ReadOnlySpan<byte> key)
    {
        if (state.Length != StateWords)
        {
            throw new ArgumentException("A ChaCha20 state has 16 words.", nameof(state));
        }

        if (key.Length != KeySize)
        {
            throw new ArgumentException("A ChaCha20 key has 32 bytes.", nameof(key));
        }

        // "expand 32-byte k" in little-endian words.
        state[0] = 0x61707865;
        state[1] = 0x3320646e;
        state[2] = 0x79622d32;
        state[3] = 0x6b206574;
        for (int i = 0; i < KeySize / sizeof(uint); i++)
        {
            state[4 + i] = BinaryPrimitives.ReadUInt32LittleEndian(key[(sizeof(uint) * i)..]);
        }
    }

    // Writes the keystream block of the state and leaves the counter as it is.
    internal static void Block(ReadOnlySpan<uint> state, Span<byte> keystream)
    {
        if (state.Length != StateWords)
        {
            throw new ArgumentException("A ChaCha20 state has 16 words.", nameof(state));
        }

        if (keystream.Length != BlockSize)
        {
            throw new ArgumentException("A keystream block has 64 bytes.", nameof(keystream));
        }

        Permute(state, keystream);
    }

    // Exclusive-ors the source with the keystream into the destination, which may be the source itself but not overlap it
    // otherwise, and advances the counter by the blocks used, a last partial one included.
    internal static void Xor(Span<uint> state, ReadOnlySpan<byte> source, Span<byte> destination)
    {
        if (KernelAcceleration.Width == KernelWidth.V256 && source.Length >= RunV256)
        {
            XorV256(state, source, destination);
        }
        else if (KernelAcceleration.Width != KernelWidth.Scalar && source.Length >= RunV128)
        {
            XorV128(state, source, destination);
        }
        else
        {
            XorScalar(state, source, destination);
        }
    }

    internal static void XorScalar(Span<uint> state, ReadOnlySpan<byte> source, Span<byte> destination)
    {
        Check(state, source, destination);
        Span<byte> keystream = stackalloc byte[BlockSize];
        while (!source.IsEmpty)
        {
            Permute(state, keystream);
            if (++state[12] == 0)
            {
                state[13]++;
            }

            if (source.Length < BlockSize)
            {
                for (int i = 0; i < source.Length; i++)
                {
                    destination[i] = (byte)(source[i] ^ keystream[i]);
                }

                break;
            }

            for (int i = 0; i < BlockSize; i += sizeof(ulong))
            {
                ulong mixed =
                    BinaryPrimitives.ReadUInt64LittleEndian(source[i..])
                    ^ BinaryPrimitives.ReadUInt64LittleEndian(keystream[i..]);
                BinaryPrimitives.WriteUInt64LittleEndian(destination[i..], mixed);
            }

            source = source[BlockSize..];
            destination = destination[BlockSize..];
        }

        CryptographicOperations.ZeroMemory(keystream);
    }

    // Four blocks at a time, lane i of every vector holding a word of block i.
    internal static void XorV128(Span<uint> state, ReadOnlySpan<byte> source, Span<byte> destination)
    {
        Check(state, source, destination);
        int whole = source.Length & ~(RunV128 - 1);
        Vector128<uint> s0 = Vector128.Create(state[0]),
            s1 = Vector128.Create(state[1]),
            s2 = Vector128.Create(state[2]),
            s3 = Vector128.Create(state[3]),
            s4 = Vector128.Create(state[4]),
            s5 = Vector128.Create(state[5]),
            s6 = Vector128.Create(state[6]),
            s7 = Vector128.Create(state[7]),
            s8 = Vector128.Create(state[8]),
            s9 = Vector128.Create(state[9]),
            s10 = Vector128.Create(state[10]),
            s11 = Vector128.Create(state[11]),
            s14 = Vector128.Create(state[14]),
            s15 = Vector128.Create(state[15]);
        ulong counter = state[12] | ((ulong)state[13] << 32);
        for (int at = 0; at < whole; at += RunV128)
        {
            Vector128<uint> s12 = Vector128.Create((uint)counter, (uint)(counter + 1), (uint)(counter + 2), (uint)(counter + 3));
            Vector128<uint> s13 = Vector128.Create(
                (uint)(counter >> 32),
                (uint)((counter + 1) >> 32),
                (uint)((counter + 2) >> 32),
                (uint)((counter + 3) >> 32)
            );
            Vector128<uint> x0 = s0,
                x1 = s1,
                x2 = s2,
                x3 = s3,
                x4 = s4,
                x5 = s5,
                x6 = s6,
                x7 = s7,
                x8 = s8,
                x9 = s9,
                x10 = s10,
                x11 = s11,
                x12 = s12,
                x13 = s13,
                x14 = s14,
                x15 = s15;
            for (int round = 0; round < DoubleRounds; round++)
            {
                QuarterRound(ref x0, ref x4, ref x8, ref x12);
                QuarterRound(ref x1, ref x5, ref x9, ref x13);
                QuarterRound(ref x2, ref x6, ref x10, ref x14);
                QuarterRound(ref x3, ref x7, ref x11, ref x15);
                QuarterRound(ref x0, ref x5, ref x10, ref x15);
                QuarterRound(ref x1, ref x6, ref x11, ref x12);
                QuarterRound(ref x2, ref x7, ref x8, ref x13);
                QuarterRound(ref x3, ref x4, ref x9, ref x14);
            }

            x0 += s0;
            x1 += s1;
            x2 += s2;
            x3 += s3;
            x4 += s4;
            x5 += s5;
            x6 += s6;
            x7 += s7;
            x8 += s8;
            x9 += s9;
            x10 += s10;
            x11 += s11;
            x12 += s12;
            x13 += s13;
            x14 += s14;
            x15 += s15;
            Transpose(ref x0, ref x1, ref x2, ref x3);
            Transpose(ref x4, ref x5, ref x6, ref x7);
            Transpose(ref x8, ref x9, ref x10, ref x11);
            Transpose(ref x12, ref x13, ref x14, ref x15);

            ReadOnlySpan<byte> from = source.Slice(at, RunV128);
            Span<byte> to = destination.Slice(at, RunV128);
            XorBlock(from, to, x0, x4, x8, x12);
            XorBlock(from[BlockSize..], to[BlockSize..], x1, x5, x9, x13);
            XorBlock(from[(2 * BlockSize)..], to[(2 * BlockSize)..], x2, x6, x10, x14);
            XorBlock(from[(3 * BlockSize)..], to[(3 * BlockSize)..], x3, x7, x11, x15);
            counter += 4;
        }

        state[12] = (uint)counter;
        state[13] = (uint)(counter >> 32);
        XorScalar(state, source[whole..], destination[whole..]);
    }

    // Eight blocks at a time, as XorV128 does four.
    internal static void XorV256(Span<uint> state, ReadOnlySpan<byte> source, Span<byte> destination)
    {
        Check(state, source, destination);
        int whole = source.Length & ~(RunV256 - 1);
        Vector256<uint> s0 = Vector256.Create(state[0]),
            s1 = Vector256.Create(state[1]),
            s2 = Vector256.Create(state[2]),
            s3 = Vector256.Create(state[3]),
            s4 = Vector256.Create(state[4]),
            s5 = Vector256.Create(state[5]),
            s6 = Vector256.Create(state[6]),
            s7 = Vector256.Create(state[7]),
            s8 = Vector256.Create(state[8]),
            s9 = Vector256.Create(state[9]),
            s10 = Vector256.Create(state[10]),
            s11 = Vector256.Create(state[11]),
            s14 = Vector256.Create(state[14]),
            s15 = Vector256.Create(state[15]);
        ulong counter = state[12] | ((ulong)state[13] << 32);
        for (int at = 0; at < whole; at += RunV256)
        {
            Vector256<uint> s12 = Vector256.Create(
                (uint)counter,
                (uint)(counter + 1),
                (uint)(counter + 2),
                (uint)(counter + 3),
                (uint)(counter + 4),
                (uint)(counter + 5),
                (uint)(counter + 6),
                (uint)(counter + 7)
            );
            Vector256<uint> s13 = Vector256.Create(
                (uint)(counter >> 32),
                (uint)((counter + 1) >> 32),
                (uint)((counter + 2) >> 32),
                (uint)((counter + 3) >> 32),
                (uint)((counter + 4) >> 32),
                (uint)((counter + 5) >> 32),
                (uint)((counter + 6) >> 32),
                (uint)((counter + 7) >> 32)
            );
            Vector256<uint> x0 = s0,
                x1 = s1,
                x2 = s2,
                x3 = s3,
                x4 = s4,
                x5 = s5,
                x6 = s6,
                x7 = s7,
                x8 = s8,
                x9 = s9,
                x10 = s10,
                x11 = s11,
                x12 = s12,
                x13 = s13,
                x14 = s14,
                x15 = s15;
            for (int round = 0; round < DoubleRounds; round++)
            {
                QuarterRound(ref x0, ref x4, ref x8, ref x12);
                QuarterRound(ref x1, ref x5, ref x9, ref x13);
                QuarterRound(ref x2, ref x6, ref x10, ref x14);
                QuarterRound(ref x3, ref x7, ref x11, ref x15);
                QuarterRound(ref x0, ref x5, ref x10, ref x15);
                QuarterRound(ref x1, ref x6, ref x11, ref x12);
                QuarterRound(ref x2, ref x7, ref x8, ref x13);
                QuarterRound(ref x3, ref x4, ref x9, ref x14);
            }

            x0 += s0;
            x1 += s1;
            x2 += s2;
            x3 += s3;
            x4 += s4;
            x5 += s5;
            x6 += s6;
            x7 += s7;
            x8 += s8;
            x9 += s9;
            x10 += s10;
            x11 += s11;
            x12 += s12;
            x13 += s13;
            x14 += s14;
            x15 += s15;
            Transpose(ref x0, ref x1, ref x2, ref x3);
            Transpose(ref x4, ref x5, ref x6, ref x7);
            Transpose(ref x8, ref x9, ref x10, ref x11);
            Transpose(ref x12, ref x13, ref x14, ref x15);

            ReadOnlySpan<byte> from = source.Slice(at, RunV256);
            Span<byte> to = destination.Slice(at, RunV256);
            XorBlock(from, to, x0, x4, x8, x12);
            XorBlock(from[BlockSize..], to[BlockSize..], x1, x5, x9, x13);
            XorBlock(from[(2 * BlockSize)..], to[(2 * BlockSize)..], x2, x6, x10, x14);
            XorBlock(from[(3 * BlockSize)..], to[(3 * BlockSize)..], x3, x7, x11, x15);
            counter += 8;
        }

        state[12] = (uint)counter;
        state[13] = (uint)(counter >> 32);
        XorV128(state, source[whole..], destination[whole..]);
    }

    private static void Check(ReadOnlySpan<uint> state, ReadOnlySpan<byte> source, ReadOnlySpan<byte> destination)
    {
        if (state.Length != StateWords)
        {
            throw new ArgumentException("A ChaCha20 state has 16 words.", nameof(state));
        }

        if (destination.Length < source.Length)
        {
            throw new ArgumentException("The destination is shorter than the source.", nameof(destination));
        }
    }

    // The twenty rounds, the addition of the state and the words written in little-endian order.
    private static void Permute(ReadOnlySpan<uint> state, Span<byte> keystream)
    {
        uint x15 = state[15],
            x0 = state[0],
            x1 = state[1],
            x2 = state[2],
            x3 = state[3],
            x4 = state[4],
            x5 = state[5],
            x6 = state[6],
            x7 = state[7],
            x8 = state[8],
            x9 = state[9],
            x10 = state[10],
            x11 = state[11],
            x12 = state[12],
            x13 = state[13],
            x14 = state[14];
        for (int round = 0; round < DoubleRounds; round++)
        {
            QuarterRound(ref x0, ref x4, ref x8, ref x12);
            QuarterRound(ref x1, ref x5, ref x9, ref x13);
            QuarterRound(ref x2, ref x6, ref x10, ref x14);
            QuarterRound(ref x3, ref x7, ref x11, ref x15);
            QuarterRound(ref x0, ref x5, ref x10, ref x15);
            QuarterRound(ref x1, ref x6, ref x11, ref x12);
            QuarterRound(ref x2, ref x7, ref x8, ref x13);
            QuarterRound(ref x3, ref x4, ref x9, ref x14);
        }

        Span<uint> words = MemoryMarshal.Cast<byte, uint>(keystream);
        words[15] = x15 + state[15];
        words[0] = x0 + state[0];
        words[1] = x1 + state[1];
        words[2] = x2 + state[2];
        words[3] = x3 + state[3];
        words[4] = x4 + state[4];
        words[5] = x5 + state[5];
        words[6] = x6 + state[6];
        words[7] = x7 + state[7];
        words[8] = x8 + state[8];
        words[9] = x9 + state[9];
        words[10] = x10 + state[10];
        words[11] = x11 + state[11];
        words[12] = x12 + state[12];
        words[13] = x13 + state[13];
        words[14] = x14 + state[14];
        if (!BitConverter.IsLittleEndian)
        {
            BinaryPrimitives.ReverseEndianness(words, words);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void QuarterRound(ref uint a, ref uint b, ref uint c, ref uint d)
    {
        a += b;
        d = BitOperations.RotateLeft(d ^ a, 16);
        c += d;
        b = BitOperations.RotateLeft(b ^ c, 12);
        a += b;
        d = BitOperations.RotateLeft(d ^ a, 8);
        c += d;
        b = BitOperations.RotateLeft(b ^ c, 7);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void QuarterRound(ref Vector128<uint> a, ref Vector128<uint> b, ref Vector128<uint> c, ref Vector128<uint> d)
    {
        a += b;
        d ^= a;
        d = (d << 16) | (d >>> 16);
        c += d;
        b ^= c;
        b = (b << 12) | (b >>> 20);
        a += b;
        d ^= a;
        d = (d << 8) | (d >>> 24);
        c += d;
        b ^= c;
        b = (b << 7) | (b >>> 25);
    }

    // The two rotations by whole bytes are shuffles here, one instruction instead of three. The 128-bit form keeps to
    // shifts, because a NativeAOT build for any x64 processor has no byte shuffle.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void QuarterRound(ref Vector256<uint> a, ref Vector256<uint> b, ref Vector256<uint> c, ref Vector256<uint> d)
    {
        a += b;
        d ^= a;
        d = Vector256
            .Shuffle(
                d.AsByte(),
                Vector256.Create(
                    (byte)2,
                    3,
                    0,
                    1,
                    6,
                    7,
                    4,
                    5,
                    10,
                    11,
                    8,
                    9,
                    14,
                    15,
                    12,
                    13,
                    18,
                    19,
                    16,
                    17,
                    22,
                    23,
                    20,
                    21,
                    26,
                    27,
                    24,
                    25,
                    30,
                    31,
                    28,
                    29
                )
            )
            .AsUInt32();
        c += d;
        b ^= c;
        b = (b << 12) | (b >>> 20);
        a += b;
        d ^= a;
        d = Vector256
            .Shuffle(
                d.AsByte(),
                Vector256.Create(
                    (byte)3,
                    0,
                    1,
                    2,
                    7,
                    4,
                    5,
                    6,
                    11,
                    8,
                    9,
                    10,
                    15,
                    12,
                    13,
                    14,
                    19,
                    16,
                    17,
                    18,
                    23,
                    20,
                    21,
                    22,
                    27,
                    24,
                    25,
                    26,
                    31,
                    28,
                    29,
                    30
                )
            )
            .AsUInt32();
        c += d;
        b ^= c;
        b = (b << 7) | (b >>> 25);
    }

    // Four vectors of one word each of blocks 0 to 3 become four vectors of four words each of one block.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Transpose(ref Vector128<uint> a, ref Vector128<uint> b, ref Vector128<uint> c, ref Vector128<uint> d)
    {
        ExchangeWords(ref a, ref b);
        ExchangeWords(ref c, ref d);
        ExchangeHalves(ref a, ref c);
        ExchangeHalves(ref b, ref d);
    }

    // The transpose of the 128-bit form in each half: the low halves become blocks 0 to 3, the high ones blocks 4 to 7.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Transpose(ref Vector256<uint> a, ref Vector256<uint> b, ref Vector256<uint> c, ref Vector256<uint> d)
    {
        ExchangeWords(ref a, ref b);
        ExchangeWords(ref c, ref d);
        ExchangeHalves(ref a, ref c);
        ExchangeHalves(ref b, ref d);
    }

    // Exchanges the odd words of a with the even words of b.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void ExchangeWords(ref Vector128<uint> a, ref Vector128<uint> b)
    {
        Vector128<uint> neighbours = Vector128.Create(1u, 0, 3, 2);
        Vector128<uint> difference =
            (Vector128.Shuffle(a, neighbours) ^ b) & Vector128.Create(uint.MaxValue, 0, uint.MaxValue, 0);
        a ^= Vector128.Shuffle(difference, neighbours);
        b ^= difference;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void ExchangeWords(ref Vector256<uint> a, ref Vector256<uint> b)
    {
        Vector256<uint> neighbours = Vector256.Create(1u, 0, 3, 2, 5, 4, 7, 6);
        Vector256<uint> difference =
            (Vector256.Shuffle(a, neighbours) ^ b)
            & Vector256.Create(uint.MaxValue, 0, uint.MaxValue, 0, uint.MaxValue, 0, uint.MaxValue, 0);
        a ^= Vector256.Shuffle(difference, neighbours);
        b ^= difference;
    }

    // Exchanges the upper two words of a with the lower two of b.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void ExchangeHalves(ref Vector128<uint> a, ref Vector128<uint> b)
    {
        Vector128<uint> halves = Vector128.Create(2u, 3, 0, 1);
        Vector128<uint> difference = (Vector128.Shuffle(a, halves) ^ b) & Vector128.Create(uint.MaxValue, uint.MaxValue, 0, 0);
        a ^= Vector128.Shuffle(difference, halves);
        b ^= difference;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void ExchangeHalves(ref Vector256<uint> a, ref Vector256<uint> b)
    {
        Vector256<uint> halves = Vector256.Create(2u, 3, 0, 1, 6, 7, 4, 5);
        Vector256<uint> difference =
            (Vector256.Shuffle(a, halves) ^ b)
            & Vector256.Create(uint.MaxValue, uint.MaxValue, 0, 0, uint.MaxValue, uint.MaxValue, 0, 0);
        a ^= Vector256.Shuffle(difference, halves);
        b ^= difference;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void XorBlock(
        ReadOnlySpan<byte> source,
        Span<byte> destination,
        Vector128<uint> words0,
        Vector128<uint> words4,
        Vector128<uint> words8,
        Vector128<uint> words12
    )
    {
        (Vector128.Create(source) ^ words0.AsByte()).CopyTo(destination);
        (Vector128.Create(source[16..]) ^ words4.AsByte()).CopyTo(destination[16..]);
        (Vector128.Create(source[32..]) ^ words8.AsByte()).CopyTo(destination[32..]);
        (Vector128.Create(source[48..]) ^ words12.AsByte()).CopyTo(destination[48..]);
    }

    // The low halves are the block at the start of the spans, the high halves the one four blocks further on.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void XorBlock(
        ReadOnlySpan<byte> source,
        Span<byte> destination,
        Vector256<uint> words0,
        Vector256<uint> words4,
        Vector256<uint> words8,
        Vector256<uint> words12
    )
    {
        const int Far = 4 * BlockSize;
        (Vector256.Create(source) ^ Vector256.Create(words0.GetLower(), words4.GetLower()).AsByte()).CopyTo(destination);
        (Vector256.Create(source[32..]) ^ Vector256.Create(words8.GetLower(), words12.GetLower()).AsByte()).CopyTo(
            destination[32..]
        );
        (Vector256.Create(source[Far..]) ^ Vector256.Create(words0.GetUpper(), words4.GetUpper()).AsByte()).CopyTo(
            destination[Far..]
        );
        (Vector256.Create(source[(Far + 32)..]) ^ Vector256.Create(words8.GetUpper(), words12.GetUpper()).AsByte()).CopyTo(
            destination[(Far + 32)..]
        );
    }
}
