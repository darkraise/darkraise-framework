// Origin: https://github.com/webmproject/libwebp/blob/v1.6.0/src/dsp/dec.c
// Version: libwebp 1.6.0, ported to C#.
// Licence: BSD 3-Clause with the WebM Project's additional IP rights grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Codecs.WebP;

// TransformOne_C, SimpleVFilter16_C and the vertical edges of FilterLoop26_C and FilterLoop24_C in 128-bit lanes,
// each equal to its scalar twin. The transform runs its first pass with one 32-bit lane per column and its second with
// one lane per row, transposing between them with cross-platform shuffles; the filters run one 16-bit lane per column,
// since every column of a vertical edge is filtered on its own (no intermediate leaves 16 bits; thresholds stay below
// 2^15); the rows of a horizontal edge are turned into columns first.
internal static partial class Vp8Dsp
{
    internal static void TransformV128(ReadOnlySpan<short> input, Span<byte> buffer, int dst)
    {
        (Vector128<int> in0, Vector128<int> in1) = Vector128.Widen(Vector128.Create(input[..8]));
        (Vector128<int> in2, Vector128<int> in3) = Vector128.Widen(Vector128.Create(input.Slice(8, 8)));
        Vector128<int> a = in0 + in2;
        Vector128<int> b = in0 - in2;
        Vector128<int> c = Mul2Lanes(in1) - Mul1Lanes(in3);
        Vector128<int> d = Mul1Lanes(in1) + Mul2Lanes(in3);
        // Lane i of the k-th vector is c[4i + k]; transposed, lane i of the j-th is c[4j + i].
        Transpose(
            a + d,
            b + c,
            b - c,
            a - d,
            out Vector128<int> c0,
            out Vector128<int> c1,
            out Vector128<int> c2,
            out Vector128<int> c3
        );

        Vector128<int> dc = c0 + Vector128.Create(4);
        a = dc + c2;
        b = dc - c2;
        c = Mul2Lanes(c1) - Mul1Lanes(c3);
        d = Mul1Lanes(c1) + Mul2Lanes(c3);
        Transpose(
            a + d,
            b + c,
            b - c,
            a - d,
            out Vector128<int> r0,
            out Vector128<int> r1,
            out Vector128<int> r2,
            out Vector128<int> r3
        );
        AddToRow(buffer, dst, r0);
        AddToRow(buffer, dst + Bps, r1);
        AddToRow(buffer, dst + 2 * Bps, r2);
        AddToRow(buffer, dst + 3 * Bps, r3);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static Vector128<int> Mul1Lanes(Vector128<int> a) =>
        Vector128.ShiftRightArithmetic(a * Vector128.Create(TransformC1), 16) + a;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static Vector128<int> Mul2Lanes(Vector128<int> a) =>
        Vector128.ShiftRightArithmetic(a * Vector128.Create(TransformC2), 16);

    // r_j[i] = t_i[j].
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void Transpose(
        Vector128<int> t0,
        Vector128<int> t1,
        Vector128<int> t2,
        Vector128<int> t3,
        out Vector128<int> r0,
        out Vector128<int> r1,
        out Vector128<int> r2,
        out Vector128<int> r3
    )
    {
        Vector128<int> x = SimdOps.ZipLower(t0, t2),
            y = SimdOps.ZipUpper(t0, t2),
            z = SimdOps.ZipLower(t1, t3),
            w = SimdOps.ZipUpper(t1, t3);
        r0 = SimdOps.ZipLower(x, z);
        r1 = SimdOps.ZipUpper(x, z);
        r2 = SimdOps.ZipLower(y, w);
        r3 = SimdOps.ZipUpper(y, w);
    }

    // STORE: the four pixels at `at` plus each lane >> 3, clipped to 0-255.
    private static void AddToRow(Span<byte> buffer, int at, Vector128<int> values) =>
        StoreRow(buffer[at..], LoadRow(buffer[at..]) + Vector128.ShiftRightArithmetic(values, 3));

    // Four pixels, a lane for each.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static Vector128<int> LoadRow(ReadOnlySpan<byte> row)
    {
        Vector128<byte> packed = Vector128.CreateScalar(MemoryMarshal.Read<uint>(row)).AsByte();
        return Vector128.WidenLower(Vector128.WidenLower(packed)).AsInt32();
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void StoreRow(Span<byte> row, Vector128<int> values)
    {
        Vector128<int> clipped = Vector128.Min(Vector128.Max(values, Vector128<int>.Zero), Vector128.Create(255));
        Vector128<ushort> words = Vector128.Narrow(clipped.AsUInt32(), clipped.AsUInt32());
        uint pixels = Vector128.Narrow(words, words).AsUInt32().ToScalar();
        MemoryMarshal.Write(row, in pixels);
    }

    internal static void SimpleVFilter16V128(Span<byte> p, int at, int stride, int thresh)
    {
        Vector128<short> thresh2 = Vector128.Create((short)(2 * thresh + 1));
        Span<byte> p1Row = p.Slice(at - 2 * stride, 16);
        Span<byte> p0Row = p.Slice(at - stride, 16);
        Span<byte> q0Row = p.Slice(at, 16);
        Span<byte> q1Row = p.Slice(at + stride, 16);
        (Vector128<ushort> p1Lo, Vector128<ushort> p1Hi) = Vector128.Widen(Vector128.Create((ReadOnlySpan<byte>)p1Row));
        (Vector128<ushort> p0Lo, Vector128<ushort> p0Hi) = Vector128.Widen(Vector128.Create((ReadOnlySpan<byte>)p0Row));
        (Vector128<ushort> q0Lo, Vector128<ushort> q0Hi) = Vector128.Widen(Vector128.Create((ReadOnlySpan<byte>)q0Row));
        (Vector128<ushort> q1Lo, Vector128<ushort> q1Hi) = Vector128.Widen(Vector128.Create((ReadOnlySpan<byte>)q1Row));

        Vector128<short> p0 = p0Lo.AsInt16();
        Vector128<short> q0 = q0Lo.AsInt16();
        SimpleLanes(p1Lo.AsInt16(), ref p0, ref q0, q1Lo.AsInt16(), thresh2);
        Vector128<short> p0High = p0Hi.AsInt16();
        Vector128<short> q0High = q0Hi.AsInt16();
        SimpleLanes(p1Hi.AsInt16(), ref p0High, ref q0High, q1Hi.AsInt16(), thresh2);
        Vector128.Narrow(p0.AsUInt16(), p0High.AsUInt16()).CopyTo(p0Row);
        Vector128.Narrow(q0.AsUInt16(), q0High.AsUInt16()).CopyTo(q0Row);
    }

    // NeedsFilter_C, then DoFilter2_C in the lanes that need it.
    private static void SimpleLanes(
        Vector128<short> p1,
        ref Vector128<short> p0,
        ref Vector128<short> q0,
        Vector128<short> q1,
        Vector128<short> thresh2
    )
    {
        Vector128<short> needs = Vector128.LessThanOrEqual(
            Vector128.Abs(p0 - q0) * Vector128.Create((short)4) + Vector128.Abs(p1 - q1),
            thresh2
        );
        Filter2Lanes(p1, p0, q0, q1, out Vector128<short> newP0, out Vector128<short> newQ0);
        p0 = Vector128.ConditionalSelect(needs, newP0, p0);
        q0 = Vector128.ConditionalSelect(needs, newQ0, q0);
    }

    // DoFilter2_C.
    private static void Filter2Lanes(
        Vector128<short> p1,
        Vector128<short> p0,
        Vector128<short> q0,
        Vector128<short> q1,
        out Vector128<short> newP0,
        out Vector128<short> newQ0
    )
    {
        Vector128<short> a = (q0 - p0) * Vector128.Create((short)3) + ClampLanes(p1 - q1, -128, 127);
        Vector128<short> a1 = ClampLanes(Vector128.ShiftRightArithmetic(a + Vector128.Create((short)4), 3), -16, 15);
        Vector128<short> a2 = ClampLanes(Vector128.ShiftRightArithmetic(a + Vector128.Create((short)3), 3), -16, 15);
        newP0 = ClampLanes(p0 + a2, 0, 255);
        newQ0 = ClampLanes(q0 - a1, 0, 255);
    }

    private static Vector128<short> ClampLanes(Vector128<short> value, short min, short max) =>
        Vector128.Min(Vector128.Max(value, Vector128.Create(min)), Vector128.Create(max));

    // FilterLoop26_C over a vertical edge: `size` (8 or 16) columns starting at `at`, rows at - 4 x stride to
    // at + 3 x stride.
    internal static void FilterLoop26V128(Span<byte> p, int at, int stride, int size, int thresh, int ithresh, int hevThresh) =>
        FilterColumns(p, at, stride, size, thresh, ithresh, hevThresh, six: true);

    // FilterLoop24_C over a vertical edge, as FilterLoop26V128.
    internal static void FilterLoop24V128(Span<byte> p, int at, int stride, int size, int thresh, int ithresh, int hevThresh) =>
        FilterColumns(p, at, stride, size, thresh, ithresh, hevThresh, six: false);

    private static void FilterColumns(
        Span<byte> p,
        int at,
        int stride,
        int size,
        int thresh,
        int ithresh,
        int hevThresh,
        bool six
    )
    {
        Span<Vector128<short>> low = stackalloc Vector128<short>[8];
        Span<Vector128<short>> high = stackalloc Vector128<short>[8];
        for (int r = 0; r < 8; r++)
        {
            int row = at + (r - 4) * stride;
            if (size == 16)
            {
                (Vector128<ushort> lo, Vector128<ushort> hi) = Vector128.Widen(
                    Vector128.Create((ReadOnlySpan<byte>)p.Slice(row, 16))
                );
                low[r] = lo.AsInt16();
                high[r] = hi.AsInt16();
            }
            else
            {
                Vector128<byte> bytes = Vector128.CreateScalar(MemoryMarshal.Read<ulong>(p.Slice(row, 8))).AsByte();
                low[r] = Vector128.WidenLower(bytes).AsInt16();
            }
        }

        int thresh2 = 2 * thresh + 1;
        FilterLanes(low, thresh2, ithresh, hevThresh, six);
        if (size == 16)
            FilterLanes(high, thresh2, ithresh, hevThresh, six);

        for (int r = six ? 1 : 2; r < (six ? 7 : 6); r++)
        {
            int row = at + (r - 4) * stride;
            if (size == 16)
            {
                Vector128.Narrow(low[r].AsUInt16(), high[r].AsUInt16()).CopyTo(p.Slice(row, 16));
            }
            else
            {
                ulong bytes = Vector128.Narrow(low[r].AsUInt16(), low[r].AsUInt16()).AsUInt64().ToScalar();
                MemoryMarshal.Write(p.Slice(row, 8), in bytes);
            }
        }
    }

    // One lane per column, rows p3, p2, p1, p0, q0, q1, q2, q3: NeedsFilter2_C, then Hev's lanes DoFilter2_C and the
    // others DoFilter6_C (six) or DoFilter4_C.
    // The same over a horizontal edge: eight rows at a time, turned so that a vector holds a column of them.
    internal static void FilterRowsV128(
        Span<byte> p,
        int at,
        int stride,
        int size,
        int thresh,
        int ithresh,
        int hevThresh,
        bool six
    )
    {
        Span<Vector128<short>> lanes = stackalloc Vector128<short>[8];
        for (int y = 0; y < size; y += 8)
        {
            Span<byte> block = p[(at - 4 + (y * stride))..];
            for (int r = 0; r < 8; r++)
            {
                ulong row = MemoryMarshal.Read<ulong>(block[(r * stride)..]);
                lanes[r] = Vector128.WidenLower(Vector128.CreateScalar(row).AsByte()).AsInt16();
            }
            Turn(lanes);
            FilterLanes(lanes, (2 * thresh) + 1, ithresh, hevThresh, six);
            Turn(lanes);
            for (int r = 0; r < 8; r++)
            {
                ulong row = Vector128.Narrow(lanes[r].AsUInt16(), lanes[r].AsUInt16()).AsUInt64().ToScalar();
                MemoryMarshal.Write(block[(r * stride)..], in row);
            }
        }
    }

    // Rows to columns of an 8x8 block.
    private static void Turn(Span<Vector128<short>> x)
    {
        Vector128<short> a0 = SimdOps.ZipLower(x[0], x[4]),
            a1 = SimdOps.ZipUpper(x[0], x[4]),
            a2 = SimdOps.ZipLower(x[1], x[5]),
            a3 = SimdOps.ZipUpper(x[1], x[5]),
            a4 = SimdOps.ZipLower(x[2], x[6]),
            a5 = SimdOps.ZipUpper(x[2], x[6]),
            a6 = SimdOps.ZipLower(x[3], x[7]),
            a7 = SimdOps.ZipUpper(x[3], x[7]);
        Vector128<short> b0 = SimdOps.ZipLower(a0, a4),
            b1 = SimdOps.ZipUpper(a0, a4),
            b2 = SimdOps.ZipLower(a1, a5),
            b3 = SimdOps.ZipUpper(a1, a5),
            b4 = SimdOps.ZipLower(a2, a6),
            b5 = SimdOps.ZipUpper(a2, a6),
            b6 = SimdOps.ZipLower(a3, a7),
            b7 = SimdOps.ZipUpper(a3, a7);
        x[0] = SimdOps.ZipLower(b0, b4);
        x[1] = SimdOps.ZipUpper(b0, b4);
        x[2] = SimdOps.ZipLower(b1, b5);
        x[3] = SimdOps.ZipUpper(b1, b5);
        x[4] = SimdOps.ZipLower(b2, b6);
        x[5] = SimdOps.ZipUpper(b2, b6);
        x[6] = SimdOps.ZipLower(b3, b7);
        x[7] = SimdOps.ZipUpper(b3, b7);
    }

    private static void FilterLanes(Span<Vector128<short>> rows, int thresh2, int ithresh, int hevThresh, bool six)
    {
        Vector128<short> p3 = rows[0];
        Vector128<short> p2 = rows[1];
        Vector128<short> p1 = rows[2];
        Vector128<short> p0 = rows[3];
        Vector128<short> q0 = rows[4];
        Vector128<short> q1 = rows[5];
        Vector128<short> q2 = rows[6];
        Vector128<short> q3 = rows[7];

        Vector128<short> it = Vector128.Create((short)ithresh);
        Vector128<short> needs =
            Vector128.LessThanOrEqual(
                Vector128.Abs(p0 - q0) * Vector128.Create((short)4) + Vector128.Abs(p1 - q1),
                Vector128.Create((short)thresh2)
            )
            & Vector128.LessThanOrEqual(Vector128.Abs(p3 - p2), it)
            & Vector128.LessThanOrEqual(Vector128.Abs(p2 - p1), it)
            & Vector128.LessThanOrEqual(Vector128.Abs(p1 - p0), it)
            & Vector128.LessThanOrEqual(Vector128.Abs(q3 - q2), it)
            & Vector128.LessThanOrEqual(Vector128.Abs(q2 - q1), it)
            & Vector128.LessThanOrEqual(Vector128.Abs(q1 - q0), it);
        Vector128<short> hevLimit = Vector128.Create((short)hevThresh);
        Vector128<short> hev =
            Vector128.GreaterThan(Vector128.Abs(p1 - p0), hevLimit) | Vector128.GreaterThan(Vector128.Abs(q1 - q0), hevLimit);
        Vector128<short> two = needs & hev;
        Vector128<short> wide = Vector128.AndNot(needs, hev);

        Filter2Lanes(p1, p0, q0, q1, out Vector128<short> twoP0, out Vector128<short> twoQ0);
        Vector128<short> newP2 = p2;
        Vector128<short> newQ2 = q2;
        Vector128<short> newP1;
        Vector128<short> newP0;
        Vector128<short> newQ0;
        Vector128<short> newQ1;
        if (six)
        {
            Vector128<short> a = ClampLanes((q0 - p0) * Vector128.Create((short)3) + ClampLanes(p1 - q1, -128, 127), -128, 127);
            Vector128<short> round = Vector128.Create((short)63);
            Vector128<short> a1 = Vector128.ShiftRightArithmetic(a * Vector128.Create((short)27) + round, 7);
            Vector128<short> a2 = Vector128.ShiftRightArithmetic(a * Vector128.Create((short)18) + round, 7);
            Vector128<short> a3 = Vector128.ShiftRightArithmetic(a * Vector128.Create((short)9) + round, 7);
            newP2 = ClampLanes(p2 + a3, 0, 255);
            newP1 = ClampLanes(p1 + a2, 0, 255);
            newP0 = ClampLanes(p0 + a1, 0, 255);
            newQ0 = ClampLanes(q0 - a1, 0, 255);
            newQ1 = ClampLanes(q1 - a2, 0, 255);
            newQ2 = ClampLanes(q2 - a3, 0, 255);
        }
        else
        {
            Vector128<short> a = (q0 - p0) * Vector128.Create((short)3);
            Vector128<short> a1 = ClampLanes(Vector128.ShiftRightArithmetic(a + Vector128.Create((short)4), 3), -16, 15);
            Vector128<short> a2 = ClampLanes(Vector128.ShiftRightArithmetic(a + Vector128.Create((short)3), 3), -16, 15);
            Vector128<short> a3 = Vector128.ShiftRightArithmetic(a1 + Vector128<short>.One, 1);
            newP1 = ClampLanes(p1 + a3, 0, 255);
            newP0 = ClampLanes(p0 + a2, 0, 255);
            newQ0 = ClampLanes(q0 - a1, 0, 255);
            newQ1 = ClampLanes(q1 - a3, 0, 255);
        }

        rows[1] = Vector128.ConditionalSelect(wide, newP2, p2);
        rows[2] = Vector128.ConditionalSelect(wide, newP1, p1);
        rows[3] = Vector128.ConditionalSelect(two, twoP0, Vector128.ConditionalSelect(wide, newP0, p0));
        rows[4] = Vector128.ConditionalSelect(two, twoQ0, Vector128.ConditionalSelect(wide, newQ0, q0));
        rows[5] = Vector128.ConditionalSelect(wide, newQ1, q1);
        rows[6] = Vector128.ConditionalSelect(wide, newQ2, q2);
    }
}
