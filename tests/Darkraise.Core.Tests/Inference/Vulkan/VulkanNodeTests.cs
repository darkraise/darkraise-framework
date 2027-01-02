using Darkraise.Inference.Compute;
using Darkraise.Inference.Vulkan.Plans;
using Darkraise.Tests.Inference.Compute;

namespace Darkraise.Tests.Inference.Vulkan;

/// <summary>Every node of the graphics card's backend against plain loops, with sizes that fill no group and no vector.</summary>
public sealed class VulkanNodeTests
{
    private static readonly TensorType[] WeightTypes = [TensorType.I8Row, TensorType.F32, TensorType.F16, TensorType.BF16];
    private static readonly TensorType[] BlockTypes =
    [
        TensorType.Q4_0,
        TensorType.Q5_0,
        TensorType.Q5_1,
        TensorType.Q8_0,
        TensorType.Q4_K,
        TensorType.Q5_K,
        TensorType.Q6_K,
    ];

    // One size for each way in which a product is cut into groups.
    [Theory]
    [InlineData(1, 1, 1, true, true)]
    [InlineData(2, 5, 17, true, true)]
    [InlineData(3, 67, 30, true, true)]
    [InlineData(3, 67, 30, true, false)]
    [InlineData(37, 130, 33, true, true)]
    [InlineData(37, 130, 33, true, false)]
    [InlineData(17, 67, 4099, true, false)]
    [InlineData(17, 67, 4099, false, true)]
    [InlineData(17, 67, 4099, false, false)]
    [InlineData(70, 35, 5463, true, false)]
    [InlineData(70, 35, 5463, false, true)]
    [InlineData(70, 35, 5463, false, false)]
    public void Product_EveryWeightTypeBiasAndActivation_EqualsPlainLoops(
        int rows,
        int inputs,
        int outputs,
        bool usesHalves,
        bool usesIntegers
    )
    {
        using VulkanModel model = new(usesHalves, usesIntegers);
        GraphAxis axis = model.Builder.Axis("rows", rows + 2);
        GraphValue x = model.Builder.Input("x", TensorType.F32, axis, inputs);
        GraphValue bias = model.Weight("bias", TensorType.F32, 1, outputs);
        foreach (TensorType type in WeightTypes)
        {
            GraphValue weight = model.Weight($"{type}", type, outputs, inputs);
            model.Builder.Output(model.Builder.Product($"{type}", x, weight));
            foreach (Activation activation in Enum.GetValues<Activation>().Where(each => each != Activation.Sigmoid))
                model.Builder.Output(model.Builder.Product($"{type} {activation}", x, weight, bias, activation));
        }

        model.Compile();
        float[] numbers = model.Numbers(rows * inputs);
        // Rows of zeros, and rows that 16 bits cannot hold.
        Array.Clear(numbers, 0, inputs);
        for (int i = 0; i < inputs && rows > 2; i++)
        {
            numbers[inputs + i] *= 1e-6f;
            numbers[2 * inputs + i] *= 1e+20f;
        }

        model.Set(x, numbers);
        model.RunBoth(new AxisCount(axis, rows));

        // What is left of the last run behind the rows of this one is not read.
        model.Plan!.Floats(x).Fill(float.NaN);
        model.Set(x, model.Numbers(inputs, 40));
        model.RunBoth(new AxisCount(axis, 1));
        Assert.Equal(1, model.Plan.Recordings);
    }

