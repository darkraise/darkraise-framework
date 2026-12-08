using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace RemoteCryptoSpike.Cipher;

/// <summary>
/// Poly1305 with the accumulator in five 26-bit limbs, two blocks per iteration in <see cref="Vector128{T}"/> of
/// 64-bit lanes: the even blocks run in lane 0 and the odd ones in lane 1, both multiplied by r squared, and the last
/// pair by r squared and r, after which the lanes are added. A single block takes the scalar path.
/// </summary>
internal struct Poly1305Vec : IPoly1305
{
    private const int BlockSize = 16;
    private const int PairSize = 2 * BlockSize;
    private const uint Mask = (1U << 26) - 1;

    private uint _r0;
    private uint _r1;
    private uint _r2;
    private uint _r3;
    private uint _r4;
    private uint _q0;
    private uint _q1;
    private uint _q2;
    private uint _q3;
    private uint _q4;
    private uint _h0;
    private uint _h1;
    private uint _h2;
    private uint _h3;
    private uint _h4;
    private uint _s0;
    private uint _s1;
    private uint _s2;
    private uint _s3;
    private Pending _pending;
    private int _pendingCount;

    public void Init(ReadOnlySpan<byte> key)
    {
        // r in 26-bit limbs, clamped as it is split.
        _r0 = BinaryPrimitives.ReadUInt32LittleEndian(key) & 0x3ffffff;
        _r1 = (BinaryPrimitives.ReadUInt32LittleEndian(key[3..]) >> 2) & 0x3ffff03;
        _r2 = (BinaryPrimitives.ReadUInt32LittleEndian(key[6..]) >> 4) & 0x3ffc0ff;
        _r3 = (BinaryPrimitives.ReadUInt32LittleEndian(key[9..]) >> 6) & 0x3f03fff;
        _r4 = (BinaryPrimitives.ReadUInt32LittleEndian(key[12..]) >> 8) & 0x00fffff;
        _s0 = BinaryPrimitives.ReadUInt32LittleEndian(key[16..]);
        _s1 = BinaryPrimitives.ReadUInt32LittleEndian(key[20..]);
        _s2 = BinaryPrimitives.ReadUInt32LittleEndian(key[24..]);
        _s3 = BinaryPrimitives.ReadUInt32LittleEndian(key[28..]);

        // q = r squared, by the scalar step with h = r.
        _h0 = _r0;
        _h1 = _r1;
        _h2 = _r2;
        _h3 = _r3;
        _h4 = _r4;
        MultiplyByR();
        _q0 = _h0;
        _q1 = _h1;
        _q2 = _h2;
        _q3 = _h3;
        _q4 = _h4;

        _h0 = 0;
        _h1 = 0;
        _h2 = 0;
        _h3 = 0;
        _h4 = 0;
        _pendingCount = 0;
    }

    public void Update(ReadOnlySpan<byte> data)
    {
        Span<byte> pending = _pending;
        if (_pendingCount > 0)
        {
            int take = Math.Min(BlockSize - _pendingCount, data.Length);
            data[..take].CopyTo(pending[_pendingCount..]);
            _pendingCount += take;
            data = data[take..];
            if (_pendingCount < BlockSize)
            {
                return;
            }

            Block(pending, 1U << 24);
            _pendingCount = 0;
        }

        int pairs = data.Length & ~(PairSize - 1);
        if (pairs > 0)
        {
            Pairs(data[..pairs]);
            data = data[pairs..];
        }

        if (data.Length >= BlockSize)
        {
            Block(data, 1U << 24);
            data = data[BlockSize..];
        }

        data.CopyTo(pending);
        _pendingCount = data.Length;
    }

