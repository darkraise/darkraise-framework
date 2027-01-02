using System.Runtime.InteropServices;
using Darkraise.AotTests.Simd;
using Darkraise.Inference.Compute;
using Darkraise.Inference.Cpu;

namespace Darkraise.AotTests.Modules;

// The kernels of the inference engine, each through the table of its width. Those of integers and those that only add, divide
// or convert must give the bits of the scalar ones; the others may round differently.
internal static unsafe partial class SimdChecks
{
    private const string InferenceModule = "Inference/Cpu/Kernels";
    private const float InferenceTolerance = 1e-5f;

    private static readonly int[] InferenceColumns = [1, 3, 4, 5, 63, 64, 65, 130, 512, 517];
    private static readonly int[] InferencePanels = [1, 2, 3, 6];

    private static CpuTier[] InferenceTiers =>
        [.. Enum.GetValues<CpuTier>().Where(tier => tier != CpuTier.Scalar && tier <= CpuFeatures.Best)];

    private static void RegisterInference(List<Check> checks)
    {
        checks.Add(new(InferenceModule, "simd ByteKernels.Quantize", InferenceQuantize));
        checks.Add(new(InferenceModule, "simd ByteKernels.MultiplyRow", c => InferenceByteProduct(c, fourRows: false)));
        checks.Add(new(InferenceModule, "simd ByteKernels.MultiplyFourRows", c => InferenceByteProduct(c, fourRows: true)));
        checks.Add(new(InferenceModule, "simd ByteKernels.FinishSums", InferenceFinishSums));
        checks.Add(new(InferenceModule, "simd FloatKernels.MultiplyRow", c => InferenceFloatProduct(c, fourRows: false)));
        checks.Add(new(InferenceModule, "simd FloatKernels.MultiplyFourRows", c => InferenceFloatProduct(c, fourRows: true)));
        checks.Add(new(InferenceModule, "simd FloatKernels.FinishSums", InferenceFinishFloatSums));
        checks.Add(new(InferenceModule, "simd BlockMath.Quantize", InferenceQuantizeBlock));
        foreach (BlockLayout layout in Enum.GetValues<BlockLayout>())
        {
            checks.Add(new(InferenceModule, $"simd {layout}Kernels.MultiplyRow", c => InferenceBlockProduct(c, layout, false)));
            checks.Add(
                new(InferenceModule, $"simd {layout}Kernels.MultiplyFourRows", c => InferenceBlockProduct(c, layout, true))
            );
        }

        checks.Add(new(InferenceModule, "simd RowKernels.AreFinite", InferenceAreFinite));
        checks.Add(new(InferenceModule, "simd RowKernels.Normalize", InferenceNormalize));
        checks.Add(new(InferenceModule, "simd RowKernels.AddNormalize", InferenceAddNormalize));
        checks.Add(new(InferenceModule, "simd RowKernels.Add", InferenceAdd));
        checks.Add(new(InferenceModule, "simd RowKernels.Multiply", InferenceMultiply));
        checks.Add(new(InferenceModule, "simd RowKernels.Apply", InferenceApply));
        checks.Add(new(InferenceModule, "simd RowKernels.Rotate", InferenceRotate));
        checks.Add(new(InferenceModule, "simd RecurrentKernels.Convolve", InferenceConvolve));
        checks.Add(new(InferenceModule, "simd RecurrentKernels.LearnDeltas", InferenceLearnDeltas));
        checks.Add(new(InferenceModule, "simd RowKernels.ReadByteRow", InferenceReadByteRow));
        checks.Add(new(InferenceModule, "simd RowKernels.ToHalves", InferenceToHalves));
        checks.Add(new(InferenceModule, "simd AttentionKernels.Attend", c => InferenceAttend(c, halves: false)));
        checks.Add(new(InferenceModule, "simd AttentionKernels.AttendHalves", c => InferenceAttend(c, halves: true)));
        checks.Add(new(InferenceModule, "simd LogitKernels.LogSum", InferenceLogSum));
        checks.Add(new(InferenceModule, "simd LogitKernels.FindAbove", InferenceFindAbove));
    }

