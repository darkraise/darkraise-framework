// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/modular/encoding/context_predict.h
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Darkraise.Imaging.Codecs.JpegXl.Bitstream;

namespace Darkraise.Imaging.Codecs.JpegXl.Modular;

// The weighted predictor's parameters (weighted::Header).
internal sealed record JxlWpHeader(int P1C, int P2C, int P3Ca, int P3Cb, int P3Cc, int P3Cd, int P3Ce, uint[] W)
{
    public static JxlWpHeader Default { get; } = Read(JxlFields.Defaults);

    public static JxlWpHeader Read(JxlFields fields)
    {
        if (fields.AllDefault())
        {
            fields = JxlFields.Defaults;
        }

        int p1C = (int)fields.Bits(5, 16);
        int p2C = (int)fields.Bits(5, 10);
        int p3Ca = (int)fields.Bits(5, 7);
        int p3Cb = (int)fields.Bits(5, 7);
        int p3Cc = (int)fields.Bits(5, 7);
        int p3Cd = (int)fields.Bits(5, 0);
        int p3Ce = (int)fields.Bits(5, 0);
        uint[] w = [fields.Bits(4, 0xd), fields.Bits(4, 0xc), fields.Bits(4, 0xc), fields.Bits(4, 0xc)];
        return new JxlWpHeader(p1C, p2C, p3Ca, p3Cb, p3Cc, p3Cd, p3Ce, w);
    }
}

// weighted::State: four sub-predictors blended by their recent errors, kept over two rows; arithmetic in 64 bits with
// the 32-bit stores libjxl makes.
internal sealed class JxlWeightedState
{
    private const int PredExtraBits = 3;
    private const long PredictionRound = ((1 << PredExtraBits) >> 1) - 1;

    private static ReadOnlySpan<uint> DivLookup =>
        [
            16777216,
            8388608,
            5592405,
            4194304,
            3355443,
            2796202,
            2396745,
            2097152,
            1864135,
            1677721,
            1525201,
            1398101,
            1290555,
            1198372,
            1118481,
            1048576,
            986895,
            932067,
            883011,
            838860,
            798915,
            762600,
            729444,
            699050,
            671088,
            645277,
            621378,
            599186,
            578524,
            559240,
            541200,
            524288,
            508400,
            493447,
            479349,
            466033,
            453438,
            441505,
            430185,
            419430,
            409200,
            399457,
            390167,
            381300,
            372827,
            364722,
            356962,
            349525,
            342392,
            335544,
            328965,
            322638,
            316551,
            310689,
            305040,
            299593,
            294337,
            289262,
            284359,
            279620,
            275036,
            270600,
            266305,
            262144,
        ];

    private readonly JxlWpHeader _header;
    private readonly long[] _prediction = new long[4];
    private readonly uint[] _weights;

    // The four sub-predictors' errors at a position side by side, over the two rows.
    private readonly uint[] _predErrors;
    private readonly int[] _error;
    private long _pred;

    public JxlWeightedState(JxlWpHeader header, int width)
    {
        _header = header;
        _weights = [.. header.W.AsSpan(0, 4)];
        int size = (width + 2) * 2;
        _predErrors = new uint[size * 4];
        _error = new int[size];
    }

