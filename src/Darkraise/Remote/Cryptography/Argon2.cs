using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace Darkraise.Remote.Cryptography;

// The types of RFC 9106, by the numbers it gives them.
internal enum Argon2Kind
{
    D = 0,
    I = 1,
    Id = 2,
}

// Argon2, version 0x13 (RFC 9106), the key derivation of PuTTY's key files. The lanes are filled one after another: the
// result is the same, and PuTTY writes files of one lane unless it is told otherwise.
//
// Which blocks Argon2i reads, and Argon2id in the first half of its first pass, follows from the parameters alone.
// Argon2d and the rest of Argon2id choose them by the content of the memory, so there the addresses that are read depend
// on the password, by definition.
internal static class Argon2
{
    public const int MinSaltSize = 8;
    public const int MinOutputSize = 4;

    private const int Version = 0x13;
    private const int Slices = 4;
    private const int BlockWords = 128;
    private const int BlockSize = BlockWords * sizeof(ulong);
    private const int PreHashSize = 64;

    // Sees the memory of each derivation on this thread, so that a test can look at it after the derivation has ended.
    [ThreadStatic]
    internal static Action<ulong[]>? AllocatedForTests;

    private static readonly ulong[] ZeroBlock = new ulong[BlockWords];

    // The limits are the RFC's: one lane or more, 8 KiB of memory or more for each, and one pass or more. A salt has at
    // least the 8 bytes the reference implementation asks for. One array holds the memory, so 16 GiB are out of reach, and
    // with them more lanes than the RFC allows. The token is read before each segment, a quarter of a lane in one pass, and
    // the output is written only at the end.
    public static void Derive(
        Argon2Kind kind,
        ReadOnlySpan<byte> password,
        ReadOnlySpan<byte> salt,
        ReadOnlySpan<byte> secret,
        ReadOnlySpan<byte> associatedData,
        int parallelism,
        int memoryKiB,
        int passes,
        Span<byte> output,
        CancellationToken cancellationToken
    )
    {
        if (!Enum.IsDefined(kind))
        {
            throw new ArgumentOutOfRangeException(nameof(kind));
        }

        if (salt.Length < MinSaltSize)
        {
            throw new ArgumentException($"The salt takes {MinSaltSize} bytes or more.", nameof(salt));
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(parallelism, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(memoryKiB, Array.MaxLength / BlockWords);
        if (memoryKiB / (2 * Slices) < parallelism)
        {
            throw new ArgumentOutOfRangeException(nameof(memoryKiB), "Each lane takes 8 KiB of memory or more.");
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(passes, 1);
        if (output.Length < MinOutputSize)
        {
            throw new ArgumentException($"The output takes {MinOutputSize} bytes or more.", nameof(output));
        }

        var shape = new Shape(kind, parallelism, memoryKiB / (Slices * parallelism), passes);
        Span<byte> seed = stackalloc byte[PreHashSize + (2 * sizeof(int))];
        Span<byte> bytes = stackalloc byte[BlockSize];

        // Pinned, because a garbage collection that moved it would leave a copy that the clearing below misses. The memory is
        // enough to finish the derivation without the password.
        ulong[] memory = GC.AllocateUninitializedArray<ulong>(shape.Blocks * BlockWords, pinned: true);
        AllocatedForTests?.Invoke(memory);
        try
        {
            Blake2b hash = default;
            hash.Init(PreHashSize);
            Add(ref hash, parallelism);
            Add(ref hash, output.Length);
            Add(ref hash, memoryKiB);
            Add(ref hash, passes);
            Add(ref hash, Version);
            Add(ref hash, (int)kind);
            AddField(ref hash, password);
            AddField(ref hash, salt);
            AddField(ref hash, secret);
            AddField(ref hash, associatedData);
            hash.Finish(seed[..PreHashSize]);

            for (int lane = 0; lane < parallelism; lane++)
            {
                BinaryPrimitives.WriteInt32LittleEndian(seed[(PreHashSize + sizeof(int))..], lane);
                for (int column = 0; column < 2; column++)
                {
                    BinaryPrimitives.WriteInt32LittleEndian(seed[PreHashSize..], column);
                    LongHash(seed, bytes);
                    Span<ulong> block = Block(memory, (lane * shape.LaneLength) + column);
                    for (int i = 0; i < BlockWords; i++)
                    {
                        block[i] = BinaryPrimitives.ReadUInt64LittleEndian(bytes[(i * sizeof(ulong))..]);
                    }
                }
            }

            for (int pass = 0; pass < passes; pass++)
            {
                for (int slice = 0; slice < Slices; slice++)
                {
                    for (int lane = 0; lane < parallelism; lane++)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        FillSegment(memory, in shape, pass, slice, lane);
                    }
                }
            }

            for (int i = 0; i < BlockWords; i++)
            {
                ulong word = 0;
                for (int lane = 1; lane <= parallelism; lane++)
                {
                    word ^= Block(memory, (lane * shape.LaneLength) - 1)[i];
                }

                BinaryPrimitives.WriteUInt64LittleEndian(bytes[(i * sizeof(ulong))..], word);
            }

            LongHash(bytes, output);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(seed);
            CryptographicOperations.ZeroMemory(bytes);

            // Block by block, because no span of bytes covers 2 GiB, which the RFC's first recommendation takes.
            for (int i = 0; i < shape.Blocks; i++)
            {
                CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(Block(memory, i)));
            }
        }
    }

    private static Span<ulong> Block(Span<ulong> memory, int index) => memory.Slice(index * BlockWords, BlockWords);

    private static void Add(ref Blake2b hash, int value)
    {
        Span<byte> bytes = stackalloc byte[sizeof(int)];
        BinaryPrimitives.WriteInt32LittleEndian(bytes, value);
        hash.Update(bytes);
    }

    private static void AddField(ref Blake2b hash, ReadOnlySpan<byte> field)
    {
        Add(ref hash, field.Length);
        hash.Update(field);
    }

    // The function H': up to 64 bytes are one digest; more are the first halves of a chain of digests and the whole of its
    // last one.
    private static void LongHash(ReadOnlySpan<byte> input, Span<byte> output)
    {
        Blake2b hash = default;
        hash.Init(Math.Min(output.Length, Blake2b.MaxDigestSize));
        Add(ref hash, output.Length);
        hash.Update(input);
        if (output.Length <= Blake2b.MaxDigestSize)
        {
            hash.Finish(output);
            return;
        }

        Span<byte> digest = stackalloc byte[Blake2b.MaxDigestSize];
        hash.Finish(digest);
        while (true)
        {
            digest[..(Blake2b.MaxDigestSize / 2)].CopyTo(output);
            output = output[(Blake2b.MaxDigestSize / 2)..];
            if (output.Length <= Blake2b.MaxDigestSize)
            {
                break;
            }

            Blake2b.Hash(digest, digest);
        }

        Blake2b.Hash(digest, output);
        CryptographicOperations.ZeroMemory(digest);
    }

    private static void FillSegment(Span<ulong> memory, in Shape shape, int pass, int slice, int lane)
    {
        Span<ulong> work = stackalloc ulong[BlockWords];
        Span<ulong> addresses = stackalloc ulong[BlockWords];
        Span<ulong> input = stackalloc ulong[BlockWords];
        input.Clear();
        input[0] = (uint)pass;
        input[1] = (uint)lane;
        input[2] = (uint)slice;
        input[3] = (uint)shape.Blocks;
        input[4] = (uint)shape.Passes;
        input[5] = (uint)shape.Kind;

        // The number of the block of addresses, each of which serves 128 blocks of the segment.
        ref ulong number = ref input[6];

        bool addressed = shape.Kind == Argon2Kind.I || (shape.Kind == Argon2Kind.Id && pass == 0 && slice < Slices / 2);
        int segment = (lane * shape.LaneLength) + (slice * shape.SegmentLength);

        // The first two blocks of each lane come from the hash of the parameters.
        for (int index = pass == 0 && slice == 0 ? 2 : 0; index < shape.SegmentLength; index++)
        {
            int current = segment + index;
            int previous = slice == 0 && index == 0 ? current + shape.LaneLength - 1 : current - 1;
            ulong choice;
            if (addressed)
            {
                if ((uint)index >= number * BlockWords)
                {
                    number++;
                    Compress(ZeroBlock, input, addresses, work, accumulate: false);
                    Compress(ZeroBlock, addresses, addresses, work, accumulate: false);
                }

                choice = addresses[index % BlockWords];
            }
            else
            {
                choice = Block(memory, previous)[0];
            }

            int reference = Reference(in shape, pass, slice, lane, index, choice);
            Compress(Block(memory, previous), Block(memory, reference), Block(memory, current), work, accumulate: pass > 0);
        }

        CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(work));
    }

