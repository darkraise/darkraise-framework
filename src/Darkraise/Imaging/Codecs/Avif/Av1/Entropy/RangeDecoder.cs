// Origin: https://aomedia.googlesource.com/aom/+/refs/tags/v3.14.1 aom_dsp/entdec.c, aom_dsp/entdec.h, aom_dsp/bitreader.h, aom_dsp/bitreader.c, aom_dsp/binary_codes_reader.c, aom_dsp/recenter.h
// Version: libaom 3.14.1, ported to C#.
// Licence: BSD 2-Clause with the Alliance for Open Media Patent License 1.0 (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Numerics;

namespace Darkraise.Imaging.Codecs.Avif.Av1.Entropy;

// libaom's od_ec_dec behind its aom_reader: the range decoder of one tile, over a 32-bit window (od_ec_window is
// uint32_t in libaom). Bits past the end of the data read as zero, as libaom reads them; HasOverflowed tells when the
// symbols read needed more bits than the data holds.
internal sealed class RangeDecoder
{
    private const int WindowSize = 32;

    private const int ProbabilityShift = 6;

    private const int MinimumProbability = 4;

    // OD_EC_LOTS_OF_BITS: the count set once the data is used up, so the window is not refilled for a long time.
    private const int LotsOfBits = 0x4000;

    private readonly byte[] _data;

    private readonly int _start;

    private readonly int _end;

    private int _position;

    // dif: the top 16 bits hold the value's offset into the range, inverted; the rest are lookahead.
    private uint _difference;

    private uint _range;

    private int _count;

    private int _tellOffset;

    // aom_reader_init (od_ec_dec_init) over length bytes of data at offset.
    internal RangeDecoder(byte[] data, int offset, int length)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(length, data.Length - offset);
        _data = data;
        _start = offset;
        _end = offset + length;
        _position = offset;
        _tellOffset = 10 - (WindowSize - 8);
        _difference = (1u << (WindowSize - 1)) - 1;
        _range = 0x8000;
        _count = -15;
        Refill();
    }

    // aom_reader.allow_update_cdf: ReadSymbol adapts the CDF after decoding the symbol.
    internal bool AllowUpdateCdf { get; init; } = true;

    // aom_read_symbol: cdf holds CDF_SIZE(count) words in libaom's stored form.
    internal int ReadSymbol(Span<ushort> cdf, int count)
    {
        int symbol = DecodeCdf(cdf, count);
        if (AllowUpdateCdf)
            Cdf.Update(cdf, symbol, count);
        return symbol;
    }

    // aom_read: probability is the 8-bit chance of a zero, out of 256.
    internal bool ReadBool(int probability)
    {
        uint f = (uint)((0x7FFFFF - (probability << 15) + probability) >> 8);
        return DecodeBool(f) != 0;
    }

    // aom_read_bit.
    internal int ReadBit() => ReadBool(128) ? 1 : 0;

    // aom_read_literal: the bits from the most significant down.
    internal int ReadLiteral(int bits)
    {
        int literal = 0;
        for (int bit = bits - 1; bit >= 0; bit--)
            literal |= ReadBit() << bit;
        return literal;
    }

    // aom_read_primitive_refsubexpfin: a value in [0, n) coded as a finite subexponential code with parameter k,
    // recentred around reference.
    internal int ReadRefSubexpFin(int n, int k, int reference)
    {
        int value = ReadSubexpFin(n, k);
        return (reference << 1) <= n ? InvRecenter(reference, value) : n - 1 - InvRecenter(n - 1 - reference, value);
    }

    // read_primitive_subexpfin.
    private int ReadSubexpFin(int n, int k)
    {
        int i = 0;
        int mk = 0;
        while (true)
        {
            int b = i != 0 ? k + i - 1 : k;
            int a = 1 << b;
            if (n <= mk + 3 * a)
                return ReadQuniform(n - mk) + mk;
            if (ReadBit() == 0)
                return ReadLiteral(b) + mk;
            i++;
            mk += a;
        }
    }

    // read_primitive_quniform.
    private int ReadQuniform(int n)
    {
        if (n <= 1)
            return 0;
        int l = System.Numerics.BitOperations.Log2((uint)n) + 1;
        int m = (1 << l) - n;
        int v = ReadLiteral(l - 1);
        return v < m ? v : (v << 1) - m + ReadBit();
    }

    // inv_recenter_nonneg.
    private static int InvRecenter(int r, int v) =>
        v > (r << 1) ? v
        : (v & 1) == 0 ? (v >> 1) + r
        : r - ((v + 1) >> 1);

    // od_ec_dec_tell: the bits read so far, rounded up.
    internal int Tell => ((_position - _start) * 8) - _count + _tellOffset;

    // aom_reader_has_overflowed.
    internal bool HasOverflowed => (Tell + 7) >> 3 > _end - _start;

    // od_ec_decode_bool_q15: f is the probability that the bit is one, scaled by 32768.
    private int DecodeBool(uint f)
    {
        uint dif = _difference;
        uint r = _range;
        uint v = ((r >> 8) * (f >> ProbabilityShift) >> (7 - ProbabilityShift)) + MinimumProbability;
        uint vw = v << (WindowSize - 16);
        int ret = 1;
        uint rNew = v;
        if (dif >= vw)
        {
            rNew = r - v;
            dif -= vw;
            ret = 0;
        }

        Normalize(dif, rNew);
        return ret;
    }

    // od_ec_decode_cdf_q15.
    private int DecodeCdf(ReadOnlySpan<ushort> icdf, int count)
    {
        uint dif = _difference;
        uint r = _range;
        int n = count - 1;
        uint c = dif >> (WindowSize - 16);
        uint u;
        uint v = r;
        int ret = -1;
        do
        {
            u = v;
            ret++;
            v =
                ((r >> 8) * ((uint)icdf[ret] >> ProbabilityShift) >> (7 - ProbabilityShift))
                + (uint)(MinimumProbability * (n - ret));
        } while (c < v);
        r = u - v;
        dif -= v << (WindowSize - 16);
        Normalize(dif, r);
        return ret;
    }

    // od_ec_dec_normalize: shifts the range back to 32768 <= range < 65536, shifting ones into dif.
    private void Normalize(uint dif, uint range)
    {
        int d = BitOperations.LeadingZeroCount(range) - 16;
        _count -= d;
        _difference = ((dif + 1) << d) - 1;
        _range = range << d;
        if (_count < 0)
            Refill();
    }

    // od_ec_dec_refill: whole bytes into the window; past the end of the data, zeros without end.
    private void Refill()
    {
        uint dif = _difference;
        int count = _count;
        int position = _position;
        int s = WindowSize - 9 - (count + 15);
        for (; s >= 0 && position < _end; s -= 8, position++)
        {
            dif ^= (uint)_data[position] << s;
            count += 8;
        }

        if (position >= _end)
        {
            _tellOffset += LotsOfBits - count;
            count = LotsOfBits;
        }

        _difference = dif;
        _count = count;
        _position = position;
    }
}
