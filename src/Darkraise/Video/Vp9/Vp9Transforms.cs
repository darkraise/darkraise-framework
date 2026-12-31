using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Video.Vp9;

/// <summary>Makes differences of samples from the values of a transform, and adds them.</summary>
/// <remarks>After vpx_dsp/inv_txfm.c of libvpx 1.15.0 (BSD-3-Clause).</remarks>
internal static class Vp9Transforms
{
    /// <summary>Adds what the values of a transform stand for.</summary>
    /// <param name="values">The values, column after column; all are 0 afterwards.</param>
    /// <param name="used">All places with a value, put together with "or".</param>
    /// <param name="size">From 0 for 4 x 4 to 3 for 32 x 32.</param>
    /// <param name="kind">1 when the columns begin small, 2 when the rows do, 3 for both.</param>
    /// <param name="samples">Where the block begins.</param>
    /// <param name="stride">How many samples lie between two rows.</param>
    /// <param name="depth">How many bits a sample has.</param>
    internal static void Add(Span<int> values, int used, int size, int kind, Span<ushort> samples, int stride, int depth) =>
        Add(values, used, size, kind, samples, stride, depth, SimdSupport.Detected);

    /// <summary>The same with vectors of a width.</summary>
    internal static void Add(
        Span<int> values,
        int used,
        int size,
        int kind,
        Span<ushort> samples,
        int stride,
        int depth,
        SimdWidth vectors
    )
    {
        int width = 4 << size,
            most = (1 << depth) - 1;
        // Behind the last bit that is set in a row or a column there is nothing.
        int rows = LengthOf(used & width - 1),
            columns = LengthOf(used >> size + 2);
        if (used == 0 && kind == 0)
        {
            AddMean(values, size, samples, stride, most);
            return;
        }

        if (size == 0)
        {
            if (depth == 8)
                Add<Vp9Four<Vp9Narrow>>(values, rows, size, kind, ref samples[0], stride, most);
            else
                Add<Vp9Four<Vp9Wide>>(values, rows, size, kind, ref samples[0], stride, most);
        }
        else if (vectors == SimdWidth.V256)
        {
            if (depth == 8)
                Add<Vp9Eight<Vp9Narrow>>(values, rows, size, kind, ref samples[0], stride, most);
            else
                Add<Vp9Eight<Vp9Wide>>(values, rows, size, kind, ref samples[0], stride, most);
        }
        else if (depth == 8)
        {
            Add<Vp9Four<Vp9Narrow>>(values, rows, size, kind, ref samples[0], stride, most);
        }
        else
        {
            Add<Vp9Four<Vp9Wide>>(values, rows, size, kind, ref samples[0], stride, most);
        }

        values[..(columns * width)].Clear();

        static int LengthOf(int bits) => bits == 0 ? 1 : 2 << System.Numerics.BitOperations.Log2((uint)bits);
    }

    /// <summary>Adds what 16 values stand for that lose nothing.</summary>
    internal static void AddLossless(Span<int> values, Span<ushort> samples, int stride, int depth)
    {
        values = values[..16];
        for (int row = 0; row < 4; row++)
        {
            (int a, int c, int d, int b) = (values[row] >> 2, values[row + 4] >> 2, values[row + 8] >> 2, values[row + 12] >> 2);
            (values[row], values[row + 4], values[row + 8], values[row + 12]) = Mix(a, b, c, d);
        }

        for (int column = 0; column < 4; column++)
        {
            Span<int> own = values.Slice(4 * column, 4);
            (int a, int b, int c, int d) = Mix(own[0], own[3], own[1], own[2]);
            Change(ref samples[column], a);
            Change(ref samples[column + stride], b);
            Change(ref samples[column + 2 * stride], c);
            Change(ref samples[column + 3 * stride], d);
        }

        values.Clear();

        void Change(ref ushort sample, int difference) => sample = (ushort)Math.Clamp(sample + difference, 0, (1 << depth) - 1);

        static (int A, int B, int C, int D) Mix(int a, int b, int c, int d)
        {
            a += c;
            d -= b;
            int e = a - d >> 1;
            b = e - b;
            c = e - c;
            return (a - b, b, c, d + c);
        }
    }