    public void Finish(Span<byte> tag)
    {
        if (_pendingCount > 0)
        {
            // A short last block ends in a 1 byte and zeros, and gets no bit at 2^128.
            Span<byte> pending = _pending;
            pending[_pendingCount] = 1;
            pending[(_pendingCount + 1)..].Clear();
            Block(pending, 0);
        }

        uint h0 = _h0,
            h1 = _h1,
            h2 = _h2,
            h3 = _h3,
            h4 = _h4;

        // Carry h fully: every limb below 2^26 again, the top carry folded in as 5.
        uint carry = h1 >> 26;
        h1 &= Mask;
        h2 += carry;
        carry = h2 >> 26;
        h2 &= Mask;
        h3 += carry;
        carry = h3 >> 26;
        h3 &= Mask;
        h4 += carry;
        carry = h4 >> 26;
        h4 &= Mask;
        h0 += carry * 5;
        carry = h0 >> 26;
        h0 &= Mask;
        h1 += carry;

        // g = h + 5 - 2^130, which is h - p; its top limb wraps below zero when h was below p.
        uint g0 = h0 + 5;
        carry = g0 >> 26;
        g0 &= Mask;
        uint g1 = h1 + carry;
        carry = g1 >> 26;
        g1 &= Mask;
        uint g2 = h2 + carry;
        carry = g2 >> 26;
        g2 &= Mask;
        uint g3 = h3 + carry;
        carry = g3 >> 26;
        g3 &= Mask;
        uint g4 = h4 + carry - (1U << 26);

        uint keep = 0 - (g4 >> 31);
        h0 = (h0 & keep) | (g0 & ~keep);
        h1 = (h1 & keep) | (g1 & ~keep);
        h2 = (h2 & keep) | (g2 & ~keep);
        h3 = (h3 & keep) | (g3 & ~keep);
        h4 = (h4 & keep) | (g4 & ~keep);

        // h mod 2^128 in four 32-bit words, then tag = (h + s) mod 2^128.
        h0 |= h1 << 26;
        h1 = (h1 >> 6) | (h2 << 20);
        h2 = (h2 >> 12) | (h3 << 14);
        h3 = (h3 >> 18) | (h4 << 8);

        ulong sum = (ulong)h0 + _s0;
        BinaryPrimitives.WriteUInt32LittleEndian(tag, (uint)sum);
        sum = (ulong)h1 + _s1 + (sum >> 32);
        BinaryPrimitives.WriteUInt32LittleEndian(tag[4..], (uint)sum);
        sum = (ulong)h2 + _s2 + (sum >> 32);
        BinaryPrimitives.WriteUInt32LittleEndian(tag[8..], (uint)sum);
        sum = (ulong)h3 + _s3 + (sum >> 32);
        BinaryPrimitives.WriteUInt32LittleEndian(tag[12..], (uint)sum);
    }

    private void Block(ReadOnlySpan<byte> block, uint highBit)
    {
        // h += the block, with its bit at 2^128, which is bit 24 of the top limb.
        _h0 += BinaryPrimitives.ReadUInt32LittleEndian(block) & Mask;
        _h1 += (BinaryPrimitives.ReadUInt32LittleEndian(block[3..]) >> 2) & Mask;
        _h2 += (BinaryPrimitives.ReadUInt32LittleEndian(block[6..]) >> 4) & Mask;
        _h3 += (BinaryPrimitives.ReadUInt32LittleEndian(block[9..]) >> 6) & Mask;
        _h4 += (BinaryPrimitives.ReadUInt32LittleEndian(block[12..]) >> 8) | highBit;
        MultiplyByR();
    }

