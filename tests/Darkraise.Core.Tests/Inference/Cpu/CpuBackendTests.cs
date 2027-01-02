using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using Darkraise.Imaging;
using Darkraise.Inference;
using Darkraise.Inference.Compute;
using Darkraise.Inference.Cpu;

namespace Darkraise.Tests.Inference.Cpu;

public sealed class CpuBackendTests
{
    [Theory]
    [InlineData(1, 1)]
    [InlineData(35, 66)]
    [InlineData(700, 512)]
    public unsafe void LoadWeight_BytesOfAFile_AreOnlyPutIntoAnotherOrder(int rows, int columns)
    {
        using CpuBackend backend = new(4);
        var weight = TestWeight.Random("w", TensorType.I8Row, rows, columns, new Random(3));

        var panels = (BytePanels)backend.LoadWeight(weight.Request, weight);

        int filledRows = (rows + 15) / 16 * 16,
            filledColumns = (columns + 3) / 4 * 4;
        for (int r = 0; r < filledRows; r++)
        {
            Assert.Equal(r < rows ? weight.Scales[r] : 1, panels.Scales[r]);
            for (int c = 0; c < filledColumns; c++)
            {
                sbyte packed = panels.Panels[(long)(r / 16) * 16 * filledColumns + c / 4 * 64 + r % 16 * 4 + c % 4];
                float expected = r < rows && c < columns ? weight.Numbers[r * columns + c] : 0;
                if (packed != expected)
                    Assert.Fail($"row {r}, column {c} is {packed}, expected {expected}");
            }
        }
    }

    [Theory]
    [InlineData(-128, 1f)]
    [InlineData(5, 0f)]
    [InlineData(5, -2f)]
    [InlineData(5, float.NaN)]
    [InlineData(5, float.PositiveInfinity)]
    public void LoadWeight_ARowThatNoConverterWrites_IsRefusedByNumber(int value, float scale)
    {
        using CpuBackend backend = new(2);
        sbyte[] bytes = new sbyte[40 * 3];
        float[] scales = [.. Enumerable.Repeat(1f, 40)];
        bytes[37 * 3 + 2] = (sbyte)value;
        scales[37] = scale;
        var weight = TestWeight.Bytes("w", 3, bytes, scales);

        MalformedFileException e = Assert.Throws<MalformedFileException>(() => backend.LoadWeight(weight.Request, weight));

        Assert.Contains("Row 37 of the weight 'w'", e.Message);
    }

    [Theory]
    [InlineData("Q4_0", 0)]
    [InlineData("Q5_0", 0)]
    [InlineData("Q5_1", 0)]
    [InlineData("Q5_1", 2)]
    [InlineData("Q8_0", 0)]
    [InlineData("Q4_K", 0)]
    [InlineData("Q4_K", 2)]
    [InlineData("Q5_K", 0)]
    [InlineData("Q5_K", 2)]
    [InlineData("Q6_K", 208)]
    public void LoadWeight_ABlockWithAScaleThatIsNotFinite_IsRefusedByItsRow(string typeName, int scaleAt)
    {
        TensorType type = Enum.Parse<TensorType>(typeName);
        using CpuBackend backend = new(2);
        foreach (Half wrong in new[] { Half.NaN, Half.PositiveInfinity, Half.NegativeInfinity })
        {
            byte[] blocks = TestWeight.RandomBlocks(type, 40, new Random(9));
            // Row 18 of 20, in its second block.
            BinaryPrimitives.WriteHalfLittleEndian(blocks.AsSpan(37 * type.BlockBytes() + scaleAt), wrong);
            if (type is TensorType.Q4_K or TensorType.Q5_K)
                blocks.AsSpan(37 * type.BlockBytes() + 4, 12).Fill(1);
            var weight = TestWeight.Stored("w", type, 2 * type.BlockColumns(), blocks);

            MalformedFileException e = Assert.Throws<MalformedFileException>(() => backend.LoadWeight(weight.Request, weight));

            Assert.Contains("Row 18 of the weight 'w'", e.Message);
        }
    }