    // The block to mix in: the upper half of the choice (J_2) gives its lane, the lower half (J_1) its place there, a late
    // one more often than an early one.
    private static int Reference(in Shape shape, int pass, int slice, int lane, int index, ulong choice)
    {
        int from = pass == 0 && slice == 0 ? lane : (int)((uint)(choice >> 32) % (uint)shape.Lanes);

        // It is one of the three segments finished last, of fewer in the first pass, or, in the lane being filled, of the
        // segment being filled. The block just before the new one is left out, and so are the ones beside that.
        int finished = (pass == 0 ? slice : Slices - 1) * shape.SegmentLength;
        int window =
            from == lane ? finished + index - 1
            : index == 0 ? finished - 1
            : finished;

        ulong square = ((choice & uint.MaxValue) * (choice & uint.MaxValue)) >> 32;
        int place = window - 1 - (int)(((ulong)window * square) >> 32);
        int start = pass == 0 ? 0 : (slice + 1) * shape.SegmentLength;
        return (from * shape.LaneLength) + ((start + place) % shape.LaneLength);
    }

    // The function G of x and y into the next block, over what that holds when it accumulates. A key file is opened once,
    // long before tiered compilation would have optimized this.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void Compress(
        ReadOnlySpan<ulong> x,
        ReadOnlySpan<ulong> y,
        Span<ulong> next,
        Span<ulong> work,
        bool accumulate
    )
    {
        for (int i = 0; i < BlockWords; i++)
        {
            ulong word = x[i] ^ y[i];
            work[i] = word;
            next[i] = accumulate ? next[i] ^ word : word;
        }

        // The block is a matrix of 8 by 8 registers of two words.
        for (int row = 0; row < BlockWords; row += 16)
        {
            Permute(work, row, 2);
        }

        for (int column = 0; column < 16; column += 2)
        {
            Permute(work, column, 16);
        }

        for (int i = 0; i < BlockWords; i++)
        {
            next[i] ^= work[i];
        }
    }

    // The permutation P over the eight registers that lie the given number of words apart.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Permute(Span<ulong> block, int start, int step)
    {
        ref ulong v0 = ref block[start];
        ref ulong v1 = ref block[start + 1];
        ref ulong v2 = ref block[start + step];
        ref ulong v3 = ref block[start + step + 1];
        ref ulong v4 = ref block[start + (2 * step)];
        ref ulong v5 = ref block[start + (2 * step) + 1];
        ref ulong v6 = ref block[start + (3 * step)];
        ref ulong v7 = ref block[start + (3 * step) + 1];
        ref ulong v8 = ref block[start + (4 * step)];
        ref ulong v9 = ref block[start + (4 * step) + 1];
        ref ulong v10 = ref block[start + (5 * step)];
        ref ulong v11 = ref block[start + (5 * step) + 1];
        ref ulong v12 = ref block[start + (6 * step)];
        ref ulong v13 = ref block[start + (6 * step) + 1];
        ref ulong v14 = ref block[start + (7 * step)];
        ref ulong v15 = ref block[start + (7 * step) + 1];

        Mix(ref v0, ref v4, ref v8, ref v12);
        Mix(ref v1, ref v5, ref v9, ref v13);
        Mix(ref v2, ref v6, ref v10, ref v14);
        Mix(ref v3, ref v7, ref v11, ref v15);

        Mix(ref v0, ref v5, ref v10, ref v15);
        Mix(ref v1, ref v6, ref v11, ref v12);
        Mix(ref v2, ref v7, ref v8, ref v13);
        Mix(ref v3, ref v4, ref v9, ref v14);
    }

    // The function GB: BLAKE2b's G with products in place of the message words.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Mix(ref ulong a, ref ulong b, ref ulong c, ref ulong d)
    {
        ulong w = a;
        ulong x = b;
        ulong y = c;
        ulong z = d;
        w += x + (2 * ((ulong)(uint)w * (uint)x));
        z = BitOperations.RotateRight(z ^ w, 32);
        y += z + (2 * ((ulong)(uint)y * (uint)z));
        x = BitOperations.RotateRight(x ^ y, 24);
        w += x + (2 * ((ulong)(uint)w * (uint)x));
        z = BitOperations.RotateRight(z ^ w, 16);
        y += z + (2 * ((ulong)(uint)y * (uint)z));
        x = BitOperations.RotateRight(x ^ y, 63);
        a = w;
        b = x;
        c = y;
        d = z;
    }

    // The memory is one lane of blocks after another, each cut into four slices; what a lane has in a slice is a segment.
    private readonly record struct Shape(Argon2Kind Kind, int Lanes, int SegmentLength, int Passes)
    {
        public int LaneLength => Slices * SegmentLength;

        public int Blocks => Lanes * LaneLength;
    }
}
