using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace Darkraise.Inference.Cpu.Kernels;

/// <summary>
/// Products with <see cref="G8Group"/>. As in <see cref="ByteKernels"/>, sizes of the row are multiplied by weights with the
/// signs of the row, and what the signs leave out is added at the end. <see cref="CpuKernels"/> describes the parameters.
/// </summary>
internal static unsafe class G8Kernels
{
    private const MethodImplOptions Hot = MethodImplOptions.AggressiveOptimization;
    private const MethodImplOptions Inline = MethodImplOptions.AggressiveInlining;

    private const int PanelRows = CpuWeight.PanelRows;
    private const int LineBytes = BytePanels.LineBytes;

    [MethodImpl(Hot)]
    internal static void MultiplyFourRowsV128(
        QuantizedBlock* rows,
        int stride,
        byte* panels,
        int blocks,
        int count,
        float* sums,
        int sumStride
    )
    {
        Vector128<short> ones = Vector128.Create((short)1);
        // There are registers for one row at a time only. The panel stays in the cache.
        for (
            int panel = 0;
            panel < count;
            panel++, panels += (long)blocks * G8Group.PerBlock * sizeof(G8Group), sums += PanelRows
        )
        {
            for (int row = 0; row < 4; row++)
                MultiplyPanelV128(rows + (nint)row * stride, panels, blocks, ones, sums + (nint)row * sumStride);
        }
    }

    [MethodImpl(Hot)]
    internal static void MultiplyRowV128(QuantizedBlock* row, byte* panels, int blocks, int count, float* sums)
    {
        Vector128<short> ones = Vector128.Create((short)1);
        for (
            int panel = 0;
            panel < count;
            panel++, panels += (long)blocks * G8Group.PerBlock * sizeof(G8Group), sums += PanelRows
        )
            MultiplyPanelV128(row, panels, blocks, ones, sums);
    }

    [MethodImpl(Hot)]
    [SkipLocalsInit]
    private static void MultiplyPanelV128(QuantizedBlock* row, byte* panel, int blocks, Vector128<short> ones, float* sums)
    {
        int* totals = stackalloc int[PanelRows];
        var w = (G8Group*)panel;
        new Span<float>(sums, PanelRows).Clear();
        for (int group = 0; group < blocks * G8Group.PerBlock; group++, w++)
        {
            QuantizedBlock* block = row + group / G8Group.PerBlock;
            int place = group % G8Group.PerBlock;
            for (int part = 0; part < PanelRows; part += 4)
            {
                sbyte* q = block->Numbers + place * G8Group.Columns;
                sbyte* line = w->Numbers + part * BytePanels.LineColumns;
                Vector128<int> total = Vector128<int>.Zero;
                for (int i = 0; i < G8Group.Lines; i++, line += LineBytes, q += BytePanels.LineColumns)
                {
                    Vector128<sbyte> four = Vector128.Create(*(int*)q).AsSByte(),
                        sign = Vector128.LessThan(four, Vector128<sbyte>.Zero);
                    total = AddLineV128(total, Vector128.Load(line), Vector128.Abs(four).AsByte(), sign, ones);
                }

                total.Store(totals + part);
            }

            FinishGroupV128(block, 0, 1, place, w, totals, sums, 0);
        }
    }

