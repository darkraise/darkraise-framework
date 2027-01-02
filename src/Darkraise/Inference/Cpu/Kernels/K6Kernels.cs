using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace Darkraise.Inference.Cpu.Kernels;

/// <summary>
/// Products with <see cref="K6Block"/>. A pair of products of 6 by 8 bits is 16002 at most, so two of them fit into 16 bits.
/// What the numbers are too large by, 32, is taken off a whole block at once. <see cref="CpuKernels"/> describes the parameters.
/// </summary>
internal static unsafe class K6Kernels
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
        Vector128<byte> lowerBits = Vector128.Create((byte)0x0F),
            upperBits = Vector128.Create((byte)0x30);
        // There are registers for one row at a time only. The panel stays in the cache.
        for (int panel = 0; panel < count; panel++, panels += (long)blocks * sizeof(K6Block), sums += PanelRows)
        {
            for (int row = 0; row < 4; row++)
                MultiplyPanelV128(rows + (nint)row * stride, panels, blocks, lowerBits, upperBits, sums + (nint)row * sumStride);
        }
    }

    [MethodImpl(Hot)]
    internal static void MultiplyRowV128(QuantizedBlock* row, byte* panels, int blocks, int count, float* sums)
    {
        Vector128<byte> lowerBits = Vector128.Create((byte)0x0F),
            upperBits = Vector128.Create((byte)0x30);
        for (int panel = 0; panel < count; panel++, panels += (long)blocks * sizeof(K6Block), sums += PanelRows)
            MultiplyPanelV128(row, panels, blocks, lowerBits, upperBits, sums);
    }

    [MethodImpl(Hot)]
    [SkipLocalsInit]
    private static void MultiplyPanelV128(
        QuantizedBlock* row,
        byte* panel,
        int blocks,
        Vector128<byte> lowerBits,
        Vector128<byte> upperBits,
        float* sums
    )
    {
        int* totals = stackalloc int[PanelRows];
        var w = (K6Block*)panel;
        new Span<float>(sums, PanelRows).Clear();
        for (int b = 0; b < blocks; b++, w++)
        {
            for (int part = 0; part < PanelRows; part += 4)
            {
                sbyte* q = row[b].Numbers;
                byte* line = w->Lines + part * BytePanels.LineColumns;
                sbyte* scales = w->Scales + part;
                Vector128<int> total = Vector128<int>.Zero;
                for (int group = 0; group < K6Block.Groups; group++)
                {
                    Vector128<byte> first = Vector128.Load(line),
                        second = Vector128.Load(line + LineBytes),
                        upper = Vector128.Load(line + 2 * LineBytes);
                    Vector128<byte> n0 = JoinV128(first, (upper.AsUInt16() << 4).AsByte(), lowerBits, upperBits),
                        n1 = JoinV128((first.AsUInt16() >> 4).AsByte(), (upper.AsUInt16() << 2).AsByte(), lowerBits, upperBits),
                        n2 = JoinV128(second, upper, lowerBits, upperBits),
                        n3 = JoinV128((second.AsUInt16() >> 4).AsByte(), (upper.AsUInt16() >> 2).AsByte(), lowerBits, upperBits);
                    Vector128<short> pairs = BlockMath.PairV128(scales, scales);
                    total = AddGroupV128(total, n0, n1, n2, n3, q, pairs);
                    line += K6Block.LinesPerGroup * LineBytes;
                    q += K6Block.GroupColumns;
                    scales += PanelRows;
                }

                total.Store(totals + part);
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
        int* totals = stackalloc int[4 * PanelRows];
        var w = (K6Block*)panels;
        for (int panel = 0; panel < count; panel++, sums += PanelRows)
        {
            for (int row = 0; row < 4; row++)
                new Span<float>(sums + (nint)row * sumStride, PanelRows).Clear();
            for (int b = 0; b < blocks; b++, w++)
            {
                for (int part = 0; part < PanelRows; part += 8)
                {
                    sbyte* q = rows[b].Numbers;
                    byte* line = w->Lines + part * BytePanels.LineColumns;
                    sbyte* scales = w->Scales + part;
                    Vector256<int> total0 = Vector256<int>.Zero,
                        total1 = total0,
                        total2 = total0,
                        total3 = total0;
                    for (int group = 0; group < K6Block.Groups; group++)
                    {
                        Vector256<byte> first = Avx.LoadVector256(line),
                            second = Avx.LoadVector256(line + LineBytes),
                            upper = Avx.LoadVector256(line + 2 * LineBytes);
                        Vector256<byte> n0 = JoinV256(first, Avx2.ShiftLeftLogical(upper.AsUInt16(), 4).AsByte()),
                            n1 = JoinV256(
                                Avx2.ShiftRightLogical(first.AsUInt16(), 4).AsByte(),
                                Avx2.ShiftLeftLogical(upper.AsUInt16(), 2).AsByte()
                            ),
                            n2 = JoinV256(second, upper),
                            n3 = JoinV256(
                                Avx2.ShiftRightLogical(second.AsUInt16(), 4).AsByte(),
                                Avx2.ShiftRightLogical(upper.AsUInt16(), 2).AsByte()
                            );
                        Vector256<short> pairs = BlockMath.PairV256(scales, scales);
                        total0 = AddGroupV256(total0, n0, n1, n2, n3, q, pairs);
                        total1 = AddGroupV256(total1, n0, n1, n2, n3, q + next, pairs);
                        total2 = AddGroupV256(total2, n0, n1, n2, n3, q + 2 * next, pairs);
                        total3 = AddGroupV256(total3, n0, n1, n2, n3, q + third, pairs);
                        line += K6Block.LinesPerGroup * LineBytes;
                        q += K6Block.GroupColumns;
                        scales += PanelRows;
                    }

                    Avx.Store(totals + part, total0);
                    Avx.Store(totals + PanelRows + part, total1);
                    Avx.Store(totals + 2 * PanelRows + part, total2);
                    Avx.Store(totals + 3 * PanelRows + part, total3);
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
        var w = (K6Block*)panels;
        for (int panel = 0; panel < count; panel++, sums += PanelRows)
        {
            new Span<float>(sums, PanelRows).Clear();
            for (int b = 0; b < blocks; b++, w++)
            {
                for (int part = 0; part < PanelRows; part += 8)
                {
                    sbyte* q = row[b].Numbers;
                    byte* line = w->Lines + part * BytePanels.LineColumns;
                    sbyte* scales = w->Scales + part;
                    Vector256<int> total = Vector256<int>.Zero;
                    for (int group = 0; group < K6Block.Groups; group++)
                    {
                        Vector256<byte> first = Avx.LoadVector256(line),
                            second = Avx.LoadVector256(line + LineBytes),
                            upper = Avx.LoadVector256(line + 2 * LineBytes);
                        Vector256<byte> n0 = JoinV256(first, Avx2.ShiftLeftLogical(upper.AsUInt16(), 4).AsByte()),
                            n1 = JoinV256(
                                Avx2.ShiftRightLogical(first.AsUInt16(), 4).AsByte(),
                                Avx2.ShiftLeftLogical(upper.AsUInt16(), 2).AsByte()
                            ),
                            n2 = JoinV256(second, upper),
                            n3 = JoinV256(
                                Avx2.ShiftRightLogical(second.AsUInt16(), 4).AsByte(),
                                Avx2.ShiftRightLogical(upper.AsUInt16(), 2).AsByte()
                            );
                        Vector256<short> pairs = BlockMath.PairV256(scales, scales);
                        total = AddGroupV256(total, n0, n1, n2, n3, q, pairs);
                        line += K6Block.LinesPerGroup * LineBytes;
                        q += K6Block.GroupColumns;
                        scales += PanelRows;
                    }

                    Avx.Store(totals + part, total);
                }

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
        int* totals = stackalloc int[4 * PanelRows];
        var w = (K6Block*)panels;
        for (int panel = 0; panel < count; panel++, sums += PanelRows)
        {
            for (int row = 0; row < 4; row++)
                new Span<float>(sums + (nint)row * sumStride, PanelRows).Clear();
            for (int b = 0; b < blocks; b++, w++)
            {
                sbyte* q = rows[b].Numbers;
                byte* line = w->Lines;
                sbyte* scales = w->Scales;
                Vector512<int> total0 = Vector512<int>.Zero,
                    total1 = total0,
                    total2 = total0,
                    total3 = total0;
                for (int group = 0; group < K6Block.Groups; group++)
                {
                    Vector512<byte> first = Avx512BW.LoadVector512(line),
                        second = Avx512BW.LoadVector512(line + LineBytes),
                        upper = Avx512BW.LoadVector512(line + 2 * LineBytes);
                    Vector512<byte> n0 = JoinV512(first, Avx512BW.ShiftLeftLogical(upper.AsUInt16(), 4).AsByte()),
                        n1 = JoinV512(
                            Avx512BW.ShiftRightLogical(first.AsUInt16(), 4).AsByte(),
                            Avx512BW.ShiftLeftLogical(upper.AsUInt16(), 2).AsByte()
                        ),
                        n2 = JoinV512(second, upper),
                        n3 = JoinV512(
                            Avx512BW.ShiftRightLogical(second.AsUInt16(), 4).AsByte(),
                            Avx512BW.ShiftRightLogical(upper.AsUInt16(), 2).AsByte()
                        );
                    Vector512<short> pairs = BlockMath.PairV512(scales, scales);
                    total0 = AddGroupV512(total0, n0, n1, n2, n3, q, pairs);
                    total1 = AddGroupV512(total1, n0, n1, n2, n3, q + next, pairs);
                    total2 = AddGroupV512(total2, n0, n1, n2, n3, q + 2 * next, pairs);
                    total3 = AddGroupV512(total3, n0, n1, n2, n3, q + third, pairs);
                    line += K6Block.LinesPerGroup * LineBytes;
                    q += K6Block.GroupColumns;
                    scales += PanelRows;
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
        var w = (K6Block*)panels;
        for (int panel = 0; panel < count; panel++, sums += PanelRows)
        {
            new Span<float>(sums, PanelRows).Clear();
            for (int b = 0; b < blocks; b++, w++)
            {
                sbyte* q = row[b].Numbers;
                byte* line = w->Lines;
                sbyte* scales = w->Scales;
                Vector512<int> total = Vector512<int>.Zero;
                for (int group = 0; group < K6Block.Groups; group++)
                {
                    Vector512<byte> first = Avx512BW.LoadVector512(line),
                        second = Avx512BW.LoadVector512(line + LineBytes),
                        upper = Avx512BW.LoadVector512(line + 2 * LineBytes);
                    Vector512<byte> n0 = JoinV512(first, Avx512BW.ShiftLeftLogical(upper.AsUInt16(), 4).AsByte()),
                        n1 = JoinV512(
                            Avx512BW.ShiftRightLogical(first.AsUInt16(), 4).AsByte(),
                            Avx512BW.ShiftLeftLogical(upper.AsUInt16(), 2).AsByte()
                        ),
                        n2 = JoinV512(second, upper),
                        n3 = JoinV512(
                            Avx512BW.ShiftRightLogical(second.AsUInt16(), 4).AsByte(),
                            Avx512BW.ShiftRightLogical(upper.AsUInt16(), 2).AsByte()
                        );
                    Vector512<short> pairs = BlockMath.PairV512(scales, scales);
                    total = AddGroupV512(total, n0, n1, n2, n3, q, pairs);
                    line += K6Block.LinesPerGroup * LineBytes;
                    q += K6Block.GroupColumns;
                    scales += PanelRows;
                }

                Avx512F.Store(totals, total);
                FinishBlockV512(row + b, 0, 1, w, totals, sums, 0);
            }
        }
    }

    // The lower 4 bits of each number, and the next 2 from above.
    [MethodImpl(Inline)]
    private static Vector128<byte> JoinV128(
        Vector128<byte> lower,
        Vector128<byte> upper,
        Vector128<byte> lowerBits,
        Vector128<byte> upperBits
    ) => lower & lowerBits | upper & upperBits;

    [MethodImpl(Inline)]
    private static Vector256<byte> JoinV256(Vector256<byte> lower, Vector256<byte> upper) =>
        Avx2.Or(Avx2.And(lower, Vector256.Create((byte)0x0F)), Avx2.And(upper, Vector256.Create((byte)0x30)));

    [MethodImpl(Inline)]
    private static Vector512<byte> JoinV512(Vector512<byte> lower, Vector512<byte> upper) =>
        Avx512F.Or(Avx512F.And(lower, Vector512.Create((byte)0x0F)), Avx512F.And(upper, Vector512.Create((byte)0x30)));

    [MethodImpl(Inline)]
    private static Vector128<int> AddGroupV128(
        Vector128<int> total,
        Vector128<byte> n0,
        Vector128<byte> n1,
        Vector128<byte> n2,
        Vector128<byte> n3,
        sbyte* q,
        Vector128<short> scales
    )
    {
        Vector128<short> sum = BlockMath.MultiplyBytesV128(n0, Vector128.Create(((int*)q)[0]).AsSByte());
        sum += BlockMath.MultiplyBytesV128(n1, Vector128.Create(((int*)q)[1]).AsSByte());
        total += BlockMath.MultiplyShortsV128(sum, scales);
        sum = BlockMath.MultiplyBytesV128(n2, Vector128.Create(((int*)q)[2]).AsSByte());
        sum += BlockMath.MultiplyBytesV128(n3, Vector128.Create(((int*)q)[3]).AsSByte());
        return total + BlockMath.MultiplyShortsV128(sum, scales);
    }

    [MethodImpl(Inline)]
    private static Vector256<int> AddGroupV256(
        Vector256<int> total,
        Vector256<byte> n0,
        Vector256<byte> n1,
        Vector256<byte> n2,
        Vector256<byte> n3,
        sbyte* q,
        Vector256<short> scales
    )
    {
        Vector256<short> sum = Avx2.MultiplyAddAdjacent(n0, Avx2.BroadcastScalarToVector256((int*)q).AsSByte());
        sum = Avx2.Add(sum, Avx2.MultiplyAddAdjacent(n1, Avx2.BroadcastScalarToVector256((int*)q + 1).AsSByte()));
        total = Avx2.Add(total, Avx2.MultiplyAddAdjacent(sum, scales));
        sum = Avx2.MultiplyAddAdjacent(n2, Avx2.BroadcastScalarToVector256((int*)q + 2).AsSByte());
        sum = Avx2.Add(sum, Avx2.MultiplyAddAdjacent(n3, Avx2.BroadcastScalarToVector256((int*)q + 3).AsSByte()));
        return Avx2.Add(total, Avx2.MultiplyAddAdjacent(sum, scales));
    }

    [MethodImpl(Inline)]
    private static Vector512<int> AddGroupV512(
        Vector512<int> total,
        Vector512<byte> n0,
        Vector512<byte> n1,
        Vector512<byte> n2,
        Vector512<byte> n3,
        sbyte* q,
        Vector512<short> scales
    )
    {
        Vector512<short> sum = Avx512BW.MultiplyAddAdjacent(n0, Vector512.Create(((int*)q)[0]).AsSByte());
        sum = Avx512BW.Add(sum, Avx512BW.MultiplyAddAdjacent(n1, Vector512.Create(((int*)q)[1]).AsSByte()));
        total = Avx512F.Add(total, Avx512BW.MultiplyAddAdjacent(sum, scales));
        sum = Avx512BW.MultiplyAddAdjacent(n2, Vector512.Create(((int*)q)[2]).AsSByte());
        sum = Avx512BW.Add(sum, Avx512BW.MultiplyAddAdjacent(n3, Vector512.Create(((int*)q)[3]).AsSByte()));
        return Avx512F.Add(total, Avx512BW.MultiplyAddAdjacent(sum, scales));
    }

    // Takes 32 times the sums of a row off and adds the block to the results of some rows. A vector of scales has those of two
    // groups, whose sums lie together too.
    [MethodImpl(Hot)]
    private static void FinishBlockV128(
        QuantizedBlock* rows,
        nint stride,
        int count,
        K6Block* w,
        int* totals,
        float* sums,
        int sumStride
    )
    {
        for (int part = 0; part < PanelRows; part += 4)
        {
            for (int group = 0; group < K6Block.Groups; group += 2)
            {
                sbyte* scales = w->Scales + group * PanelRows + part;
                Vector128<short> pairs = BlockMath.PairV128(scales, scales + PanelRows) << 5;
                for (nint row = 0; row < count; row++)
                {
                    Vector128<short> both = Vector128.Create(*(int*)(rows[row * stride].HalfSums + group)).AsInt16();
                    int* total = totals + row * PanelRows + part;
                    (Vector128.Load(total) - BlockMath.MultiplyShortsV128(pairs, both)).Store(total);
                }
            }

            Vector128<float> factors = KernelMath.LoadHalvesV128((short*)w->Factors + part);
            for (nint row = 0; row < count; row++)
            {
                float* y = sums + row * sumStride + part;
                Vector128<float> block = factors * Vector128.ConvertToSingle(Vector128.Load(totals + row * PanelRows + part));
                (Vector128.Load(y) + block * Vector128.Create(rows[row * stride].Inverse)).Store(y);
            }
        }
    }

    [MethodImpl(Hot)]
    private static void FinishBlockV256(
        QuantizedBlock* rows,
        nint stride,
        int count,
        K6Block* w,
        int* totals,
        float* sums,
        int sumStride
    )
    {
        for (int part = 0; part < PanelRows; part += 8)
        {
            for (int group = 0; group < K6Block.Groups; group += 2)
            {
                sbyte* scales = w->Scales + group * PanelRows + part;
                Vector256<short> pairs = Avx2.ShiftLeftLogical(BlockMath.PairV256(scales, scales + PanelRows), 5);
                for (nint row = 0; row < count; row++)
                {
                    Vector256<short> both = Avx2.BroadcastScalarToVector256((int*)(rows[row * stride].HalfSums + group))
                        .AsInt16();
                    int* total = totals + row * PanelRows + part;
                    Avx.Store(total, Avx2.Subtract(Avx.LoadVector256(total), Avx2.MultiplyAddAdjacent(pairs, both)));
                }
            }

            Vector256<float> factors = KernelMath.LoadHalvesV256((short*)w->Factors + part);
            for (nint row = 0; row < count; row++)
            {
                float* y = sums + row * sumStride + part;
                Vector256<float> block = Avx.Multiply(
                    factors,
                    Avx.ConvertToVector256Single(Avx.LoadVector256(totals + row * PanelRows + part))
                );
                block = Avx.Multiply(block, Avx.BroadcastScalarToVector256(&rows[row * stride].Inverse));
                Avx.Store(y, Avx.Add(Avx.LoadVector256(y), block));
            }
        }
    }

    [MethodImpl(Hot)]
    private static void FinishBlockV512(
        QuantizedBlock* rows,
        nint stride,
        int count,
        K6Block* w,
        int* totals,
        float* sums,
        int sumStride
    )
    {
        for (int group = 0; group < K6Block.Groups; group += 2)
        {
            sbyte* scales = w->Scales + group * PanelRows;
            Vector512<short> pairs = Avx512BW.ShiftLeftLogical(BlockMath.PairV512(scales, scales + PanelRows), 5);
            for (nint row = 0; row < count; row++)
            {
                Vector512<short> both = Vector512.Create(*(int*)(rows[row * stride].HalfSums + group)).AsInt16();
                int* total = totals + row * PanelRows;
                Avx512F.Store(total, Avx512F.Subtract(Avx512F.LoadVector512(total), Avx512BW.MultiplyAddAdjacent(pairs, both)));
            }
        }

        Vector512<float> factors = KernelMath.LoadHalvesV512((short*)w->Factors);
        for (nint row = 0; row < count; row++)
        {
            float* y = sums + row * sumStride;
            Vector512<float> block = Avx512F.Multiply(
                factors,
                Avx512F.ConvertToVector512Single(Avx512F.LoadVector512(totals + row * PanelRows))
            );
            block = Avx512F.Multiply(block, Vector512.Create(rows[row * stride].Inverse));
            Avx512F.Store(y, Avx512F.Add(Avx512F.LoadVector512(y), block));
        }
    }
}