    // Among large sums one that is a little off can be on the other side of zero, where the function jumps from 0 to 1. So it is
    // compared with what it makes of the card's own sums, which the other tests compare with plain ones.
    [Theory]
    [InlineData(3, 67, 30, true, true)]
    [InlineData(37, 130, 33, true, false)]
    [InlineData(17, 67, 4099, true, false)]
    [InlineData(17, 67, 4099, false, true)]
    [InlineData(70, 35, 5463, true, false)]
    [InlineData(70, 35, 5463, false, false)]
    public void Product_WithSigmoid_EqualsTheFunctionOfItsSums(
        int rows,
        int inputs,
        int outputs,
        bool usesHalves,
        bool usesIntegers
    )
    {
        using VulkanModel model = new(usesHalves, usesIntegers);
        GraphAxis axis = model.Builder.Axis("rows", rows);
        GraphValue x = model.Builder.Input("x", TensorType.F32, axis, inputs);
        GraphValue bias = model.Weight("bias", TensorType.F32, 1, outputs);
        List<(GraphValue Sums, GraphValue Bounded)> pairs = [];
        foreach (TensorType type in WeightTypes)
        {
            GraphValue weight = model.Weight($"{type}", type, outputs, inputs);
            pairs.Add(
                (
                    model.Builder.Product($"{type}", x, weight, bias),
                    model.Builder.Product($"{type} Sigmoid", x, weight, bias, Activation.Sigmoid)
                )
            );
        }

        foreach ((GraphValue sums, GraphValue bounded) in pairs)
        {
            model.Builder.Output(sums);
            model.Builder.Output(bounded);
        }

        VulkanPlan plan = model.Compile();
        float[] numbers = model.Numbers(rows * inputs);
        for (int i = 0; i < inputs; i++)
            numbers[inputs + i] *= 1e+20f;
        model.Set(x, numbers);
        plan.Run([new AxisCount(axis, rows)], TestContext.Current.CancellationToken);

        foreach ((GraphValue sums, GraphValue bounded) in pairs)
        {
            float[] from = plan.Read(sums).ToArray(),
                to = plan.Read(bounded).ToArray();
            for (int i = 0; i < from.Length; i++)
                Assert.Equal(1 / (1 + Math.Exp(-(double)from[i])), to[i], 1e-6);
        }
    }

    [Theory]
    [InlineData(1, 256, 1, true)]
    [InlineData(1, 768, 1100, true)]
    [InlineData(1, 768, 1100, false)]
    [InlineData(2, 512, 97, true)]
    [InlineData(4, 512, 97, true)]
    [InlineData(7, 768, 33, true)]
    [InlineData(7, 768, 33, false)]
    [InlineData(15, 512, 77, true)]
    [InlineData(35, 768, 1100, true)]
    [InlineData(35, 256, 4100, false)]
    public void Product_EveryBlockTypeBiasAndActivation_EqualsPlainLoops(int rows, int inputs, int outputs, bool usesIntegers)
    {
        using VulkanModel model = new(usesIntegers: usesIntegers);
        GraphAxis axis = model.Builder.Axis("rows", rows);
        GraphValue x = model.Builder.Input("x", TensorType.F32, axis, inputs);
        // The short blocks also come in widths that are no whole number of 256 columns.
        GraphValue part = model.Builder.Slice("part", x, 0, inputs - 224);
        GraphValue bias = model.Weight("bias", TensorType.F32, 1, outputs);
        foreach (TensorType type in BlockTypes)
        {
            GraphValue weight = model.Weight($"{type}", type, outputs, inputs);
            model.Builder.Output(model.Builder.Product($"{type}", x, weight));
            model.Builder.Output(model.Builder.Product($"{type} and a bias", x, weight, bias, Activation.Swish));
            if (type.BlockColumns() == 32)
            {
                GraphValue narrow = model.Weight($"{type} narrow", type, outputs, inputs - 224);
                model.Builder.Output(model.Builder.Product($"{type} narrow", part, narrow, bias));
            }
        }

        model.Compile();
        float[] numbers = model.Numbers(rows * inputs);
        // A block of zeros, and one that is far larger than those beside it.
        if (rows > 1)
        {
            Array.Clear(numbers, 0, 256);
            foreach (ref float number in numbers.AsSpan(inputs, 256))
                number *= 20;
        }

        model.Set(x, numbers);
        model.RunBoth(new AxisCount(axis, rows));
    }