    [MethodImpl(Hot)]
    [SkipLocalsInit]
    internal static void MultiplyFourRowsV256(
        QuantizedBlock* rows,
        int stride,
        byte* panels,
        int blocks,
        int count,
        float* sums,
        int sumStride
    )
    {
        nint next = (nint)stride * sizeof(QuantizedBlock),
            third = 3 * next;
        int* totals = stackalloc int[4 * PanelRows];
        var w = (G8Group*)panels;
        for (int panel = 0; panel < count; panel++, sums += PanelRows)
        {
            for (int row = 0; row < 4; row++)
                new Span<float>(sums + (nint)row * sumStride, PanelRows).Clear();
            for (int group = 0; group < blocks * G8Group.PerBlock; group++, w++)
            {
                QuantizedBlock* block = rows + group / G8Group.PerBlock;
                int place = group % G8Group.PerBlock;
                sbyte* q = block->Numbers + place * G8Group.Columns;
                sbyte* line = w->Numbers;
                Vector256<int> total00 = Vector256<int>.Zero,
                    total01 = total00,
                    total10 = total00,
                    total11 = total00,
                    total20 = total00,
                    total21 = total00,
                    total30 = total00,
                    total31 = total00;
                for (int i = 0; i < G8Group.Lines; i++, line += LineBytes, q += BytePanels.LineColumns)
                {
                    Vector256<sbyte> n0 = Avx.LoadVector256(line),
                        n1 = Avx.LoadVector256(line + 32);
                    Vector256<sbyte> four = Avx2.BroadcastScalarToVector256((int*)q).AsSByte(),
                        sign = Avx2.CompareGreaterThan(Vector256<sbyte>.Zero, four);
                    Vector256<byte> size = Avx2.Abs(four);
                    total00 = AddLineV256(total00, n0, size, sign);
                    total01 = AddLineV256(total01, n1, size, sign);
                    four = Avx2.BroadcastScalarToVector256((int*)(q + next)).AsSByte();
                    sign = Avx2.CompareGreaterThan(Vector256<sbyte>.Zero, four);
                    size = Avx2.Abs(four);
                    total10 = AddLineV256(total10, n0, size, sign);
                    total11 = AddLineV256(total11, n1, size, sign);
                    four = Avx2.BroadcastScalarToVector256((int*)(q + 2 * next)).AsSByte();
                    sign = Avx2.CompareGreaterThan(Vector256<sbyte>.Zero, four);
                    size = Avx2.Abs(four);
                    total20 = AddLineV256(total20, n0, size, sign);
                    total21 = AddLineV256(total21, n1, size, sign);
                    four = Avx2.BroadcastScalarToVector256((int*)(q + third)).AsSByte();
                    sign = Avx2.CompareGreaterThan(Vector256<sbyte>.Zero, four);
                    size = Avx2.Abs(four);
                    total30 = AddLineV256(total30, n0, size, sign);
                    total31 = AddLineV256(total31, n1, size, sign);
                }

                Avx.Store(totals, total00);
                Avx.Store(totals + 8, total01);
                Avx.Store(totals + PanelRows, total10);
                Avx.Store(totals + PanelRows + 8, total11);
                Avx.Store(totals + 2 * PanelRows, total20);
                Avx.Store(totals + 2 * PanelRows + 8, total21);
                Avx.Store(totals + 3 * PanelRows, total30);
                Avx.Store(totals + 3 * PanelRows + 8, total31);
                FinishGroupV256(block, stride, 4, place, w, totals, sums, sumStride);
            }
        }
    }

    [MethodImpl(Hot)]
    [SkipLocalsInit]
    internal static void MultiplyRowV256(QuantizedBlock* row, byte* panels, int blocks, int count, float* sums)
    {
        int* totals = stackalloc int[PanelRows];
        var w = (G8Group*)panels;
        for (int panel = 0; panel < count; panel++, sums += PanelRows)
        {
            new Span<float>(sums, PanelRows).Clear();
            for (int group = 0; group < blocks * G8Group.PerBlock; group++, w++)
            {
                QuantizedBlock* block = row + group / G8Group.PerBlock;
                int place = group % G8Group.PerBlock;
                sbyte* q = block->Numbers + place * G8Group.Columns;
                sbyte* line = w->Numbers;
                Vector256<int> total0 = Vector256<int>.Zero,
                    total1 = total0;
                for (int i = 0; i < G8Group.Lines; i++, line += LineBytes, q += BytePanels.LineColumns)
                {
                    Vector256<sbyte> n0 = Avx.LoadVector256(line),
                        n1 = Avx.LoadVector256(line + 32);
                    Vector256<sbyte> four = Avx2.BroadcastScalarToVector256((int*)q).AsSByte(),
                        sign = Avx2.CompareGreaterThan(Vector256<sbyte>.Zero, four);
                    Vector256<byte> size = Avx2.Abs(four);
                    total0 = AddLineV256(total0, n0, size, sign);
                    total1 = AddLineV256(total1, n1, size, sign);
                }

                Avx.Store(totals, total0);
                Avx.Store(totals + 8, total1);
                FinishGroupV256(block, 0, 1, place, w, totals, sums, 0);
            }
        }
    }