    // One value alone makes the same difference everywhere.
    private static void AddMean(Span<int> values, int size, Span<ushort> samples, int stride, int most)
    {
        long half = (long)values[0] * 11585 + (1 << 13) >> 14;
        int bits = Math.Min(size + 4, 6);
        var difference = (int)((half * 11585 + (1 << 13) >> 14) + (1 << bits - 1) >> bits);
        values[0] = 0;
        // Whether it is added or taken away, nothing passes 16 bits before the limits hold.
        Vector128<ushort> more = Vector128.Create((ushort)Math.Clamp(difference, 0, most)),
            less = Vector128.Create((ushort)Math.Clamp(-difference, 0, most)),
            limit = Vector128.Create((ushort)most);
        int width = 4 << size;
        for (int row = 0; row < width; row++)
        {
            Span<ushort> line = samples.Slice(row * stride, width);
            if (width == 4)
            {
                foreach (ref ushort sample in line)
                    sample = (ushort)Math.Clamp(sample + difference, 0, most);
                continue;
            }

            foreach (ref Vector128<ushort> eight in MemoryMarshal.Cast<ushort, Vector128<ushort>>(line))
            {
                Vector128<ushort> sum = Vector128.Min(eight + more, limit);
                eight = Vector128.Max(sum, less) - less;
            }
        }
    }

    [SkipLocalsInit]
    private static void Add<T>(Span<int> values, int rows, int size, int kind, ref ushort samples, int stride, int most)
        where T : unmanaged, IVp9Lane<T>
    {
        int width = 4 << size,
            bits = Math.Min(size + 4, 6);
        Span<T> from = stackalloc T[32],
            to = stackalloc T[32];
        Span<int> between = stackalloc int[32 * 32];
        between = between[..(width * width)];
        ref int first = ref MemoryMarshal.GetReference(values[..(width * width)]);
        ref int second = ref MemoryMarshal.GetReference(between);
        // First the rows, several at a time, whose results lie row after row.
        for (int row = 0; row < width; row += T.Count)
        {
            if (row >= rows)
            {
                between[(row * width)..].Clear();
                break;
            }

            for (int i = 0; i < width; i++)
                from[i] = T.Load(ref Unsafe.Add(ref first, i * width + row));
            Transform(from, to, size, (kind & 2) != 0);
            for (int i = 0; i < width; i += T.Count)
            {
                T.Transpose(to.Slice(i, T.Count));
                for (int j = 0; j < T.Count; j++)
                    T.Store(to[i + j], ref Unsafe.Add(ref second, (row + j) * width + i));
            }
        }

        for (int column = 0; column < width; column += T.Count)
        {
            for (int i = 0; i < width; i++)
                from[i] = T.Load(ref Unsafe.Add(ref second, i * width + column));
            Transform(from, to, size, (kind & 1) != 0);
            for (int i = 0; i < width; i++)
                T.Add(to[i], bits, ref Unsafe.Add(ref samples, i * stride + column), most);
        }
    }

