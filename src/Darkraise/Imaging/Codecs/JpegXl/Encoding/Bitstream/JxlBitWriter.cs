// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/enc_bit_writer.cc, enc_fields.cc, fields.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;
using System.Diagnostics;
using Darkraise.Imaging.Codecs.JpegXl.Bitstream;

namespace Darkraise.Imaging.Codecs.JpegXl.Encoding.Bitstream;

// The writing side of JxlBitReader: bits are written least significant first. One writer per section; not thread-safe.
internal sealed class JxlBitWriter
{
    private const int MaxBitsPerCall = 56;
    private const int MinCapacity = 256;

    private byte[] _bytes = [];

    // The whole bytes written; the bits after them, always fewer than eight, are the low ones of _pending.
    private int _length;
    private ulong _pending;
    private int _pendingBits;

    // Bits written.
    public long Position => (_length * 8L) + _pendingBits;

    // The bytes written, valid until the next write. The position must be on a byte boundary.
    public ReadOnlySpan<byte> Written =>
        _pendingBits == 0
            ? _bytes.AsSpan(0, _length)
            : throw new InvalidOperationException($"The JPEG XL section ends inside a byte, at bit {Position}.");

    // Writes the low count bits of value, 0 to 56 of them. The bits above count must be 0.
    public void WriteBits(ulong value, int count)
    {
        Debug.Assert((uint)count <= MaxBitsPerCall && value >> count == 0, "The value does not fit its bits.");
        Reserve(sizeof(ulong));
        ulong bits = _pending | (value << _pendingBits);
        BinaryPrimitives.WriteUInt64LittleEndian(_bytes.AsSpan(_length), bits);
        int used = _pendingBits + count;
        _length += used >> 3;
        _pending = bits >> (used & ~7);
        _pendingBits = used & 7;
    }

    public void WriteBool(bool value) => WriteBits(value ? 1ul : 0ul, 1);

    // A direct distribution equal to the value, else the one that writes it in the fewest bits and of those the first, as
    // U32Coder::ChooseSelector; ArgumentOutOfRangeException when none holds it.
    public void WriteU32(uint value, JxlU32 d0, JxlU32 d1, JxlU32 d2, JxlU32 d3)
    {
        ReadOnlySpan<JxlU32> distributions = [d0, d1, d2, d3];
        int chosen = -1;
        for (int i = 0; i < distributions.Length; i++)
        {
            JxlU32 d = distributions[i];
            bool holds = value >= d.Offset && value - d.Offset < 1ul << d.Bits;
            if (holds && (chosen < 0 || d.Bits < distributions[chosen].Bits))
            {
                chosen = i;
            }
        }

        if (chosen < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(value), value, "No distribution of the U32 field holds the value.");
        }

        WriteBits((uint)chosen, 2);
        WriteBits(value - distributions[chosen].Offset, distributions[chosen].Bits);
    }

    public void WriteU64(ulong value)
    {
        if (value == 0)
        {
            WriteBits(0, 2);
            return;
        }

        if (value <= 16)
        {
            WriteBits(1, 2);
            WriteBits(value - 1, 4);
            return;
        }

        if (value <= 272)
        {
            WriteBits(2, 2);
            WriteBits(value - 17, 8);
            return;
        }

        WriteBits(3, 2);
        WriteBits(value & 0xFFF, 12);
        value >>= 12;
        for (int shift = 12; value != 0 && shift < 60; shift += 8)
        {
            WriteBool(true);
            WriteBits(value & 0xFF, 8);
            value >>= 8;
        }

        // The last four bits of 64 end the sequence by themselves.
        WriteBool(value != 0);
        if (value != 0)
        {
            WriteBits(value, 4);
        }
    }

    // The half-precision value of value with its mantissa cut off, not rounded, as F16Coder::Write; a magnitude below
    // 2^-24 writes 0. ArgumentOutOfRangeException from a magnitude of 65,536 and for a value that is not a number.
    public void WriteF16(float value)
    {
        uint bits = BitConverter.SingleToUInt32Bits(value);
        int exponent = (int)((bits >> 23) & 0xFF) - 127;
        uint mantissa = bits & 0x7FFFFF;
        if (exponent > 15)
        {
            throw new ArgumentOutOfRangeException(nameof(value), value, "A half-precision field does not hold the value.");
        }

        if (exponent < -24)
        {
            WriteBits(0, 16);
            return;
        }

        // Below 2^-14 the half is subnormal: its exponent is 0 and the leading one is part of the mantissa.
        uint half = exponent < -14 ? (mantissa | 0x800000) >> (-1 - exponent) : ((uint)(exponent + 15) << 10) | (mantissa >> 13);
        WriteBits(((bits >> 31) << 15) | half, 16);
    }

    public void ZeroPadToByte()
    {
        if (_pendingBits != 0)
        {
            WriteBits(0, 8 - _pendingBits);
        }
    }

    // Appends every bit of other, at any bit position of either.
    public void Append(JxlBitWriter other)
    {
        ReadOnlySpan<byte> source = other._bytes.AsSpan(0, other._length);
        Reserve(checked(source.Length + sizeof(ulong)));
        if (_pendingBits == 0)
        {
            source.CopyTo(_bytes.AsSpan(_length));
            _length += source.Length;
        }
        else
        {
            for (; source.Length >= sizeof(ulong); source = source[sizeof(ulong)..])
            {
                ulong word = BinaryPrimitives.ReadUInt64LittleEndian(source);
                BinaryPrimitives.WriteUInt64LittleEndian(_bytes.AsSpan(_length), _pending | (word << _pendingBits));
                _pending = word >> (64 - _pendingBits);
                _length += sizeof(ulong);
            }

            foreach (byte value in source)
            {
                WriteBits(value, 8);
            }
        }

        WriteBits(other._pending, other._pendingBits);
    }

    private void Reserve(int more)
    {
        if (_bytes.Length - _length < more)
        {
            Grow(more);
        }
    }

    private void Grow(int more)
    {
        long doubled = Math.Min(Array.MaxLength, Math.Max(MinCapacity, 2L * _bytes.Length));
        Array.Resize(ref _bytes, checked((int)Math.Max((long)_length + more, doubled)));
    }
}