    private void MultiplyByR()
    {
        uint r0 = _r0,
            r1 = _r1,
            r2 = _r2,
            r3 = _r3,
            r4 = _r4;

        // 2^130 = 5 mod p, so a product that lands at or above limb 5 comes back multiplied by 5.
        uint f1 = r1 * 5,
            f2 = r2 * 5,
            f3 = r3 * 5,
            f4 = r4 * 5;
        uint h0 = _h0,
            h1 = _h1,
            h2 = _h2,
            h3 = _h3,
            h4 = _h4;

        // Limbs of h are below 2^27 and of r below 2^26, so each sum of five products is below 2^58.
        ulong d0 = ((ulong)h0 * r0) + ((ulong)h1 * f4) + ((ulong)h2 * f3) + ((ulong)h3 * f2) + ((ulong)h4 * f1);
        ulong d1 = ((ulong)h0 * r1) + ((ulong)h1 * r0) + ((ulong)h2 * f4) + ((ulong)h3 * f3) + ((ulong)h4 * f2);
        ulong d2 = ((ulong)h0 * r2) + ((ulong)h1 * r1) + ((ulong)h2 * r0) + ((ulong)h3 * f4) + ((ulong)h4 * f3);
        ulong d3 = ((ulong)h0 * r3) + ((ulong)h1 * r2) + ((ulong)h2 * r1) + ((ulong)h3 * r0) + ((ulong)h4 * f4);
        ulong d4 = ((ulong)h0 * r4) + ((ulong)h1 * r3) + ((ulong)h2 * r2) + ((ulong)h3 * r1) + ((ulong)h4 * r0);

        Carry(d0, d1, d2, d3, d4);
    }

    private void Carry(ulong d0, ulong d1, ulong d2, ulong d3, ulong d4)
    {
        d1 += d0 >> 26;
        d2 += d1 >> 26;
        d3 += d2 >> 26;
        d4 += d3 >> 26;
        ulong low = ((uint)d0 & Mask) + ((d4 >> 26) * 5);
        _h0 = (uint)low & Mask;
        _h1 = ((uint)d1 & Mask) + (uint)(low >> 26);
        _h2 = (uint)d2 & Mask;
        _h3 = (uint)d3 & Mask;
        _h4 = (uint)d4 & Mask;
    }

