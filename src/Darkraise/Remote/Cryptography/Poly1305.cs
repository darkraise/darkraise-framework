using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.Arm;
using System.Runtime.Intrinsics.X86;
using System.Security.Cryptography;

namespace Darkraise.Remote.Cryptography;

// The Poly1305 one-time authenticator (RFC 8439 section 2.5): Init, any number of Updates, then Finish, which clears the
// key, because a key serves one message.
// The accumulator h and the multiplier r are kept in five limbs of 26 bits, so that the five products of a column add up in
// 64 bits and are carried once per block. Carry leaves every limb below 2^26 but h1, which stays below 2^26 + 2^10; the
// bounds in the comments below start from there.
// No branch and no index depends on the key, the accumulator or the message.
internal struct Poly1305
{
    internal const int KeySize = 32;
    internal const int BlockSize = 16;
    internal const int TagSize = 16;

    private const int LimbBits = 26;
    private const uint LimbMask = (1U << LimbBits) - 1;

    // The bit at 2^128 that a whole block is given, in the top limb.
    private const uint HighBit = 1U << (128 - (4 * LimbBits));

    // Where the vector path has made up for the square of r that it computes first.
    private const int VectorThreshold = 6 * BlockSize;

    private uint _r0;
    private uint _r1;
    private uint _r2;
    private uint _r3;
    private uint _r4;
    private uint _h0;
    private uint _h1;
    private uint _h2;
    private uint _h3;
    private uint _h4;
    private uint _pad0;
    private uint _pad1;
    private uint _pad2;
    private uint _pad3;
    private PendingBlock _pending;
    private int _pendingCount;

    internal void Init(ReadOnlySpan<byte> key)
    {
        if (key.Length != KeySize)
        {
            throw new ArgumentException("A Poly1305 key has 32 bytes.", nameof(key));
        }

        // The masks clamp r while it is split.
        _r0 = BinaryPrimitives.ReadUInt32LittleEndian(key) & 0x3ffffff;
        _r1 = (BinaryPrimitives.ReadUInt32LittleEndian(key[3..]) >> 2) & 0x3ffff03;
        _r2 = (BinaryPrimitives.ReadUInt32LittleEndian(key[6..]) >> 4) & 0x3ffc0ff;
        _r3 = (BinaryPrimitives.ReadUInt32LittleEndian(key[9..]) >> 6) & 0x3f03fff;
        _r4 = (BinaryPrimitives.ReadUInt32LittleEndian(key[12..]) >> 8) & 0x00fffff;
        _h0 = 0;
        _h1 = 0;
        _h2 = 0;
        _h3 = 0;
        _h4 = 0;
        _pad0 = BinaryPrimitives.ReadUInt32LittleEndian(key[16..]);
        _pad1 = BinaryPrimitives.ReadUInt32LittleEndian(key[20..]);
        _pad2 = BinaryPrimitives.ReadUInt32LittleEndian(key[24..]);
        _pad3 = BinaryPrimitives.ReadUInt32LittleEndian(key[28..]);
        _pendingCount = 0;
    }

    internal void Update(ReadOnlySpan<byte> data)
    {
        Span<byte> pending = _pending;
        if (_pendingCount > 0)
        {
            int taken = Math.Min(BlockSize - _pendingCount, data.Length);
            data[..taken].CopyTo(pending[_pendingCount..]);
            _pendingCount += taken;
            if (_pendingCount < BlockSize)
            {
                return;
            }

            BlocksScalar(pending);
            data = data[taken..];
        }

        int whole = data.Length & ~(BlockSize - 1);
        Blocks(data[..whole]);
        data[whole..].CopyTo(pending);
        _pendingCount = data.Length - whole;
    }