    // A plan for each number of rows, because that number decides which shaders make the products.
    [Fact]
    public void Run_ARowOfBlocksAloneAndAmongAHundred_HasTheSameBits()
    {
        const int width = 768;
        using VulkanModel model = new();
        Assert.SkipUnless(model.Backend.UsesIntegers, "The card multiplies no 8-bit numbers.");
        model.Weight("norm", TensorType.F32, 1, width);
        foreach (TensorType type in BlockTypes)
            model.Weight($"{type}", type, width, width);
        float[] numbers = model.Numbers(100 * width);

        float[] together = Run(100);

        Assert.True(together.Distinct().Count() > 60_000);
        foreach (int count in new[] { 1, 2, 4, 8, 16, 32 })
            Assert.True(Run(count).AsSpan().SequenceEqual(together), $"{count} rows at a time");

        float[] Run(int count)
        {
            GraphBuilder builder = new();
            GraphAxis rows = builder.Axis("rows", count);
            GraphValue x = builder.Input("x", TensorType.F32, rows, width),
                positions = builder.Input("positions", TensorType.I32, rows, 1);
            GraphValue frequencies = builder.Constant("frequencies", 16, Enumerable.Range(1, 16).Select(i => 1f / i).ToArray());
            GraphValue y = builder.Rotate("turned", x, positions, frequencies, 32),
                norm = builder.Weight(model.Plain.Weights["norm"].Request);
            foreach (TensorType type in BlockTypes)
            {
                GraphValue product = builder.Product($"{type}", y, builder.Weight(model.Plain.Weights[$"{type}"].Request));
                GraphValue gate = builder.Unary($"{type} gate", product, UnaryKind.Swish);
                y = builder.Normalize($"{type} norm", builder.Multiply($"{type} gated", gate, y), norm, 1e-6f, width);
            }

            builder.Output(y);
            IComputePlan plan = model.Backend.Compile(builder.Build(), model.Weights, model.States);
            List<float> results = [];
            for (int first = 0; first < 100; first += count)
            {
                int now = Math.Min(count, 100 - first);
                numbers.AsSpan(first * width, now * width).CopyTo(plan.Floats(x));
                Enumerable.Range(first, now).ToArray().CopyTo(plan.Integers(positions));
                plan.Run([new AxisCount(rows, now)], TestContext.Current.CancellationToken);
                results.AddRange(plan.Read(y));
            }

            return [.. results];
        }
    }

    [Theory]
    [InlineData(1, 32258, false, 1u)]
    [InlineData(8, 32258, false, 8u)]
    [InlineData(16, 32258, true, 16u)]
    [InlineData(128, 32258, true, 32u)]
    [InlineData(128, 2048, true, 16u)]
    [InlineData(128, 512, false, 8u)]
    public void ProductShape_HasTilesWhereTheyFillACard(int rows, int outputs, bool isTile, uint rowsPerGroup)
    {
        ProductShape shape = ProductShape.For(rows, outputs);

        Assert.Equal((isTile, rowsPerGroup), (shape.IsTile, shape.Rows));
        RequireWhole(shape);
    }

    [Theory]
    [InlineData(1, 32258, false, 1u)]
    [InlineData(8, 512, false, 8u)]
    [InlineData(16, 32258, true, 16u)]
    [InlineData(128, 512, true, 16u)]
    [InlineData(128, 32258, true, 32u)]
    public void ProductShape_ForIntegers_HasTilesAsSoonAsTheyAreFull(int rows, int outputs, bool isTile, uint rowsPerGroup)
    {
        ProductShape shape = ProductShape.ForIntegers(rows, outputs);

        Assert.Equal((isTile, rowsPerGroup), (shape.IsTile, shape.Rows));
        RequireWhole(shape);
    }

