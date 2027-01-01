using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace Darkraise.Inference.Cpu.Kernels;

/// <summary>
/// Products with <see cref="K4Block"/>. A pair of products of 4 by 8 bits is 3810 at most, so those of a whole group fit into 16
/// bits. <see cref="CpuKernels"/> describes the parameters.
/// </summary>
internal static unsafe class K4Kernels
{
    private const MethodImplOptions Hot = MethodImplOptions.AggressiveOptimization;
    private const MethodImplOptions Inline = MethodImplOptions.AggressiveInlining;

    private const int PanelRows = CpuWeight.PanelRows;
    private const int LineBytes = BytePanels.LineBytes;
    private const int Groups = K4Block.Groups;
    private const int LineColumns = 2 * BytePanels.LineColumns;
    private const int LowerBits = 15;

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
        Vector128<byte> lowerBits = Vector128.Create((byte)LowerBits);
        // There are registers for one row at a time only. The panel stays in the cache.
        for (int panel = 0; panel < count; panel++, panels += (long)blocks * sizeof(K4Block), sums += PanelRows)
        {
            for (int row = 0; row < 4; row++)
                MultiplyPanelV128(rows + (nint)row * stride, panels, blocks, lowerBits, sums + (nint)row * sumStride);
        }
    }

    [MethodImpl(Hot)]
    internal static void MultiplyRowV128(QuantizedBlock* row, byte* panels, int blocks, int count, float* sums)
    {
        Vector128<byte> lowerBits = Vector128.Create((byte)LowerBits);
        for (int panel = 0; panel < count; panel++, panels += (long)blocks * sizeof(K4Block), sums += PanelRows)
            MultiplyPanelV128(row, panels, blocks, lowerBits, sums);
    }

    [MethodImpl(Hot)]
    [SkipLocalsInit]
    private static void MultiplyPanelV128(QuantizedBlock* row, byte* panel, int blocks, Vector128<byte> lowerBits, float* sums)
    {
        int* totals = stackalloc int[PanelRows];
        var w = (K4Block*)panel;
        new Span<float>(sums, PanelRows).Clear();
        for (int b = 0; b < blocks; b++, w++)
        {
            new Span<int>(totals, PanelRows).Clear();
            for (int part = 0; part < PanelRows; part += 4)
            {
                sbyte* q = row[b].Numbers;
                byte* line = w->Lines + part * BytePanels.LineColumns;
                for (int group = 0; group < Groups; group++)
                {
                    Vector128<short> sum = Vector128<short>.Zero;
                    for (int i = 0; i < K4Block.LinesPerGroup; i++, line += LineBytes, q += LineColumns)
                    {
                        Vector128<byte> bits = Vector128.Load(line);
                        sum = AddLineV128(sum, bits & lowerBits, bits >> 4, q);
                    }

                    byte* scales = w->Scales + group * PanelRows + part;
                    AddTotalV128(totals + part, sum, BlockMath.PairV128(scales, scales));
                }
            }

            FinishBlockV128(row + b, 0, 1, w, totals, sums, 0);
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
        // The sums of a block for each row, which have no registers beside those of a group.
        byte* room = stackalloc byte[4 * PanelRows * sizeof(int) + 63];
        int* totals = (int*)(((nint)room + 63) & -64);
        var w = (K4Block*)panels;
        for (int panel = 0; panel < count; panel++, sums += PanelRows)
        {
            for (int row = 0; row < 4; row++)
                new Span<float>(sums + (nint)row * sumStride, PanelRows).Clear();

            for (int b = 0; b < blocks; b++, w++)
            {
                new Span<int>(totals, 4 * PanelRows).Clear();
                // Made behind the calls, which leave no vector in its register.
                Vector256<byte> lowerBits = Vector256.Create((byte)LowerBits);
                sbyte* q = rows[b].Numbers;
                byte* line = w->Lines;
                for (int group = 0; group < Groups; group++)
                {
                    Vector256<short> sum00 = Vector256<short>.Zero,
                        sum01 = sum00,
                        sum10 = sum00,
                        sum11 = sum00,
                        sum20 = sum00,
                        sum21 = sum00,
                        sum30 = sum00,
                        sum31 = sum00;
                    byte* end = line + K4Block.LinesPerGroup * LineBytes;
                    do
                    {
                        Vector256<byte> lower0 = Avx.LoadVector256(line),
                            lower1 = Avx.LoadVector256(line + 32);
                        Vector256<byte> upper0 = Avx2.ShiftRightLogical(lower0.AsUInt16(), 4).AsByte(),
                            upper1 = Avx2.ShiftRightLogical(lower1.AsUInt16(), 4).AsByte();
                        lower0 = Avx2.And(lower0, lowerBits);
                        lower1 = Avx2.And(lower1, lowerBits);
                        upper0 = Avx2.And(upper0, lowerBits);
                        upper1 = Avx2.And(upper1, lowerBits);
                        Vector256<sbyte> four = Avx2.BroadcastScalarToVector256((int*)q).AsSByte();
                        sum00 = Avx2.Add(sum00, Avx2.MultiplyAddAdjacent(lower0, four));
                        sum01 = Avx2.Add(sum01, Avx2.MultiplyAddAdjacent(lower1, four));
                        four = Avx2.BroadcastScalarToVector256((int*)(q + 4)).AsSByte();
                        sum00 = Avx2.Add(sum00, Avx2.MultiplyAddAdjacent(upper0, four));
                        sum01 = Avx2.Add(sum01, Avx2.MultiplyAddAdjacent(upper1, four));
                        four = Avx2.BroadcastScalarToVector256((int*)(q + next)).AsSByte();
                        sum10 = Avx2.Add(sum10, Avx2.MultiplyAddAdjacent(lower0, four));
                        sum11 = Avx2.Add(sum11, Avx2.MultiplyAddAdjacent(lower1, four));
                        four = Avx2.BroadcastScalarToVector256((int*)(q + next + 4)).AsSByte();
                        sum10 = Avx2.Add(sum10, Avx2.MultiplyAddAdjacent(upper0, four));
                        sum11 = Avx2.Add(sum11, Avx2.MultiplyAddAdjacent(upper1, four));
                        four = Avx2.BroadcastScalarToVector256((int*)(q + 2 * next)).AsSByte();
                        sum20 = Avx2.Add(sum20, Avx2.MultiplyAddAdjacent(lower0, four));
                        sum21 = Avx2.Add(sum21, Avx2.MultiplyAddAdjacent(lower1, four));
                        four = Avx2.BroadcastScalarToVector256((int*)(q + 2 * next + 4)).AsSByte();
                        sum20 = Avx2.Add(sum20, Avx2.MultiplyAddAdjacent(upper0, four));
                        sum21 = Avx2.Add(sum21, Avx2.MultiplyAddAdjacent(upper1, four));
                        four = Avx2.BroadcastScalarToVector256((int*)(q + third)).AsSByte();
                        sum30 = Avx2.Add(sum30, Avx2.MultiplyAddAdjacent(lower0, four));
                        sum31 = Avx2.Add(sum31, Avx2.MultiplyAddAdjacent(lower1, four));
                        four = Avx2.BroadcastScalarToVector256((int*)(q + third + 4)).AsSByte();
                        sum30 = Avx2.Add(sum30, Avx2.MultiplyAddAdjacent(upper0, four));
                        sum31 = Avx2.Add(sum31, Avx2.MultiplyAddAdjacent(upper1, four));
                        line += LineBytes;
                        q += LineColumns;
                    } while (line < end);

                    byte* scales = w->Scales + group * PanelRows;
                    Vector256<short> scales0 = BlockMath.PairV256(scales, scales),
                        scales1 = BlockMath.PairV256(scales + 8, scales + 8);
                    AddTotalV256(totals, sum00, scales0);
                    AddTotalV256(totals + 8, sum01, scales1);
                    AddTotalV256(totals + 16, sum10, scales0);
                    AddTotalV256(totals + 24, sum11, scales1);
                    AddTotalV256(totals + 32, sum20, scales0);
                    AddTotalV256(totals + 40, sum21, scales1);
                    AddTotalV256(totals + 48, sum30, scales0);
                    AddTotalV256(totals + 56, sum31, scales1);
                }

                FinishBlockV256(rows + b, stride, 4, w, totals, sums, sumStride);
            }
        }
    }

    [MethodImpl(Hot)]
    [SkipLocalsInit]
    internal static void MultiplyRowV256(QuantizedBlock* row, byte* panels, int blocks, int count, float* sums)
    {
        int* totals = stackalloc int[PanelRows];
        var w = (K4Block*)panels;
        for (int panel = 0; panel < count; panel++, sums += PanelRows)
        {
            new Span<float>(sums, PanelRows).Clear();
            for (int b = 0; b < blocks; b++, w++)
            {
                Vector256<byte> lowerBits = Vector256.Create((byte)LowerBits);
                sbyte* q = row[b].Numbers;
                byte* line = w->Lines;
                Vector256<int> total0 = Vector256<int>.Zero,
                    total1 = total0;
                for (int group = 0; group < Groups; group++)
                {
                    Vector256<short> sum0 = Vector256<short>.Zero,
                        sum1 = sum0;
                    for (int i = 0; i < K4Block.LinesPerGroup; i++, line += LineBytes, q += LineColumns)
                    {
                        Vector256<byte> bits0 = Avx.LoadVector256(line),
                            bits1 = Avx.LoadVector256(line + 32);
                        Vector256<sbyte> four = Avx2.BroadcastScalarToVector256((int*)q).AsSByte();
                        sum0 = Avx2.Add(sum0, Avx2.MultiplyAddAdjacent(Avx2.And(bits0, lowerBits), four));
                        sum1 = Avx2.Add(sum1, Avx2.MultiplyAddAdjacent(Avx2.And(bits1, lowerBits), four));
                        four = Avx2.BroadcastScalarToVector256((int*)(q + 4)).AsSByte();
                        bits0 = Avx2.And(Avx2.ShiftRightLogical(bits0.AsUInt16(), 4).AsByte(), lowerBits);
                        bits1 = Avx2.And(Avx2.ShiftRightLogical(bits1.AsUInt16(), 4).AsByte(), lowerBits);
                        sum0 = Avx2.Add(sum0, Avx2.MultiplyAddAdjacent(bits0, four));
                        sum1 = Avx2.Add(sum1, Avx2.MultiplyAddAdjacent(bits1, four));
                    }

                    byte* scales = w->Scales + group * PanelRows;
                    total0 = Avx2.Add(total0, Avx2.MultiplyAddAdjacent(sum0, BlockMath.PairV256(scales, scales)));
                    total1 = Avx2.Add(total1, Avx2.MultiplyAddAdjacent(sum1, BlockMath.PairV256(scales + 8, scales + 8)));
                }

                Avx.Store(totals, total0);
                Avx.Store(totals + 8, total1);
                FinishBlockV256(row + b, 0, 1, w, totals, sums, 0);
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
        byte* room = stackalloc byte[4 * PanelRows * sizeof(int) + 63];
        int* totals = (int*)(((nint)room + 63) & -64);
        var w = (K4Block*)panels;
        for (int panel = 0; panel < count; panel++, sums += PanelRows)
        {
            for (int row = 0; row < 4; row++)
                new Span<float>(sums + (nint)row * sumStride, PanelRows).Clear();

            for (int b = 0; b < blocks; b++, w++)
            {
                Vector512<byte> lowerBits = Vector512.Create((byte)LowerBits);
                sbyte* q = rows[b].Numbers;
                byte* line = w->Lines;
                Vector512<int> total0 = Vector512<int>.Zero,
                    total1 = total0,
                    total2 = total0,
                    total3 = total0;
                for (int group = 0; group < Groups; group++)
                {
                    Vector512<short> sum0 = Vector512<short>.Zero,
                        sum1 = sum0,
                        sum2 = sum0,
                        sum3 = sum0;
                    byte* end = line + K4Block.LinesPerGroup * LineBytes;
                    do
                    {
                        Vector512<byte> bits = Avx512BW.LoadVector512(line);
                        Vector512<byte> lower = Avx512F.And(bits, lowerBits),
                            upper = Avx512F.And(Avx512BW.ShiftRightLogical(bits.AsUInt16(), 4).AsByte(), lowerBits);
                        sum0 = AddLineV512(sum0, lower, upper, q);
                        sum1 = AddLineV512(sum1, lower, upper, q + next);
                        sum2 = AddLineV512(sum2, lower, upper, q + 2 * next);
                        sum3 = AddLineV512(sum3, lower, upper, q + third);
                        line += LineBytes;
                        q += LineColumns;
                    } while (line < end);

                    byte* scales = w->Scales + group * PanelRows;
                    Vector512<short> pairs = BlockMath.PairV512(scales, scales);
                    total0 = Avx512F.Add(total0, Avx512BW.MultiplyAddAdjacent(sum0, pairs));
                    total1 = Avx512F.Add(total1, Avx512BW.MultiplyAddAdjacent(sum1, pairs));
                    total2 = Avx512F.Add(total2, Avx512BW.MultiplyAddAdjacent(sum2, pairs));
                    total3 = Avx512F.Add(total3, Avx512BW.MultiplyAddAdjacent(sum3, pairs));
                }

                Avx512F.Store(totals, total0);
                Avx512F.Store(totals + PanelRows, total1);
                Avx512F.Store(totals + 2 * PanelRows, total2);
                Avx512F.Store(totals + 3 * PanelRows, total3);
                FinishBlockV512(rows + b, stride, 4, w, totals, sums, sumStride);
            }
        }
    }

    [MethodImpl(Hot)]
    [SkipLocalsInit]
    internal static void MultiplyRowV512(QuantizedBlock* row, byte* panels, int blocks, int count, float* sums)
    {
        int* totals = stackalloc int[PanelRows];
        var w = (K4Block*)panels;
        for (int panel = 0; panel < count; panel++, sums += PanelRows)
        {
            new Span<float>(sums, PanelRows).Clear();
            for (int b = 0; b < blocks; b++, w++)
            {
                Vector512<byte> lowerBits = Vector512.Create((byte)LowerBits);
                sbyte* q = row[b].Numbers;
                byte* line = w->Lines;
                Vector512<int> total = Vector512<int>.Zero;
                for (int group = 0; group < Groups; group++)
                {
                    Vector512<short> sum = Vector512<short>.Zero;
                    for (int i = 0; i < K4Block.LinesPerGroup; i++, line += LineBytes, q += LineColumns)
                    {
                        Vector512<byte> bits = Avx512BW.LoadVector512(line);
                        Vector512<byte> upper = Avx512BW.ShiftRightLogical(bits.AsUInt16(), 4).AsByte();
                        sum = AddLineV512(sum, Avx512F.And(bits, lowerBits), Avx512F.And(upper, lowerBits), q);
                    }

                    byte* scales = w->Scales + group * PanelRows;
                    total = Avx512F.Add(total, Avx512BW.MultiplyAddAdjacent(sum, BlockMath.PairV512(scales, scales)));
                }

                Avx512F.Store(totals, total);
                FinishBlockV512(row + b, 0, 1, w, totals, sums, 0);
            }
        }
    }

    [MethodImpl(Inline)]
    private static Vector128<short> AddLineV128(Vector128<short> sum, Vector128<byte> lower, Vector128<byte> upper, sbyte* q)
    {
        sum += BlockMath.MultiplyBytesV128(lower, Vector128.Create(*(int*)q).AsSByte());
        return sum + BlockMath.MultiplyBytesV128(upper, Vector128.Create(*(int*)(q + 4)).AsSByte());
    }

    [MethodImpl(Inline)]
    private static Vector512<short> AddLineV512(Vector512<short> sum, Vector512<byte> lower, Vector512<byte> upper, sbyte* q)
    {
        sum = Avx512BW.Add(sum, Avx512BW.MultiplyAddAdjacent(lower, Vector512.Create(*(int*)q).AsSByte()));
        return Avx512BW.Add(sum, Avx512BW.MultiplyAddAdjacent(upper, Vector512.Create(*(int*)(q + 4)).AsSByte()));
    }

    [MethodImpl(Inline)]
    private static void AddTotalV128(int* total, Vector128<short> sum, Vector128<short> scales) =>
        (BlockMath.MultiplyShortsV128(sum, scales) + Vector128.Load(total)).Store(total);

    [MethodImpl(Inline)]
    private static void AddTotalV256(int* total, Vector256<short> sum, Vector256<short> scales) =>
        Avx.Store(total, Avx2.Add(Avx2.MultiplyAddAdjacent(sum, scales), Avx.LoadVector256(total)));

    // Adds a block to the results of some rows. A vector of minimums has those of two groups, whose sums lie together too.
    [MethodImpl(Hot)]
    private static void FinishBlockV128(
        QuantizedBlock* rows,
        int stride,
        int count,
        K4Block* w,
        int* totals,
        float* sums,
        int sumStride
    )
    {
        for (int part = 0; part < PanelRows; part += 4)
        {
            byte* mins = w->Mins + part;
            Vector128<short> mins0 = BlockMath.PairV128(mins, mins + PanelRows),
                mins1 = BlockMath.PairV128(mins + 2 * PanelRows, mins + 3 * PanelRows),
                mins2 = BlockMath.PairV128(mins + 4 * PanelRows, mins + 5 * PanelRows),
                mins3 = BlockMath.PairV128(mins + 6 * PanelRows, mins + 7 * PanelRows);
            Vector128<float> factors = KernelMath.LoadHalvesV128((short*)w->Factors + part),
                floors = KernelMath.LoadHalvesV128((short*)w->Floors + part);
            for (int row = 0; row < count; row++)
            {
                QuantizedBlock* x = rows + (nint)row * stride;
                var both = (int*)x->Sums;
                Vector128<int> floor = BlockMath.MultiplyShortsV128(mins0, Vector128.Create(both[0]).AsInt16());
                floor += BlockMath.MultiplyShortsV128(mins1, Vector128.Create(both[1]).AsInt16());
                floor += BlockMath.MultiplyShortsV128(mins2, Vector128.Create(both[2]).AsInt16());
                floor += BlockMath.MultiplyShortsV128(mins3, Vector128.Create(both[3]).AsInt16());
                Vector128<float> block = factors * Vector128.ConvertToSingle(Vector128.Load(totals + row * PanelRows + part));
                block = (block - floors * Vector128.ConvertToSingle(floor)) * Vector128.Create(x->Inverse);
                float* y = sums + (nint)row * sumStride + part;
                (Vector128.Load(y) + block).Store(y);
            }
        }
    }

    [MethodImpl(Hot)]
    private static void FinishBlockV256(
        QuantizedBlock* rows,
        int stride,
        int count,
        K4Block* w,
        int* totals,
        float* sums,
        int sumStride
    )
    {
        for (int part = 0; part < PanelRows; part += 8)
        {
            byte* mins = w->Mins + part;
            Vector256<short> mins0 = BlockMath.PairV256(mins, mins + PanelRows),
                mins1 = BlockMath.PairV256(mins + 2 * PanelRows, mins + 3 * PanelRows),
                mins2 = BlockMath.PairV256(mins + 4 * PanelRows, mins + 5 * PanelRows),
                mins3 = BlockMath.PairV256(mins + 6 * PanelRows, mins + 7 * PanelRows);
            Vector256<float> factors = KernelMath.LoadHalvesV256((short*)w->Factors + part),
                floors = KernelMath.LoadHalvesV256((short*)w->Floors + part);
            for (int row = 0; row < count; row++)
            {
                QuantizedBlock* x = rows + (nint)row * stride;
                var both = (int*)x->Sums;
                Vector256<int> floor = Avx2.MultiplyAddAdjacent(mins0, Avx2.BroadcastScalarToVector256(both).AsInt16());
                floor = Avx2.Add(floor, Avx2.MultiplyAddAdjacent(mins1, Avx2.BroadcastScalarToVector256(both + 1).AsInt16()));
                floor = Avx2.Add(floor, Avx2.MultiplyAddAdjacent(mins2, Avx2.BroadcastScalarToVector256(both + 2).AsInt16()));
                floor = Avx2.Add(floor, Avx2.MultiplyAddAdjacent(mins3, Avx2.BroadcastScalarToVector256(both + 3).AsInt16()));
                Vector256<int> total = Avx.LoadVector256(totals + row * PanelRows + part);
                Vector256<float> block = Avx.Multiply(factors, Avx.ConvertToVector256Single(total));
                block = Avx.Subtract(block, Avx.Multiply(floors, Avx.ConvertToVector256Single(floor)));
                block = Avx.Multiply(block, Avx.BroadcastScalarToVector256(&x->Inverse));
                float* y = sums + (nint)row * sumStride + part;
                Avx.Store(y, Avx.Add(Avx.LoadVector256(y), block));
            }
        }
    }

    [MethodImpl(Hot)]
    private static void FinishBlockV512(
        QuantizedBlock* rows,
        int stride,
        int count,
        K4Block* w,
        int* totals,
        float* sums,
        int sumStride
    )
    {
        byte* mins = w->Mins;
        Vector512<short> mins0 = BlockMath.PairV512(mins, mins + PanelRows),
            mins1 = BlockMath.PairV512(mins + 2 * PanelRows, mins + 3 * PanelRows),
            mins2 = BlockMath.PairV512(mins + 4 * PanelRows, mins + 5 * PanelRows),
            mins3 = BlockMath.PairV512(mins + 6 * PanelRows, mins + 7 * PanelRows);
        Vector512<float> factors = KernelMath.LoadHalvesV512((short*)w->Factors),
            floors = KernelMath.LoadHalvesV512((short*)w->Floors);
        for (int row = 0; row < count; row++)
        {
            QuantizedBlock* x = rows + (nint)row * stride;
            var both = (int*)x->Sums;
            Vector512<int> floor = Avx512BW.MultiplyAddAdjacent(mins0, Vector512.Create(both[0]).AsInt16());
            floor = Avx512F.Add(floor, Avx512BW.MultiplyAddAdjacent(mins1, Vector512.Create(both[1]).AsInt16()));
            floor = Avx512F.Add(floor, Avx512BW.MultiplyAddAdjacent(mins2, Vector512.Create(both[2]).AsInt16()));
            floor = Avx512F.Add(floor, Avx512BW.MultiplyAddAdjacent(mins3, Vector512.Create(both[3]).AsInt16()));
            Vector512<int> total = Avx512F.LoadVector512(totals + row * PanelRows);
            Vector512<float> block = Avx512F.Multiply(factors, Avx512F.ConvertToVector512Single(total));
            block = Avx512F.Subtract(block, Avx512F.Multiply(floors, Avx512F.ConvertToVector512Single(floor)));
            block = Avx512F.Multiply(block, Vector512.Create(x->Inverse));
            float* y = sums + (nint)row * sumStride;
            Avx512F.Store(y, Avx512F.Add(Avx512F.LoadVector512(y), block));
        }
    }
}