    private static void Transform<T>(ReadOnlySpan<T> from, Span<T> to, int size, bool isSine)
        where T : unmanaged, IVp9Lane<T>
    {
        switch (size)
        {
            case 0 when isSine:
                Sine4(from, to);
                break;
            case 0:
                Cosine4(from, 1, to);
                break;
            case 1 when isSine:
                Sine8(from, to);
                break;
            case 1:
                Cosine8(from, 1, to);
                break;
            case 2 when isSine:
                Sine16(from, to);
                break;
            case 2:
                Cosine16(from, 1, to);
                break;
            default:
                Cosine32(from, to);
                break;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static (T, T) Turn<T>(T a, T b, int m, int n)
        where T : unmanaged, IVp9Lane<T> => (T.Mix(a, m, b, -n), T.Mix(a, n, b, m));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static (T, T) TurnDown<T>(T a, T b, int m, int n)
        where T : unmanaged, IVp9Lane<T> => (T.Mix(a, -m, b, -n), T.Mix(a, -n, b, m));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static (T, T) Cross<T>(T a, T b)
        where T : unmanaged, IVp9Lane<T> => (a + b, a - b);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Cosine4<T>(ReadOnlySpan<T> from, int step, Span<T> to)
        where T : unmanaged, IVp9Lane<T>
    {
        (T b, T a) = Turn(from[0], from[2 * step], 11585, 11585);
        (T c, T d) = Turn(from[step], from[3 * step], 6270, 15137);
        (to[0], to[3]) = Cross(a, d);
        (to[1], to[2]) = Cross(b, c);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Cosine8<T>(ReadOnlySpan<T> from, int step, Span<T> to)
        where T : unmanaged, IVp9Lane<T>
    {
        Cosine4(from, 2 * step, to);
        (T a, T d) = Turn(from[step], from[7 * step], 3196, 16069);
        (T b, T c) = Turn(from[5 * step], from[3 * step], 13623, 9102);
        (a, b) = Cross(a, b);
        (d, c) = Cross(d, c);
        (b, c) = Turn(c, b, 11585, 11585);
        (T e, T f, T g, T h) = (to[0], to[1], to[2], to[3]);
        (to[0], to[7]) = Cross(e, d);
        (to[1], to[6]) = Cross(f, c);
        (to[2], to[5]) = Cross(g, b);
        (to[3], to[4]) = Cross(h, a);
    }

    private static void Cosine16<T>(ReadOnlySpan<T> from, int step, Span<T> to)
        where T : unmanaged, IVp9Lane<T>
    {
        Cosine8(from, 2 * step, to);
        (T a, T h) = Turn(from[step], from[15 * step], 1606, 16305);
        (T b, T g) = Turn(from[9 * step], from[7 * step], 12665, 10394);
        (T c, T f) = Turn(from[5 * step], from[11 * step], 7723, 14449);
        (T d, T e) = Turn(from[13 * step], from[3 * step], 15679, 4756);
        (a, b) = Cross(a, b);
        (d, c) = Cross(d, c);
        (e, f) = Cross(e, f);
        (h, g) = Cross(h, g);
        (b, g) = Turn(g, b, 6270, 15137);
        (c, f) = TurnDown(c, f, 6270, 15137);
        (a, d) = Cross(a, d);
        (b, c) = Cross(b, c);
        (h, e) = Cross(h, e);
        (g, f) = Cross(g, f);
        (c, f) = Turn(f, c, 11585, 11585);
        (d, e) = Turn(e, d, 11585, 11585);
        to = to[..16];
        Finish(to, 0, 16, h);
        Finish(to, 1, 16, g);
        Finish(to, 2, 16, f);
        Finish(to, 3, 16, e);
        Finish(to, 4, 16, d);
        Finish(to, 5, 16, c);
        Finish(to, 6, 16, b);
        Finish(to, 7, 16, a);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Finish<T>(Span<T> to, int at, int size, T odd)
        where T : unmanaged, IVp9Lane<T> => (to[at], to[size - 1 - at]) = Cross(to[at], odd);

    private static void Cosine32<T>(ReadOnlySpan<T> from, Span<T> to)
        where T : unmanaged, IVp9Lane<T>
    {
        from = from[..32];
        to = to[..32];
        Cosine16(from, 2, to);
        (T a, T p) = Turn(from[1], from[31], 804, 16364);
        (T b, T o) = Turn(from[17], from[15], 12140, 11003);
        (T c, T n) = Turn(from[9], from[23], 7005, 14811);
        (T d, T m) = Turn(from[25], from[7], 15426, 5520);
        (T e, T l) = Turn(from[5], from[27], 3981, 15893);
        (T f, T k) = Turn(from[21], from[11], 14053, 8423);
        (T g, T j) = Turn(from[13], from[19], 9760, 13160);
        (T h, T i) = Turn(from[29], from[3], 16207, 2404);
        (a, b) = Cross(a, b);
        (d, c) = Cross(d, c);
        (e, f) = Cross(e, f);
        (h, g) = Cross(h, g);
        (i, j) = Cross(i, j);
        (l, k) = Cross(l, k);
        (m, n) = Cross(m, n);
        (p, o) = Cross(p, o);
        (b, o) = Turn(o, b, 3196, 16069);
        (c, n) = TurnDown(c, n, 3196, 16069);
        (f, k) = Turn(k, f, 13623, 9102);
        (g, j) = TurnDown(g, j, 13623, 9102);
        (a, d) = Cross(a, d);
        (b, c) = Cross(b, c);
        (h, e) = Cross(h, e);
        (g, f) = Cross(g, f);
        (i, l) = Cross(i, l);
        (j, k) = Cross(j, k);
        (p, m) = Cross(p, m);
        (o, n) = Cross(o, n);
        (c, n) = Turn(n, c, 6270, 15137);
        (d, m) = Turn(m, d, 6270, 15137);
        (e, l) = TurnDown(e, l, 6270, 15137);
        (f, k) = TurnDown(f, k, 6270, 15137);
        (a, h) = Cross(a, h);
        (b, g) = Cross(b, g);
        (c, f) = Cross(c, f);
        (d, e) = Cross(d, e);
        (p, i) = Cross(p, i);
        (o, j) = Cross(o, j);
        (n, k) = Cross(n, k);
        (m, l) = Cross(m, l);
        (e, l) = Turn(l, e, 11585, 11585);
        (f, k) = Turn(k, f, 11585, 11585);
        (g, j) = Turn(j, g, 11585, 11585);
        (h, i) = Turn(i, h, 11585, 11585);
        Finish(to, 0, 32, p);
        Finish(to, 1, 32, o);
        Finish(to, 2, 32, n);
        Finish(to, 3, 32, m);
        Finish(to, 4, 32, l);
        Finish(to, 5, 32, k);
        Finish(to, 6, 32, j);
        Finish(to, 7, 32, i);
        Finish(to, 8, 32, h);
        Finish(to, 9, 32, g);
        Finish(to, 10, 32, f);
        Finish(to, 11, 32, e);
        Finish(to, 12, 32, d);
        Finish(to, 13, 32, c);
        Finish(to, 14, 32, b);
        Finish(to, 15, 32, a);
    }

    private static void Sine4<T>(ReadOnlySpan<T> from, Span<T> to)
        where T : unmanaged, IVp9Lane<T>
    {
        (T a, T b, T c, T d) = (from[0], from[1], from[2], from[3]);
        T sum = a - c + d;
        to[0] = T.Mix(a, 5283, b, 13377, c, 15212, d, 9929);
        to[1] = T.Mix(a, 9929, b, 13377, c, -5283, d, -15212);
        to[2] = T.Mix(sum, 13377, sum, 0);
        to[3] = T.Mix(a, 5283 + 9929, b, -13377, c, 15212 - 5283, d, 9929 - 15212);
    }

    // The products of two pairs, added and subtracted before they are rounded.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static (T, T) Pairs<T>(T a, int m, T b, int n, T c, int o, T d, int p)
        where T : unmanaged, IVp9Lane<T> => (T.Mix(a, m, b, n, c, o, d, p), T.Mix(a, m, b, n, c, -o, d, -p));

    private static void Sine8<T>(ReadOnlySpan<T> from, Span<T> to)
        where T : unmanaged, IVp9Lane<T>
    {
        from = from[..8];
        to = to[..8];
        (T a, T e) = Pairs(from[7], 16305, from[0], 1606, from[3], 10394, from[4], 12665);
        (T b, T f) = Pairs(from[7], 1606, from[0], -16305, from[3], 12665, from[4], -10394);
        (T c, T g) = Pairs(from[5], 14449, from[2], 7723, from[1], 4756, from[6], 15679);
        (T d, T h) = Pairs(from[5], 7723, from[2], -14449, from[1], 15679, from[6], -4756);
        (a, c) = Cross(a, c);
        (b, d) = Cross(b, d);
        (T i, T k) = Pairs(e, 15137, f, 6270, g, -6270, h, 15137);
        (T j, T l) = Pairs(e, 6270, f, -15137, g, 15137, h, 6270);
        (d, c) = Turn(c, d, 11585, 11585);
        (l, k) = Turn(k, l, 11585, 11585);
        (to[0], to[1], to[2], to[3]) = (a, -i, k, -c);
        (to[4], to[5], to[6], to[7]) = (d, -l, j, -b);
    }

    private static void Sine16<T>(ReadOnlySpan<T> from, Span<T> to)
        where T : unmanaged, IVp9Lane<T>
    {
        from = from[..16];
        to = to[..16];
        (T a, T i) = Pairs(from[15], 16364, from[0], 804, from[7], 11003, from[8], 12140);
        (T b, T j) = Pairs(from[15], 804, from[0], -16364, from[7], 12140, from[8], -11003);
        (T c, T k) = Pairs(from[13], 15893, from[2], 3981, from[5], 8423, from[10], 14053);
        (T d, T l) = Pairs(from[13], 3981, from[2], -15893, from[5], 14053, from[10], -8423);
        (T e, T m) = Pairs(from[11], 14811, from[4], 7005, from[3], 5520, from[12], 15426);
        (T f, T n) = Pairs(from[11], 7005, from[4], -14811, from[3], 15426, from[12], -5520);
        (T g, T o) = Pairs(from[9], 13160, from[6], 9760, from[1], 2404, from[14], 16207);
        (T h, T p) = Pairs(from[9], 9760, from[6], -13160, from[1], 16207, from[14], -2404);
        (a, e) = Cross(a, e);
        (b, f) = Cross(b, f);
        (c, g) = Cross(c, g);
        (d, h) = Cross(d, h);
        (T q, T s) = Pairs(i, 16069, j, 3196, m, -3196, n, 16069);
        (T r, T t) = Pairs(i, 3196, j, -16069, m, 16069, n, 3196);
        (T u, T w) = Pairs(k, 9102, l, 13623, o, -13623, p, 9102);
        (T v, T x) = Pairs(k, 13623, l, -9102, o, 9102, p, 13623);
        (a, c) = Cross(a, c);
        (b, d) = Cross(b, d);
        (i, k) = Pairs(e, 15137, f, 6270, g, -6270, h, 15137);
        (j, l) = Pairs(e, 6270, f, -15137, g, 15137, h, 6270);
        (q, u) = Cross(q, u);
        (r, v) = Cross(r, v);
        (m, o) = Pairs(s, 15137, t, 6270, w, -6270, x, 15137);
        (n, p) = Pairs(s, 6270, t, -15137, w, 15137, x, 6270);
        (to[0], to[1], to[2], to[3]) = (a, -q, m, -i);
        to[4] = T.Mix(k, 11585, l, 11585);
        to[5] = T.Mix(o, -11585, p, -11585);
        to[6] = T.Mix(u, 11585, v, 11585);
        to[7] = T.Mix(c, -11585, d, -11585);
        to[8] = T.Mix(c, 11585, d, -11585);
        to[9] = T.Mix(u, -11585, v, 11585);
        to[10] = T.Mix(o, 11585, p, -11585);
        to[11] = T.Mix(k, -11585, l, 11585);
        (to[12], to[13], to[14], to[15]) = (j, -n, r, -b);
    }
}