    [Theory]
    [InlineData(1, 2048, 151_936, false, 1u)]
    [InlineData(3, 6144, 2048, false, 4u)]
    [InlineData(8, 2048, 2048, false, 8u)]
    [InlineData(8, 65_536, 2048, false, 4u)]
    [InlineData(32, 2048, 6144, true, 16u)]
    [InlineData(64, 576, 576, true, 16u)]
    [InlineData(512, 2048, 2048, true, 32u)]
    public void ProductShape_ForBlocks_FitsIntoTheMemoryOfAGroup(
        int rows,
        int columns,
        int outputs,
        bool isTile,
        uint rowsPerGroup
    )
    {
        foreach (TensorType type in BlockTypes)
        {
            ProductShape shape = ProductShape.ForBlocks(type, rows, columns, outputs);

            Assert.Equal((isTile, rowsPerGroup), (shape.IsTile, shape.Rows));
            RequireWhole(shape);
            if (!isTile)
                Assert.InRange(shape.Rows * shape.Outputs * (columns / ProductShape.PartColumns) * sizeof(float), 1, 16 << 10);
        }
    }

    [Theory]
    [InlineData(262_140, 4u)]
    [InlineData(262_144, 8u)]
    public void ProductShape_OfAVeryLargeVocabulary_StaysInsideADimension(int outputs, uint outputsPerGroup)
    {
        Assert.Equal(outputsPerGroup, ProductShape.For(1, outputs).Outputs);
        Assert.Equal(outputsPerGroup, ProductShape.ForIntegers(1, outputs).Outputs);
        Assert.Equal(outputsPerGroup, ProductShape.ForBlocks(TensorType.Q8_0, 1, 1152, outputs).Outputs);
    }

    [Theory]
    [InlineData(1_048_560)]
    [InlineData(1_048_564)]
    [InlineData(2_097_152)]
    [InlineData(16_777_216)]
    public void ProductShape_OfAVeryLargeVocabulary_FitsIntoTheMemoryOfAGroup(int outputs)
    {
        foreach (int rows in new[] { 1, 2, 4, 8 })
        foreach (ProductShape shape in new[] { ProductShape.For(rows, outputs), ProductShape.ForIntegers(rows, outputs) })
        {
            Assert.False(shape.IsTile);
            Assert.InRange(shape.Group * shape.Rows * shape.Outputs * sizeof(float), 1u, 16u << 10);
        }
    }

    [Fact]
    public void Product_WithTwoMillionOutputs_EqualsPlainLoops()
    {
        using VulkanModel model = new();
        GraphAxis axis = model.Builder.Axis("rows", 8);
        GraphValue x = model.Builder.Input("x", TensorType.F32, axis, 3);
        foreach (TensorType type in new[] { TensorType.F16, TensorType.I8Row })
            model.Builder.Output(model.Builder.Product($"{type}", x, model.Weight($"{type}", type, 2_097_152, 3)));
        model.Compile();
        model.Set(x, model.Numbers(7 * 3));

        model.RunBoth(new AxisCount(axis, 7));
    }

    // The invocations of a tile have as many blocks as there are.
    private static void RequireWhole(ProductShape shape)
    {
        Assert.Equal(0u, shape.Outputs % 4);
        if (shape.IsTile)
            Assert.Equal(shape.Group, shape.Rows / shape.BlockRows * (shape.Outputs / shape.BlockOutputs));
    }

    [Theory]
    [InlineData(5, 0, 1)]
    [InlineData(33, 7, 26)]
    [InlineData(1030, 3, 256)]
    [InlineData(32_258, 101, 24)]
    public void SelectLargest_FindsThemWhereverTheyAre(int columns, int kept, int count)
    {
        const int group = 512;
        using VulkanModel model = new();
        GraphAxis axis = model.Builder.Axis("rows", 7);
        GraphValue x = model.Builder.Input("x", TensorType.F32, axis, columns);
        GraphValue y = model.Builder.SelectLargest("y", x, kept, count);
        model.Builder.Output(y);
        VulkanPlan plan = model.Compile();
        float[] random = model.Numbers(columns, 20);
        float[][] rows =
        [
            random,
            [.. random.Order()],
            [.. random.OrderDescending()],
            // Many are equal, then all.
            [.. random.Select(number => MathF.Round(number / 10))],
            new float[columns],
            // The largest ones are so close together that they do not fit into the first sample.
            [.. random.Select((number, i) => i % group < count ? number + 50 : number)],
        ];
        model.Set(x, [.. rows.SelectMany(row => row)]);

        plan.Run([new AxisCount(axis, rows.Length)], TestContext.Current.CancellationToken);
        model.Plain.Run(model.Graph!);

        float[] expected = model.Plain.Read(y);
        ReadOnlySpan<float> actual = plan.Read(y);
        for (int i = 0; i < expected.Length; i++)
        {
            bool isRest = i % y.Columns == kept + count && float.IsFinite(expected[i]);
            Assert.Equal(expected[i], actual[i], isRest ? 1e-4f : 0);
        }
    }

