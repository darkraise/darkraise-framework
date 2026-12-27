// Ported from djvu-rs 0.43.0 (crate djvu-iw44), MIT License, Copyright (c) 2026 Lev Matyushkin.

using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace Darkraise.Documents.Djvu.Wavelets;

/// <summary>Makes samples of wavelets, from the coarse ones to the fine ones (DjVu 3 specification, appendix 1).</summary>
internal static class WaveletTransform
{
    /// <summary>Restores the samples in place.</summary>
    /// <param name="data">The numbers.</param>
    /// <param name="width">The width of the picture.</param>
    /// <param name="height">Its height.</param>
    /// <param name="stride">From one row to the next; at least the width.</param>
    /// <param name="shift">The power of two of the coarsest step.</param>
    /// <param name="cancellationToken">Ends the work.</param>
    internal static void Restore(
        Span<short> data,
        int width,
        int height,
        int stride,
        int shift,
        CancellationToken cancellationToken
    )
    {
        for (; shift >= 0; shift--)
        {
            cancellationToken.ThrowIfCancellationRequested();
            RestoreColumns(data, width, height, stride, shift);
            cancellationToken.ThrowIfCancellationRequested();
            for (int y = 0; y < height; y += 1 << shift)
                RestoreRow(data.Slice(y * stride, width), shift);
        }
    }

    private static void RestoreRow(Span<short> row, int shift)
    {
        int last = (row.Length - 1) >> shift,
            before3,
            before = 0,
            after = 0,
            after3 = last >= 1 ? row[1 << shift] : 0;
        for (int k = 0; k <= last; k += 2)
        {
            before3 = before;
            before = after;
            after = after3;
            // DjVuLibre keeps the number before in two places near the end of short rows, and the pictures count on it.
            after3 =
                k + 3 <= last ? row[(k + 3) << shift]
                : k is 2 or 4 ? after
                : 0;
            ref short value = ref row[k << shift];
            value = (short)(value - (((9 * (before + after)) - (before3 + after3) + 16) >> 5));
        }

        for (int k = 1; k <= last; k += 2)
        {
            ref short value = ref row[k << shift];
            int near = row[(k - 1) << shift];
            if (k == last)
                value = (short)(value + near);
            else if (k < 3 || k + 3 > last)
                value = (short)(value + ((near + row[(k + 1) << shift] + 1) >> 1));
            else
                value = (short)(
                    value + (((9 * (near + row[(k + 1) << shift])) - (row[(k - 3) << shift] + row[(k + 3) << shift]) + 8) >> 4)
                );
        }
    }

    // Row by row, which is the order of the memory.
    private static void RestoreColumns(Span<short> data, int width, int height, int stride, int shift)
    {
        int last = (height - 1) >> shift;
        // What lies outside of the picture is nothing.
        short[] nothing = new short[width];
        for (int k = 0; k <= last; k += 2)
            Lift(Row(data, k), Row(data, k - 1), Row(data, k + 1), Row(data, k - 3), Row(data, k + 3), 1 << shift);
        for (int k = 1; k <= last; k += 2)
        {
            Span<short> row = Row(data, k),
                before = Row(data, k - 1);
            if (k == last)
                Add(row, before, 1 << shift);
            else if (k < 3 || k + 3 > last)
                AddMean(row, before, Row(data, k + 1), 1 << shift);
            else
                Predict(row, before, Row(data, k + 1), Row(data, k - 3), Row(data, k + 3), 1 << shift);
        }

        Span<short> Row(Span<short> all, int k) => k < 0 || k > last ? nothing : all.Slice((k << shift) * stride, width);
    }

    // Samples side by side are taken eight at a time.
    internal static void Lift(
        Span<short> row,
        ReadOnlySpan<short> before,
        ReadOnlySpan<short> after,
        ReadOnlySpan<short> before3,
        ReadOnlySpan<short> after3,
        int step
    )
    {
        int x = 0;
        if (step == 1)
        {
            for (; x <= row.Length - Vector128<short>.Count; x += Vector128<short>.Count)
            {
                (Vector128<int> low, Vector128<int> high) = Weigh(before, after, before3, after3, x);
                Vector128<int> half = Vector128.Create(16);
                Store(row, x, Vector128<int>.Zero - ((low + half) >> 5), Vector128<int>.Zero - ((high + half) >> 5));
            }
        }

        for (; x < row.Length; x += step)
            row[x] = (short)(row[x] - (((9 * (before[x] + after[x])) - (before3[x] + after3[x]) + 16) >> 5));
    }

    internal static void Predict(
        Span<short> row,
        ReadOnlySpan<short> before,
        ReadOnlySpan<short> after,
        ReadOnlySpan<short> before3,
        ReadOnlySpan<short> after3,
        int step
    )
    {
        int x = 0;
        if (step == 1)
        {
            for (; x <= row.Length - Vector128<short>.Count; x += Vector128<short>.Count)
            {
                (Vector128<int> low, Vector128<int> high) = Weigh(before, after, before3, after3, x);
                Vector128<int> half = Vector128.Create(8);
                Store(row, x, (low + half) >> 4, (high + half) >> 4);
            }
        }

        for (; x < row.Length; x += step)
            row[x] = (short)(row[x] + (((9 * (before[x] + after[x])) - (before3[x] + after3[x]) + 8) >> 4));
    }

    private static void AddMean(Span<short> row, ReadOnlySpan<short> before, ReadOnlySpan<short> after, int step)
    {
        for (int x = 0; x < row.Length; x += step)
            row[x] = (short)(row[x] + ((before[x] + after[x] + 1) >> 1));
    }

    private static void Add(Span<short> row, ReadOnlySpan<short> before, int step)
    {
        for (int x = 0; x < row.Length; x += step)
            row[x] += before[x];
    }

    // Nine times the two near ones without the two far ones.
    private static (Vector128<int> Low, Vector128<int> High) Weigh(
        ReadOnlySpan<short> before,
        ReadOnlySpan<short> after,
        ReadOnlySpan<short> before3,
        ReadOnlySpan<short> after3,
        int x
    )
    {
        (Vector128<int> low1, Vector128<int> high1) = Vector128.Widen(Load(before, x));
        (Vector128<int> low2, Vector128<int> high2) = Vector128.Widen(Load(after, x));
        (Vector128<int> low3, Vector128<int> high3) = Vector128.Widen(Load(before3, x));
        (Vector128<int> low4, Vector128<int> high4) = Vector128.Widen(Load(after3, x));
        (Vector128<int> low, Vector128<int> high) = (low1 + low2, high1 + high2);
        return ((low << 3) + low - (low3 + low4), (high << 3) + high - (high3 + high4));
    }

    private static Vector128<short> Load(ReadOnlySpan<short> row, int x) =>
        Vector128.LoadUnsafe(ref MemoryMarshal.GetReference(row[x..(x + Vector128<short>.Count)]));

    private static void Store(Span<short> row, int x, Vector128<int> low, Vector128<int> high) =>
        (Load(row, x) + Vector128.Narrow(low, high)).CopyTo(row[x..]);
}
