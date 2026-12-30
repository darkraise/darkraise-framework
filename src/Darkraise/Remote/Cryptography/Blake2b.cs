using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace Darkraise.Remote.Cryptography;

// BLAKE2b (RFC 7693) without a key, the hash Argon2 is built on: Hash for a message at hand, or Init, any number of
// Updates and one Finish. No branch and no index depends on the data, only on its length, and nothing is allocated.
internal struct Blake2b
{
    public const int BlockSize = 128;
    public const int MaxDigestSize = 64;

    private const int StateWords = 8;
    private const int BlockWords = 16;
    private const int Rounds = 12;

    private State _state;
    private Block _pending;
    private int _pendingCount;
    private int _digestSize;

    // The message bytes compressed so far. The specification counts them in 128 bits, of which no message reaches the
    // upper half.
    private ulong _count;

    // The first 64 fraction bits of the square roots of the first eight primes, as in SHA-512.
    private static ReadOnlySpan<ulong> InitializationVector =>
        [
            0x6A09E667F3BCC908,
            0xBB67AE8584CAA73B,
            0x3C6EF372FE94F82B,
            0xA54FF53A5F1D36F1,
            0x510E527FADE682D1,
            0x9B05688C2B3E6C1F,
            0x1F83D9ABFB41BD6B,
            0x5BE0CD19137E2179,
        ];

    // SIGMA: the order in which each round takes the words of the block. Rounds 10 and 11 start over.
    // csharpier-ignore
    private static ReadOnlySpan<byte> Schedule =>
    [
        0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15,
        14, 10, 4, 8, 9, 15, 13, 6, 1, 12, 0, 2, 11, 7, 5, 3,
        11, 8, 12, 0, 5, 2, 15, 13, 10, 14, 3, 6, 7, 1, 9, 4,
        7, 9, 3, 1, 13, 12, 11, 14, 2, 6, 5, 10, 4, 0, 15, 8,
        9, 0, 5, 7, 2, 4, 10, 15, 14, 1, 11, 12, 6, 8, 3, 13,
        2, 12, 6, 10, 0, 11, 8, 3, 4, 13, 7, 5, 15, 14, 1, 9,
        12, 5, 1, 15, 14, 13, 4, 10, 0, 7, 6, 3, 9, 2, 8, 11,
        13, 11, 7, 14, 12, 1, 3, 9, 5, 0, 15, 4, 8, 6, 2, 10,
        6, 15, 14, 9, 11, 3, 0, 8, 12, 2, 13, 7, 1, 4, 10, 5,
        10, 2, 8, 4, 7, 6, 1, 5, 15, 11, 9, 14, 3, 12, 13, 0,
    ];

    // The digest has the size of its span, from 1 to 64 bytes, and may overwrite the message.
    public static void Hash(ReadOnlySpan<byte> message, Span<byte> digest)
    {
        Blake2b hash = default;
        hash.Init(digest.Length);
        hash.Update(message);
        hash.Finish(digest);
    }

    public void Init(int digestSize)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(digestSize, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(digestSize, MaxDigestSize);
        this = default;
        _digestSize = digestSize;
        Span<ulong> state = _state;
        InitializationVector.CopyTo(state);

        // The parameter block: the digest's size, no key, and one for both the fan-out and the depth of a tree hash.
        state[0] ^= 0x01010000 ^ (uint)digestSize;
    }

    public void Update(ReadOnlySpan<byte> message)
    {
        Span<byte> pending = _pending;
        while (!message.IsEmpty)
        {
            // The last block is compressed differently, so a full one waits here until more of the message comes.
            if (_pendingCount == BlockSize)
            {
                _count += BlockSize;
                Compress(_state, pending, _count, last: false);
                _pendingCount = 0;
            }

            int taken = Math.Min(BlockSize - _pendingCount, message.Length);
            message[..taken].CopyTo(pending[_pendingCount..]);
            _pendingCount += taken;
            message = message[taken..];
        }
    }

    // Writes the digest and clears everything the hash held.
    public void Finish(Span<byte> digest)
    {
        if (digest.Length != _digestSize)
        {
            throw new ArgumentException("The digest has the size given to Init.", nameof(digest));
        }

        Span<ulong> state = _state;
        Span<byte> pending = _pending;
        pending[_pendingCount..].Clear();
        _count += (uint)_pendingCount;
        Compress(state, pending, _count, last: true);

        for (int i = 0; i < StateWords; i++)
        {
            BinaryPrimitives.WriteUInt64LittleEndian(pending[(i * sizeof(ulong))..], state[i]);
        }

        pending[..digest.Length].CopyTo(digest);
        CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(new Span<Blake2b>(ref this)));
    }

    // The specification's function F. The count covers the message up to the end of this block. Internal for the
    // specification's self-test, half of whose hashes take a key.
    internal static void Compress(Span<ulong> state, ReadOnlySpan<byte> block, ulong count, bool last)
    {
        Span<ulong> v = stackalloc ulong[2 * StateWords];
        state[..StateWords].CopyTo(v);
        InitializationVector.CopyTo(v[StateWords..]);
        v[12] ^= count;
        if (last)
        {
            v[14] = ~v[14];
        }

        for (int round = 0; round < Rounds; round++)
        {
            ReadOnlySpan<byte> order = Schedule.Slice(round % 10 * BlockWords, BlockWords);
            Mix(ref v[0], ref v[4], ref v[8], ref v[12], Word(block, order[0]), Word(block, order[1]));
            Mix(ref v[1], ref v[5], ref v[9], ref v[13], Word(block, order[2]), Word(block, order[3]));
            Mix(ref v[2], ref v[6], ref v[10], ref v[14], Word(block, order[4]), Word(block, order[5]));
            Mix(ref v[3], ref v[7], ref v[11], ref v[15], Word(block, order[6]), Word(block, order[7]));

            Mix(ref v[0], ref v[5], ref v[10], ref v[15], Word(block, order[8]), Word(block, order[9]));
            Mix(ref v[1], ref v[6], ref v[11], ref v[12], Word(block, order[10]), Word(block, order[11]));
            Mix(ref v[2], ref v[7], ref v[8], ref v[13], Word(block, order[12]), Word(block, order[13]));
            Mix(ref v[3], ref v[4], ref v[9], ref v[14], Word(block, order[14]), Word(block, order[15]));
        }

        for (int i = 0; i < StateWords; i++)
        {
            state[i] ^= v[i] ^ v[i + StateWords];
        }

        CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(v));
    }

    private static ulong Word(ReadOnlySpan<byte> block, int index) =>
        BinaryPrimitives.ReadUInt64LittleEndian(block[(index * sizeof(ulong))..]);

    // The specification's function G. A call would pass the message words on the stack on Windows, where nothing clears them.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Mix(ref ulong a, ref ulong b, ref ulong c, ref ulong d, ulong x, ulong y)
    {
        a += b + x;
        d = BitOperations.RotateRight(d ^ a, 32);
        c += d;
        b = BitOperations.RotateRight(b ^ c, 24);
        a += b + y;
        d = BitOperations.RotateRight(d ^ a, 16);
        c += d;
        b = BitOperations.RotateRight(b ^ c, 63);
    }

    [InlineArray(StateWords)]
    private struct State
    {
        private ulong _first;
    }

    [InlineArray(BlockSize)]
    private struct Block
    {
        private byte _first;
    }
}
