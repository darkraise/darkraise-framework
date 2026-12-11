// Origin: https://aomedia.googlesource.com/aom/+/refs/tags/v3.14.1 aom_dsp/entenc.c, aom_dsp/entenc.h, aom_dsp/bitwriter.h, aom_dsp/bitwriter.c
// Version: libaom 3.14.1, ported to C#.
// Licence: BSD 2-Clause with the Alliance for Open Media Patent License 1.0 (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Imaging.Codecs.Avif.Av1.Entropy;

// libaom's od_ec_enc behind its aom_writer: a range encoder whose low end is a 64-bit window, flushed in whole bytes
// with the carry propagated backwards through the bytes already written.
internal sealed class RangeEncoder
{
    private const int ProbabilityShift = 6;

    private const int MinimumProbability = 4;

    private byte[] _buffer = new byte[1024];

    private int _offset;

    private ulong _low;

    private uint _range = 0x8000;

    // -9 so that it crosses zero after one byte and one carry bit have accumulated.
    private int _count = -9;

    private bool _finished;

    // aom_writer.allow_update_cdf: WriteSymbol adapts the CDF after coding the symbol.
    internal bool AllowUpdateCdf { get; init; } = true;

    // aom_write_symbol: cdf holds CDF_SIZE(count) words in libaom's stored form.
    internal void WriteSymbol(int symbol, Span<ushort> cdf, int count)
    {
        EncodeQ15(symbol > 0 ? cdf[symbol - 1] : (uint)Cdf.ProbabilityTop, cdf[symbol], symbol, count);
        if (AllowUpdateCdf)
            Cdf.Update(cdf, symbol, count);
    }

    // aom_write: probability is the 8-bit chance of a zero, out of 256.
    internal void WriteBool(bool bit, int probability)
    {
        uint f = (uint)((0x7FFFFF - (probability << 15) + probability) >> 8);
        uint r = _range;
        uint v = ((r >> 8) * (f >> ProbabilityShift) >> (7 - ProbabilityShift)) + MinimumProbability;
        ulong l = _low;
        if (bit)
            l += r - v;
        Normalize(l, bit ? v : r - v);
    }

    // aom_write_literal: the bits from the most significant down, each at probability one half.
    internal void WriteLiteral(uint value, int bits)
    {
        for (int bit = bits - 1; bit >= 0; bit--)
            WriteBool(((value >> bit) & 1) != 0, 128);
    }

    // od_ec_enc_done: the fewest bytes that decode every symbol written, whatever bits follow them.
    internal byte[] Finish()
    {
        if (_finished)
            throw new InvalidOperationException("The range encoder has already finished.");
        _finished = true;
        ulong l = _low;
        int c = _count;
        int s = 10;
        const ulong m = 0x3FFF;
        ulong e = ((l + m) & ~m) | (m + 1);
        s += c;
        int offset = _offset;
        EnsureCapacity(offset + Math.Max((s + 7) >> 3, 0));
        if (s > 0)
        {
            ulong n = (1UL << (c + 16)) - 1;
            do
            {
                uint value = (ushort)(e >> (c + 16));
                _buffer[offset] = (byte)value;
                if ((value & 0x100) != 0)
                    PropagateCarry(offset - 1);
                offset++;
                e &= n;
                s -= 8;
                c -= 8;
                n >>= 8;
            } while (s > 0);
        }

        return _buffer.AsSpan(0, offset).ToArray();
    }

    // od_ec_encode_q15: fl and fh are 32768 minus the cumulative probability before and through the symbol.
    private void EncodeQ15(uint fl, uint fh, int symbol, int count)
    {
        ulong l = _low;
        uint r = _range;
        int n = count - 1;
        if (fl < Cdf.ProbabilityTop)
        {
            uint u =
                ((r >> 8) * (fl >> ProbabilityShift) >> (7 - ProbabilityShift)) + (uint)(MinimumProbability * (n - (symbol - 1)));
            uint v = ((r >> 8) * (fh >> ProbabilityShift) >> (7 - ProbabilityShift)) + (uint)(MinimumProbability * (n - symbol));
            l += r - u;
            r = u - v;
        }
        else
        {
            r -= ((r >> 8) * (fh >> ProbabilityShift) >> (7 - ProbabilityShift)) + (uint)(MinimumProbability * (n - symbol));
        }

        Normalize(l, r);
    }

    // od_ec_enc_normalize: renormalizes so that 32768 <= range < 65536, flushing whole bytes once the window holds
    // 40 bits (one byte stays free for the carry and 16 bits for the next symbol).
    private void Normalize(ulong low, uint range)
    {
        if (_finished)
            throw new InvalidOperationException("The range encoder has already finished.");
        int c = _count;
        int d = 16 - (32 - System.Numerics.BitOperations.LeadingZeroCount(range));
        int s = c + d;
        if (s >= 40)
        {
            EnsureCapacity(_offset + 8);
            int ready = (s >> 3) + 1;
            c += 24 - (ready << 3);
            ulong output = low >> c;
            low &= (1UL << c) - 1;
            ulong mask = 1UL << (ready << 3);
            ulong carry = output & mask;
            output &= mask - 1;
            for (int i = 0; i < ready; i++)
                _buffer[_offset + i] = (byte)(output >> ((ready - 1 - i) << 3));
            if (carry != 0)
                PropagateCarry(_offset - 1);
            _offset += ready;
            s = c + d - 24;
        }

        _low = low << d;
        _range = range << d;
        _count = s;
    }

    // propagate_carry_bwd
    private void PropagateCarry(int offset)
    {
        uint carry;
        do
        {
            uint sum = _buffer[offset] + 1u;
            _buffer[offset--] = (byte)sum;
            carry = sum >> 8;
        } while (carry != 0);
    }

    private void EnsureCapacity(int needed)
    {
        if (needed <= _buffer.Length)
            return;
        Array.Resize(ref _buffer, Math.Max(needed, (2 * _buffer.Length) + 8));
    }
}