    [MethodImpl(Hot)]
    [SkipLocalsInit]
    internal static void MultiplyFourRowsV512(
        QuantizedBlock* rows,
        int stride,
        byte* panels,
        int blocks,
        int count,
        float* sums,
        int sumStride
    )
    {
        nint next = (nint)stride * sizeof(QuantizedBlock),
            third = 3 * next;
        int* totals = stackalloc int[4 * PanelRows];
        var w = (G8Group*)panels;
        for (int panel = 0; panel < count; panel++, sums += PanelRows)
        {
            for (int row = 0; row < 4; row++)
                new Span<float>(sums + (nint)row * sumStride, PanelRows).Clear();
            for (int group = 0; group < blocks * G8Group.PerBlock; group++, w++)
            {
                QuantizedBlock* block = rows + group / G8Group.PerBlock;
                int place = group % G8Group.PerBlock;
                sbyte* q = block->Numbers + place * G8Group.Columns;
                sbyte* line = w->Numbers;
                Vector512<int> total0 = Vector512<int>.Zero,
                    total1 = total0,
                    total2 = total0,
                    total3 = total0;
                for (int i = 0; i < G8Group.Lines; i++, line += LineBytes, q += BytePanels.LineColumns)
                {
                    Vector512<sbyte> n = Avx512BW.LoadVector512(line);
                    Vector512<sbyte> four = Vector512.Create(*(int*)q).AsSByte(),
                        sign = Avx512BW.CompareGreaterThan(Vector512<sbyte>.Zero, four);
                    Vector512<byte> size = Avx512BW.Abs(four);
                    total0 = AddLineV512(total0, n, size, sign);
                    four = Vector512.Create(*(int*)(q + next)).AsSByte();
                    sign = Avx512BW.CompareGreaterThan(Vector512<sbyte>.Zero, four);
                    size = Avx512BW.Abs(four);
                    total1 = AddLineV512(total1, n, size, sign);
                    four = Vector512.Create(*(int*)(q + 2 * next)).AsSByte();
                    sign = Avx512BW.CompareGreaterThan(Vector512<sbyte>.Zero, four);
                    size = Avx512BW.Abs(four);
                    total2 = AddLineV512(total2, n, size, sign);
                    four = Vector512.Create(*(int*)(q + third)).AsSByte();
                    sign = Avx512BW.CompareGreaterThan(Vector512<sbyte>.Zero, four);
                    size = Avx512BW.Abs(four);
                    total3 = AddLineV512(total3, n, size, sign);
                }

                Avx512F.Store(totals, total0);
                Avx512F.Store(totals + PanelRows, total1);
                Avx512F.Store(totals + 2 * PanelRows, total2);
                Avx512F.Store(totals + 3 * PanelRows, total3);
                FinishGroupV512(block, stride, 4, place, w, totals, sums, sumStride);
            }
        }
    }

    [MethodImpl(Hot)]
    [SkipLocalsInit]
    internal static void MultiplyRowV512(QuantizedBlock* row, byte* panels, int blocks, int count, float* sums)
    {
        int* totals = stackalloc int[PanelRows];
        var w = (G8Group*)panels;
        for (int panel = 0; panel < count; panel++, sums += PanelRows)
        {
            new Span<float>(sums, PanelRows).Clear();
            for (int group = 0; group < blocks * G8Group.PerBlock; group++, w++)
            {
                QuantizedBlock* block = row + group / G8Group.PerBlock;
                int place = group % G8Group.PerBlock;
                sbyte* q = block->Numbers + place * G8Group.Columns;
                sbyte* line = w->Numbers;
                Vector512<int> total = Vector512<int>.Zero;
                for (int i = 0; i < G8Group.Lines; i++, line += LineBytes, q += BytePanels.LineColumns)
                {
                    Vector512<sbyte> n = Avx512BW.LoadVector512(line);
                    Vector512<sbyte> four = Vector512.Create(*(int*)q).AsSByte(),
                        sign = Avx512BW.CompareGreaterThan(Vector512<sbyte>.Zero, four);
                    Vector512<byte> size = Avx512BW.Abs(four);
                    total = AddLineV512(total, n, size, sign);
                }

                Avx512F.Store(totals, total);
                FinishGroupV512(block, 0, 1, place, w, totals, sums, 0);
            }
        }
    }

    [MethodImpl(Inline)]
    private static Vector128<int> AddLineV128(
        Vector128<int> sum,
        Vector128<sbyte> weights,
        Vector128<byte> size,
        Vector128<sbyte> sign,
        Vector128<short> ones
    )
    {
        Vector128<short> pairs = BlockMath.MultiplyBytesV128(size, weights ^ sign);
        return sum + BlockMath.MultiplyShortsV128(pairs, ones);
    }