    // The prediction for (x, y) from its neighbours; with properties, the largest-magnitude neighbouring error goes to
    // properties[offset] (the weighted predictor's property).
    public long Predict(int x, int y, int xsize, long n, long w, long ne, long nw, long nn, int[]? properties, int offset)
    {
        int curRow = (y & 1) != 0 ? 0 : xsize + 2;
        int prevRow = (y & 1) != 0 ? xsize + 2 : 0;
        int posN = prevRow + x;
        int posNE = x < xsize - 1 ? posN + 1 : posN;
        int posNW = x > 0 ? posN - 1 : posN;
        ReadOnlySpan<uint> errorsN = _predErrors.AsSpan(posN * 4, 4);
        ReadOnlySpan<uint> errorsNE = _predErrors.AsSpan(posNE * 4, 4);
        ReadOnlySpan<uint> errorsNW = _predErrors.AsSpan(posNW * 4, 4);
        ReadOnlySpan<uint> most = _weights.AsSpan(0, 4);
        uint w0 = ErrorWeight(unchecked(errorsN[0] + errorsNE[0] + errorsNW[0]), most[0]),
            w1 = ErrorWeight(unchecked(errorsN[1] + errorsNE[1] + errorsNW[1]), most[1]),
            w2 = ErrorWeight(unchecked(errorsN[2] + errorsNE[2] + errorsNW[2]), most[2]),
            w3 = ErrorWeight(unchecked(errorsN[3] + errorsNE[3] + errorsNW[3]), most[3]);

        n = AddBits(n);
        w = AddBits(w);
        ne = AddBits(ne);
        nw = AddBits(nw);
        nn = AddBits(nn);
        long teW = x == 0 ? 0 : _error[curRow + x - 1];
        long teN = _error[posN];
        long teNW = _error[posNW];
        long sumWN = teN + teW;
        long teNE = _error[posNE];
        if (properties is not null)
        {
            long p = teW;
            if (Math.Abs(teN) > Math.Abs(p))
            {
                p = teN;
            }

            if (Math.Abs(teNW) > Math.Abs(p))
            {
                p = teNW;
            }

            if (Math.Abs(teNE) > Math.Abs(p))
            {
                p = teNE;
            }

            properties[offset] = unchecked((int)p);
        }

        long p0 = w + ne - n,
            p1 = n - (((sumWN + teNE) * _header.P1C) >> 5),
            p2 = w - (((sumWN + teNW) * _header.P2C) >> 5),
            p3 =
                n
                - (
                    (
                        (teNW * _header.P3Ca)
                        + (teN * _header.P3Cb)
                        + (teNE * _header.P3Cc)
                        + ((nn - n) * _header.P3Cd)
                        + ((nw - w) * _header.P3Ce)
                    ) >> 5
                );
        Span<long> prediction = _prediction.AsSpan(0, 4);
        prediction[0] = p0;
        prediction[1] = p1;
        prediction[2] = p2;
        prediction[3] = p3;

        // WeightedAverage. Every weight is 4 or more, so their sum has five bits or more, and 16 to 31 once shifted down to
        // them; what each weight loses can take it below 16, never to 0.
        int down = BitOperations.Log2(unchecked(w0 + w1 + w2 + w3)) - 4;
        w0 >>= down;
        w1 >>= down;
        w2 >>= down;
        w3 >>= down;
        uint weightSum = w0 + w1 + w2 + w3;
        long sum = unchecked((weightSum >> 1) - 1u + (p0 * w0) + (p1 * w1) + (p2 * w2) + (p3 * w3));
        _pred = unchecked(sum * DivLookup[(int)weightSum - 1]) >> 24;
        if (((teN ^ teW) | (teN ^ teNW)) > 0)
        {
            return (_pred + PredictionRound) >> PredExtraBits;
        }

        long max = Math.Max(w, Math.Max(ne, n));
        long min = Math.Min(w, Math.Min(ne, n));
        _pred = Math.Max(min, Math.Min(max, _pred));
        return (_pred + PredictionRound) >> PredExtraBits;
    }

    public void UpdateErrors(long value, int x, int y, int xsize)
    {
        int curRow = (y & 1) != 0 ? 0 : xsize + 2;
        int prevRow = (y & 1) != 0 ? xsize + 2 : 0;
        value = AddBits(value);
        _error[curRow + x] = unchecked((int)(_pred - value));
        Span<uint> here = _predErrors.AsSpan((curRow + x) * 4, 4);
        Span<uint> above = _predErrors.AsSpan((prevRow + x + 1) * 4, 4);
        ReadOnlySpan<long> prediction = _prediction.AsSpan(0, 4);
        for (int i = 0; i < prediction.Length; i++)
        {
            uint err = unchecked((uint)((Math.Abs(prediction[i] - value) + PredictionRound) >> PredExtraBits));
            here[i] = err;
            above[i] = unchecked(above[i] + err);
        }
    }

    private static long AddBits(long x) => unchecked((long)((ulong)x << PredExtraBits));

    // x shifted down is below 64, the length of the table.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint ErrorWeight(uint x, uint maxWeight)
    {
        int shift = Math.Max(BitOperations.Log2((ulong)x + 1) - 5, 0);
        uint inverse = Unsafe.Add(ref MemoryMarshal.GetReference(DivLookup), (x >> shift) & 63);
        return 4 + unchecked((maxWeight * inverse) >> shift);
    }
}
