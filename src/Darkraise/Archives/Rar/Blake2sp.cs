using System.Buffers.Binary;
using System.Numerics;
using Darkraise.Archives.Reading;

namespace Darkraise.Archives.Rar;

/// <summary>BLAKE2sp (RFC 7693 and the paper of BLAKE2): eight BLAKE2s next to each other, and one over their results.</summary>
internal sealed class Blake2sp : Checksum
{
    private const int Lanes = 8;
    private const int Block = 64;

    private static readonly uint[] s_start =
    [
        0x6A09E667,
        0xBB67AE85,
        0x3C6EF372,
        0xA54FF53A,
        0x510E527F,
        0x9B05688C,
        0x1F83D9AB,
        0x5BE0CD19,
    ];

    private static ReadOnlySpan<byte> Order =>
        [
            0,
            1,
            2,
            3,
            4,
            5,
            6,
            7,
            8,
            9,
            10,
            11,
            12,
            13,
            14,
            15,
            14,
            10,
            4,
            8,
            9,
            15,
            13,
            6,
            1,
            12,
            0,
            2,
            11,
            7,
            5,
            3,
            11,
            8,
            12,
            0,
            5,
            2,
            15,
            13,
            10,
            14,
            3,
            6,
            7,
            1,
            9,
            4,
            7,
            9,
            3,
            1,
            13,
            12,
            11,
            14,
            2,
            6,
            5,
            10,
            4,
            0,
            15,
            8,
            9,
            0,
            5,
            7,
            2,
            4,
            10,
            15,
            14,
            1,
            11,
            12,
            6,
            8,
            3,
            13,
            2,
            12,
            6,
            10,
            0,
            11,
            8,
            3,
            4,
            13,
            7,
            5,
            15,
            14,
            1,
            9,
            12,
            5,
            1,
            15,
            14,
            13,
            4,
            10,
            0,
            7,
            6,
            3,
            9,
            2,
            8,
            11,
            13,
            11,
            7,
            14,
            12,
            1,
            3,
            9,
            5,
            0,
            15,
            4,
            8,
            6,
            2,
            10,
            6,
            15,
            14,
            9,
            11,
            3,
            0,
            8,
            12,
            2,
            13,
            7,
            1,
            4,
            10,
            5,
            10,
            2,
            8,
            4,
            7,
            6,
            1,
            5,
            15,
            11,
            9,
            14,
            3,
            12,
            13,
            0,
        ];

    private readonly byte[] _expected;
    private readonly Lane[] _lanes = new Lane[Lanes];
    private int _lane;

    internal Blake2sp(byte[] expected)
    {
        _expected = expected;
        for (int i = 0; i < Lanes; i++)
            _lanes[i] = new Lane((uint)i, isRoot: false, isLast: i == Lanes - 1);
    }

    internal override void Append(ReadOnlySpan<byte> data)
    {
        while (!data.IsEmpty)
        {
            Lane lane = _lanes[_lane];
            int count = Math.Min(data.Length, Block - lane.InStripe);
            lane.Append(data[..count]);
            lane.InStripe += count;
            data = data[count..];
            if (lane.InStripe < Block)
                continue;
            lane.InStripe = 0;
            _lane = (_lane + 1) % Lanes;
        }
    }

    internal override bool Matches()
    {
        var root = new Lane(0, isRoot: true, isLast: true);
        foreach (Lane lane in _lanes)
            root.Append(lane.Finish());
        return root.Finish().AsSpan().SequenceEqual(_expected);
    }

    private sealed class Lane
    {
        private readonly uint[] _state = [.. s_start];
        private readonly byte[] _buffer = new byte[Block];
        private readonly bool _isLast;
        private int _count;
        private ulong _total;

        internal Lane(uint index, bool isRoot, bool isLast)
        {
            _isLast = isLast;
            // A digest of 32 bytes, 8 lanes, a depth of 2; the place in the tree; inner digests of 32 bytes.
            _state[0] ^= 32 | (Lanes << 16) | (2 << 24);
            _state[2] ^= index;
            _state[3] ^= (isRoot ? 1U << 16 : 0) | (32U << 24);
        }

        internal int InStripe { get; set; }

        internal void Append(ReadOnlySpan<byte> data)
        {
            while (!data.IsEmpty)
            {
                // The last block is only known when no other follows.
                if (_count == Block)
                {
                    _total += Block;
                    Compress(0, 0);
                    _count = 0;
                }

                int count = Math.Min(data.Length, Block - _count);
                data[..count].CopyTo(_buffer.AsSpan(_count));
                _count += count;
                data = data[count..];
            }
        }

        internal byte[] Finish()
        {
            _total += (uint)_count;
            _buffer.AsSpan(_count).Clear();
            Compress(uint.MaxValue, _isLast ? uint.MaxValue : 0);
            byte[] digest = new byte[32];
            for (int i = 0; i < 8; i++)
                BinaryPrimitives.WriteUInt32LittleEndian(digest.AsSpan(4 * i), _state[i]);
            return digest;
        }

        private void Compress(uint last, uint lastLane)
        {
            Span<uint> words = stackalloc uint[16],
                v = stackalloc uint[16];
            for (int i = 0; i < 16; i++)
                words[i] = BinaryPrimitives.ReadUInt32LittleEndian(_buffer.AsSpan(4 * i));
            _state.CopyTo(v);
            s_start.CopyTo(v[8..]);
            v[12] ^= (uint)_total;
            v[13] ^= (uint)(_total >> 32);
            v[14] ^= last;
            v[15] ^= lastLane;
            for (int round = 0; round < 10; round++)
            {
                ReadOnlySpan<byte> order = Order.Slice(round * 16, 16);
                for (int i = 0; i < 8; i++)
                {
                    int turn = i < 4 ? 0 : 1;
                    ref uint a = ref v[i & 3],
                        b = ref v[4 + ((i + turn) & 3)],
                        c = ref v[8 + ((i + (2 * turn)) & 3)],
                        d = ref v[12 + ((i + (3 * turn)) & 3)];
                    a += b + words[order[2 * i]];
                    d = BitOperations.RotateRight(d ^ a, 16);
                    c += d;
                    b = BitOperations.RotateRight(b ^ c, 12);
                    a += b + words[order[(2 * i) + 1]];
                    d = BitOperations.RotateRight(d ^ a, 8);
                    c += d;
                    b = BitOperations.RotateRight(b ^ c, 7);
                }
            }

            for (int i = 0; i < 8; i++)
                _state[i] ^= v[i] ^ v[i + 8];
        }
    }
}
