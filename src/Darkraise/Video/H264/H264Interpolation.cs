using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace Darkraise.Video.H264;

/// <summary>Takes blocks from between the samples of a picture, and mixes them (ITU-T H.264, 8.4.2.2 and 8.4.2.3).</summary>
/// <remarks>Vectors take eight samples at once, also where fewer are wanted: sources and targets have as many behind the block.</remarks>
internal static class H264Interpolation
{
    /// <summary>The rows of what a block is made from lie this far apart.</summary>
    internal const int BlockStride = 16;

    // How many samples before a block, and in all beside it, its halves need.
    internal const int Before = 2;
    internal const int Around = 5;

    private const int Lanes = 8;

    // With more bits sums of colours do not fit into 16 bits.
    private const int MostOfShortColors = 1023;

    /// <summary>Takes a block of brightness.</summary>
    /// <param name="source">The samples.</param>
    /// <param name="at">Where the block begins there.</param>
    /// <param name="stride">How far its rows lie apart.</param>
    /// <param name="target">Where it goes.</param>
    /// <param name="width">4, 8 or 16.</param>
    /// <param name="height">4, 8 or 16.</param>
    /// <param name="x">How many quarters of a sample it lies to the right.</param>
    /// <param name="y">How many it lies below.</param>
    /// <param name="most">The greatest sample.</param>
    internal static void TakeBrightness(
        ReadOnlySpan<ushort> source,
        int at,
        int stride,
        Span<ushort> target,
        int width,
        int height,
        int x,
        int y,
        int most
    )
    {
        // All that the kernels read lies in this part.
        bool isWhole = (x | y) == 0;
        int first = isWhole ? at : at - Before * stride - Before,
            rows = height - 1 + (isWhole ? 0 : Around - Before),
            last = at + rows * stride + Math.Max(width, Lanes) + (isWhole ? 0 : Around - Before);
        ref ushort begin = ref MemoryMarshal.GetReference(source[first..last]);
        ref ushort from = ref Unsafe.Add(ref begin, at - first);
        ref ushort to = ref MemoryMarshal.GetReference(target[..(BlockStride * height)]);
        // Quarters are the mean of the two halves, or samples, that are nearest.
        if (y == 0)
        {
            if (x == 0)
            {
                Copy(ref from, stride, ref to, width, height);
                return;
            }

            Across(ref from, stride, ref to, width, height, most);
            if (x != 2)
                Mix(ref Unsafe.Add(ref from, x >> 1), stride, ref to, width, height);
            return;
        }

        if (x == 0)
        {
            Down(ref from, stride, ref to, width, height, most);
            if (y != 2)
                Mix(ref Unsafe.Add(ref from, (y >> 1) * stride), stride, ref to, width, height);
            return;
        }

        Span<ushort> other = stackalloc ushort[BlockStride * 16];
        ref ushort second = ref MemoryMarshal.GetReference(other);
        if (x != 2 && y != 2)
        {
            Across(ref Unsafe.Add(ref from, (y >> 1) * stride), stride, ref to, width, height, most);
            Down(ref Unsafe.Add(ref from, x >> 1), stride, ref second, width, height, most);
            Mix(ref second, BlockStride, ref to, width, height);
            return;
        }

        Middle(ref from, stride, ref to, width, height, most);
        if (x != 2)
            Down(ref Unsafe.Add(ref from, x >> 1), stride, ref second, width, height, most);
        else if (y != 2)
            Across(ref Unsafe.Add(ref from, (y >> 1) * stride), stride, ref second, width, height, most);
        else
            return;
        Mix(ref second, BlockStride, ref to, width, height);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<ushort> Load(ref ushort from, int at) => Vector128.LoadUnsafe(ref Unsafe.Add(ref from, at));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Store(Vector128<ushort> value, ref ushort to, int at) => value.StoreUnsafe(ref Unsafe.Add(ref to, at));

    private static void Copy(ref ushort from, int stride, ref ushort to, int width, int height)
    {
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x += Lanes)
                Store(Load(ref from, y * stride + x), ref to, y * BlockStride + x);
        }
    }

    // The mean of two samples, where a half counts as one.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<ushort> Mean(Vector128<ushort> a, Vector128<ushort> b) => (a | b) - ((a ^ b) >>> 1);

    private static void Mix(ref ushort from, int stride, ref ushort to, int width, int height)
    {
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x += Lanes)
            {
                int at = y * BlockStride + x;
                Store(Mean(Load(ref to, at), Load(ref from, y * stride + x)), ref to, at);
            }
        }
    }

    // Takes the halves between samples that lie a step apart. The sums of 8 bits fit into 16.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Take(ref ushort from, int step, int stride, ref ushort to, int width, int height, int most)
    {
        bool isShort = most == byte.MaxValue;
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x += Lanes)
            {
                ref ushort one = ref Unsafe.Add(ref from, y * stride + x);
                Vector128<ushort> outer = Load(ref one, -2 * step) + Load(ref one, 3 * step),
                    between = Load(ref one, -step) + Load(ref one, 2 * step),
                    inner = Load(ref one, 0) + Load(ref one, step),
                    value;
                if (isShort)
                {
                    Vector128<short> sum = outer.AsInt16() + (((inner << 2) - between).AsInt16() * Vector128.Create((short)5));
                    sum = sum + Vector128.Create((short)16) >> 5;
                    value = Vector128.Min(Vector128.Max(sum, Vector128<short>.Zero), Vector128.Create((short)most)).AsUInt16();
                }
                else
                {
                    value = Vector128.Narrow(
                        Limit(
                            Weigh(Vector128.WidenLower(outer), Vector128.WidenLower(between), Vector128.WidenLower(inner)),
                            5,
                            most
                        ),
                        Limit(
                            Weigh(Vector128.WidenUpper(outer), Vector128.WidenUpper(between), Vector128.WidenUpper(inner)),
                            5,
                            most
                        )
                    );
                }

                Store(value, ref to, y * BlockStride + x);
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<int> Weigh(Vector128<uint> outer, Vector128<uint> between, Vector128<uint> inner) =>
        outer.AsInt32() + ((inner << 2) - between).AsInt32() * Vector128.Create(5);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<uint> Limit(Vector128<int> sum, int shift, int most)
    {
        sum = sum + Vector128.Create(1 << shift - 1) >> shift;
        return Vector128.Min(Vector128.Max(sum, Vector128<int>.Zero), Vector128.Create(most)).AsUInt32();
    }

    private static void Across(ref ushort from, int stride, ref ushort to, int width, int height, int most) =>
        Take(ref from, 1, stride, ref to, width, height, most);

    private static void Down(ref ushort from, int stride, ref ushort to, int width, int height, int most) =>
        Take(ref from, stride, stride, ref to, width, height, most);

    // Halves in both directions, which are rounded only once.
    private static void Middle(ref ushort from, int stride, ref ushort to, int width, int height, int most)
    {
        const int Half = Lanes / 2;
        Span<int> sums = stackalloc int[BlockStride * (16 + Around)];
        ref int rows = ref MemoryMarshal.GetReference(sums);
        for (int y = 0; y < height + Around; y++)
        {
            for (int x = 0; x < width; x += Lanes)
            {
                ref ushort one = ref Unsafe.Add(ref from, (y - Before) * stride + x);
                Vector128<ushort> outer = Load(ref one, -2) + Load(ref one, 3),
                    between = Load(ref one, -1) + Load(ref one, 2),
                    inner = Load(ref one, 0) + Load(ref one, 1);
                ref int sum = ref Unsafe.Add(ref rows, y * BlockStride + x);
                Weigh(Vector128.WidenLower(outer), Vector128.WidenLower(between), Vector128.WidenLower(inner))
                    .StoreUnsafe(ref sum);
                Weigh(Vector128.WidenUpper(outer), Vector128.WidenUpper(between), Vector128.WidenUpper(inner))
                    .StoreUnsafe(ref Unsafe.Add(ref sum, Half));
            }
        }

        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x += Lanes)
            {
                ref int one = ref Unsafe.Add(ref rows, y * BlockStride + x);
                Vector128<ushort> value = Vector128.Narrow(Sum(ref one, most), Sum(ref Unsafe.Add(ref one, Half), most));
                Store(value, ref to, y * BlockStride + x);
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static Vector128<uint> Sum(ref int one, int most)
        {
            Vector128<int> outer = Row(ref one, 0) + Row(ref one, 5),
                between = Row(ref one, 1) + Row(ref one, 4),
                inner = Row(ref one, 2) + Row(ref one, 3);
            return Limit(outer + ((inner << 2) - between) * Vector128.Create(5), 10, most);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static Vector128<int> Row(ref int one, int row) => Vector128.LoadUnsafe(ref Unsafe.Add(ref one, row * BlockStride));
    }

    /// <summary>Takes a block of a colour, whose place is told in eighths of a sample.</summary>
    internal static void TakeColor(
        ReadOnlySpan<ushort> source,
        int at,
        int stride,
        Span<ushort> target,
        int width,
        int height,
        int x,
        int y,
        int most
    )
    {
        const int Behind = 9;
        ref ushort from = ref MemoryMarshal.GetReference(source[at..(at + height * stride + Behind)]);
        ref ushort to = ref MemoryMarshal.GetReference(target[..(BlockStride * height)]);
        if ((x | y) == 0)
        {
            Copy(ref from, stride, ref to, width, height);
            return;
        }

        uint a = (uint)((8 - x) * (8 - y)),
            b = (uint)(x * (8 - y)),
            c = (uint)((8 - x) * y),
            d = (uint)(x * y);
        for (int row = 0; row < height; row++)
        {
            ref ushort upper = ref Unsafe.Add(ref from, row * stride);
            ref ushort lower = ref Unsafe.Add(ref upper, stride);
            Vector128<ushort> p = Load(ref upper, 0),
                q = Load(ref upper, 1),
                r = Load(ref lower, 0),
                s = Load(ref lower, 1),
                value;
            if (most <= MostOfShortColors)
                value =
                    p * Vector128.Create((ushort)a)
                        + q * Vector128.Create((ushort)b)
                        + r * Vector128.Create((ushort)c)
                        + s * Vector128.Create((ushort)d)
                        + Vector128.Create((ushort)32)
                    >>> 6;
            else
                value = Vector128.Narrow(
                    Weigh4(Vector128.WidenLower(p), Vector128.WidenLower(q), Vector128.WidenLower(r), Vector128.WidenLower(s)),
                    Weigh4(Vector128.WidenUpper(p), Vector128.WidenUpper(q), Vector128.WidenUpper(r), Vector128.WidenUpper(s))
                );
            Store(value, ref to, row * BlockStride);
        }

        Vector128<uint> Weigh4(Vector128<uint> p, Vector128<uint> q, Vector128<uint> r, Vector128<uint> s) =>
            p * a + q * b + r * c + s * d + Vector128.Create(32u) >>> 6;
    }

    /// <summary>Puts the mean of two blocks.</summary>
    internal static void PutMean(
        ReadOnlySpan<ushort> first,
        ReadOnlySpan<ushort> second,
        Span<ushort> target,
        int stride,
        int width,
        int height
    )
    {
        for (int y = 0; y < height; y++)
        {
            ReadOnlySpan<ushort> a = first.Slice(y * BlockStride, width),
                b = second.Slice(y * BlockStride, width);
            Span<ushort> to = target.Slice(y * stride, width);
            int x = 0;
            for (; x + Lanes <= width; x += Lanes)
                Mean(Vector128.Create(a[x..]), Vector128.Create(b[x..])).CopyTo(to[x..]);
            for (; x < width; x++)
                to[x] = (ushort)(a[x] + b[x] + 1 >> 1);
        }
    }

    /// <summary>
    /// Puts the sum of two blocks times their factors, which is rounded and shifted, and then moved. For one block the second factor
    /// is 0.
    /// </summary>
    internal static void PutWeighted(
        ReadOnlySpan<ushort> first,
        ReadOnlySpan<ushort> second,
        Span<ushort> target,
        int stride,
        int width,
        int height,
        int ofFirst,
        int ofSecond,
        int shift,
        int offset,
        int most
    )
    {
        const int Half = Lanes / 2;
        int round = shift > 0 ? 1 << shift - 1 : 0;
        for (int y = 0; y < height; y++)
        {
            ReadOnlySpan<ushort> a = first.Slice(y * BlockStride, width),
                b = second.Slice(y * BlockStride, width);
            Span<ushort> to = target.Slice(y * stride, width);
            int x = 0;
            for (; x + Lanes <= width; x += Lanes)
            {
                Vector128<ushort> p = Vector128.Create(a[x..]),
                    q = Vector128.Create(b[x..]);
                Vector128
                    .Narrow(
                        Weigh(Vector128.WidenLower(p), Vector128.WidenLower(q)),
                        Weigh(Vector128.WidenUpper(p), Vector128.WidenUpper(q))
                    )
                    .CopyTo(to[x..]);
            }

            if (x + Half <= width)
            {
                Vector128<uint> value = Weigh(
                    Vector128.WidenLower(Vector64.Create(a[x..]).ToVector128Unsafe()),
                    Vector128.WidenLower(Vector64.Create(b[x..]).ToVector128Unsafe())
                );
                Vector128.Narrow(value, value).GetLower().CopyTo(to[x..]);
                x += Half;
            }

            for (; x < width; x++)
                to[x] = (ushort)Math.Clamp((a[x] * ofFirst + b[x] * ofSecond + round >> shift) + offset, 0, most);
        }

        Vector128<uint> Weigh(Vector128<uint> p, Vector128<uint> q)
        {
            Vector128<int> value =
                (p.AsInt32() * ofFirst + q.AsInt32() * ofSecond + Vector128.Create(round) >> shift) + Vector128.Create(offset);
            return Vector128.Min(Vector128.Max(value, Vector128<int>.Zero), Vector128.Create(most)).AsUInt32();
        }
    }
}