    [Fact]
    public void GetRows_EveryTable_GivesItsRowsAndZeros()
    {
        using VulkanModel model = new();
        GraphAxis axis = model.Builder.Axis("rows", 60);
        GraphValue ids = model.Builder.Input("ids", TensorType.I32, axis, 1);
        foreach (TensorType type in WeightTypes)
            model.Builder.Output(model.Builder.GetRows($"{type}", model.Weight($"{type}", type, 53, 1037), ids, 6.5f));
        model.Builder.Output(model.Builder.GetRows("constant", model.Builder.Constant("sin", 9, model.Numbers(53 * 9)), ids, 3));
        model.Compile();
        model.Set(ids, 52, 0, -1, 16, 15, 47, 48, 52);

        Assert.InRange(model.RunBoth(new AxisCount(axis, 8)), 0, 1e-6f);
    }

    [Fact]
    public void GetRows_ATableOfBlocks_GivesItsNumbers()
    {
        using VulkanModel model = new();
        GraphAxis axis = model.Builder.Axis("rows", 60);
        GraphValue ids = model.Builder.Input("ids", TensorType.I32, axis, 1);
        foreach (TensorType type in BlockTypes)
        {
            GraphValue table = model.Weight($"{type}", type, 53, type.BlockColumns() == 32 ? 1056 : 1280);
            model.Builder.Output(model.Builder.GetRows($"{type}", table, ids, 1));
            model.Builder.Output(model.Builder.GetRows($"{type} scaled", table, ids, 6.5f));
        }

        model.Compile();
        model.Set(ids, 52, 0, -1, 16, 15, 47, 48, 52);

        Assert.InRange(model.RunBoth(new AxisCount(axis, 8)), 0, 1e-6f);
    }

    [Theory]
    [InlineData(2, 1)]
    [InlineData(6, 3)]
    [InlineData(18, 2)]
    [InlineData(34, 2)]
    [InlineData(64, 2)]
    [InlineData(128, 9)]
    [InlineData(256, 3)]
    public void NormalizeMultiplyUnaryAndRotate_OverViews_EqualPlainLoops(int headWidth, int heads)
    {
        using VulkanModel model = new();
        GraphBuilder builder = model.Builder;
        int columns = headWidth * heads,
            aligned = columns + 3 & -4;
        GraphAxis rows = builder.Axis("rows", 9);
        GraphValue x = builder.Input("x", TensorType.F32, rows, 2 * aligned + 1);
        GraphValue positions = builder.Input("positions", TensorType.I32, rows, 1);
        GraphValue frequencies = builder.Constant(
            "frequencies",
            headWidth / 2,
            Enumerable.Range(0, headWidth / 2).Select(i => i == 3 ? 0 : MathF.Pow(1e6f, -2f * i / headWidth)).ToArray()
        );
        GraphValue row = model.Weight("row", TensorType.F32, 1, columns),
            head = model.Weight("head", TensorType.F32, 1, headWidth);
        GraphValue a = builder.Slice("a", x, 0, columns);
        List<PartlyTurned> partly = [];
        foreach (int start in new[] { aligned, aligned + 1 })
        {
            GraphValue b = builder.Slice($"b from {start}", x, start, columns);
            builder.Output(builder.Normalize($"the norm of rows from {start}", b, row, 1e-6f, columns));
            builder.Output(builder.Normalize($"the norm of heads from {start}", b, head, 1e-5f, headWidth));
            builder.Output(builder.Multiply($"gated from {start}", a, b));
            foreach (UnaryKind kind in Enum.GetValues<UnaryKind>())
                builder.Output(builder.Unary($"{kind} from {start}", b, kind));
            builder.Output(builder.Rotate($"turned from {start}", b, positions, frequencies, headWidth));
            builder.Output(builder.Rotate($"turned and longer from {start}", b, positions, frequencies, headWidth, 1.19f));
            partly.Add(new PartlyTurned(builder, b, positions, headWidth));
        }

        model.Compile();
        model.Set(x, model.Numbers(8 * (2 * aligned + 1)));
        model.Set(positions, 0, 1, 2, 77, 4095, 3, 3, 40_000);

        Assert.InRange(model.RunBoth(new AxisCount(rows, 8)), 0, 1e-4f);
        Assert.All(partly, each => each.RequireSameBits(model.Plan!));
    }

