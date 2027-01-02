using Darkraise.Inference.Compute;
using Darkraise.Inference.Cpu;
using Darkraise.Tests.Inference.Compute;

namespace Darkraise.Tests.Inference.Cpu;

/// <summary>Every node of the processor's backend against plain loops, with sizes that fill no vector and no panel.</summary>
public sealed class CpuNodeTests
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

    [Theory]
    [InlineData(1, 1, 1)]
    [InlineData(3, 5, 17)]
    [InlineData(4, 64, 48)]
    [InlineData(37, 130, 33)]
    [InlineData(71, 67, 1100)]
    public void Product_EveryWeightTypeBiasAndActivation_EqualsPlainLoops(int rows, int inputs, int outputs)
    {
        using CpuModel model = new();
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
        // Rows of zeros, and rows so small that no scale fits.
        Array.Clear(numbers, 0, inputs);
        if (rows > 1)
            Array.Fill(numbers, 1e-42f, inputs, inputs);
        model.Set(x, numbers);

        model.RunBoth(new AxisCount(axis, rows));
        model.Set(x, model.Numbers(inputs, 40));
        // The sums reach 400 and round by up to 1e-4, of which a sigmoid, never above 1 itself, passes on a quarter.
        model.RunBoth(4, new AxisCount(axis, 1));
    }

    [Theory]
    [InlineData(1, 256, 1)]
    [InlineData(4, 512, 48)]
    [InlineData(7, 768, 33)]
    [InlineData(35, 256, 1100)]
    public void Product_EveryBlockTypeBiasAndActivation_EqualsPlainLoops(int rows, int inputs, int outputs)
    {
        using CpuModel model = new();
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
        // A block of zeros, one so small that no scale fits, and one that is far larger than those beside it.
        if (rows > 1)
        {
            Array.Clear(numbers, 0, 256);
            Array.Fill(numbers, 1e-42f, inputs, 256);
            foreach (ref float number in numbers.AsSpan(2 * inputs, 256))
                number *= 20;
        }

        model.Set(x, numbers);

        model.RunBoth(new AxisCount(axis, rows));
    }

    [Fact]
    public void GetRows_ATableOfBlocks_GivesExactlyItsNumbers()
    {
        using CpuModel model = new();
        GraphAxis axis = model.Builder.Axis("rows", 60);
        GraphValue ids = model.Builder.Input("ids", TensorType.I32, axis, 1);
        List<(GraphValue Rows, TestWeight Table)> tables = [];
        foreach (TensorType type in BlockTypes)
        {
            GraphValue table = model.Weight($"{type}", type, 53, type.BlockColumns() == 32 ? 288 : 512);
            tables.Add((model.Builder.GetRows($"{type}", table, ids, 1), model.Plain.Weights[$"{type}"]));
            model.Builder.Output(tables[^1].Rows);
            model.Builder.Output(model.Builder.GetRows($"{type} scaled", table, ids, 6.5f));
        }

        IComputePlan plan = model.Compile();
        int[] wanted = [52, 0, -1, 16, 15, 47, 48, 52];
        model.Set(ids, wanted);

        model.RunBoth(new AxisCount(axis, wanted.Length));

        foreach ((GraphValue rows, TestWeight table) in tables)
        {
            float[] expected =
            [
                .. wanted.SelectMany(id => id < 0 ? new float[rows.Columns] : table.Numbers.Chunk(rows.Columns).ElementAt(id)),
            ];
            Assert.True(plan.Read(rows).SequenceEqual(expected), rows.Name);
        }
    }

    [Theory]
    [InlineData(2, 1)]
    [InlineData(6, 3)]
    [InlineData(34, 2)]
    [InlineData(64, 2)]
    public void NormalizeMultiplyUnaryAndRotate_OverViews_EqualPlainLoops(int headWidth, int heads)
    {
        using CpuModel model = new();
        GraphBuilder builder = model.Builder;
        int columns = headWidth * heads;
        GraphAxis rows = builder.Axis("rows", 9);
        GraphValue x = builder.Input("x", TensorType.F32, rows, 2 * columns + 1);
        GraphValue positions = builder.Input("positions", TensorType.I32, rows, 1);
        GraphValue a = builder.Slice("a", x, 0, columns),
            b = builder.Slice("b", x, columns + 1, columns);
        GraphValue frequencies = builder.Constant(
            "frequencies",
            headWidth / 2,
            Enumerable.Range(0, headWidth / 2).Select(i => i == 3 ? 0 : MathF.Pow(1e6f, -2f * i / headWidth)).ToArray()
        );
        GraphValue row = model.Weight("row", TensorType.F32, 1, columns),
            head = model.Weight("head", TensorType.F32, 1, headWidth);
        builder.Output(builder.Normalize("the norm of rows", a, row, 1e-6f, columns));
        builder.Output(builder.Normalize("the norm of heads", b, head, 1e-5f, headWidth));
        builder.Output(builder.Multiply("gated", a, b));
        foreach (UnaryKind kind in Enum.GetValues<UnaryKind>())
            builder.Output(builder.Unary($"{kind}", b, kind));
        builder.Output(builder.Rotate("turned", b, positions, frequencies, headWidth));
        builder.Output(builder.Rotate("turned and longer", a, positions, frequencies, headWidth, 1.19f));
        PartlyTurned partly = new(builder, b, positions, headWidth);
        model.Compile();
        model.Set(x, model.Numbers(8 * (2 * columns + 1)));
        model.Set(positions, 0, 1, 2, 77, 4095, 3, 3, 40_000);

        model.RunBoth(new AxisCount(rows, 8));
        partly.RequireSameBits(model.Plan!);
    }

    [Fact]
    public void Run_ARowOfBlocksAloneAndAmongAHundred_HasTheSameBits()
    {
        using CpuModel model = new(threads: 4);
        GraphBuilder builder = model.Builder;
        const int width = 256;
        GraphAxis rows = builder.Axis("rows", 100);
        GraphValue x = builder.Input("x", TensorType.F32, rows, width),
            positions = builder.Input("positions", TensorType.I32, rows, 1);
        GraphValue weight = model.Weight("norm", TensorType.F32, 1, width);
        GraphValue frequencies = builder.Constant("frequencies", 16, Enumerable.Range(1, 16).Select(i => 1f / i).ToArray());
        GraphValue y = builder.Rotate("turned", x, positions, frequencies, 32);
        foreach (TensorType type in BlockTypes)
        {
            GraphValue product = builder.Product($"{type}", y, model.Weight($"{type}", type, width, width));
            GraphValue gate = builder.Unary($"{type} gate", product, UnaryKind.Swish);
            y = builder.Normalize($"{type} norm", builder.Multiply($"{type} gated", gate, y), weight, 1e-6f, width);
        }

        builder.Output(y);
        IComputePlan plan = model.Compile();
        float[] numbers = model.Numbers(100 * width);
        numbers.CopyTo(plan.Floats(x));
        Enumerable.Range(0, 100).ToArray().CopyTo(plan.Integers(positions));

        plan.Run([new AxisCount(rows, 100)], CancellationToken.None);
        float[] together = plan.Read(y).ToArray();
        Assert.True(together.Distinct().Count() > 20_000);
        for (int i = 0; i < 100; i++)
        {
            numbers.AsSpan(i * width, width).CopyTo(plan.Floats(x));
            plan.Integers(positions)[0] = i;
            plan.Run([new AxisCount(rows, 1)], CancellationToken.None);
            Assert.True(together.AsSpan(i * width, width).SequenceEqual(plan.Read(y)), $"row {i} differs");
        }
    }

    [Fact]
    public void GetRows_EveryTable_GivesItsRowsAndZeros()
    {
        using CpuModel model = new();
        GraphAxis axis = model.Builder.Axis("rows", 60);
        GraphValue ids = model.Builder.Input("ids", TensorType.I32, axis, 1);
        GraphValue zeros = model.Builder.Input("first", TensorType.I32, axis, 1);
        foreach (TensorType type in WeightTypes)
        {
            GraphValue table = model.Weight($"{type}", type, 53, 37);
            model.Builder.Output(model.Builder.GetRows($"{type}", table, ids, 6.5f));
            GraphValue oneRow = model.Weight($"{type} of one row", TensorType.F32, 1, 21);
            model.Builder.Output(model.Builder.GetRows($"{type} of one row", oneRow, zeros));
        }

        model.Builder.Output(model.Builder.GetRows("constant", model.Builder.Constant("sin", 9, model.Numbers(53 * 9)), ids, 3));
        model.Compile();
        model.Set(ids, 52, 0, -1, 16, 15, 47, 48, 52);
        model.Set(zeros, 0, -1, 0, 0, 0, -1, 0, 0);

        model.RunBoth(new AxisCount(axis, 8));
    }

    [Fact]
    public void AddNormalizeAddSliceAndSelectRows_OverViewsOfViews_EqualPlainLoops()
    {
        using CpuModel model = new();
        GraphBuilder builder = model.Builder;
        GraphAxis rows = builder.Axis("rows", 40),
            wanted = builder.Axis("wanted", 7);
        GraphValue x = builder.Input("x", TensorType.F32, rows, 99);
        GraphValue indexes = builder.Input("indexes", TensorType.I32, wanted, 1);
        GraphValue sum = builder.Add("sum", builder.Slice("a", x, 0, 33), builder.Slice("b", x, 33, 33));
        GraphValue inner = builder.Slice("inner", builder.Slice("outer", x, 60, 38), 5, 33);
        GraphValue normal = builder.AddNormalize(
            "norm",
            sum,
            inner,
            model.Weight("gamma", TensorType.F32, 1, 33),
            builder.Constant("beta", 33, model.Numbers(33)),
            1e-5f
        );
        builder.Output(normal);
        builder.Output(builder.Slice("read by the host", x, 7, 5));
        builder.Output(builder.SelectRows("selected", normal, indexes));
        builder.Output(builder.SelectRows("selected of a view", inner, indexes));
        model.Compile();
        model.Set(x, model.Numbers(31 * 99));
        model.Set(indexes, 30, 0, 17, 17);

        model.RunBoth(new AxisCount(rows, 31), new AxisCount(wanted, 4));
    }

    [Theory]
    [InlineData(false, 4, 8)]
    [InlineData(false, 2, 7)]
    [InlineData(true, 1, 12)]
    public void Attention_OverStatesWithATable_EqualsPlainLoops(bool inHalves, int keyValueHeads, int width)
    {
        TensorType type = inHalves ? TensorType.F16 : TensorType.F32;
        using CpuModel model = new();
        GraphBuilder builder = model.Builder;
        int columns = keyValueHeads * width;
        GraphAxis rows = builder.Axis("rows", 9),
            listed = builder.Axis("listed", 50);
        GraphValue stored = builder.Input("stored", TensorType.F32, rows, 2 * columns);
        GraphValue targets = builder.Input("targets", TensorType.I32, rows, 1);
        GraphValue q = builder.Input("q", TensorType.F32, rows, 4 * width);
        GraphValue ranges = builder.Input("ranges", TensorType.I32, rows, 2);
        GraphValue table = builder.Input("table", TensorType.I32, listed, 1);
        GraphValue keys = model.State("k", type, 23, columns),
            values = model.State("v", type, 23, columns);
        builder.StoreRows("k", keys, builder.Slice("k", stored, 0, columns), targets);
        builder.StoreRows("v", values, builder.Slice("v", stored, columns, columns), targets);
        builder.Output(builder.Attention("table", q, keys, values, ranges, table, 4, keyValueHeads, width, 0.4f));
        builder.Output(builder.Attention("rows", q, keys, values, ranges, null, 4, keyValueHeads, width, 0.4f));
        model.Compile();

        // The rows of the first run are still there in the second one.
        for (int run = 0; run < 2; run++)
        {
            model.Set(stored, model.Numbers(5 * 2 * columns));
            int[] stores = run == 0 ? [22, 0, 7, 11, 3] : [1, 0, 9, 21, 2];
            model.Set(targets, stores);
            model.Set(q, model.Numbers(5 * 4 * width));
            model.Set(ranges, 0, 1, 5, 17, 2, 9, 20, 3, 13, 4);
            model.Set(table, [.. Enumerable.Range(0, 23).Select(i => i * 7 % 23)]);
            model.RunBoth(new AxisCount(rows, 5), new AxisCount(listed, 23));
        }
    }

    [Theory]
    [InlineData(8)]
    [InlineData(6)]
    [InlineData(3)]
    public void Attention_OfFewRowsOverManyKeys_IsCutByHeads(int keyValueHeads)
    {
        const int width = 64;
        using CpuModel model = new(threads: 4);
        GraphBuilder builder = model.Builder;
        int heads = keyValueHeads == 3 ? 6 : keyValueHeads,
            columns = keyValueHeads * width;
        GraphAxis rows = builder.Axis("rows", 7),
            listed = builder.Axis("listed", 200);
        GraphValue q = builder.Input("q", TensorType.F32, rows, heads * width);
        GraphValue ranges = builder.Input("ranges", TensorType.I32, rows, 2);
        GraphValue stored = builder.Input("stored", TensorType.F32, listed, 2 * columns);
        GraphValue keys = builder.Slice("k", stored, 0, columns),
            values = builder.Slice("v", stored, columns, columns);
        builder.Output(builder.Attention("a", q, keys, values, ranges, null, heads, keyValueHeads, width, 0.1f));
        model.Compile();
        model.Set(q, model.Numbers(7 * heads * width));
        model.Set(stored, model.Numbers(200 * 2 * columns));
        model.Set(ranges, 0, 130, 3, 130, 70, 130, 1, 130, 2, 130, 0, 200, 199, 1);

        model.RunBoth(new AxisCount(rows, 7), new AxisCount(listed, 200));
    }

    [Fact]
    public void Attention_OverResultsOfTheSameRun_EqualsPlainLoops()
    {
        using CpuModel model = new();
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

        model.RunBoth(new AxisCount(tokens, 50));
    }

    [Theory]
    [InlineData(64, true)]
    [InlineData(256, false)]
    public void Attention_ThroughAMovingWindow_GivesARowTheSameBitsInEverySlot(int width, bool inHalves)
    {
        using CpuBackend backend = new(3);
        using WindowedTexts texts = new(backend, inHalves ? TensorType.F16 : TensorType.F32, width);

        texts.RequireSameBits();
    }

    [Fact]
    public void Run_ARowAloneAndAmongAHundred_HasTheSameBits()
    {
        using CpuModel model = new(threads: 4);
        GraphBuilder builder = model.Builder;
        const int width = 48;
        GraphAxis rows = builder.Axis("rows", 100);
        GraphValue x = builder.Input("x", TensorType.F32, rows, width);
        GraphValue ranges = builder.Input("ranges", TensorType.I32, rows, 2);
        GraphValue targets = builder.Input("targets", TensorType.I32, rows, 1);
        GraphValue state = model.State("rows", TensorType.F32, 100, width);
        GraphValue bias = model.Weight("bias", TensorType.F32, 1, width);
        GraphValue bytes = builder.Product(
            "bytes",
            x,
            model.Weight("bytes", TensorType.I8Row, width, width),
            bias,
            Activation.Swish
        );
        GraphValue floats = builder.Product(
            "floats",
            x,
            model.Weight("floats", TensorType.F32, width, width),
            bias,
            Activation.Gelu
        );
        GraphValue normal = builder.AddNormalize("norm", bytes, floats, bias, bias, 1e-5f);
        GraphValue attended = builder.Attention("attention", normal, state, state, ranges, null, 4, 4, width / 4, 0.3f);
        builder.StoreRows("store", state, normal, targets);
        builder.Output(attended);
        IComputePlan plan = model.Compile();
        float[] numbers = model.Numbers(100 * width);
        int[] all = [.. Enumerable.Range(0, 100)];
        numbers.CopyTo(plan.Floats(x));
        all.CopyTo(plan.Integers(targets));
        all.SelectMany(i => new[] { i % 40, 1 + i % 59 }).ToArray().CopyTo(plan.Integers(ranges));

        // The second run reads what the first one stored, and stores the same again.
        plan.Run([new AxisCount(rows, 100)], CancellationToken.None);
        plan.Run([new AxisCount(rows, 100)], CancellationToken.None);
        float[] together = plan.Read(attended).ToArray();
        Assert.True(together.Distinct().Count() > 4000);
        for (int i = 0; i < 100; i++)
        {
            numbers.AsSpan(i * width, width).CopyTo(plan.Floats(x));
            plan.Integers(targets)[0] = i;
            plan.Integers(ranges)[0] = i % 40;
            plan.Integers(ranges)[1] = 1 + i % 59;
            plan.Run([new AxisCount(rows, 1)], CancellationToken.None);
            Assert.True(together.AsSpan(i * width, width).SequenceEqual(plan.Read(attended)), $"row {i} differs");
        }
    }

    [Fact]
    public void Run_WithoutRows_GivesEmptyResults()
    {
        using CpuModel model = new();
        GraphAxis axis = model.Builder.Axis("rows", 3);
        GraphValue x = model.Builder.Input("x", TensorType.F32, axis, 4);
        GraphValue ranges = model.Builder.Input("ranges", TensorType.I32, axis, 2);
        GraphValue bytes = model.Builder.Product("bytes", x, model.Weight("bytes", TensorType.I8Row, 4, 4));
        GraphValue floats = model.Builder.Product("floats", bytes, model.Weight("floats", TensorType.F32, 4, 4));
        GraphValue attended = model.Builder.Attention("attention", floats, bytes, floats, ranges, null, 2, 2, 2, 1);
        model.Builder.Output(attended);
        IComputePlan plan = model.Compile();

        plan.Run([new AxisCount(axis, 0)], CancellationToken.None);

        Assert.Equal(0, plan.Read(attended).Length);
    }

    [Fact]
    public void ProductTiles_AnySize_CoverEveryNumberOnce()
    {
        (int Rows, int Inputs, int Outputs, int Threads)[] sizes =
        [
            (1, 512, 32258, 4),
            (33, 1, 1, 1),
            (128, 2048, 512, 8),
            (5, 3, 40000, 2),
        ];
        foreach ((int rows, int inputs, int outputs, int threads) in sizes)
        {
            ProductTiles tiles = new(rows, inputs, outputs, threads);
            byte[] seen = new byte[(long)rows * outputs];
            for (int i = 0; i < tiles.Count; i++)
            {
                ProductTile tile = tiles[i];
                Assert.True(tile.Panels is >= 1 and <= ProductTiles.MaxPanels);
                Assert.True(tile.Outputs > (tile.Panels - 1) * 16 && tile.Outputs <= tile.Panels * 16);
                Assert.Equal(tile.FirstPanel * 16, tile.FirstOutput);
                for (int row = tile.FirstRow; row < tile.EndRow; row++)
                {
                    foreach (ref byte count in seen.AsSpan(row * outputs + tile.FirstOutput, tile.Outputs))
                        count++;
                }
            }

            Assert.False(seen.AsSpan().ContainsAnyExcept((byte)1));
        }
    }
}