    internal void Finish(Span<byte> tag)
    {
        if (tag.Length != TagSize)
        {
            throw new ArgumentException("A Poly1305 tag has 16 bytes.", nameof(tag));
        }

        if (_pendingCount > 0)
        {
            // A short last block ends in a byte of 1 and zeros, and has no bit at 2^128.
            Span<byte> pending = _pending;
            pending[_pendingCount] = 1;
            pending[(_pendingCount + 1)..].Clear();
            Absorb(pending, 0);
        }

        uint h0 = _h0,
            h1 = _h1,
            h2 = _h2,
            h3 = _h3,
            h4 = _h4;

        // The carry left in h1 goes all the way round. It comes back to h1 only when h2, h3 and h4 were full, and then h1
        // had just overflowed and has room for it.
        uint carry = h1 >> LimbBits;
        h1 &= LimbMask;
        h2 += carry;
        carry = h2 >> LimbBits;
        h2 &= LimbMask;
        h3 += carry;
        carry = h3 >> LimbBits;
        h3 &= LimbMask;
        h4 += carry;
        carry = h4 >> LimbBits;
        h4 &= LimbMask;
        h0 += carry * 5;
        carry = h0 >> LimbBits;
        h0 &= LimbMask;
        h1 += carry;

        // h is below 2^130 now, so it holds p = 2^130 - 5 at most once. g = h + 5 - 2^130 is h - p, and its top limb is
        // negative when h was below p.
        uint g0 = h0 + 5;
        carry = g0 >> LimbBits;
        g0 &= LimbMask;
        uint g1 = h1 + carry;
        carry = g1 >> LimbBits;
        g1 &= LimbMask;
        uint g2 = h2 + carry;
        carry = g2 >> LimbBits;
        g2 &= LimbMask;
        uint g3 = h3 + carry;
        carry = g3 >> LimbBits;
        g3 &= LimbMask;
        uint g4 = h4 + carry - (1U << LimbBits);

        uint keep = 0 - (g4 >> 31);
        h0 = (h0 & keep) | (g0 & ~keep);
        h1 = (h1 & keep) | (g1 & ~keep);
        h2 = (h2 & keep) | (g2 & ~keep);
        h3 = (h3 & keep) | (g3 & ~keep);
        h4 = (h4 & keep) | (g4 & ~keep);

        // The tag is h plus the pad modulo 2^128, in 32-bit words.
        ulong sum = (ulong)(h0 | (h1 << 26)) + _pad0;
        BinaryPrimitives.WriteUInt32LittleEndian(tag, (uint)sum);
        sum = (ulong)((h1 >> 6) | (h2 << 20)) + _pad1 + (sum >> 32);
        BinaryPrimitives.WriteUInt32LittleEndian(tag[4..], (uint)sum);
        sum = (ulong)((h2 >> 12) | (h3 << 14)) + _pad2 + (sum >> 32);
        BinaryPrimitives.WriteUInt32LittleEndian(tag[8..], (uint)sum);
        sum = (ulong)((h3 >> 18) | (h4 << 8)) + _pad3 + (sum >> 32);
        BinaryPrimitives.WriteUInt32LittleEndian(tag[12..], (uint)sum);

        CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(new Span<Poly1305>(ref this)));
    }

    // Takes a whole number of blocks. Update is the way in for a message of any length.
    internal void Blocks(ReadOnlySpan<byte> blocks)
    {
        if (KernelAcceleration.Width != KernelWidth.Scalar && blocks.Length >= VectorThreshold)
        {
            BlocksV128(blocks);
        }
        else
        {
            BlocksScalar(blocks);
        }
    }

    internal void BlocksScalar(ReadOnlySpan<byte> blocks)
    {
        Check(blocks);
        Absorb(blocks, HighBit);
    }

    // Two blocks at a time, one in each lane. The first lane starts from the accumulator, and both are multiplied by the
    // square of r per pair; the last time the first lane is owed the square and the second r itself, and then their sum is
    // the accumulator. A block left over takes the scalar path.
    internal void BlocksV128(ReadOnlySpan<byte> blocks)
    {
        const int PairSize = 2 * BlockSize;
        Check(blocks);
        ReadOnlySpan<byte> pairs = blocks[..(blocks.Length & ~(PairSize - 1))];
        if (!pairs.IsEmpty)
        {
            uint q0 = _r0,
                q1 = _r1,
                q2 = _r2,
                q3 = _r3,
                q4 = _r4;
            MultiplyScalar(ref q0, ref q1, ref q2, ref q3, ref q4, _r0, _r1, _r2, _r3, _r4);
            Vector128<ulong> m0 = Vector128.Create((ulong)q0);
            Vector128<ulong> m1 = Vector128.Create((ulong)q1);
            Vector128<ulong> m2 = Vector128.Create((ulong)q2);
            Vector128<ulong> m3 = Vector128.Create((ulong)q3);
            Vector128<ulong> m4 = Vector128.Create((ulong)q4);
            Vector128<ulong> f1 = Vector128.Create((ulong)q1 * 5);
            Vector128<ulong> f2 = Vector128.Create((ulong)q2 * 5);
            Vector128<ulong> f3 = Vector128.Create((ulong)q3 * 5);
            Vector128<ulong> f4 = Vector128.Create((ulong)q4 * 5);
            Vector128<ulong> h0 = Vector128.Create(_h0, 0UL);
            Vector128<ulong> h1 = Vector128.Create(_h1, 0UL);
            Vector128<ulong> h2 = Vector128.Create(_h2, 0UL);
            Vector128<ulong> h3 = Vector128.Create(_h3, 0UL);
            Vector128<ulong> h4 = Vector128.Create(_h4, 0UL);
            Vector128<ulong> mask = Vector128.Create((ulong)LimbMask);
            Vector128<ulong> highBit = Vector128.Create((ulong)HighBit);
            Vector128<ulong> d0,
                d1,
                d2,
                d3,
                d4;
            while (true)
            {
                Vector128<ulong> low = Vector128.Create(
                    BinaryPrimitives.ReadUInt64LittleEndian(pairs),
                    BinaryPrimitives.ReadUInt64LittleEndian(pairs[BlockSize..])
                );
                Vector128<ulong> high = Vector128.Create(
                    BinaryPrimitives.ReadUInt64LittleEndian(pairs[8..]),
                    BinaryPrimitives.ReadUInt64LittleEndian(pairs[(BlockSize + 8)..])
                );
                h0 += low & mask;
                h1 += (low >>> 26) & mask;
                h2 += ((low >>> 52) | (high << 12)) & mask;
                h3 += (high >>> 14) & mask;
                h4 += (high >>> 40) | highBit;

                pairs = pairs[PairSize..];
                bool last = pairs.IsEmpty;
                if (last)
                {
                    m0 = Vector128.Create(q0, (ulong)_r0);
                    m1 = Vector128.Create(q1, (ulong)_r1);
                    m2 = Vector128.Create(q2, (ulong)_r2);
                    m3 = Vector128.Create(q3, (ulong)_r3);
                    m4 = Vector128.Create(q4, (ulong)_r4);
                    f1 = Vector128.Create((ulong)q1 * 5, (ulong)_r1 * 5);
                    f2 = Vector128.Create((ulong)q2 * 5, (ulong)_r2 * 5);
                    f3 = Vector128.Create((ulong)q3 * 5, (ulong)_r3 * 5);
                    f4 = Vector128.Create((ulong)q4 * 5, (ulong)_r4 * 5);
                }

                // A limb of h is below 2^27 + 2^10 here, one of r or its square below 2^26 + 2^10 and a multiplier below 2^29,
                // so Multiply gets nothing above 32 bits, and a sum of five products, at most four of them times 5, is below
                // 2^58.
                d0 = Multiply(h0, m0) + Multiply(h1, f4) + Multiply(h2, f3) + Multiply(h3, f2) + Multiply(h4, f1);
                d1 = Multiply(h0, m1) + Multiply(h1, m0) + Multiply(h2, f4) + Multiply(h3, f3) + Multiply(h4, f2);
                d2 = Multiply(h0, m2) + Multiply(h1, m1) + Multiply(h2, m0) + Multiply(h3, f4) + Multiply(h4, f3);
                d3 = Multiply(h0, m3) + Multiply(h1, m2) + Multiply(h2, m1) + Multiply(h3, m0) + Multiply(h4, f4);
                d4 = Multiply(h0, m4) + Multiply(h1, m3) + Multiply(h2, m2) + Multiply(h3, m1) + Multiply(h4, m0);
                if (last)
                {
                    break;
                }

                d1 += d0 >>> LimbBits;
                d2 += d1 >>> LimbBits;
                d3 += d2 >>> LimbBits;
                d4 += d3 >>> LimbBits;
                Vector128<ulong> top = d4 >>> LimbBits;
                Vector128<ulong> wrapped = (d0 & mask) + top + (top << 2);
                h0 = wrapped & mask;
                h1 = (d1 & mask) + (wrapped >>> LimbBits);
                h2 = d2 & mask;
                h3 = d3 & mask;
                h4 = d4 & mask;
            }

            Carry(
                Vector128.Sum(d0),
                Vector128.Sum(d1),
                Vector128.Sum(d2),
                Vector128.Sum(d3),
                Vector128.Sum(d4),
                out _h0,
                out _h1,
                out _h2,
                out _h3,
                out _h4
            );
            blocks = blocks[(blocks.Length & ~(PairSize - 1))..];
        }

        BlocksScalar(blocks);
    }

    private static void Check(ReadOnlySpan<byte> blocks)
    {
        if (blocks.Length % BlockSize != 0)
        {
            throw new ArgumentException("Poly1305 takes whole blocks of 16 bytes here.", nameof(blocks));
        }
    }

    private void Absorb(ReadOnlySpan<byte> blocks, uint highBit)
    {
        uint r0 = _r0,
            r1 = _r1,
            r2 = _r2,
            r3 = _r3,
            r4 = _r4;
        uint h0 = _h0,
            h1 = _h1,
            h2 = _h2,
            h3 = _h3,
            h4 = _h4;
        while (blocks.Length >= BlockSize)
        {
            ulong low = BinaryPrimitives.ReadUInt64LittleEndian(blocks);
            ulong high = BinaryPrimitives.ReadUInt64LittleEndian(blocks[8..]);
            h0 += (uint)low & LimbMask;
            h1 += (uint)(low >> 26) & LimbMask;
            h2 += (uint)((low >> 52) | (high << 12)) & LimbMask;
            h3 += (uint)(high >> 14) & LimbMask;
            h4 += (uint)(high >> 40) | highBit;
            MultiplyScalar(ref h0, ref h1, ref h2, ref h3, ref h4, r0, r1, r2, r3, r4);
            blocks = blocks[BlockSize..];
        }

        _h0 = h0;
        _h1 = h1;
        _h2 = h2;
        _h3 = h3;
        _h4 = h4;
    }

    // h times r. 2^130 is 5 modulo p, so what a product has at limb 5 and above comes back at limb 0 times 5. The limbs of h
    // are below 2^28 and those of r below 2^26, which keeps a sum of five products below 2^59.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void MultiplyScalar(
        ref uint h0,
        ref uint h1,
        ref uint h2,
        ref uint h3,
        ref uint h4,
        uint r0,
        uint r1,
        uint r2,
        uint r3,
        uint r4
    )
    {
        uint f1 = r1 * 5,
            f2 = r2 * 5,
            f3 = r3 * 5,
            f4 = r4 * 5;
        ulong d0 = ((ulong)h0 * r0) + ((ulong)h1 * f4) + ((ulong)h2 * f3) + ((ulong)h3 * f2) + ((ulong)h4 * f1);
        ulong d1 = ((ulong)h0 * r1) + ((ulong)h1 * r0) + ((ulong)h2 * f4) + ((ulong)h3 * f3) + ((ulong)h4 * f2);
        ulong d2 = ((ulong)h0 * r2) + ((ulong)h1 * r1) + ((ulong)h2 * r0) + ((ulong)h3 * f4) + ((ulong)h4 * f3);
        ulong d3 = ((ulong)h0 * r3) + ((ulong)h1 * r2) + ((ulong)h2 * r1) + ((ulong)h3 * r0) + ((ulong)h4 * f4);
        ulong d4 = ((ulong)h0 * r4) + ((ulong)h1 * r3) + ((ulong)h2 * r2) + ((ulong)h3 * r1) + ((ulong)h4 * r0);
        Carry(d0, d1, d2, d3, d4, out h0, out h1, out h2, out h3, out h4);
    }

    // Five sums below 2^59 as limbs, the carry out of the top one folded into the lowest.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Carry(
        ulong d0,
        ulong d1,
        ulong d2,
        ulong d3,
        ulong d4,
        out uint h0,
        out uint h1,
        out uint h2,
        out uint h3,
        out uint h4
    )
    {
        d1 += d0 >> LimbBits;
        d2 += d1 >> LimbBits;
        d3 += d2 >> LimbBits;
        d4 += d3 >> LimbBits;
        ulong wrapped = ((uint)d0 & LimbMask) + ((d4 >> LimbBits) * 5);
        h0 = (uint)wrapped & LimbMask;
        h1 = ((uint)d1 & LimbMask) + (uint)(wrapped >> LimbBits);
        h2 = (uint)d2 & LimbMask;
        h3 = (uint)d3 & LimbMask;
        h4 = (uint)d4 & LimbMask;
    }

    // The products of the low 32 bits of each lane; the high ones are zero. The portable operator multiplies 64-bit lanes,
    // for which x64 has no instruction below AVX-512 and Arm none, and makes this path slower than the scalar one.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<ulong> Multiply(Vector128<ulong> left, Vector128<ulong> right)
    {
        if (Sse2.IsSupported)
        {
            return Sse2.Multiply(left.AsUInt32(), right.AsUInt32());
        }

        if (AdvSimd.IsSupported)
        {
            return AdvSimd.MultiplyWideningLower(AdvSimd.ExtractNarrowingLower(left), AdvSimd.ExtractNarrowingLower(right));
        }

        return left * right;
    }

    [InlineArray(BlockSize)]
    private struct PendingBlock
    {
        private byte _first;
    }
}
