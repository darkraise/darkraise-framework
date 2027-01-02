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
// one lane per row, transposing between them with cross-platform shuffles; the filters run one lane per column, since every
// column of a vertical edge is filtered on its own; the rows of a horizontal edge are turned into columns first.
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
        FilterColumns(p, default, at, stride, size, thresh, ithresh, hevThresh, six: true);

    // FilterLoop24_C over a vertical edge, as FilterLoop26V128.
    internal static void FilterLoop24V128(Span<byte> p, int at, int stride, int size, int thresh, int ithresh, int hevThresh) =>
        FilterColumns(p, default, at, stride, size, thresh, ithresh, hevThresh, six: false);

    // Sixteen columns, or eight, or with a second plane the same eight of both.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    internal static void FilterColumns(
        Span<byte> p,
        Span<byte> other,
        int at,
        int stride,
        int size,
        int thresh,
        int ithresh,
        int hevThresh,
        bool six
    )
    {
        ref byte first = ref MemoryMarshal.GetReference(p.Slice(at - 4 * stride, 7 * stride + size));
        bool two = !other.IsEmpty;
        ref byte second = ref two ? ref MemoryMarshal.GetReference(other.Slice(at - 4 * stride, 7 * stride + size)) : ref first;
        EdgeRows rows = default;
        for (int r = 0; r < 8; r++)
        {
            ref byte row = ref Unsafe.Add(ref first, r * stride);
            rows[r] =
                size == 16
                    ? Vector128.LoadUnsafe(ref row)
                    : SimdOps
                        .ZipLower(
                            Vector128.CreateScalarUnsafe(Unsafe.ReadUnaligned<long>(ref row)),
                            Vector128.CreateScalarUnsafe(Unsafe.ReadUnaligned<long>(ref Unsafe.Add(ref second, r * stride)))
                        )
                        .AsByte();
        }

        if (!FilterEdge(ref rows, thresh, ithresh, hevThresh, six))
            return;
        for (int r = six ? 1 : 2; r < (six ? 7 : 6); r++)
        {
            ref byte row = ref Unsafe.Add(ref first, r * stride);
            if (size == 16)
            {
                rows[r].StoreUnsafe(ref row);
                continue;
            }

            Unsafe.WriteUnaligned(ref row, rows[r].AsUInt64().ToScalar());
            if (two)
                Unsafe.WriteUnaligned(ref Unsafe.Add(ref second, r * stride), rows[r].AsUInt64().GetElement(1));
        }
    }

    // The same over a horizontal edge: 16 rows, or 8 that come twice, or 8 of each of two planes, turned so that a vector
    // holds a column of them.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    internal static void FilterRowsV128(
        Span<byte> p,
        Span<byte> other,
        int at,
        int stride,
        int size,
        int thresh,
        int ithresh,
        int hevThresh,
        bool six
    )
    {
        ref byte first = ref MemoryMarshal.GetReference(p.Slice(at - 4, (size - 1) * stride + 8));
        ref byte second = ref first;
        if (!other.IsEmpty)
            second = ref MemoryMarshal.GetReference(other.Slice(at - 4, (size - 1) * stride + 8));
        else if (size == 16)
            second = ref Unsafe.Add(ref first, 8 * stride);
        Vector128<short> low = Vector128.Create((short)0xFF);
        EdgeRows rows = default;
        for (int r = 0; r < 4; r++)
        {
            ref byte row = ref Unsafe.Add(ref first, r * 2 * stride);
            rows[r] = (Widened(ref row) | (Widened(ref Unsafe.Add(ref row, stride)) << 8)).AsByte();
            row = ref Unsafe.Add(ref second, r * 2 * stride);
            rows[r + 4] = (Widened(ref row) | (Widened(ref Unsafe.Add(ref row, stride)) << 8)).AsByte();
        }

        Turn(ref rows);
        if (!FilterEdge(ref rows, thresh, ithresh, hevThresh, six))
            return;
        Turn(ref rows);
        for (int r = 0; r < 8; r++)
        {
            Vector128<short> both = rows[r].AsInt16();
            Vector128<ulong> bytes = Vector128.Narrow((both & low).AsUInt16(), both.AsUInt16() >>> 8).AsUInt64();
            ref byte row = ref Unsafe.Add(ref r < 4 ? ref first : ref second, (r & 3) * 2 * stride);
            Unsafe.WriteUnaligned(ref row, bytes.ToScalar());
            Unsafe.WriteUnaligned(ref Unsafe.Add(ref row, stride), bytes.GetElement(1));
        }

        static Vector128<short> Widened(ref byte row) =>
            Vector128.WidenLower(Vector128.CreateScalar(Unsafe.ReadUnaligned<ulong>(ref row)).AsByte()).AsInt16();
    }

    // The rows p3, p2, p1, p0, q0, q1, q2 and q3 along an edge.
    [InlineArray(8)]
    private struct EdgeRows
    {
        private Vector128<byte> _row;
    }

    // Rows to columns of an 8x8 block.
    private static void Turn(ref EdgeRows rows)
    {
        Vector128<short> a0 = SimdOps.ZipLower(rows[0].AsInt16(), rows[4].AsInt16()),
            a1 = SimdOps.ZipUpper(rows[0].AsInt16(), rows[4].AsInt16()),
            a2 = SimdOps.ZipLower(rows[1].AsInt16(), rows[5].AsInt16()),
            a3 = SimdOps.ZipUpper(rows[1].AsInt16(), rows[5].AsInt16()),
            a4 = SimdOps.ZipLower(rows[2].AsInt16(), rows[6].AsInt16()),
            a5 = SimdOps.ZipUpper(rows[2].AsInt16(), rows[6].AsInt16()),
            a6 = SimdOps.ZipLower(rows[3].AsInt16(), rows[7].AsInt16()),
            a7 = SimdOps.ZipUpper(rows[3].AsInt16(), rows[7].AsInt16());
        Vector128<short> b0 = SimdOps.ZipLower(a0, a4),
            b1 = SimdOps.ZipUpper(a0, a4),
            b2 = SimdOps.ZipLower(a1, a5),
            b3 = SimdOps.ZipUpper(a1, a5),
            b4 = SimdOps.ZipLower(a2, a6),
            b5 = SimdOps.ZipUpper(a2, a6),
            b6 = SimdOps.ZipLower(a3, a7),
            b7 = SimdOps.ZipUpper(a3, a7);
        rows[0] = SimdOps.ZipLower(b0, b4).AsByte();
        rows[1] = SimdOps.ZipUpper(b0, b4).AsByte();
        rows[2] = SimdOps.ZipLower(b1, b5).AsByte();
        rows[3] = SimdOps.ZipUpper(b1, b5).AsByte();
        rows[4] = SimdOps.ZipLower(b2, b6).AsByte();
        rows[5] = SimdOps.ZipUpper(b2, b6).AsByte();
        rows[6] = SimdOps.ZipLower(b3, b7).AsByte();
        rows[7] = SimdOps.ZipUpper(b3, b7).AsByte();
    }

    // NeedsFilter2_C, then Hev's lanes DoFilter2_C and the others DoFilter6_C (six) or DoFilter4_C, a byte for each pixel
    // along the edge: dec_sse2.c's arithmetic, on samples less 128 that saturate where the C code clips. Gives false when
    // no pixel needs it.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static bool FilterEdge(ref EdgeRows rows, int thresh, int ithresh, int hevThresh, bool six)
    {
        Vector128<byte> p1 = rows[2],
            p0 = rows[3],
            q0 = rows[4],
            q1 = rows[5];
        Vector128<byte> p1p0 = Distance(p1, p0),
            q1q0 = Distance(q1, q0);
        Vector128<byte> inner = Vector128.Max(
            Vector128.Max(p1p0, q1q0),
            Vector128.Max(
                Vector128.Max(Distance(rows[0], rows[1]), Distance(rows[1], p1)),
                Vector128.Max(Distance(rows[7], rows[6]), Distance(rows[6], q1))
            )
        );
        Vector128<byte> p0q0 = Distance(p0, q0);
        Vector128<byte> edge = Vector128.AddSaturate(
            Vector128.AddSaturate(p0q0, p0q0),
            ((Distance(p1, q1) & Vector128.Create((byte)0xFE)).AsUInt16() >>> 1).AsByte()
        );
        Vector128<sbyte> needs = (
            Vector128.LessThanOrEqual(edge, Vector128.Create((byte)thresh))
            & Vector128.LessThanOrEqual(inner, Vector128.Create((byte)ithresh))
        ).AsSByte();
        if (needs == Vector128<sbyte>.Zero)
            return false;

        Vector128<sbyte> hev = Vector128.GreaterThan(Vector128.Max(p1p0, q1q0), Vector128.Create((byte)hevThresh)).AsSByte();
        Vector128<sbyte> sp1 = Signed(p1),
            sp0 = Signed(p0),
            sq0 = Signed(q0),
            sq1 = Signed(q1);
        Vector128<sbyte> outer = Vector128.SubtractSaturate(sp1, sq1);
        Vector128<sbyte> step = Vector128.SubtractSaturate(sq0, sp0);
        Vector128<sbyte> delta = six ? outer : outer & hev;
        delta = Vector128.AddSaturate(delta, step);
        delta = Vector128.AddSaturate(delta, step);
        delta = Vector128.AddSaturate(delta, step) & needs;

        Vector128<sbyte> near = six ? delta & hev : delta;
        Vector128<sbyte> up = Vector128.AddSaturate(near, Vector128.Create((sbyte)3)) >> 3;
        Vector128<sbyte> down = Vector128.AddSaturate(near, Vector128.Create((sbyte)4)) >> 3;
        sp0 = Vector128.AddSaturate(sp0, up);
        sq0 = Vector128.SubtractSaturate(sq0, down);
        if (six)
        {
            Vector128<short> nine = Vector128.Create((short)9);
            Vector128<sbyte> far = Vector128.AndNot(delta, hev);
            Vector128<short> low = Vector128.WidenLower(far) * nine,
                high = Vector128.WidenUpper(far) * nine;
            Vector128<short> sumLow = low + Vector128.Create((short)63),
                sumHigh = high + Vector128.Create((short)63);
            Vector128<sbyte> sp2 = Signed(rows[1]),
                sq2 = Signed(rows[6]);
            Move(ref sp2, ref sq2, sumLow, sumHigh);
            sumLow += low;
            sumHigh += high;
            Move(ref sp1, ref sq1, sumLow, sumHigh);
            Move(ref sp0, ref sq0, sumLow + low, sumHigh + high);
            rows[1] = Unsigned(sp2);
            rows[6] = Unsigned(sq2);
        }
        else
        {
            Vector128<sbyte> half = Vector128.AndNot((down + Vector128<sbyte>.One) >> 1, hev);
            sp1 = Vector128.AddSaturate(sp1, half);
            sq1 = Vector128.SubtractSaturate(sq1, half);
        }

        rows[2] = Unsigned(sp1);
        rows[3] = Unsigned(sp0);
        rows[4] = Unsigned(sq0);
        rows[5] = Unsigned(sq1);
        return true;

        static Vector128<byte> Distance(Vector128<byte> a, Vector128<byte> b) =>
            Vector128.SubtractSaturate(a, b) | Vector128.SubtractSaturate(b, a);

        static Vector128<sbyte> Signed(Vector128<byte> samples) => (samples ^ Vector128.Create((byte)0x80)).AsSByte();

        static Vector128<byte> Unsigned(Vector128<sbyte> samples) => samples.AsByte() ^ Vector128.Create((byte)0x80);

        static void Move(ref Vector128<sbyte> p, ref Vector128<sbyte> q, Vector128<short> low, Vector128<short> high)
        {
            Vector128<sbyte> by = Vector128.NarrowWithSaturation(low >> 7, high >> 7);
            p = Vector128.AddSaturate(p, by);
            q = Vector128.SubtractSaturate(q, by);
        }
    }
}