    // A whole number of pairs of blocks, each block with its bit at 2^128.
    private void Pairs(ReadOnlySpan<byte> data)
    {
        Vector128<ulong> mask = Vector128.Create((ulong)Mask);
        Vector128<ulong> highBit = Vector128.Create(1UL << 24);

        // Lane 0 starts from h and lane 1 from zero. Every limb stays below 2^32, which Multiply needs: a limb is
        // below 2^26 + 2^10 after a carry and below 2^27 + 2^10 with a block added, and five times a limb of r or
        // of r squared is below 2^29.
        Vector128<ulong> h0 = Vector128.Create(_h0, 0UL);
        Vector128<ulong> h1 = Vector128.Create(_h1, 0UL);
        Vector128<ulong> h2 = Vector128.Create(_h2, 0UL);
        Vector128<ulong> h3 = Vector128.Create(_h3, 0UL);
        Vector128<ulong> h4 = Vector128.Create(_h4, 0UL);

        Vector128<ulong> q0 = Vector128.Create((ulong)_q0);
        Vector128<ulong> q1 = Vector128.Create((ulong)_q1);
        Vector128<ulong> q2 = Vector128.Create((ulong)_q2);
        Vector128<ulong> q3 = Vector128.Create((ulong)_q3);
        Vector128<ulong> q4 = Vector128.Create((ulong)_q4);
        Vector128<ulong> f1 = Vector128.Create((ulong)_q1 * 5);
        Vector128<ulong> f2 = Vector128.Create((ulong)_q2 * 5);
        Vector128<ulong> f3 = Vector128.Create((ulong)_q3 * 5);
        Vector128<ulong> f4 = Vector128.Create((ulong)_q4 * 5);

        Vector128<ulong> d0,
            d1,
            d2,
            d3,
            d4;
        while (true)
        {
            Vector128<ulong> low = Vector128.Create(
                BinaryPrimitives.ReadUInt64LittleEndian(data),
                BinaryPrimitives.ReadUInt64LittleEndian(data[BlockSize..])
            );
            Vector128<ulong> high = Vector128.Create(
                BinaryPrimitives.ReadUInt64LittleEndian(data[8..]),
                BinaryPrimitives.ReadUInt64LittleEndian(data[(BlockSize + 8)..])
            );
            h0 += low & mask;
            h1 += (low >> 26) & mask;
            h2 += ((low >> 52) | (high << 12)) & mask;
            h3 += (high >> 14) & mask;
            h4 += (high >> 40) | highBit;

            data = data[PairSize..];
            if (data.IsEmpty)
            {
                break;
            }

            d0 = Multiply(h0, q0) + Multiply(h1, f4) + Multiply(h2, f3) + Multiply(h3, f2) + Multiply(h4, f1);
            d1 = Multiply(h0, q1) + Multiply(h1, q0) + Multiply(h2, f4) + Multiply(h3, f3) + Multiply(h4, f2);
            d2 = Multiply(h0, q2) + Multiply(h1, q1) + Multiply(h2, q0) + Multiply(h3, f4) + Multiply(h4, f3);
            d3 = Multiply(h0, q3) + Multiply(h1, q2) + Multiply(h2, q1) + Multiply(h3, q0) + Multiply(h4, f4);
            d4 = Multiply(h0, q4) + Multiply(h1, q3) + Multiply(h2, q2) + Multiply(h3, q1) + Multiply(h4, q0);

            d1 += d0 >> 26;
            d2 += d1 >> 26;
            d3 += d2 >> 26;
            d4 += d3 >> 26;
            Vector128<ulong> top = d4 >> 26;
            Vector128<ulong> folded = (d0 & mask) + top + (top << 2);
            h0 = folded & mask;
            h1 = (d1 & mask) + (folded >> 26);
            h2 = d2 & mask;
            h3 = d3 & mask;
            h4 = d4 & mask;
        }

        // The last pair: lane 0 by r squared and lane 1 by r, then the two lanes added.
        q0 = Vector128.Create(_q0, (ulong)_r0);
        q1 = Vector128.Create(_q1, (ulong)_r1);
        q2 = Vector128.Create(_q2, (ulong)_r2);
        q3 = Vector128.Create(_q3, (ulong)_r3);
        q4 = Vector128.Create(_q4, (ulong)_r4);
        f1 = Vector128.Create((ulong)_q1 * 5, (ulong)_r1 * 5);
        f2 = Vector128.Create((ulong)_q2 * 5, (ulong)_r2 * 5);
        f3 = Vector128.Create((ulong)_q3 * 5, (ulong)_r3 * 5);
        f4 = Vector128.Create((ulong)_q4 * 5, (ulong)_r4 * 5);

        d0 = Multiply(h0, q0) + Multiply(h1, f4) + Multiply(h2, f3) + Multiply(h3, f2) + Multiply(h4, f1);
        d1 = Multiply(h0, q1) + Multiply(h1, q0) + Multiply(h2, f4) + Multiply(h3, f3) + Multiply(h4, f2);
        d2 = Multiply(h0, q2) + Multiply(h1, q1) + Multiply(h2, q0) + Multiply(h3, f4) + Multiply(h4, f3);
        d3 = Multiply(h0, q3) + Multiply(h1, q2) + Multiply(h2, q1) + Multiply(h3, q0) + Multiply(h4, f4);
        d4 = Multiply(h0, q4) + Multiply(h1, q3) + Multiply(h2, q2) + Multiply(h3, q1) + Multiply(h4, q0);

        // Each lane's sum is below 2^59, so the two added still fit.
        Carry(
            d0.GetElement(0) + d0.GetElement(1),
            d1.GetElement(0) + d1.GetElement(1),
            d2.GetElement(0) + d2.GetElement(1),
            d3.GetElement(0) + d3.GetElement(1),
            d4.GetElement(0) + d4.GetElement(1)
        );
    }

    // The product of the low 32 bits of each lane. Both operands are below 2^32, so the generic 64-bit product,
    // which x64 has no instruction for below AVX-512, gives the same value where SSE2 is absent.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<ulong> Multiply(Vector128<ulong> left, Vector128<ulong> right) =>
        Sse2.IsSupported ? Sse2.Multiply(left.AsUInt32(), right.AsUInt32()) : left * right;

    [InlineArray(BlockSize)]
    private struct Pending
    {
        private byte _first;
    }
}
