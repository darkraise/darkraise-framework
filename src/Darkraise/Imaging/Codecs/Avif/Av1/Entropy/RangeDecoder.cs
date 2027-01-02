// Origin: https://aomedia.googlesource.com/aom/+/refs/tags/v3.14.1 aom_dsp/entdec.c, aom_dsp/entdec.h, aom_dsp/bitreader.h, aom_dsp/bitreader.c, aom_dsp/binary_codes_reader.c, aom_dsp/recenter.h
// Version: libaom 3.14.1, ported to C#.
// Licence: BSD 2-Clause with the Alliance for Open Media Patent License 1.0 (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace Darkraise.Imaging.Codecs.Avif.Av1.Entropy;

// libaom's od_ec_dec behind its aom_reader: the range decoder of one tile, over a 64-bit window (od_ec_window is
// uint32_t in libaom, which changes no symbol). Bits past the end of the data read as zero, as libaom reads them; HasOverflowed tells when the
// symbols read needed more bits than the data holds.
internal sealed class RangeDecoder
{
    private const int WindowSize = 64;

    private const int ProbabilityShift = 6;

    private const int MinimumProbability = 4;

    // OD_EC_LOTS_OF_BITS: the count set once the data is used up, so the window is not refilled for a long time.
    private const int LotsOfBits = 0x4000;

    private readonly byte[] _data;

    private readonly int _start;

    private readonly int _end;

    private int _position;

    // dif: the top 16 bits hold the value's offset into the range, inverted; the rest are lookahead.
    private ulong _difference;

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
        // Bytes read less bits left is 15 before the first symbol, where the count of bits read starts at 1.
        _tellOffset = -14;
        _difference = (1ul << (WindowSize - 1)) - 1;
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

    // ReadSymbol of four symbols, which most of a picture's are, without a branch on the symbol.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal int ReadSymbol4(Span<ushort> cdf)
    {
        cdf = cdf[..5];
        ulong dif = _difference;
        uint r = _range;
        uint scale = r >> 8;
        uint c0 = cdf[0];
        uint c1 = cdf[1];
        uint c2 = cdf[2];
        uint v0 = (scale * (c0 >> ProbabilityShift) >> (7 - ProbabilityShift)) + (3 * MinimumProbability);
        uint v1 = (scale * (c1 >> ProbabilityShift) >> (7 - ProbabilityShift)) + (2 * MinimumProbability);
        uint v2 = (scale * (c2 >> ProbabilityShift) >> (7 - ProbabilityShift)) + MinimumProbability;
        uint c = (uint)(dif >> (WindowSize - 16));
        int above0 = (int)(c - v0) >> 31;
        int above1 = (int)(c - v1) >> 31;
        int above2 = (int)(c - v2) >> 31;
        int symbol = -(above0 + above1 + above2);

        // The bounds from the range down to 0, 16 bits each: the symbol's upper one and the one below it.
        ulong bounds = r | ((ulong)v0 << 16) | ((ulong)v1 << 32) | ((ulong)v2 << 48);
        uint u = (uint)(bounds >> (16 * symbol)) & 0xFFFF;
        uint v = (uint)(bounds >> 16 >> (16 * symbol)) & 0xFFFF;
        Normalize(dif - ((ulong)v << (WindowSize - 16)), u - v);

        if (AllowUpdateCdf)
        {
            uint counter = cdf[4];
            int rate = 5 + (int)(counter >> 4);
            cdf[0] = Cdf.Adapted(c0, above0, rate);
            cdf[1] = Cdf.Adapted(c1, above1, rate);
            cdf[2] = Cdf.Adapted(c2, above2, rate);
            cdf[4] = (ushort)(counter + (counter < 32 ? 1u : 0u));
        }

        return symbol;
    }

    // aom_read: probability is the 8-bit chance of a zero, out of 256.
    internal bool ReadBool(int probability)
    {
        uint f = (uint)((0x7FFFFF - (probability << 15) + probability) >> 8);
        return DecodeBool(f) != 0;
    }

    // aom_read_bit: aom_read at 128, without a branch on the bit, which no one can predict.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal int ReadBit()
    {
        ulong dif = _difference;
        uint r = _range;
        uint v = (r >> 8 << 7) + MinimumProbability;
        int one = (int)((uint)(dif >> (WindowSize - 16)) - v) >> 31;
        uint below = v & ~(uint)one;
        Normalize(dif - ((ulong)below << (WindowSize - 16)), (v & (uint)one) | ((r - v) & ~(uint)one));
        return -one;
    }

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
        ulong dif = _difference;
        uint r = _range;
        uint v = ((r >> 8) * (f >> ProbabilityShift) >> (7 - ProbabilityShift)) + MinimumProbability;
        ulong vw = (ulong)v << (WindowSize - 16);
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
        ulong dif = _difference;
        uint r = _range;
        int n = count - 1;
        uint c = (uint)(dif >> (WindowSize - 16));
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
        dif -= (ulong)v << (WindowSize - 16);
        Normalize(dif, r);
        return ret;
    }

    // od_ec_dec_normalize: shifts the range back to 32768 <= range < 65536, shifting ones into dif.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void Normalize(ulong dif, uint range)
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
        ulong dif = _difference;
        int count = _count;
        int position = _position;
        int s = WindowSize - 9 - (count + 15);
        if (_end - position > sizeof(ulong))
        {
            // The bytes that fit at once; the bits of the next one below them are cleared.
            ulong next = BinaryPrimitives.ReadUInt64BigEndian(_data.AsSpan(position)) >> (WindowSize - 8 - s);
            int bytes = (s >> 3) + 1;
            _difference = dif ^ (next >> (s & 7) << (s & 7));
            _count = count + (bytes * 8);
            _position = position + bytes;
            return;
        }

        for (; s >= 0 && position < _end; s -= 8, position++)
        {
            dif ^= (ulong)_data[position] << s;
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
