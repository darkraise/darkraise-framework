using Darkraise.Inference.Compute;
using Darkraise.Inference.Vulkan.Plans;

namespace Darkraise.Tests.Inference.Vulkan;

/// <summary>Every node of the graphics card's backend against plain loops, with sizes that fill no group and no vector.</summary>
public sealed class VulkanNodeTests
{
    private static readonly TensorType[] WeightTypes = [TensorType.I8Row, TensorType.F32, TensorType.F16];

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
            foreach (Activation activation in Enum.GetValues<Activation>())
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
