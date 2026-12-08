using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace RemoteCryptoSpike.Cipher;

/// <summary>How <see cref="ChaCha20.Xor"/> computes whole runs of blocks. The caller chooses; nothing detects.</summary>
internal enum ChaChaPath
{
    Scalar,

    /// <summary>Four blocks at a time, one per lane of sixteen <see cref="Vector128{T}"/> state words.</summary>
    V128,

    /// <summary>Eight blocks at a time in <see cref="Vector256{T}"/>; needs AVX2.</summary>
    V256,
}

/// <summary>
/// ChaCha20 over a 16-word state the caller fills: words 0 to 3 are the constants and 4 to 11 the key
/// (<see cref="SetKey"/>), 12 and 13 a 64-bit block counter, low word first, and 14 and 15 the nonce. RFC 8439's
/// layout is the same state with a 32-bit counter in word 12 and its nonce in words 13 to 15, as long as that counter
/// does not wrap.
/// </summary>
internal static class ChaCha20
{
    public const int KeySize = 32;
    public const int BlockSize = 64;
    public const int StateWords = 16;

    public static bool CanRun(ChaChaPath path) => path != ChaChaPath.V256 || Vector256.IsHardwareAccelerated;

    public static void SetKey(Span<uint> state, ReadOnlySpan<byte> key)
    {
        state[0] = 0x61707865;
        state[1] = 0x3320646e;
        state[2] = 0x79622d32;
        state[3] = 0x6b206574;
        for (int i = 0; i < 8; i++)
        {
            state[4 + i] = BinaryPrimitives.ReadUInt32LittleEndian(key[(4 * i)..]);
        }
    }

    /// <summary>Writes the keystream block of <paramref name="state"/>; the counter is not advanced.</summary>
    public static void Block(ReadOnlySpan<uint> state, Span<byte> output)
    {
        Span<uint> words = stackalloc uint[StateWords];
        Permute(state, words);
        for (int i = 0; i < StateWords; i++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(output[(4 * i)..], words[i]);
        }
    }

    /// <summary>
    /// XORs <paramref name="source"/> with the keystream into <paramref name="destination"/> and advances the counter
    /// by the blocks used, a final partial block included. A vector path takes the whole runs of four or eight blocks
    /// and leaves the rest to the scalar one.
    /// </summary>
    public static void Xor(Span<uint> state, ReadOnlySpan<byte> source, Span<byte> destination, ChaChaPath path)
    {
        if (state.Length != StateWords || destination.Length < source.Length)
        {
            throw new ArgumentException("The state has 16 words and the destination holds the source.");
        }

        int done = path switch
        {
            ChaChaPath.V128 => Xor128(state, source, destination),
            ChaChaPath.V256 => Xor256(state, source, destination),
            _ => 0,
        };
        XorScalar(state, source[done..], destination[done..]);
    }

