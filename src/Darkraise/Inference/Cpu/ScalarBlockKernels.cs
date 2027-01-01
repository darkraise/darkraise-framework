using System.Runtime.CompilerServices;

namespace Darkraise.Inference.Cpu;

/// <summary>
/// The products with <see cref="BlockPanels"/> without vectors, which define what those with vectors have to give, to the last
/// bit. <see cref="CpuKernels"/> describes the parameters.
/// </summary>
/// <remarks>
/// The sums of a block are whole numbers, which then become F32, are multiplied with the scales of the weight and last with that
/// of the row. Blocks are added in their order.
/// </remarks>
internal static unsafe class ScalarBlockKernels
{
    private const MethodImplOptions Hot = MethodImplOptions.AggressiveOptimization;
    private const int PanelRows = CpuWeight.PanelRows;
    private const int LineColumns = BytePanels.LineColumns;
    private const int LineBytes = BytePanels.LineBytes;

    [SkipLocalsInit]
    internal static bool Quantize(float* x, QuantizedBlock* block)
    {
        byte* magnitudes = stackalloc byte[QuantizedBlock.Columns];
        block->Inverse = ScalarKernels.Quantize(x, QuantizedBlock.Columns, magnitudes, block->Numbers);
        new Span<short>(block->HalfSums, 16).Clear();
        new Span<short>(block->Sums, 8).Clear();
        new Span<short>(block->Negatives, 8).Clear();
        for (int i = 0; i < QuantizedBlock.Columns; i++)
        {
            sbyte q = block->Numbers[i];
            block->HalfSums[i / 16] += q;
            block->Sums[i / 32] += q;
            block->Negatives[i / 32] += (short)Math.Max(-q, 0);
        }

        return !float.IsNaN(block->Inverse);
    }

    internal static void MultiplyFourK4Rows(
        QuantizedBlock* rows,
        int stride,
        byte* panels,
        int blocks,
        int count,
        float* sums,
        int sumStride
    )
    {
        for (int row = 0; row < 4; row++)
            MultiplyK4Row(rows + (long)row * stride, panels, blocks, count, sums + row * sumStride);
    }

    [MethodImpl(Hot)]
    internal static void MultiplyK4Row(QuantizedBlock* row, byte* panels, int blocks, int count, float* sums)
    {
        var w = (K4Block*)panels;
        for (int panel = 0; panel < count; panel++, sums += PanelRows)
        {
            new Span<float>(sums, PanelRows).Clear();
            for (int b = 0; b < blocks; b++, w++)
            {
                for (int r = 0; r < PanelRows; r++)
                {
                    int total = 0,
                        floor = 0;
                    for (int group = 0; group < K4Block.Groups; group++)
                    {
                        byte* lines = w->Lines + group * K4Block.LinesPerGroup * LineBytes + r * LineColumns;
                        sbyte* q = row[b].Numbers + group * K4Block.GroupColumns;
                        int sum = 0;
                        for (int c = 0; c < K4Block.GroupColumns; c++)
                            sum += q[c] * (lines[c / 8 * LineBytes + c % 4] >> (c & 4) & 15);
                        total += sum * w->Scales[group * PanelRows + r];
                        floor += row[b].Sums[group] * w->Mins[group * PanelRows + r];
                    }

                    sums[r] += (ReadHalf(w->Factors[r]) * total - ReadHalf(w->Floors[r]) * floor) * row[b].Inverse;
                }
            }
        }
    }

    internal static void MultiplyFourK6Rows(
        QuantizedBlock* rows,
        int stride,
        byte* panels,
        int blocks,
        int count,
        float* sums,
        int sumStride
    )
    {
        for (int row = 0; row < 4; row++)
            MultiplyK6Row(rows + (long)row * stride, panels, blocks, count, sums + row * sumStride);
    }

    [MethodImpl(Hot)]
    internal static void MultiplyK6Row(QuantizedBlock* row, byte* panels, int blocks, int count, float* sums)
    {
        var w = (K6Block*)panels;
        for (int panel = 0; panel < count; panel++, sums += PanelRows)
        {
            new Span<float>(sums, PanelRows).Clear();
            for (int b = 0; b < blocks; b++, w++)
            {
                for (int r = 0; r < PanelRows; r++)
                {
                    int total = 0;
                    for (int group = 0; group < K6Block.Groups; group++)
                    {
                        byte* lines = w->Lines + group * K6Block.LinesPerGroup * LineBytes + r * LineColumns;
                        sbyte* q = row[b].Numbers + group * K6Block.GroupColumns;
                        int sum = 0;
                        for (int c = 0; c < K6Block.GroupColumns; c++)
                        {
                            int lower = lines[c / 8 * LineBytes + c % 4] >> (c & 4) & 15,
                                upper = lines[2 * LineBytes + c % 4] >> c / 4 * 2 & 3;
                            sum += q[c] * (lower | upper << 4);
                        }

                        total += (sum - 32 * row[b].HalfSums[group]) * w->Scales[group * PanelRows + r];
                    }

                    sums[r] += ReadHalf(w->Factors[r]) * total * row[b].Inverse;
                }
            }
        }
    }

    internal static void MultiplyFourG8Rows(
        QuantizedBlock* rows,
        int stride,
        byte* panels,
        int blocks,
        int count,
        float* sums,
        int sumStride
    )
    {
        for (int row = 0; row < 4; row++)
            MultiplyG8Row(rows + (long)row * stride, panels, blocks, count, sums + row * sumStride);
    }

    [MethodImpl(Hot)]
    internal static void MultiplyG8Row(QuantizedBlock* row, byte* panels, int blocks, int count, float* sums)
    {
        var w = (G8Group*)panels;
        for (int panel = 0; panel < count; panel++, sums += PanelRows)
        {
            new Span<float>(sums, PanelRows).Clear();
            for (int group = 0; group < blocks * G8Group.PerBlock; group++, w++)
            {
                QuantizedBlock* block = row + group / G8Group.PerBlock;
                int place = group % G8Group.PerBlock;
                sbyte* q = block->Numbers + place * G8Group.Columns;
                for (int r = 0; r < PanelRows; r++)
                {
                    sbyte* lines = w->Numbers + r * LineColumns;
                    int sum = 0;
                    for (int c = 0; c < G8Group.Columns; c++)
                        sum += q[c] * lines[c / 4 * LineBytes + c % 4];
                    sums[r] += (w->Scales[r] * sum + w->Offsets[r] * block->Sums[place]) * block->Inverse;
                }
            }
        }
    }

    private static float ReadHalf(ushort bits) => (float)BitConverter.UInt16BitsToHalf(bits);
}