    [Fact]
    public void Unary_OfVeryLargeNumbers_StaysFinite()
    {
        using VulkanModel model = new();
        GraphAxis rows = model.Builder.Axis("rows", 1);
        GraphValue x = model.Builder.Input("x", TensorType.F32, rows, 6);
        foreach (UnaryKind kind in Enum.GetValues<UnaryKind>())
            model.Builder.Output(model.Builder.Unary($"{kind}", x, kind));
        model.Compile();
        model.Set(x, [-1e30f, -200, -60, 60, 200, 1e30f]);

        model.RunBoth(new AxisCount(rows, 1));
    }

    [Fact]
    public void GeluTanh_IsExactAndNotTheOtherGelu()
    {
        const int columns = 2001;
        using VulkanModel model = new();
        GraphAxis rows = model.Builder.Axis("rows", 1);
        GraphValue x = model.Builder.Input("x", TensorType.F32, rows, columns);
        GraphValue near = model.Builder.Unary("near", x, UnaryKind.GeluTanh);
        model.Builder.Output(near);
        model.Builder.Output(model.Builder.Unary("exact", x, UnaryKind.Gelu));
        VulkanPlan plan = model.Compile();
        model.Set(x, [.. Enumerable.Range(0, columns).Select(i => (i - 1000) / 100f)]);

        model.RunBoth(new AxisCount(rows, 1));

        float[] plain = model.Plain.Read(near),
            other = plan.Read(model.Graph!.Outputs[1]).ToArray(),
            actual = plan.Read(near).ToArray();
        for (int i = 0; i < columns; i++)
            Assert.Equal(plain[i], actual[i], 1e-5f);
        Assert.InRange(actual.Zip(other, (a, b) => Math.Abs(a - b)).Max(), 1e-4f, 1e-3f);
    }

    [Fact]
    public void AddNormalizeAddSliceAndSelectRows_OverViewsOfViews_EqualPlainLoops()
    {
        using VulkanModel model = new();
        GraphBuilder builder = model.Builder;
        GraphAxis rows = builder.Axis("rows", 40),
            wanted = builder.Axis("wanted", 7);
        GraphValue x = builder.Input("x", TensorType.F32, rows, 99);
        GraphValue indexes = builder.Input("indexes", TensorType.I32, wanted, 1);
        GraphValue sum = builder.Add("sum", builder.Slice("a", x, 0, 33), builder.Slice("b", x, 33, 33));
        GraphValue aligned = builder.Slice("inner", builder.Slice("outer", x, 60, 38), 4, 33),
            unaligned = builder.Slice("inner", builder.Slice("outer", x, 60, 38), 5, 33);
        foreach (GraphValue inner in new[] { aligned, unaligned })
        {
            GraphValue normal = builder.AddNormalize(
                "norm",
                sum,
                inner,
                model.Weight($"gamma {inner.Index}", TensorType.F32, 1, 33),
                builder.Constant("beta", 33, model.Numbers(33)),
                1e-5f
            );
            builder.Output(normal);
            builder.Output(builder.SelectRows("selected", normal, indexes));
            builder.Output(builder.SelectRows("selected of a view", inner, indexes));
        }

        builder.Output(builder.Slice("read by the host", x, 7, 5));
        builder.Output(builder.Slice("read by the host", x, 8, 5));
        model.Compile();
        model.Set(x, model.Numbers(31 * 99));
        model.Set(indexes, 30, 0, 17, 17);

        Assert.InRange(model.RunBoth(new AxisCount(rows, 31), new AxisCount(wanted, 4)), 0, 1e-5f);
    }

