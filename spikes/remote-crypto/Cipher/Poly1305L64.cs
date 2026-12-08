using System.Buffers.Binary;
using System.Runtime.CompilerServices;

namespace RemoteCryptoSpike.Cipher;

/// <summary>
/// Poly1305 with the accumulator in three 64-bit limbs and the 64 x 64 -> 128 products of <c>Math.BigMul</c>,
/// the default wide product of <c>Field51</c>.
/// </summary>
internal struct Poly1305L64 : IPoly1305
{
    private const int BlockSize = 16;

    private ulong _r0;
    private ulong _r1;
    private ulong _h0;
    private ulong _h1;
    private ulong _h2;
    private ulong _s0;
    private ulong _s1;
    private Pending _pending;
    private int _pendingCount;

    public void Init(ReadOnlySpan<byte> key)
    {
        _r0 = BinaryPrimitives.ReadUInt64LittleEndian(key) & 0x0FFFFFFC0FFFFFFF;
        _r1 = BinaryPrimitives.ReadUInt64LittleEndian(key[8..]) & 0x0FFFFFFC0FFFFFFC;
        _s0 = BinaryPrimitives.ReadUInt64LittleEndian(key[16..]);
        _s1 = BinaryPrimitives.ReadUInt64LittleEndian(key[24..]);
        _h0 = 0;
        _h1 = 0;
        _h2 = 0;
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

            Blocks(pending, 1);
            _pendingCount = 0;
        }

        int whole = data.Length & ~(BlockSize - 1);
        Blocks(data[..whole], 1);
        data = data[whole..];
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
            Blocks(pending, 0);
        }

        ulong h0 = _h0,
            h1 = _h1,
            h2 = _h2;

        // h is below 2p. g = h - p, with p = 2^130 - 5; the borrow out of the top limb says h was below p.
        ulong g0 = h0 - 0xFFFFFFFFFFFFFFFB;
        ulong borrow = Borrow(h0, 0xFFFFFFFFFFFFFFFB, g0);
        ulong g1 = h1 - 0xFFFFFFFFFFFFFFFF - borrow;
        borrow = Borrow(h1, 0xFFFFFFFFFFFFFFFF, g1);
        borrow = Borrow(h2, 3, h2 - 3 - borrow);

        ulong keep = 0 - borrow;
        h0 = (h0 & keep) | (g0 & ~keep);
        h1 = (h1 & keep) | (g1 & ~keep);

        // tag = (h + s) mod 2^128
        ulong t0 = h0 + _s0;
        ulong t1 = h1 + _s1 + Carry(h0, _s0, t0);
        BinaryPrimitives.WriteUInt64LittleEndian(tag, t0);
        BinaryPrimitives.WriteUInt64LittleEndian(tag[8..], t1);
    }

    private void Blocks(ReadOnlySpan<byte> data, ulong highBit)
    {
        ulong r0 = _r0,
            r1 = _r1,
            h0 = _h0,
            h1 = _h1,
            h2 = _h2;

        while (data.Length >= BlockSize)
        {
            // h += the block, with its bit at 2^128.
            h0 = Add(h0, BinaryPrimitives.ReadUInt64LittleEndian(data), out ulong carry);
            h1 = Add(h1, BinaryPrimitives.ReadUInt64LittleEndian(data[8..]), carry, out carry);
            h2 += carry + highBit;

            // h * r in columns m0 to m3. r's limbs have their top four bits clear and h2 is at most 7, so
            // h2 * r0 and h2 * r1 fit 64 bits and no column passes 128.
            ulong m0High = Math.BigMul(h0, r0, out ulong m0Low);
            ulong m1High = Math.BigMul(h1, r0, out ulong m1Low);
            ulong high = Math.BigMul(h0, r1, out ulong low);
            m1Low = Add(m1Low, low, out carry);
            m1High += high + carry;
            ulong m2High = Math.BigMul(h1, r1, out ulong m2Low);
            m2Low = Add(m2Low, h2 * r0, out carry);
            m2High += carry;
            ulong m3 = h2 * r1;

            ulong t1 = Add(m1Low, m0High, out carry);
            ulong t2 = Add(m2Low, m1High, carry, out carry);
            ulong t3 = m3 + m2High + carry;

            // 2^130 = 5 mod p. The part above 2^130 is c; (c0, c1) is 4c, and 4c then c are added to the rest.
            ulong c0 = t2 & ~3UL;
            ulong c1 = t3;
            h0 = Add(m0Low, c0, out carry);
            h1 = Add(t1, c1, carry, out carry);
            h2 = (t2 & 3) + carry;
            c0 = (c0 >> 2) | (c1 << 62);
            c1 >>= 2;
            h0 = Add(h0, c0, out carry);
            h1 = Add(h1, c1, carry, out carry);
            h2 += carry;

            data = data[BlockSize..];
        }

        _h0 = h0;
        _h1 = h1;
        _h2 = h2;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ulong Add(ulong a, ulong b, out ulong carry)
    {
        ulong sum = a + b;
        carry = sum < a ? 1UL : 0UL;
        return sum;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ulong Add(ulong a, ulong b, ulong carryIn, out ulong carry)
    {
        ulong partial = a + b;
        ulong sum = partial + carryIn;
        carry = (partial < a ? 1UL : 0UL) | (sum < partial ? 1UL : 0UL);
        return sum;
    }

    // The carry out of sum = a + b (+ a carry in), from the top bits alone: no comparison for a compiler to branch on.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ulong Carry(ulong a, ulong b, ulong sum) => ((a & b) | ((a | b) & ~sum)) >> 63;

    // The borrow out of difference = a - b (- a borrow in), the same way.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ulong Borrow(ulong a, ulong b, ulong difference) => ((~a & b) | (~(a ^ b) & difference)) >> 63;

    [InlineArray(BlockSize)]
    private struct Pending
    {
        private byte _first;
    }
}