    [MethodImpl(Inline)]
    private static Vector256<int> AddLineV256(
        Vector256<int> sum,
        Vector256<sbyte> weights,
        Vector256<byte> size,
        Vector256<sbyte> sign
    )
    {
        Vector256<short> pairs = Avx2.MultiplyAddAdjacent(size, Avx2.Xor(weights, sign));
        return Avx2.Add(sum, Avx2.MultiplyAddAdjacent(pairs, Vector256.Create((short)1)));
    }

    [MethodImpl(Inline)]
    private static Vector512<int> AddLineV512(
        Vector512<int> sum,
        Vector512<sbyte> weights,
        Vector512<byte> size,
        Vector512<sbyte> sign
    )
    {
        Vector512<short> pairs = Avx512BW.MultiplyAddAdjacent(size, Avx512F.Xor(weights, sign));
        return Avx512F.Add(sum, Avx512BW.MultiplyAddAdjacent(pairs, Vector512.Create((short)1)));
    }

    // Adds a group to the results of some rows.
    [MethodImpl(Hot)]
    private static void FinishGroupV128(
        QuantizedBlock* rows,
        nint stride,
        int count,
        int place,
        G8Group* w,
        int* totals,
        float* sums,
        int sumStride
    )
    {
        for (int part = 0; part < PanelRows; part += 4)
        {
            Vector128<float> scales = Vector128.Load(w->Scales + part),
                offsets = Vector128.Load(w->Offsets + part);
            for (nint row = 0; row < count; row++)
            {
                QuantizedBlock* x = rows + row * stride;
                float* y = sums + row * sumStride + part;
                Vector128<int> total =
                    Vector128.Load(totals + row * PanelRows + part) + Vector128.Create((int)x->Negatives[place]);
                Vector128<float> block =
                    scales * Vector128.ConvertToSingle(total) + offsets * Vector128.Create((float)x->Sums[place]);
                (Vector128.Load(y) + block * Vector128.Create(x->Inverse)).Store(y);
            }
        }
    }

    [MethodImpl(Hot)]
    private static void FinishGroupV256(
        QuantizedBlock* rows,
        nint stride,
        int count,
        int place,
        G8Group* w,
        int* totals,
        float* sums,
        int sumStride
    )
    {
        for (int part = 0; part < PanelRows; part += 8)
        {
            Vector256<float> scales = Avx.LoadVector256(w->Scales + part),
                offsets = Avx.LoadVector256(w->Offsets + part);
            for (nint row = 0; row < count; row++)
            {
                QuantizedBlock* x = rows + row * stride;
                float* y = sums + row * sumStride + part;
                Vector256<int> total = Avx2.Add(
                    Avx.LoadVector256(totals + row * PanelRows + part),
                    Vector256.Create((int)x->Negatives[place])
                );
                Vector256<float> block = Avx.Multiply(scales, Avx.ConvertToVector256Single(total));
                block = Avx.Add(block, Avx.Multiply(offsets, Vector256.Create((float)x->Sums[place])));
                block = Avx.Multiply(block, Avx.BroadcastScalarToVector256(&x->Inverse));
                Avx.Store(y, Avx.Add(Avx.LoadVector256(y), block));
            }
        }
    }

    [MethodImpl(Hot)]
    private static void FinishGroupV512(
        QuantizedBlock* rows,
        nint stride,
        int count,
        int place,
        G8Group* w,
        int* totals,
        float* sums,
        int sumStride
    )
    {
        Vector512<float> scales = Avx512F.LoadVector512(w->Scales),
            offsets = Avx512F.LoadVector512(w->Offsets);
        for (nint row = 0; row < count; row++)
        {
            QuantizedBlock* x = rows + row * stride;
            float* y = sums + row * sumStride;
            Vector512<int> total = Avx512F.Add(
                Avx512F.LoadVector512(totals + row * PanelRows),
                Vector512.Create((int)x->Negatives[place])
            );
            Vector512<float> block = Avx512F.Multiply(scales, Avx512F.ConvertToVector512Single(total));
            block = Avx512F.Add(block, Avx512F.Multiply(offsets, Vector512.Create((float)x->Sums[place])));
            block = Avx512F.Multiply(block, Vector512.Create(x->Inverse));
            Avx512F.Store(y, Avx512F.Add(Avx512F.LoadVector512(y), block));
        }
    }
}
