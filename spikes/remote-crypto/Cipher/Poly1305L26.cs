using System.Buffers.Binary;
using System.Runtime.CompilerServices;

namespace RemoteCryptoSpike.Cipher;

/// <summary>Poly1305 with the accumulator in five 26-bit limbs and 32 x 32 -> 64 products.</summary>
internal struct Poly1305L26 : IPoly1305
{
    private const int BlockSize = 16;
    private const uint Mask = (1U << 26) - 1;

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

            Blocks(pending, 1U << 24);
            _pendingCount = 0;
        }

        int whole = data.Length & ~(BlockSize - 1);
        Blocks(data[..whole], 1U << 24);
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

    private void Blocks(ReadOnlySpan<byte> data, uint highBit)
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

        while (data.Length >= BlockSize)
        {
            // h += the block, with its bit at 2^128, which is bit 24 of the top limb.
            h0 += BinaryPrimitives.ReadUInt32LittleEndian(data) & Mask;
            h1 += (BinaryPrimitives.ReadUInt32LittleEndian(data[3..]) >> 2) & Mask;
            h2 += (BinaryPrimitives.ReadUInt32LittleEndian(data[6..]) >> 4) & Mask;
            h3 += (BinaryPrimitives.ReadUInt32LittleEndian(data[9..]) >> 6) & Mask;
            h4 += (BinaryPrimitives.ReadUInt32LittleEndian(data[12..]) >> 8) | highBit;

            // Limbs of h are below 2^27 and of r below 2^26, so each sum of five products is below 2^58.
            ulong d0 = ((ulong)h0 * r0) + ((ulong)h1 * f4) + ((ulong)h2 * f3) + ((ulong)h3 * f2) + ((ulong)h4 * f1);
            ulong d1 = ((ulong)h0 * r1) + ((ulong)h1 * r0) + ((ulong)h2 * f4) + ((ulong)h3 * f3) + ((ulong)h4 * f2);
            ulong d2 = ((ulong)h0 * r2) + ((ulong)h1 * r1) + ((ulong)h2 * r0) + ((ulong)h3 * f4) + ((ulong)h4 * f3);
            ulong d3 = ((ulong)h0 * r3) + ((ulong)h1 * r2) + ((ulong)h2 * r1) + ((ulong)h3 * r0) + ((ulong)h4 * f4);
            ulong d4 = ((ulong)h0 * r4) + ((ulong)h1 * r3) + ((ulong)h2 * r2) + ((ulong)h3 * r1) + ((ulong)h4 * r0);

            d1 += d0 >> 26;
            d2 += d1 >> 26;
            d3 += d2 >> 26;
            d4 += d3 >> 26;
            ulong low = ((uint)d0 & Mask) + ((d4 >> 26) * 5);
            h0 = (uint)low & Mask;
            h1 = ((uint)d1 & Mask) + (uint)(low >> 26);
            h2 = (uint)d2 & Mask;
            h3 = (uint)d3 & Mask;
            h4 = (uint)d4 & Mask;

            data = data[BlockSize..];
        }

        _h0 = h0;
        _h1 = h1;
        _h2 = h2;
        _h3 = h3;
        _h4 = h4;
    }

    [InlineArray(BlockSize)]
    private struct Pending
    {
        private byte _first;
    }
}