    [Theory]
    [InlineData("F32", 1, 300)]
    [InlineData("F32", 40, 300)]
    [InlineData("F16", 1, 7)]
    [InlineData("F16", 40, 300)]
    [InlineData("BF16", 40, 7)]
    public void LoadWeight_ANumberThatIsNotFinite_IsRefusedByItsRow(string typeName, int rows, int columns)
    {
        TensorType type = Enum.Parse<TensorType>(typeName);
        using CpuBackend backend = new(2);
        foreach (float wrong in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity })
        {
            byte[] bytes = new byte[rows * type.RowBytes(columns)];
            Span<byte> last = bytes.AsSpan(bytes.Length - (int)type.RowBytes(1));
            if (type == TensorType.F32)
                BinaryPrimitives.WriteSingleLittleEndian(last, wrong);
            else if (type == TensorType.F16)
                BinaryPrimitives.WriteHalfLittleEndian(last, (Half)wrong);
            else
                BinaryPrimitives.WriteUInt16LittleEndian(last, (ushort)(BitConverter.SingleToUInt32Bits(wrong) >> 16));
            var weight = TestWeight.Stored("w", type, columns, bytes);

            MalformedFileException e = Assert.Throws<MalformedFileException>(() => backend.LoadWeight(weight.Request, weight));

            Assert.Contains($"Row {rows - 1} of the weight 'w'", e.Message);
        }
    }

    [Fact]
    public void LoadWeight_ColumnsThatAreNoWholeBlocks_AreRefused()
    {
        using CpuBackend backend = new(1);
        foreach (
            TensorType type in new[]
            {
                TensorType.Q4_0,
                TensorType.Q5_0,
                TensorType.Q5_1,
                TensorType.Q8_0,
                TensorType.Q4_K,
                TensorType.Q6_K,
            }
        )
        {
            WeightRequest request = new("w", type, 4, type.BlockColumns() + 1);
            ArgumentException e = Assert.Throws<ArgumentException>(() =>
                backend.LoadWeight(request, new FailingSource(new IOException()))
            );
            Assert.Contains("'w'", e.Message);
        }
    }

    [Fact]
    public void LoadWeight_ASourceThatFailsOrIsCancelled_LeavesTheBackendUsable()
    {
        using CpuModel model = new();
        WeightRequest large = new("large", TensorType.F32, 5000, 256);
        foreach (Exception failure in new Exception[] { new IOException("gone"), new OperationCanceledException() })
            Assert.Same(failure, Assert.ThrowsAny<Exception>(() => model.Backend.LoadWeight(large, new FailingSource(failure))));
        foreach (TensorType type in new[] { TensorType.Q4_K, TensorType.Q8_0 })
            Assert.Throws<IOException>(() =>
                model.Backend.LoadWeight(new("k", type, 5000, 256), new FailingSource(new IOException()))
            );
        Assert.Throws<NotSupportedException>(() =>
            model.Backend.LoadWeight(new("i", TensorType.I32, 4, 256), new FailingSource(new IOException()))
        );

        AddProduct(model, out GraphAxis axis, out GraphValue x);
        model.Compile();
        model.Set(x, model.Numbers(20));
        model.RunBoth(new AxisCount(axis, 2));
    }

    [Fact]
    public void Run_AValueThatIsNotFinite_EndsWithTheNameOfTheNode()
    {
        using CpuModel model = new();
        AddProduct(model, out GraphAxis axis, out GraphValue x);
        GraphValue floats = model.Builder.Product("floats", x, model.Weight("f", TensorType.F32, 3, 10));
        IComputePlan plan = model.Compile();
        AxisCount[] rows = [new(axis, 2)];

        foreach (float bad in new[] { float.NaN, float.NegativeInfinity })
        {
            model.Set(x, model.Numbers(20));
            plan.Floats(x)[13] = bad;
            NotFiniteNumberException e = Assert.Throws<NotFiniteNumberException>(() => plan.Run(rows, default));
            Assert.Contains("'bytes'", e.Message);
            Assert.Throws<InvalidOperationException>(() => plan.Read(model.Graph!.Outputs[0]).Length);
        }

        model.Set(x, model.Numbers(20));
        model.RunBoth(rows);
        GraphBuilder other = new();
        axis = other.Axis("rows", 1);
        x = other.Input("x", TensorType.F32, axis, 10);
        other.Product("floats", x, other.Weight(new("f", TensorType.F32, 3, 10)));
        using IComputePlan second = model.Backend.Compile(other.Build(), model.Weights, model.States);
        second.Floats(x)[9] = float.NaN;
        Assert.Contains("'floats'", Assert.Throws<NotFiniteNumberException>(() => second.Run([new(axis, 1)], default)).Message);
    }

    [Theory]
    [InlineData("I8Row")]
    [InlineData("F32")]
    [InlineData("Q8_0")]
    public void Run_AProductTooLargeForF32_EndsWithTheNameOfTheNode(string typeName)
    {
        using CpuModel model = new();
        GraphAxis axis = model.Builder.Axis("rows", 5);
        GraphValue x = model.Builder.Input("x", TensorType.F32, axis, 256);
        GraphValue weight = model.Weight("w", Enum.Parse<TensorType>(typeName), 20, 256);
        model.Builder.Output(model.Builder.Product("last", x, weight));
        IComputePlan plan = model.Compile();
        AxisCount[] rows = [new(axis, 5)];
        float[] numbers = model.Numbers(5 * 256);
        model.Set(x, numbers);
        model.RunBoth(rows);

        plan.Floats(x)[(4 * 256)..].Fill(3e38f);

        NotFiniteNumberException e = Assert.Throws<NotFiniteNumberException>(() => plan.Run(rows, default));
        Assert.Contains("'last'", e.Message);
        Assert.Throws<InvalidOperationException>(() => plan.Read(model.Graph!.Outputs[0]).Length);
        model.Set(x, numbers);
        model.RunBoth(rows);
    }

    [Fact]
    public void Run_CancelledOrWithAWrongIndex_LeavesThePlanUsable()
    {
        using CpuModel model = new();
        GraphAxis axis = model.Builder.Axis("rows", 2);
        GraphValue ids = model.Builder.Input("ids", TensorType.I32, axis, 1);
        model.Builder.Output(model.Builder.GetRows("rows", model.Weight("w", TensorType.I8Row, 5, 6), ids));
        IComputePlan plan = model.Compile();
        AxisCount[] rows = [new(axis, 2)];
        model.Set(ids, 4, -1);

        Assert.Throws<OperationCanceledException>(() => plan.Run(rows, new CancellationToken(true)));
        model.RunBoth(rows);
        plan.Integers(ids)[1] = 5;
        Assert.Throws<ArgumentException>(() => plan.Run(rows, default));
        Assert.Throws<ArgumentException>(() => plan.Run([new(axis, 3)], default));
        model.Set(ids, 0, 2);
        model.RunBoth(rows);
    }

    [Fact]
    public void Run_AfterTheFirstTime_AllocatesNothing()
    {
        // One thread, so that this one does all the work.
        using CpuModel model = new(threads: 1);
        GraphBuilder builder = model.Builder;
        GraphAxis rows = builder.Axis("rows", 6);
        GraphValue ids = builder.Input("ids", TensorType.I32, rows, 1);
        GraphValue ranges = builder.Input("ranges", TensorType.I32, rows, 2);
        GraphValue embedding = model.Weight("token_embd", TensorType.I8Row, 40, 16);
        GraphValue norm = model.Weight("norm", TensorType.F32, 1, 16);
        GraphValue state = model.State("k", TensorType.F16, 40, 16);
        GraphValue x = builder.GetRows("token_embd", embedding, ids, 4);
        GraphValue y = builder.Product("ffn", x, model.Weight("ffn", TensorType.F32, 16, 16), norm, Activation.Relu);
        x = builder.AddNormalize("norm", x, y, norm, norm, 1e-5f);
        builder.StoreRows("k", state, x, ids);
        x = builder.Add("sum", x, builder.Attention("attention", x, state, state, ranges, ids, 2, 2, 8, 0.5f));
        GraphValue logits = builder.Product("output", builder.SelectRows("last", x, ids), embedding);
        builder.Output(logits);
        builder.Output(builder.Slice("first", logits, 0, 3));
        IComputePlan plan = model.Compile();
        new[] { 0, 1, 2, 3, 4, 5 }.CopyTo(plan.Integers(ids));
        new[] { 0, 1, 0, 2, 1, 2, 0, 4, 3, 2, 5, 1 }.CopyTo(plan.Integers(ranges));
        plan.Run([new AxisCount(rows, 6)], CancellationToken.None);
        // In a native program the runtime makes an object of its own at the first read.
        _ = plan.Read(logits)[0];

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int count = 1; count <= 6; count++)
        {
            // Rows are selected and stored by the same numbers, so a run has them all.
            plan.Run([new AxisCount(rows, 6)], CancellationToken.None);
            _ = plan.Read(logits)[0];
        }

        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    [Fact]
    public void Plans_OfOneBackend_ShareTheScratchMemory()
    {
        using CpuModel model = new();
        GraphAxis axis = model.Builder.Axis("rows", 16);
        GraphValue x = model.Builder.Input("x", TensorType.F32, axis, 64);
        GraphValue last = x;
        for (int i = 0; i < 20; i++)
            last = model.Builder.Add($"{i}", last, x);
        model.Builder.Output(last);
        var plan = (CpuPlan)model.Compile();
        // No more than two of the twenty results live at the same time.
        Assert.Equal(2L * 16 * 64 * sizeof(float), plan.ScratchBytes);
        model.Set(x, model.Numbers(16 * 64));
        model.RunBoth(new AxisCount(axis, 16));

        using IComputePlan other = model.Backend.Compile(model.Graph!, model.Weights, model.States);
        Assert.Equal(model.Plain.Read(x), plan.Floats(x).ToArray());
        Assert.Equal(0, other.Floats(x)[0]);
        other.Run([new AxisCount(axis, 16)], CancellationToken.None);
        Assert.Equal(0, other.Read(last)[0]);
        Assert.Throws<InvalidOperationException>(() => plan.Read(last).Length);
        Assert.Throws<ArgumentException>(() => plan.Read(x).Length);
        Assert.Throws<ArgumentException>(() => plan.Integers(x).Length);
    }

    [Fact]
    public void States_AreZerosAtFirst_AndTheirRowsCanBeCopied()
    {
        using CpuModel model = new();
        GraphAxis axis = model.Builder.Axis("rows", 6);
        GraphValue x = model.Builder.Input("x", TensorType.F32, axis, 3);
        GraphValue targets = model.Builder.Input("targets", TensorType.I32, axis, 1);
        GraphValue ranges = model.Builder.Input("ranges", TensorType.I32, axis, 2);
        GraphValue state = model.State("s", TensorType.F16, 6, 3);
        // One key a query, so the result is that row of the state.
        GraphValue read = model.Builder.Attention("read", x, state, state, ranges, null, 1, 1, 3, 1);
        model.Builder.StoreRows("store", state, x, targets);
        model.Builder.Output(read);
        IComputePlan plan = model.Compile();
        IComputeState bound = model.States["s"];
        AxisCount[] rows = [new(axis, 6)];
        float[] numbers = [.. Enumerable.Range(1, 18).Select(i => i / 4f)];
        numbers.CopyTo(plan.Floats(x));
        new[] { 0, 1, 2, 3, 4, 5 }.CopyTo(plan.Integers(targets));
        new[] { 0, 1, 1, 1, 2, 1, 3, 1, 4, 1, 5, 1 }.CopyTo(plan.Integers(ranges));

        plan.Run(rows, CancellationToken.None);
        Assert.Equal(new float[18], plan.Read(read).ToArray());
        model.Backend.CopyRows(bound, [new RowCopy(0, 2, 4), new RowCopy(5, 0, 1)]);
        plan.Run(rows, CancellationToken.None);

        // The rows begin with 1, 4, 7, 10, 13 and 16 quarters, and the second copy reads what the first one has written.
        float[] firsts = [.. plan.Read(read).ToArray().Where((_, i) => i % 3 == 0).Select(quarter => quarter * 4)];
        Assert.Equal([10, 4, 1, 4, 7, 10], firsts);
        foreach (RowCopy wrong in new RowCopy[] { new(0, 3, 4), new(-1, 0, 1), new(0, 0, -1), new(6, 0, 1) })
            Assert.Throws<ArgumentException>(() => model.Backend.CopyRows(bound, [wrong]));
        using CpuBackend other = new(1);
        Assert.Throws<ArgumentException>(() => other.CopyRows(bound, []));
    }

    [Fact]
    public void Compile_WhatIsNotItsOwnOrUnknown_IsRefused()
    {
        using CpuModel model = new();
        AddProduct(model, out GraphAxis axis, out GraphValue x);
        ComputeGraph graph = model.Builder.Build();
        using CpuBackend other = new(1);
        Assert.Throws<ArgumentException>(() => other.Compile(graph, model.Weights, model.States));

        ComputeGraph strange = new([axis], graph.Values, [new StrangeNode { Name = "odd", Result = graph.Outputs[0] }], []);
        NotSupportedException e = Assert.Throws<NotSupportedException>(() =>
            model.Backend.Compile(strange, model.Weights, model.States)
        );
        Assert.Contains("StrangeNode 'odd'", e.Message);
        model.Compile();
        model.Set(x, model.Numbers(10));
        model.RunBoth(new AxisCount(axis, 1));
    }

    [Fact]
    public void WhyTooLarge_NamesWhatIsNeededAndWhatThereIs()
    {
        using CpuBackend backend = new(1);
        WeightRequest small = new("w", TensorType.I8Row, 100, 100);
        StateRequest state = new("s", TensorType.F32, 100, 100);

        Assert.Null(backend.WhyTooLarge([small], [state]));
        string? reason = backend.WhyTooLarge([small with { Rows = int.MaxValue, Columns = 1 << 20 }], [state]);
        Assert.StartsWith("The model needs 2097", reason);
        Assert.Contains("GiB", reason);
        Assert.NotNull(backend.WhyTooLarge([small], [state with { Rows = int.MaxValue, Columns = int.MaxValue }]));
        Assert.Throws<ComputeDeviceException>(() =>
            backend.CreateState(state with { Rows = int.MaxValue, Columns = int.MaxValue })
        );
    }

    [Fact]
    public void Dispose_ReleasesPlansButNotTheMemoryUnderThem()
    {
        CpuModel model = new();
        AddProduct(model, out GraphAxis axis, out GraphValue x);
        IComputePlan plan = model.Compile();
        model.Set(x, model.Numbers(10));
        foreach (IComputeWeight weight in model.Weights.Values)
            weight.Dispose();
        model.RunBoth(new AxisCount(axis, 1));
        Assert.Throws<ObjectDisposedException>(() => model.Backend.Compile(model.Graph!, model.Weights, model.States));

        model.Dispose();
        model.Dispose();

        Assert.Throws<ObjectDisposedException>(() => plan.Run([new AxisCount(axis, 1)], default));
        Assert.Throws<ObjectDisposedException>(() => plan.Read(model.Graph!.Outputs[0]).Length);
        Assert.Throws<ObjectDisposedException>(() => plan.Floats(x).Length);
        Assert.Throws<ObjectDisposedException>(() => model.Backend.CreateState(new("s", TensorType.F32, 1, 1)));
        plan.Dispose();
    }

    [Fact]
    public void Dispose_OfAStateOrAWeight_LeavesNothingOfItInTheBackend()
    {
        using CpuBackend backend = new(1);

        WeakReference[] disposed = CreateAndDispose(backend);
        GC.Collect();

        Assert.All(disposed, reference => Assert.False(reference.IsAlive));
    }

    [Fact]
    public void Dispose_WhileTheBackendIsAtWork_WaitsForIt()
    {
        using CpuModel model = new();
        model.State("s", TensorType.F32, 2, 2);
        model.Weight("w", TensorType.F32, 2, 2);
        foreach (IDisposable used in new IDisposable[] { model.States["s"], model.Weights["w"] })
        {
            Thread thread = new(used.Dispose) { IsBackground = true };
            lock (model.Backend.Gate)
            {
                thread.Start();
                Assert.False(thread.Join(100), $"{used} was disposed");
            }

            Assert.True(thread.Join(TimeSpan.FromSeconds(30)));
        }

        Assert.Throws<ObjectDisposedException>(() => model.Backend.CopyRows(model.States["s"], []));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    public void RunOnHost_WorkThatUsesTheBackend_IsRefused(int threads)
    {
        CpuModel model = new(threads);
        AddProduct(model, out GraphAxis axis, out GraphValue x);
        IComputePlan plan = model.Compile();
        IComputeState state = model.Backend.CreateState(new("s", TensorType.F32, 2, 2));
        Action[] uses =
        [
            () => model.Backend.RunOnHost(2, _ => { }),
            () => plan.Run([new(axis, 1)], default),
            () => model.Backend.CopyRows(state, []),
            state.Dispose,
            model.Dispose,
        ];
        int refused = 0;
        Thread thread = new(() =>
        {
            foreach (Action use in uses)
            {
                try
                {
                    model.Backend.RunOnHost(64, _ => use());
                }
                catch (InvalidOperationException)
                {
                    refused++;
                }
            }
        })
        {
            IsBackground = true,
        };
        thread.Start();

        Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "the work never ended");
        Assert.Equal(uses.Length, refused);
        int done = 0;
        model.Backend.RunOnHost(64, _ => Interlocked.Increment(ref done));
        Assert.Equal(64, done);
        model.Set(x, model.Numbers(10));
        model.RunBoth(new AxisCount(axis, 1));
        model.Dispose();
    }

    [Fact]
    public void Device_NamesTheWidthTheThreadsAndTheReason()
    {
        using CpuBackend chosen = new(3, fallbackReason: "no card");
        using CpuBackend standard = new();

        Assert.Equal("CPU", chosen.Device.Backend);
        Assert.Contains(", 3 threads", chosen.Device.Details);
        Assert.Equal("no card", chosen.Device.FallbackReason);
        Assert.False(string.IsNullOrWhiteSpace(chosen.Device.Name));
        Assert.Equal(Math.Max(1, Environment.ProcessorCount * 2 / 3), standard.Team.Threads);
        Assert.Equal(Math.Min(4, standard.Team.Threads), standard.GenerationThreads);
        Assert.StartsWith("256-bit, 1 thread", CpuFeatures.Describe(CpuTier.V256, 1));
        Assert.Equal(
            CpuFeatures.HasAvx2 && CpuFeatures.Best < CpuTier.V256,
            chosen.Device.Details.Contains("<IlcInstructionSet>x86-64-v3</IlcInstructionSet>")
        );
        Assert.Throws<ArgumentOutOfRangeException>(() => new CpuBackend(-1));
    }

    [Theory]
    [InlineData(4, 2)]
    [InlineData(5, 6)]
    public void Compile_AFewRows_UseTheThreadsOfGeneration(int rows, int threads)
    {
        using CpuBackend backend = new(6, generationThreads: 2);
        GraphBuilder builder = new();
        GraphValue x = builder.Input("x", TensorType.F32, builder.Axis("rows", rows), 8);
        builder.Add("sum", x, x);

        using var plan = (CpuPlan)
            backend.Compile(builder.Build(), new Dictionary<string, IComputeWeight>(), new Dictionary<string, IComputeState>());

        Assert.Equal(threads, plan.Threads);
    }

    private static void AddProduct(CpuModel model, out GraphAxis axis, out GraphValue x)
    {
        axis = model.Builder.Axis("rows", 2);
        x = model.Builder.Input("x", TensorType.F32, axis, 10);
        model.Builder.Output(model.Builder.Product("bytes", x, model.Weight("w", TensorType.I8Row, 20, 10)));
    }

    // In a method of its own, so that nothing on the stack keeps them.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference[] CreateAndDispose(CpuBackend backend)
    {
        var numbers = TestWeight.Random("w", TensorType.F32, 20, 4, new Random(1));
        IComputeState state = backend.CreateState(new("s", TensorType.F32, 1, 1));
        IComputeWeight weight = backend.LoadWeight(numbers.Request, numbers);
        state.Dispose();
        weight.Dispose();
        return [new WeakReference(state), new WeakReference(weight)];
    }

    private sealed class FailingSource(Exception failure) : IWeightSource
    {
        public void ReadRows(int firstRow, Span<byte> rows)
        {
            if (firstRow > 2000)
                throw failure;
        }

        public void ReadScales(int firstRow, Span<float> scales) => throw failure;
    }

    private sealed record StrangeNode : GraphNode
    {
        internal override IReadOnlyList<GraphValue> Operands => [];
    }
}