    private static void XorScalar(Span<uint> state, ReadOnlySpan<byte> source, Span<byte> destination)
    {
        Span<uint> words = stackalloc uint[StateWords];
        Span<byte> keystream = MemoryMarshal.AsBytes(words);
        while (!source.IsEmpty)
        {
            Permute(state, words);
            if (!BitConverter.IsLittleEndian)
            {
                BinaryPrimitives.ReverseEndianness(words, words);
            }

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

                return;
            }

            for (int i = 0; i < BlockSize; i += 8)
            {
                ulong mixed = MemoryMarshal.Read<ulong>(source[i..]) ^ MemoryMarshal.Read<ulong>(keystream[i..]);
                MemoryMarshal.Write(destination[i..], in mixed);
            }

            source = source[BlockSize..];
            destination = destination[BlockSize..];
        }
    }

    // The 20 rounds over the state, with the state added back.
    private static void Permute(ReadOnlySpan<uint> state, Span<uint> output)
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

        for (int round = 0; round < 10; round++)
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

        output[15] = x15 + state[15];
        output[0] = x0 + state[0];
        output[1] = x1 + state[1];
        output[2] = x2 + state[2];
        output[3] = x3 + state[3];
        output[4] = x4 + state[4];
        output[5] = x5 + state[5];
        output[6] = x6 + state[6];
        output[7] = x7 + state[7];
        output[8] = x8 + state[8];
        output[9] = x9 + state[9];
        output[10] = x10 + state[10];
        output[11] = x11 + state[11];
        output[12] = x12 + state[12];
        output[13] = x13 + state[13];
        output[14] = x14 + state[14];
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

    // Returns the bytes it took: the whole runs of four blocks.
    private static int Xor128(Span<uint> state, ReadOnlySpan<byte> source, Span<byte> destination)
    {
        const int Run = 4 * BlockSize;
        int length = source.Length & ~(Run - 1);
        if (length == 0)
        {
            return 0;
        }

        ref byte from = ref MemoryMarshal.GetReference(source);
        ref byte to = ref MemoryMarshal.GetReference(destination);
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

        for (int offset = 0; offset < length; offset += Run)
        {
            // Lane i holds block counter + i, so a carry into the high word lands in the right lane.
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

            for (int round = 0; round < 10; round++)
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

            // After the transposes the first vector of each group holds block 0's four words of that group, the
            // second block 1's, and so on.
            Transpose(ref x0, ref x1, ref x2, ref x3);
            Transpose(ref x4, ref x5, ref x6, ref x7);
            Transpose(ref x8, ref x9, ref x10, ref x11);
            Transpose(ref x12, ref x13, ref x14, ref x15);

            nuint at = (nuint)offset;
            XorBlock(ref from, ref to, at, x0, x4, x8, x12);
            XorBlock(ref from, ref to, at + BlockSize, x1, x5, x9, x13);
            XorBlock(ref from, ref to, at + (2 * BlockSize), x2, x6, x10, x14);
            XorBlock(ref from, ref to, at + (3 * BlockSize), x3, x7, x11, x15);
            counter += 4;
        }

        state[12] = (uint)counter;
        state[13] = (uint)(counter >> 32);
        return length;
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

    // Turns four vectors of one word each for blocks 0 to 3 into four vectors of four words each for one block.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Transpose(ref Vector128<uint> a, ref Vector128<uint> b, ref Vector128<uint> c, ref Vector128<uint> d)
    {
        if (Sse2.IsSupported)
        {
            Vector128<ulong> ab01 = Sse2.UnpackLow(a, b).AsUInt64();
            Vector128<ulong> cd01 = Sse2.UnpackLow(c, d).AsUInt64();
            Vector128<ulong> ab23 = Sse2.UnpackHigh(a, b).AsUInt64();
            Vector128<ulong> cd23 = Sse2.UnpackHigh(c, d).AsUInt64();
            a = Sse2.UnpackLow(ab01, cd01).AsUInt32();
            b = Sse2.UnpackHigh(ab01, cd01).AsUInt32();
            c = Sse2.UnpackLow(ab23, cd23).AsUInt32();
            d = Sse2.UnpackHigh(ab23, cd23).AsUInt32();
        }
        else
        {
            Vector128<uint> block0 = Vector128.Create(a[0], b[0], c[0], d[0]);
            Vector128<uint> block1 = Vector128.Create(a[1], b[1], c[1], d[1]);
            Vector128<uint> block2 = Vector128.Create(a[2], b[2], c[2], d[2]);
            Vector128<uint> block3 = Vector128.Create(a[3], b[3], c[3], d[3]);
            a = block0;
            b = block1;
            c = block2;
            d = block3;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void XorBlock(
        ref byte from,
        ref byte to,
        nuint at,
        Vector128<uint> words0,
        Vector128<uint> words4,
        Vector128<uint> words8,
        Vector128<uint> words12
    )
    {
        (Vector128.LoadUnsafe(ref from, at) ^ Bytes(words0)).StoreUnsafe(ref to, at);
        (Vector128.LoadUnsafe(ref from, at + 16) ^ Bytes(words4)).StoreUnsafe(ref to, at + 16);
        (Vector128.LoadUnsafe(ref from, at + 32) ^ Bytes(words8)).StoreUnsafe(ref to, at + 32);
        (Vector128.LoadUnsafe(ref from, at + 48) ^ Bytes(words12)).StoreUnsafe(ref to, at + 48);
    }

    // The keystream is the words in little-endian order.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<byte> Bytes(Vector128<uint> words) =>
        BitConverter.IsLittleEndian
            ? words.AsByte()
            : Vector128.Shuffle(words.AsByte(), Vector128.Create((byte)3, 2, 1, 0, 7, 6, 5, 4, 11, 10, 9, 8, 15, 14, 13, 12));

    // Returns the bytes it took: the whole runs of eight blocks.
    private static int Xor256(Span<uint> state, ReadOnlySpan<byte> source, Span<byte> destination)
    {
        const int Run = 8 * BlockSize;
        int length = source.Length & ~(Run - 1);
        if (length == 0)
        {
            return 0;
        }

        ref byte from = ref MemoryMarshal.GetReference(source);
        ref byte to = ref MemoryMarshal.GetReference(destination);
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

        for (int offset = 0; offset < length; offset += Run)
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

            for (int round = 0; round < 10; round++)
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

            // After the transposes the first vector of each group holds that group's four words of block 0 in its
            // low half and of block 4 in its high half, the second those of blocks 1 and 5, and so on.
            Transpose(ref x0, ref x1, ref x2, ref x3);
            Transpose(ref x4, ref x5, ref x6, ref x7);
            Transpose(ref x8, ref x9, ref x10, ref x11);
            Transpose(ref x12, ref x13, ref x14, ref x15);

            nuint at = (nuint)offset;
            XorBlocks(ref from, ref to, at, x0, x4, x8, x12);
            XorBlocks(ref from, ref to, at + BlockSize, x1, x5, x9, x13);
            XorBlocks(ref from, ref to, at + (2 * BlockSize), x2, x6, x10, x14);
            XorBlocks(ref from, ref to, at + (3 * BlockSize), x3, x7, x11, x15);
            counter += 8;
        }

        state[12] = (uint)counter;
        state[13] = (uint)(counter >> 32);
        return length;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void QuarterRound(ref Vector256<uint> a, ref Vector256<uint> b, ref Vector256<uint> c, ref Vector256<uint> d)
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

    // The 128-bit transpose in each half: the low halves become blocks 0 to 3, the high halves blocks 4 to 7.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Transpose(ref Vector256<uint> a, ref Vector256<uint> b, ref Vector256<uint> c, ref Vector256<uint> d)
    {
        Vector256<ulong> ab01 = Avx2.UnpackLow(a, b).AsUInt64();
        Vector256<ulong> cd01 = Avx2.UnpackLow(c, d).AsUInt64();
        Vector256<ulong> ab23 = Avx2.UnpackHigh(a, b).AsUInt64();
        Vector256<ulong> cd23 = Avx2.UnpackHigh(c, d).AsUInt64();
        a = Avx2.UnpackLow(ab01, cd01).AsUInt32();
        b = Avx2.UnpackHigh(ab01, cd01).AsUInt32();
        c = Avx2.UnpackLow(ab23, cd23).AsUInt32();
        d = Avx2.UnpackHigh(ab23, cd23).AsUInt32();
    }

    // Writes the block at `at` from the low halves and the block four further on from the high halves.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void XorBlocks(
        ref byte from,
        ref byte to,
        nuint at,
        Vector256<uint> words0,
        Vector256<uint> words4,
        Vector256<uint> words8,
        Vector256<uint> words12
    )
    {
        const nuint Far = 4 * BlockSize;
        Vector256<byte> lowFirst = Avx2.Permute2x128(words0, words4, 0x20).AsByte();
        Vector256<byte> lowSecond = Avx2.Permute2x128(words8, words12, 0x20).AsByte();
        Vector256<byte> highFirst = Avx2.Permute2x128(words0, words4, 0x31).AsByte();
        Vector256<byte> highSecond = Avx2.Permute2x128(words8, words12, 0x31).AsByte();
        (Vector256.LoadUnsafe(ref from, at) ^ lowFirst).StoreUnsafe(ref to, at);
        (Vector256.LoadUnsafe(ref from, at + 32) ^ lowSecond).StoreUnsafe(ref to, at + 32);
        (Vector256.LoadUnsafe(ref from, at + Far) ^ highFirst).StoreUnsafe(ref to, at + Far);
        (Vector256.LoadUnsafe(ref from, at + Far + 32) ^ highSecond).StoreUnsafe(ref to, at + Far + 32);
    }
}