    [Theory]
    [InlineData(false, 4, 8)]
    [InlineData(false, 2, 7)]
    [InlineData(true, 1, 12)]
    [InlineData(true, 4, 9)]
    [InlineData(true, 4, 64)]
    public void Attention_OverStatesWithATable_EqualsPlainLoops(bool inHalves, int keyValueHeads, int width)
    {
        TensorType type = inHalves ? TensorType.F16 : TensorType.F32;
        using VulkanModel model = new();
        GraphBuilder builder = model.Builder;
        int columns = keyValueHeads * width;
        const int cached = 323;
        GraphAxis rows = builder.Axis("rows", 9),
            listed = builder.Axis("listed", 400);
        GraphValue stored = builder.Input("stored", TensorType.F32, rows, 2 * columns);
        GraphValue targets = builder.Input("targets", TensorType.I32, rows, 1);
        GraphValue q = builder.Input("q", TensorType.F32, rows, 4 * width);
        GraphValue ranges = builder.Input("ranges", TensorType.I32, rows, 2);
        GraphValue table = builder.Input("table", TensorType.I32, listed, 1);
        GraphValue keys = model.State("k", type, cached, columns),
            values = model.State("v", type, cached, columns);
        builder.StoreRows("k", keys, builder.Slice("k", stored, 0, columns), targets);
        builder.StoreRows("v", values, builder.Slice("v", stored, columns, columns), targets);
        builder.Output(builder.Attention("table", q, keys, values, ranges, table, 4, keyValueHeads, width, 1.4f));
        builder.Output(builder.Attention("rows", q, keys, values, ranges, null, 4, keyValueHeads, width, 1.4f));
        model.Compile();

        // The rows of the first run are still there in the second one.
        for (int run = 0; run < 2; run++)
        {
            model.Set(stored, model.Numbers(5 * 2 * columns));
            int[] stores = run == 0 ? [cached - 1, 0, 7, 11, 3] : [1, 0, 9, 21, 2];
            model.Set(targets, stores);
            model.Set(q, model.Numbers(5 * 4 * width));
            model.Set(ranges, 0, 1, 5, 17, 2, 320, cached - 3, 3, 13, 65);
            model.Set(table, [.. Enumerable.Range(0, cached).Select(i => i * 7 % cached)]);
            Assert.InRange(model.RunBoth(new AxisCount(rows, 5), new AxisCount(listed, cached)), 0, 1e-4f);
        }
    }

