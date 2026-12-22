using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace Darkraise.Remote.Cryptography;

// The functions of FIPS 202 that ML-KEM is built on. They are written here because macOS offers none of them and OpenSSL
// before 3.3 cannot read SHAKE in pieces, so one code path serves every system. No branch and no index depends on the
// data, only on its length, and nothing is allocated.
internal static class Keccak
{
    public const int Sha3_256Size = 32;
    public const int Sha3_512Size = 64;

    // The bytes a function absorbs or yields between two permutations: the 200 of the state less twice the number in its
    // name, counted in bytes.
    public const int Shake128Rate = 168;
    private const int Shake256Rate = 136;
    private const int Sha3_256Rate = 136;
    private const int Sha3_512Rate = 72;

    // The bits a function appends to its message (01 for SHA-3, 1111 for SHAKE) and the first one of the padding, low bit
    // first.
    private const byte Sha3Suffix = 0x06;
    private const byte ShakeSuffix = 0x1F;

    private const int LaneCount = 25;
    private const int LaneSize = sizeof(ulong);

    // Iota's constants, one for each of the 24 rounds.
    private static ReadOnlySpan<ulong> RoundConstants =>
        [
            0x0000000000000001,
            0x0000000000008082,
            0x800000000000808A,
            0x8000000080008000,
            0x000000000000808B,
            0x0000000080000001,
            0x8000000080008081,
            0x8000000000008009,
            0x000000000000008A,
            0x0000000000000088,
            0x0000000080008009,
            0x000000008000000A,
            0x000000008000808B,
            0x800000000000008B,
            0x8000000000008089,
            0x8000000000008003,
            0x8000000000008002,
            0x8000000000000080,
            0x000000000000800A,
            0x800000008000000A,
            0x8000000080008081,
            0x8000000000008080,
            0x0000000080000001,
            0x8000000080008008,
        ];

    public static void Sha3_256(ReadOnlySpan<byte> message, Span<byte> hash)
    {
        RequireLength(hash, Sha3_256Size);
        Hash(message, hash, Sha3_256Rate, Sha3Suffix);
    }

    public static void Sha3_512(ReadOnlySpan<byte> message, Span<byte> hash)
    {
        RequireLength(hash, Sha3_512Size);
        Hash(message, hash, Sha3_512Rate, Sha3Suffix);
    }

    // The output may have any length.
    public static void Shake256(ReadOnlySpan<byte> message, Span<byte> output) =>
        Hash(message, output, Shake256Rate, ShakeSuffix);

    // Absorbs the message, and leaves the output to be read for as long as the caller needs it. The message is public: the
    // reader is returned by value, and Clear does not reach the copy that leaves behind.
    public static Reader Shake128(ReadOnlySpan<byte> message) => new(message, Shake128Rate, ShakeSuffix);

    private static void Hash(ReadOnlySpan<byte> message, Span<byte> output, int rate, byte suffix)
    {
        var reader = new Reader(message, rate, suffix);
        reader.Read(output);
        reader.Clear();
    }

    private static void RequireLength(Span<byte> hash, int length)
    {
        if (hash.Length != length)
        {
            throw new ArgumentException($"The hash takes {length} bytes.", nameof(hash));
        }
    }