    private static void InferenceQuantize(CheckContext context)
    {
        Random random = context.Random(801);
        foreach (int columns in InferenceColumns)
        {
            float[][] rows =
            [
                InferenceFloats(random, columns, 3),
                InferenceFloats(random, columns, 1e30f),
                // So near to zero that no scale fits.
                InferenceFloats(random, columns, 1e-42f),
                new float[columns],
                // With a scale of 1 these lie halfway between two whole numbers.
                [.. Enumerable.Range(0, columns).Select(i => i == columns - 1 ? -127f : i % 254 - 126.5f)],
            ];
            foreach (float[] row in rows)
            {
                string label = $"ByteKernels.Quantize of {columns}, starting with {row[0]}";
                (float expected, byte[] sizes, sbyte[] values) = InferenceQuantized(context, label, CpuTier.Scalar, row);
                foreach (CpuTier tier in InferenceTiers)
                {
                    (float inverse, byte[] magnitudes, sbyte[] signs) = InferenceQuantized(context, label, tier, row);
                    SimdHarness.Agree<float>(context, label, tier, [expected], [inverse], NaNRule.BitExact);
                    SimdHarness.Agree<byte>(context, label, tier, sizes, magnitudes, NaNRule.BitExact);
                    // The scalar kernel keeps the values there, the others a mask of the negative ones.
                    signs = [.. signs.Select((s, i) => s == -1 ? (sbyte)-magnitudes[i] : (sbyte)(magnitudes[i] + s))];
                    SimdHarness.Agree<sbyte>(context, label, tier, values, signs, NaNRule.BitExact);
                }
            }

            foreach (float wrong in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity })
            {
                float[] row = InferenceFloats(random, columns, 1);
                int place = random.Next(columns);
                row[place] = wrong;
                foreach (CpuTier tier in InferenceTiers)
                {
                    float inverse = InferenceQuantized(context, "ByteKernels.Quantize", tier, row).Inverse;
                    context.Require(float.IsNaN(inverse), $"ByteKernels.Quantize: {tier} took {wrong} at {place} of {columns}");
                }
            }
        }
    }

    private static (float Inverse, byte[] Magnitudes, sbyte[] Signs) InferenceQuantized(
        CheckContext context,
        string label,
        CpuTier tier,
        float[] row
    )
    {
        int room = (row.Length + 63) & -64;
        Guarded<float> source = Guarded<float>.Trailing(row);
        Guarded<byte> magnitudes = Guarded<byte>.Zeroed(room);
        Guarded<sbyte> signs = Guarded<sbyte>.Zeroed(room);
        // What was there before must not stay behind the columns.
        magnitudes.Body.Fill(77);
        signs.Body.Fill(77);
        float inverse;
        fixed (float* x = source.Body)
        fixed (byte* m = magnitudes.Body)
        fixed (sbyte* s = signs.Body)
            inverse = CpuKernels.For(tier).Quantize(x, row.Length, m, s);
        SimdHarness.Unchanged(context, label, tier, source, row);
        SimdHarness.Intact(context, label, tier, magnitudes);
        SimdHarness.Intact(context, label, tier, signs);
        return (inverse, magnitudes.Body.ToArray(), signs.Body.ToArray());
    }

    private static void InferenceByteProduct(CheckContext context, bool fourRows)
    {
        Random random = context.Random(802);
        foreach (int columns in InferenceColumns)
        {
            foreach (int count in InferencePanels)
            {
                int lines = (columns + 3) / 4;
                sbyte[] panels = new sbyte[count * lines * 64];
                // The largest products of all, then any.
                for (int i = 0; i < panels.Length; i++)
                    panels[i] = (sbyte)(count == 1 ? 127 - 254 * random.Next(2) : random.Next(-127, 128));
                float[] rows =
                    count == 1
                        ? [.. Enumerable.Range(0, 4 * columns).Select(_ => 1f - 2 * random.Next(2))]
                        : InferenceFloats(random, 4 * columns, 2);
                string label = $"a byte product of {columns} columns and {count} panels";
                int[] expected = InferenceByteSums(context, label, CpuTier.Scalar, rows, panels, lines, count, fourRows);
                foreach (CpuTier tier in InferenceTiers)
                {
                    int[] sums = InferenceByteSums(context, label, tier, rows, panels, lines, count, fourRows);
                    SimdHarness.Agree<int>(context, label, tier, expected, sums, NaNRule.BitExact);
                }
            }
        }
    }

    private static int[] InferenceByteSums(
        CheckContext context,
        string label,
        CpuTier tier,
        float[] rows,
        sbyte[] panels,
        int lines,
        int count,
        bool fourRows
    )
    {
        CpuKernels kernels = CpuKernels.For(tier);
        int columns = rows.Length / 4,
            stride = (columns + 63) & -64,
            sumStride = count * 16 + 16;
        byte[] magnitudes = new byte[4 * stride];
        sbyte[] signs = new sbyte[4 * stride];
        Guarded<int> sums = Guarded<int>.Zeroed(3 * sumStride + count * 16);
        sums.Body.Fill(-1);
        fixed (float* x = rows)
        fixed (byte* m = magnitudes)
        fixed (
            sbyte* s = signs,
                w = panels
        )
        fixed (int* target = sums.Body)
        {
            for (int row = 0; row < 4; row++)
                kernels.Quantize(x + row * columns, columns, m + row * stride, s + row * stride);
            if (fourRows)
                kernels.MultiplyFourRows(m, s, stride, w, lines, count, target, sumStride);
            for (int row = 0; row < 4 && !fourRows; row++)
                kernels.MultiplyRow(m + row * stride, s + row * stride, w, lines, count, target + row * sumStride);
        }

        SimdHarness.Intact(context, label, tier, sums);
        return sums.Body.ToArray();
    }

    private static void InferenceFinishSums(CheckContext context)
    {
        Random random = context.Random(803);
        foreach (int columns in Enumerable.Range(1, 50))
        {
            int whole = (columns + 15) & -16;
            int[] sums = [.. Enumerable.Range(0, whole).Select(_ => random.Next(-2_000_000, 2_000_000))];
            float[] scales = [.. Enumerable.Range(0, whole).Select(_ => 20 + 200 * random.NextSingle())];
            float[] bias = InferenceFloats(random, columns, 2);
            foreach (Activation activation in Enum.GetValues<Activation>())
            {
                foreach (bool withBias in new[] { false, true })
                {
                    string label = $"ByteKernels.FinishSums of {columns}, {activation}{(withBias ? " and a bias" : "")}";
                    InferenceCompare(
                        context,
                        label,
                        columns,
                        activation is Activation.None or Activation.Relu ? 0 : InferenceTolerance,
                        (kernels, result) =>
                        {
                            fixed (int* s = sums)
                            fixed (
                                float* w = scales,
                                    b = bias
                            )
                                kernels.FinishSums(s, 0.004f, w, withBias ? b : null, activation, (float*)result, columns);
                        }
                    );
                }
            }
        }
    }

    private static void InferenceFinishFloatSums(CheckContext context)
    {
        Random random = context.Random(804);
        foreach (int columns in Enumerable.Range(1, 50))
        {
            float[] sums = InferenceFloats(random, (columns + 15) & -16, 30);
            float[] bias = InferenceFloats(random, columns, 2);
            foreach (Activation activation in Enum.GetValues<Activation>())
            {
                foreach (bool withBias in new[] { false, true })
                    InferenceCompare(
                        context,
                        $"FloatKernels.FinishSums of {columns}, {activation}{(withBias ? " and a bias" : "")}",
                        columns,
                        activation is Activation.None or Activation.Relu ? 0 : InferenceTolerance,
                        (kernels, result) =>
                        {
                            fixed (
                                float* s = sums,
                                    b = bias
                            )
                                kernels.FinishFloatSums(s, withBias ? b : null, activation, (float*)result, columns);
                        }
                    );
            }
        }
    }

    private static void InferenceFloatProduct(CheckContext context, bool fourRows)
    {
        Random random = context.Random(805);
        foreach (int columns in InferenceColumns)
        {
            foreach (int count in InferencePanels)
            {
                float[] rows = InferenceFloats(random, 4 * columns, 1),
                    panels = InferenceFloats(random, count * columns * 16, 1);
                int sumStride = count * 16 + 16;
                InferenceCompare(
                    context,
                    $"a float product of {columns} columns and {count} panels",
                    3 * sumStride + count * 16,
                    InferenceTolerance,
                    (kernels, result) =>
                    {
                        float* sums = (float*)result;
                        fixed (
                            float* x = rows,
                                w = panels
                        )
                        {
                            if (fourRows)
                                kernels.MultiplyFourFloatRows(x, columns, w, columns, count, sums, sumStride);
                            for (int row = 0; row < 4 && !fourRows; row++)
                                kernels.MultiplyFloatRow(x + row * columns, w, columns, count, sums + row * sumStride);
                        }
                    },
                    floor: MathF.Sqrt(columns)
                );
            }
        }
    }

    private static void InferenceQuantizeBlock(CheckContext context)
    {
        Random random = context.Random(813);
        float[][] rows =
        [
            InferenceFloats(random, QuantizedBlock.Columns, 3),
            InferenceFloats(random, QuantizedBlock.Columns, 1e30f),
            InferenceFloats(random, QuantizedBlock.Columns, 1e-42f),
            new float[QuantizedBlock.Columns],
            [.. Enumerable.Repeat(-1f, QuantizedBlock.Columns)],
            [.. Enumerable.Range(0, QuantizedBlock.Columns).Select(i => i == 9 ? -127f : i % 254 - 126.5f)],
        ];
        foreach (float[] row in rows)
        {
            string label = $"BlockMath.Quantize, starting with {row[0]}";
            byte[] expected = InferenceQuantizedBlock(context, label, CpuTier.Scalar, row, out _);
            foreach (CpuTier tier in InferenceTiers)
            {
                byte[] block = InferenceQuantizedBlock(context, label, tier, row, out bool isFinite);
                context.Require(isFinite, $"{label}: {tier} refused it");
                SimdHarness.Agree<byte>(context, label, tier, expected, block, NaNRule.BitExact);
            }
        }

        foreach (float wrong in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity })
        {
            int place = random.Next(QuantizedBlock.Columns);
            rows[0][place] = wrong;
            foreach (CpuTier tier in InferenceTiers.Prepend(CpuTier.Scalar))
            {
                InferenceQuantizedBlock(context, "BlockMath.Quantize", tier, rows[0], out bool isFinite);
                context.Require(!isFinite, $"BlockMath.Quantize: {tier} took {wrong} at {place}");
            }
        }
    }

    private static byte[] InferenceQuantizedBlock(
        CheckContext context,
        string label,
        CpuTier tier,
        float[] row,
        out bool isFinite
    )
    {
        Guarded<float> source = Guarded<float>.Trailing(row);
        Guarded<byte> block = Guarded<byte>.Zeroed(sizeof(QuantizedBlock));
        fixed (float* x = source.Body)
        fixed (byte* target = block.Body)
            isFinite = CpuKernels.For(tier).QuantizeBlock(x, (QuantizedBlock*)target);
        SimdHarness.Unchanged(context, label, tier, source, row);
        SimdHarness.Intact(context, label, tier, block);
        return block.Body.ToArray();
    }

    private static void InferenceBlockProduct(CheckContext context, BlockLayout layout, bool fourRows)
    {
        Random random = context.Random(814);
        foreach (int blocks in new[] { 1, 2, 3 })
        {
            foreach (int count in InferencePanels)
            {
                // The largest sums of all, then any.
                bool areLargest = count == 1;
                Guarded<byte> panels = Guarded<byte>.Trailing(InferenceBlockPanels(random, layout, blocks * count, areLargest));
                int columns = blocks * QuantizedBlock.Columns,
                    sumStride = count * 16 + 16;
                float[] rows = areLargest
                    ?
                    [
                        .. Enumerable
                            .Range(0, 4 * columns)
                            .Select(i => i < 2 * columns ? 1 - 2 * (i / columns) : 1 - 2f * random.Next(2)),
                    ]
                    : InferenceFloats(random, 4 * columns, 2);
                QuantizedBlock[] quantized = new QuantizedBlock[4 * blocks];
                fixed (float* x = rows)
                fixed (QuantizedBlock* q = quantized)
                {
                    for (int i = 0; i < quantized.Length; i++)
                        CpuKernels.Scalar.QuantizeBlock(x + i * QuantizedBlock.Columns, q + i);
                }

                InferenceCompare(
                    context,
                    $"a product of {layout} with {count} panels of {blocks} blocks",
                    3 * sumStride + count * 16,
                    0,
                    (kernels, result) =>
                    {
                        BlockProduct product = layout switch
                        {
                            BlockLayout.K4 => kernels.MultiplyK4,
                            BlockLayout.K6 => kernels.MultiplyK6,
                            _ => kernels.MultiplyG8,
                        };
                        float* sums = (float*)result;
                        fixed (QuantizedBlock* q = quantized)
                        fixed (byte* w = panels.Body)
                        {
                            if (fourRows)
                                product.FourRows(q, blocks, w, blocks, count, sums, sumStride);
                            for (int row = 0; row < 4 && !fourRows; row++)
                                product.Row(q + row * blocks, w, blocks, count, sums + row * sumStride);
                        }
                    }
                );
            }
        }
    }

    private static byte[] InferenceBlockPanels(Random random, BlockLayout layout, int count, bool areLargest)
    {
        int bytes = layout switch
        {
            BlockLayout.K4 => sizeof(K4Block),
            BlockLayout.K6 => sizeof(K6Block),
            _ => G8Group.PerBlock * sizeof(G8Group),
        };
        byte[] panels = new byte[count * bytes];
        random.NextBytes(panels);
        fixed (byte* first = panels)
        {
            for (byte* block = first; block < first + panels.Length; block += bytes)
            {
                switch (layout)
                {
                    case BlockLayout.K4:
                        var k4 = (K4Block*)block;
                        for (int i = 0; i < CpuWeight.PanelRows; i++)
                        {
                            k4->Factors[i] = InferenceHalf(random);
                            k4->Floors[i] = InferenceHalf(random);
                        }

                        // They have 6 bits.
                        for (int i = 0; i < K4Block.Groups * CpuWeight.PanelRows; i++)
                        {
                            k4->Scales[i] = (byte)(areLargest ? 63 : k4->Scales[i] & 63);
                            k4->Mins[i] = (byte)(areLargest ? 63 : k4->Mins[i] & 63);
                        }

                        if (areLargest)
                            new Span<byte>(k4->Lines, K4Block.Groups * K4Block.LinesPerGroup * 64).Fill(0xFF);
                        break;
                    case BlockLayout.K6:
                        var k6 = (K6Block*)block;
                        for (int i = 0; i < CpuWeight.PanelRows; i++)
                            k6->Factors[i] = InferenceHalf(random);
                        if (areLargest)
                        {
                            new Span<sbyte>(k6->Scales, K6Block.Groups * CpuWeight.PanelRows).Fill(-128);
                            new Span<byte>(k6->Lines, K6Block.Groups * K6Block.LinesPerGroup * 64).Fill(0xFF);
                        }

                        break;
                    default:
                        for (int g = 0; g < G8Group.PerBlock; g++)
                        {
                            G8Group* group = (G8Group*)block + g;
                            InferenceFloats(random, 2 * CpuWeight.PanelRows, 0.1f).CopyTo(new Span<float>(group, 32));
                            if (areLargest)
                                new Span<sbyte>(group->Numbers, G8Group.Lines * 64).Fill(-128);
                        }

                        break;
                }
            }
        }

        return panels;
    }

    private static ushort InferenceHalf(Random random) => BitConverter.HalfToUInt16Bits((Half)(random.NextSingle() - 0.5f));

    private static void InferenceAreFinite(CheckContext context)
    {
        Random random = context.Random(806);
        foreach (CpuTier tier in InferenceTiers)
        {
            CpuKernels kernels = CpuKernels.For(tier);
            foreach (int count in Enumerable.Range(0, 70))
            {
                float[] numbers = InferenceFloats(random, count + 1, float.MaxValue);
                // The one behind the row is not of the row.
                numbers[count] = float.NaN;
                fixed (float* x = numbers)
                {
                    context.Require(kernels.AreFinite(x, count), $"RowKernels.AreFinite: {tier} refused {count} numbers");
                    for (int i = 0; i < count; i++)
                    {
                        float kept = numbers[i];
                        numbers[i] = (i % 3) switch
                        {
                            0 => float.NaN,
                            1 => float.PositiveInfinity,
                            _ => float.NegativeInfinity,
                        };
                        context.Require(!kernels.AreFinite(x, count), $"RowKernels.AreFinite: {tier} took {numbers[i]} at {i}");
                        numbers[i] = kept;
                    }
                }
            }
        }
    }

    private static void InferenceAddNormalize(CheckContext context)
    {
        Random random = context.Random(807);
        foreach (int columns in InferenceColumns)
        {
            float[] gamma = InferenceFloats(random, columns, 2),
                beta = InferenceFloats(random, columns, 2),
                y = InferenceFloats(random, columns, 1);
            // The mean of the third one is far larger than what the numbers differ by, and the squares of the last one pass F32.
            foreach ((float range, float offset) in new[] { (1f, 0f), (1f, 1f), (1f, 1000f), (3e38f, 0f) })
            {
                float[] x = [.. InferenceFloats(random, columns, range).Select(v => v + offset)];
                InferenceCompare(
                    context,
                    $"RowKernels.AddNormalize of {columns} up to {range} around {offset}",
                    columns,
                    InferenceTolerance,
                    (kernels, result) =>
                    {
                        fixed (
                            float* a = x,
                                b = y,
                                g = gamma,
                                c = beta
                        )
                            kernels.AddNormalize(a, b, g, c, 1e-5f, (float*)result, columns);
                    },
                    // Only the bits that the numbers have left beside the offset can be compared.
                    floor: 4
                );
            }
        }
    }

    private static void InferenceAdd(CheckContext context)
    {
        Random random = context.Random(808);
        foreach (int columns in Enumerable.Range(0, 70))
        {
            float[] a = InferenceFloats(random, columns, 3),
                b = InferenceFloats(random, columns, 3);
            InferenceCompare(context, $"RowKernels.Add of {columns}", columns, 0, (kernels, result) =>
            {
                fixed (
                    float* x = a,
                        y = b
                )
                    kernels.Add(x, y, (float*)result, columns);
            });
        }
    }

    private static void InferenceMultiply(CheckContext context)
    {
        Random random = context.Random(815);
        foreach (int columns in Enumerable.Range(0, 70))
        {
            float[] a = InferenceFloats(random, columns, 3),
                b = InferenceFloats(random, columns, 3);
            InferenceCompare(context, $"RowKernels.Multiply of {columns}", columns, 0, (kernels, result) =>
            {
                fixed (
                    float* x = a,
                        y = b
                )
                    kernels.Multiply(x, y, (float*)result, columns);
            });
        }
    }

    private static void InferenceNormalize(CheckContext context)
    {
        Random random = context.Random(816);
        foreach (int columns in InferenceColumns)
        {
            float[] weight = InferenceFloats(random, columns, 2);
            foreach (float range in new[] { 0f, 1e-3f, 1, 1000, 3e38f })
            {
                float[] x = InferenceFloats(random, columns, range);
                InferenceCompare(
                    context,
                    $"RowKernels.Normalize of {columns} up to {range}",
                    columns,
                    InferenceTolerance,
                    (kernels, result) =>
                    {
                        fixed (
                            float* a = x,
                                w = weight
                        )
                            kernels.Normalize(a, w, 1e-6f, (float*)result, columns);
                    }
                );
            }
        }
    }

    private static void InferenceApply(CheckContext context)
    {
        Random random = context.Random(817);
        foreach (int columns in Enumerable.Range(0, 50))
        {
            float[] x = InferenceFloats(random, columns, 12);
            foreach (UnaryKind kind in Enum.GetValues<UnaryKind>())
                Compare(x, kind);
            Compare(InferenceFloats(random, columns, 3e38f), UnaryKind.Swish);
            Compare(InferenceFloats(random, columns, 3e38f), UnaryKind.GeluTanh);
            Compare(InferenceFloats(random, columns, 80), UnaryKind.Sigmoid);
        }

        void Compare(float[] x, UnaryKind kind) =>
            InferenceCompare(
                context,
                $"RowKernels.Apply of {x.Length}, {kind}",
                x.Length,
                InferenceTolerance,
                (kernels, result) =>
                {
                    fixed (float* a = x)
                        kernels.Apply(a, kind, (float*)result, x.Length);
                }
            );
    }

    private static void InferenceRotate(CheckContext context)
    {
        Random random = context.Random(818);
        foreach (int pairs in Enumerable.Range(1, 50))
        {
            float[] x = InferenceFloats(random, 2 * pairs, 3);
            (float Sin, float Cos)[] turns = [.. InferenceFloats(random, pairs, 400).Select(MathF.SinCos)];
            float[] cosines = [.. turns.Select(turn => turn.Cos)],
                sines = [.. turns.Select(turn => turn.Sin)];
            InferenceCompare(
                context,
                $"RowKernels.Rotate of {pairs} pairs",
                2 * pairs,
                InferenceTolerance,
                (kernels, result) =>
                {
                    fixed (
                        float* a = x,
                            c = cosines,
                            s = sines
                    )
                        kernels.Rotate(a, c, s, (float*)result, pairs);
                },
                floor: 1
            );
        }
    }

    private static void InferenceConvolve(CheckContext context)
    {
        Random random = context.Random(820);
        foreach (int columns in InferenceColumns)
        foreach (int taps in new[] { 2, 4, 5 })
        {
            float[] panels = InferenceFloats(random, (columns + 15) / 16 * 16 * taps, 2),
                x = InferenceFloats(random, columns * taps, 3);
            InferenceCompare(
                context,
                $"RecurrentKernels.Convolve of {columns} columns and {taps} taps",
                columns,
                InferenceTolerance,
                (kernels, result) =>
                {
                    float** rows = stackalloc float*[taps];
                    fixed (
                        float* weight = panels,
                            first = x
                    )
                    {
                        for (int i = 0; i < taps; i++)
                            rows[i] = first + i * columns;
                        kernels.Convolve(rows, weight, taps, (float*)result, columns);
                    }
                },
                floor: 1
            );
        }
    }

    private static void InferenceLearnDeltas(CheckContext context)
    {
        Random random = context.Random(821);
        foreach (int columns in new[] { 16, 7 })
        foreach (int width in new[] { 1, 5, 23, 128 })
        foreach (int rows in new[] { 1, 2, 9 })
        foreach (bool staysInPlace in new[] { true, false })
        {
            // Strides beyond the numbers, as rows of more heads have.
            int keyStride = width + 3,
                valueStride = columns + 2,
                size = width * columns;
            float[] keys = InferenceFloats(random, rows * keyStride, 1 / MathF.Sqrt(width)),
                queries = InferenceFloats(random, rows * keyStride, 1 / MathF.Sqrt(width)),
                values = InferenceFloats(random, rows * valueStride, 2),
                writes = [.. InferenceFloats(random, rows, 0.5f).Select(x => x + 0.5f)],
                factors = [.. InferenceFloats(random, rows, 0.5f).Select(x => x + 0.5f)],
                before = InferenceFloats(random, size, 1);
            // The matrix after the rows, and behind it what each row answers.
            InferenceCompare(
                context,
                $"RecurrentKernels.LearnDeltas of {width} by {columns}, {rows} rows, in place: {staysInPlace}",
                size + rows * valueStride,
                InferenceTolerance,
                (kernels, result) =>
                {
                    float* target = (float*)result;
                    fixed (
                        float* k = keys,
                            q = queries,
                            v = values,
                            w = writes,
                            f = factors,
                            matrix = before
                    )
                    {
                        if (staysInPlace)
                            before.CopyTo(new Span<float>(target, size));
                        DeltaRows part = new()
                        {
                            Source = staysInPlace ? target : matrix,
                            Target = target,
                            Rows = rows,
                            Width = width,
                            Columns = columns,
                            Queries = q,
                            QueryStride = keyStride,
                            Keys = k,
                            KeyStride = keyStride,
                            Values = v,
                            ValueStride = valueStride,
                            Writes = w,
                            WriteStride = 1,
                            Factors = f,
                            FactorStride = 1,
                            Result = target + size,
                            ResultStride = valueStride,
                        };
                        kernels.LearnDeltas(&part);
                    }
                },
                floor: 1
            );
        }
    }

    private static void InferenceReadByteRow(CheckContext context)
    {
        Random random = context.Random(809);
        foreach (int columns in InferenceColumns)
        {
            sbyte[] panel = new sbyte[(columns + 3) / 4 * 64];
            random.NextBytes(MemoryMarshal.AsBytes(panel.AsSpan()));
            foreach (int row in new[] { 0, 15 })
            {
                InferenceCompare(context, $"RowKernels.ReadByteRow of {columns}", columns, 0, (kernels, result) =>
                {
                    fixed (sbyte* first = panel)
                        kernels.ReadByteRow(first + row * 4, columns, 57.3f, 22.6f, (float*)result);
                });
            }
        }
    }

    private static void InferenceToHalves(CheckContext context)
    {
        // Every number of F16, its middles to the next one, and what lies just beside those.
        List<float> numbers = [0, -0f, 65519.99f, 65520, 65536, 1e10f, 1e-10f, float.MaxValue, float.Epsilon];
        for (int bits = 0; bits < 0x7C00; bits++)
        {
            float number = (float)BitConverter.UInt16BitsToHalf((ushort)bits),
                middle = (float)((number + (double)(float)BitConverter.UInt16BitsToHalf((ushort)(bits + 1))) / 2);
            if (float.IsInfinity(middle))
                middle = 65520;
            float sign = bits % 2 == 0 ? 1 : -1;
            numbers.AddRange([number * sign, middle, -middle, MathF.BitIncrement(middle), MathF.BitDecrement(middle) * sign]);
        }

        numbers.AddRange([float.PositiveInfinity, float.NegativeInfinity]);
        float[] source = [.. numbers];
        foreach (CpuTier tier in InferenceTiers.Prepend(CpuTier.Scalar))
        {
            foreach (int count in new[] { source.Length, 1, 7, 8, 9, 15, 16, 17 })
            {
                Guarded<Half> halves = Guarded<Half>.Zeroed(count);
                fixed (float* x = source)
                fixed (Half* result = halves.Body)
                    CpuKernels.For(tier).ToHalves(x, result, count);
                const string label = "RowKernels.ToHalves";
                SimdHarness.Intact(context, label, tier, halves);
                for (int i = 0; i < count; i++)
                {
                    context.Require(
                        BitConverter.HalfToUInt16Bits(halves.Body[i]) == BitConverter.HalfToUInt16Bits((Half)source[i]),
                        $"{label}: {tier} made {source[i]:R} into {halves.Body[i]}"
                    );
                }
            }

            float[] nothing = [.. Enumerable.Repeat(float.NaN, 16)];
            Half[] kept = new Half[16];
            fixed (float* x = nothing)
            fixed (Half* result = kept)
                CpuKernels.For(tier).ToHalves(x, result, 16);
            context.Require(kept.All(Half.IsNaN), $"RowKernels.ToHalves: {tier} made a number of what is none");
        }
    }

    private static void InferenceAttend(CheckContext context, bool halves)
    {
        Random random = context.Random(810);
        foreach (int width in new[] { 1, 7, 8, 16, 20, 32, 64, 100 })
        {
            InferenceAttend(context, random, halves, width, rows: 1, heads: 1, headsPerKey: 1);
            InferenceAttend(context, random, halves, width, rows: 3, heads: 4, headsPerKey: 2);
        }
    }

    private static void InferenceAttend(
        CheckContext context,
        Random random,
        bool halves,
        int width,
        int rows,
        int heads,
        int headsPerKey
    )
    {
        const int storedRows = 40;
        int length = heads * width,
            keyLength = length / headsPerKey,
            queryStride = length + 2,
            keyStride = keyLength + 3,
            valueStride = 2 * keyLength + 1;
        float[] query = InferenceFloats(random, rows * queryStride, 2),
            keys = InferenceFloats(random, storedRows * keyStride, 1),
            values = InferenceFloats(random, storedRows * valueStride, 1);
        Half[] halfKeys = [.. keys.Select(k => (Half)k)],
            halfValues = [.. values.Select(v => (Half)v)];
        int[] table = [.. Enumerable.Range(0, storedRows).Select(i => i * 7 % storedRows)];
        foreach (int count in new[] { 1, 2, 3, 4, 5, 8, 15, 16, 17, 40 })
        {
            int[] ranges = [.. Enumerable.Range(0, rows).SelectMany(row => new[] { row * (storedRows - count) / rows, count })];
            foreach (bool withTable in new[] { false, true })
            {
                string label =
                    $"attention of {rows} rows, {heads} heads and {width} columns over {count} keys"
                    + (withTable ? " of a table" : "");
                InferenceCompare(
                    context,
                    label,
                    rows * length,
                    InferenceTolerance,
                    (kernels, result) =>
                    {
                        Attend(kernels, 0, rows, (float*)result);

                        // A row has the same bits alone and beside others.
                        float[] alone = new float[length];
                        for (int row = 0; row < rows; row++)
                        {
                            fixed (float* target = alone)
                                Attend(kernels, row, 1, target);
                            SimdHarness.Agree<float>(
                                context,
                                $"{label}, row {row} alone",
                                kernels.Tier,
                                new ReadOnlySpan<float>((float*)result + row * length, length).ToArray(),
                                alone,
                                NaNRule.BitExact
                            );
                        }
                    },
                    floor: 1
                );

                void Attend(CpuKernels kernels, int first, int some, float* result)
                {
                    Guarded<float> scores = Guarded<float>.Zeroed((int)AttentionRows.ScoreNumbers(some, heads, count));
                    fixed (
                        float* q = query,
                            k = keys,
                            v = values,
                            s = scores.Body
                    )
                    fixed (
                        Half* halfKey = halfKeys,
                            halfValue = halfValues
                    )
                    fixed (
                        int* numbers = table,
                            range = ranges
                    )
                    {
                        AttentionRows part = new()
                        {
                            Queries = q + first * queryStride,
                            QueryStride = queryStride,
                            Rows = some,
                            Keys = halves ? halfKey : k,
                            Values = halves ? halfValue : v,
                            KeyStride = keyStride,
                            ValueStride = valueStride,
                            Ranges = range + 2 * first,
                            Table = withTable ? numbers : null,
                            Heads = heads,
                            HeadsPerKey = headsPerKey,
                            Width = width,
                            Scale = 0.4f,
                            Scores = s,
                            Result = result,
                            ResultStride = length,
                        };
                        if (halves)
                            kernels.AttendHalves(&part);
                        else
                            kernels.Attend(&part);
                    }

                    SimdHarness.Intact(context, label, kernels.Tier, scores);
                }
            }
        }
    }

    private static void InferenceLogSum(CheckContext context)
    {
        Random random = context.Random(811);
        foreach (int count in new[] { 1, 3, 4, 15, 16, 17, 1023, 1024, 5000, 32258 })
        {
            float[] scores = InferenceFloats(random, count, 15);
            for (int i = 0; i < count; i += 9)
                scores[i] = i == 0 && count < 4 ? scores[i] : float.NegativeInfinity;
            InferenceLogSumOf(context, scores, $"LogitKernels.LogSum of {count}");
        }

        InferenceLogSumOf(
            context,
            [.. Enumerable.Repeat(float.NegativeInfinity, 37)],
            "LogitKernels.LogSum of what is banned as a whole"
        );
    }

    private static void InferenceLogSumOf(CheckContext context, float[] scores, string label) =>
        InferenceCompare(
            context,
            label,
            1,
            InferenceTolerance,
            (kernels, result) =>
            {
                fixed (float* x = scores)
                    *(float*)result = kernels.LogSum(x, scores.Length);
            },
            floor: 1
        );

    private static void InferenceFindAbove(CheckContext context)
    {
        Random random = context.Random(812);
        float[] scores = InferenceFloats(random, 217, 10);
        foreach (CpuTier tier in InferenceTiers)
        {
            foreach (float bound in new[] { -20f, 9, 9.8f, 11, scores[100] })
            {
                foreach (int count in new[] { 217, 216, 13 })
                {
                    for (int start = 0; start <= count; start++)
                    {
                        int expected,
                            found;
                        fixed (float* x = scores)
                        {
                            expected = CpuKernels.Scalar.FindAbove(x, start, count, bound);
                            found = CpuKernels.For(tier).FindAbove(x, start, count, bound);
                        }

                        context.Require(
                            found == expected,
                            $"LogitKernels.FindAbove: {tier} found {found} from {start} of {count} on, expected {expected}"
                        );
                    }
                }
            }
        }
    }

    /// <param name="context">The check.</param>
    /// <param name="label">What is compared.</param>
    /// <param name="length">The numbers of the result.</param>
    /// <param name="tolerance">0 where the bits have to be the same.</param>
    /// <param name="run">Gets the kernels of a width and the address of the result.</param>
    /// <param name="floor">The size of the terms where they can cancel out; see <see cref="SimdHarness.AgreeWithin"/>.</param>
    private static void InferenceCompare(
        CheckContext context,
        string label,
        int length,
        float tolerance,
        Action<CpuKernels, nint> run,
        float floor = 1e-30f
    )
    {
        float[] expected = Run(CpuTier.Scalar);
        foreach (CpuTier tier in InferenceTiers)
        {
            if (tolerance == 0)
                SimdHarness.Agree<float>(context, label, tier, expected, Run(tier), NaNRule.BitExact);
            else
                SimdHarness.AgreeWithin(context, label, tier, expected, Run(tier), tolerance, floor);
        }

        float[] Run(CpuTier tier)
        {
            Guarded<float> result = Guarded<float>.Zeroed(length);
            // The guard is there also when nothing is to be written.
            fixed (float* target = &result.Array[result.Offset])
                run(CpuKernels.For(tier), (nint)target);
            SimdHarness.Intact(context, label, tier, result);
            return result.Body.ToArray();
        }
    }

    private static float[] InferenceFloats(Random random, int count, float range) =>
        [.. Enumerable.Range(0, count).Select(_ => (random.NextSingle() * 2 - 1) * range)];
}