    // Rows of several texts, which share their keys or do not, in groups that are not full.
    [Theory]
    [InlineData(true, 64, "1, 29, 1, 1")]
    [InlineData(true, 128, "13, 30, 2")]
    [InlineData(false, 128, "3, 1, 1, 1, 1, 1")]
    [InlineData(false, 64, "40")]
    [InlineData(true, 32, "17, 18")]
    [InlineData(true, 256, "21")]
    [InlineData(true, 8, "21")]
    public void Attention_OfTextsThatAreRead_EqualsPlainLoops(bool inHalves, int width, string lengths)
    {
        int[] texts = [.. lengths.Split(", ").Select(int.Parse)];
        const int context = 70;
        TensorType type = inHalves ? TensorType.F16 : TensorType.F32;
        using VulkanModel model = new();
        GraphBuilder builder = model.Builder;
        int columns = 2 * width,
            count = texts.Sum();
        GraphAxis rows = builder.Axis("rows", 64);
        GraphValue q = builder.Input("q", TensorType.F32, rows, 4 * width),
            stored = builder.Input("stored", TensorType.F32, rows, 2 * columns),
            targets = builder.Input("targets", TensorType.I32, rows, 1),
            ranges = builder.Input("ranges", TensorType.I32, rows, 2);
        GraphValue keys = model.State("k", type, 8 * context, columns),
            values = model.State("v", type, 8 * context, columns);
        builder.StoreRows("k", keys, builder.Slice("k", stored, 0, columns), targets);
        builder.StoreRows("v", values, builder.Slice("v", stored, columns, columns), targets);
        builder.Output(builder.Attention("a", q, keys, values, ranges, null, 4, 2, width, 0.5f));
        model.Compile();

        // The second run goes on behind the rows of the first one.
        (int Text, int Position)[] places = [.. texts.SelectMany((n, t) => Enumerable.Range(0, n).Select(p => (t, p)))];
        for (int run = 0; run < 2; run++)
        {
            int[] first = [.. places.Select(place => place.Text * context)],
                seen = [.. places.Select(place => place.Position + run * texts[place.Text])];
            model.Set(stored, model.Numbers(count * 2 * columns));
            model.Set(targets, [.. first.Zip(seen, (start, position) => start + position)]);
            model.Set(q, model.Numbers(count * 4 * width));
            model.Set(
                ranges,
                [.. first.Zip(seen, (start, position) => new[] { start, position + 1 }).SelectMany(range => range)]
            );
            Assert.InRange(model.RunBoth(new AxisCount(rows, count)), 0, 1e-4f);
        }
    }

    [Fact]
    public void Attention_OverResultsOfTheSameRun_EqualsPlainLoops()
    {
        using VulkanModel model = new();
        GraphBuilder builder = model.Builder;
        GraphAxis tokens = builder.Axis("tokens", 64);
        GraphValue x = builder.Input("x", TensorType.F32, tokens, 24);
        GraphValue ranges = builder.Input("ranges", TensorType.I32, tokens, 2);
        GraphValue fused = builder.Product("qkv", x, model.Weight("qkv", TensorType.I8Row, 72, 24));
        GraphValue keys = builder.Slice("k", fused, 24, 24);
        GraphValue ownValues = builder.Product("v", x, model.Weight("v", TensorType.F32, 24, 24));
        // The values lie further apart in one case, as a slice, than in the other.
        foreach (GraphValue values in new[] { builder.Slice("v", fused, 48, 24), ownValues })
            builder.Output(builder.Attention("a", builder.Slice("q", fused, 0, 24), keys, values, ranges, null, 3, 3, 8, 0.35f));
        model.Compile();
        model.Set(x, model.Numbers(50 * 24));
        // Three sentences of 1, 30 and 19 tokens.
        int[] lengths = [1, 30, 19];
        model.Set(
            ranges,
            [.. lengths.SelectMany((n, i) => Enumerable.Repeat(new[] { lengths[..i].Sum(), n }, n)).SelectMany(r => r)]
        );

        Assert.InRange(model.RunBoth(new AxisCount(tokens, 50)), 0, 1e-4f);
    }

    [Fact]
    public void Run_WithoutRows_GivesEmptyResults()
    {
        using VulkanModel model = new();
        GraphAxis axis = model.Builder.Axis("rows", 3);
        GraphValue x = model.Builder.Input("x", TensorType.F32, axis, 4);
        GraphValue ranges = model.Builder.Input("ranges", TensorType.I32, axis, 2);
        GraphValue bytes = model.Builder.Product("bytes", x, model.Weight("bytes", TensorType.I8Row, 4, 4));
        GraphValue floats = model.Builder.Product("floats", bytes, model.Weight("floats", TensorType.F32, 4, 4));
        GraphValue attended = model.Builder.Attention("attention", floats, bytes, floats, ranges, null, 2, 2, 2, 1);
        model.Builder.Output(attended);
        VulkanPlan plan = model.Compile();
        plan.Floats(x).Fill(float.NaN);

        plan.Run([new AxisCount(axis, 0)], TestContext.Current.CancellationToken);

        Assert.Equal(0, plan.Read(attended).Length);
    }
}