    // Keccak-f[1600].
    private static void Permute(Span<ulong> state)
    {
        Span<ulong> next = stackalloc ulong[LaneCount];
        ReadOnlySpan<ulong> constants = RoundConstants;
        for (int round = 0; round < constants.Length; round += 2)
        {
            Round(state, next, constants[round]);
            Round(next, state, constants[round + 1]);
        }

        // A round can be undone, so the state after one tells the message as well as the message itself.
        CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(next));
    }

    // One round from a to e. Lane (x, y) of FIPS 202 is element x + 5y. Theta adds the parities of two columns to each lane;
    // rho rotates the lanes and pi moves them, so each group of five below collects one row of the result; chi combines the
    // row, and iota adds the round's constant to the first lane.
    private static void Round(ReadOnlySpan<ulong> a, Span<ulong> e, ulong constant)
    {
        // The compiler drops the bounds check of every constant index below once it knows the length.
        a = a[..LaneCount];
        e = e[..LaneCount];

        ulong c0 = a[0] ^ a[5] ^ a[10] ^ a[15] ^ a[20];
        ulong c1 = a[1] ^ a[6] ^ a[11] ^ a[16] ^ a[21];
        ulong c2 = a[2] ^ a[7] ^ a[12] ^ a[17] ^ a[22];
        ulong c3 = a[3] ^ a[8] ^ a[13] ^ a[18] ^ a[23];
        ulong c4 = a[4] ^ a[9] ^ a[14] ^ a[19] ^ a[24];
        ulong d0 = c4 ^ BitOperations.RotateLeft(c1, 1);
        ulong d1 = c0 ^ BitOperations.RotateLeft(c2, 1);
        ulong d2 = c1 ^ BitOperations.RotateLeft(c3, 1);
        ulong d3 = c2 ^ BitOperations.RotateLeft(c4, 1);
        ulong d4 = c3 ^ BitOperations.RotateLeft(c0, 1);

        ulong b0 = a[0] ^ d0;
        ulong b1 = BitOperations.RotateLeft(a[6] ^ d1, 44);
        ulong b2 = BitOperations.RotateLeft(a[12] ^ d2, 43);
        ulong b3 = BitOperations.RotateLeft(a[18] ^ d3, 21);
        ulong b4 = BitOperations.RotateLeft(a[24] ^ d4, 14);
        e[0] = b0 ^ (~b1 & b2) ^ constant;
        e[1] = b1 ^ (~b2 & b3);
        e[2] = b2 ^ (~b3 & b4);
        e[3] = b3 ^ (~b4 & b0);
        e[4] = b4 ^ (~b0 & b1);

        b0 = BitOperations.RotateLeft(a[3] ^ d3, 28);
        b1 = BitOperations.RotateLeft(a[9] ^ d4, 20);
        b2 = BitOperations.RotateLeft(a[10] ^ d0, 3);
        b3 = BitOperations.RotateLeft(a[16] ^ d1, 45);
        b4 = BitOperations.RotateLeft(a[22] ^ d2, 61);
        e[5] = b0 ^ (~b1 & b2);
        e[6] = b1 ^ (~b2 & b3);
        e[7] = b2 ^ (~b3 & b4);
        e[8] = b3 ^ (~b4 & b0);
        e[9] = b4 ^ (~b0 & b1);

        b0 = BitOperations.RotateLeft(a[1] ^ d1, 1);
        b1 = BitOperations.RotateLeft(a[7] ^ d2, 6);
        b2 = BitOperations.RotateLeft(a[13] ^ d3, 25);
        b3 = BitOperations.RotateLeft(a[19] ^ d4, 8);
        b4 = BitOperations.RotateLeft(a[20] ^ d0, 18);
        e[10] = b0 ^ (~b1 & b2);
        e[11] = b1 ^ (~b2 & b3);
        e[12] = b2 ^ (~b3 & b4);
        e[13] = b3 ^ (~b4 & b0);
        e[14] = b4 ^ (~b0 & b1);

        b0 = BitOperations.RotateLeft(a[4] ^ d4, 27);
        b1 = BitOperations.RotateLeft(a[5] ^ d0, 36);
        b2 = BitOperations.RotateLeft(a[11] ^ d1, 10);
        b3 = BitOperations.RotateLeft(a[17] ^ d2, 15);
        b4 = BitOperations.RotateLeft(a[23] ^ d3, 56);
        e[15] = b0 ^ (~b1 & b2);
        e[16] = b1 ^ (~b2 & b3);
        e[17] = b2 ^ (~b3 & b4);
        e[18] = b3 ^ (~b4 & b0);
        e[19] = b4 ^ (~b0 & b1);

        b0 = BitOperations.RotateLeft(a[2] ^ d2, 62);
        b1 = BitOperations.RotateLeft(a[8] ^ d3, 55);
        b2 = BitOperations.RotateLeft(a[14] ^ d4, 39);
        b3 = BitOperations.RotateLeft(a[15] ^ d0, 41);
        b4 = BitOperations.RotateLeft(a[21] ^ d1, 2);
        e[20] = b0 ^ (~b1 & b2);
        e[21] = b1 ^ (~b2 & b3);
        e[22] = b2 ^ (~b3 & b4);
        e[23] = b3 ^ (~b4 & b0);
        e[24] = b4 ^ (~b0 & b1);
    }

    // One absorbed message, whose output is read in pieces of any length. It is a value, so that it costs no allocation:
    // a copy of it reads the same bytes again.
    internal ref struct Reader
    {
        private readonly int _rate;
        private Lanes _state;

        // Where the next byte lies in the state. At the rate the state has nothing left, and the next byte comes after
        // another permutation.
        private int _position;

        internal Reader(ReadOnlySpan<byte> message, int rate, byte suffix)
        {
            _rate = rate;
            _position = rate;
            Span<ulong> state = _state;
            while (message.Length >= rate)
            {
                Add(state, message[..rate]);
                Permute(state);
                message = message[rate..];
            }

            // The last block holds the rest of the message, the suffix, and the padding's closing one as its last bit.
            Add(state, message);
            state[message.Length / LaneSize] ^= (ulong)suffix << (8 * (message.Length % LaneSize));
            state[(rate / LaneSize) - 1] ^= 1UL << 63;
        }

        public void Read(Span<byte> output)
        {
            Span<ulong> state = _state;
            while (!output.IsEmpty)
            {
                if (_position == _rate)
                {
                    Permute(state);
                    _position = 0;
                }

                // A whole lane where the position and the space left allow it, else one byte.
                ulong lane = state[_position / LaneSize];
                int used = _position % LaneSize;
                if (used == 0 && output.Length >= LaneSize)
                {
                    BinaryPrimitives.WriteUInt64LittleEndian(output, lane);
                    output = output[LaneSize..];
                    _position += LaneSize;
                }
                else
                {
                    output[0] = (byte)(lane >> (8 * used));
                    output = output[1..];
                    _position++;
                }
            }
        }

        // For a secret message, which the state tells.
        public void Clear()
        {
            Span<ulong> state = _state;
            CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(state));
        }

        // Adds up to one block of the message to the state, from the first lane on.
        private static void Add(Span<ulong> state, ReadOnlySpan<byte> bytes)
        {
            int lane = 0;
            while (bytes.Length >= LaneSize)
            {
                state[lane++] ^= BinaryPrimitives.ReadUInt64LittleEndian(bytes);
                bytes = bytes[LaneSize..];
            }

            for (int i = 0; i < bytes.Length; i++)
            {
                state[lane] ^= (ulong)bytes[i] << (8 * i);
            }
        }

        [InlineArray(LaneCount)]
        private struct Lanes
        {
            private ulong _element;
        }
    }
}
