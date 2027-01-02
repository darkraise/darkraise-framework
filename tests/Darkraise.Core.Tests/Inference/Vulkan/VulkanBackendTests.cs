using System.Buffers.Binary;
using Darkraise.Imaging;
using Darkraise.Inference;
using Darkraise.Inference.Compute;
using Darkraise.Inference.Vulkan;
using Darkraise.Inference.Vulkan.Device;
using Darkraise.Inference.Vulkan.Native;
using Darkraise.Inference.Vulkan.Plans;
using Darkraise.Tests.Inference.Cpu;

namespace Darkraise.Tests.Inference.Vulkan;

public sealed class VulkanBackendTests
{
    [Theory]
    [InlineData(0f)]
    [InlineData(-2f)]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    public void LoadWeight_AScaleThatNoConverterWrites_IsRefusedByRow(float scale)
    {
        using VulkanModel model = new();
        float[] scales = [.. Enumerable.Repeat(1f, 40)];
        scales[37] = scale;
        var weight = TestWeight.Bytes("w", 3, new sbyte[40 * 3], scales);

        MalformedFileException e = Assert.Throws<MalformedFileException>(() => model.Backend.LoadWeight(weight.Request, weight));

        Assert.Contains("Row 37 of the weight 'w'", e.Message);
    }

    [Theory]
    [InlineData(nameof(TensorType.Q4_0), 2 * 18)]
    [InlineData(nameof(TensorType.Q5_0), 2 * 22)]
    [InlineData(nameof(TensorType.Q5_1), 2 * 24 + 2)]
    [InlineData(nameof(TensorType.Q8_0), 2 * 34)]
    [InlineData(nameof(TensorType.Q4_K), 144 + 2)]
    [InlineData(nameof(TensorType.Q5_K), 176)]
    [InlineData(nameof(TensorType.Q6_K), 210 + 208)]
    public void LoadWeight_ABlockWhoseScaleIsNotFinite_IsRefusedByRow(string name, int place)
    {
        TensorType type = Enum.Parse<TensorType>(name);
        using VulkanModel model = new();
        const int columns = 512;
        int rowBytes = (int)type.RowBytes(columns);
        byte[] rows = new byte[40 * rowBytes];
        BinaryPrimitives.WriteHalfLittleEndian(rows.AsSpan(37 * rowBytes + place), Half.PositiveInfinity);
        var weight = TestWeight.Stored("w", type, columns, rows);

        MalformedFileException e = Assert.Throws<MalformedFileException>(() => model.Backend.LoadWeight(weight.Request, weight));

        Assert.Contains("Row 37 of the weight 'w'", e.Message);
    }

    [Theory]
    [InlineData(nameof(TensorType.F32), 0x7F800000u)]
    [InlineData(nameof(TensorType.F32), 0xFFC00000u)]
    [InlineData(nameof(TensorType.F16), 0xFC00u)]
    [InlineData(nameof(TensorType.F16), 0x7E00u)]
    [InlineData(nameof(TensorType.BF16), 0x7F80u)]
    [InlineData(nameof(TensorType.BF16), 0xFFC0u)]
    public void LoadWeight_ANumberThatIsNotFinite_IsRefusedByRow(string name, uint bits)
    {
        TensorType type = Enum.Parse<TensorType>(name);
        using VulkanModel model = new();
        int rowBytes = (int)type.RowBytes(5);
        byte[] rows = new byte[40 * rowBytes];
        BitConverter.GetBytes(bits)[..(rowBytes / 5)].CopyTo(rows, 37 * rowBytes + rowBytes / 5 * 3);
        var weight = TestWeight.Stored("w", type, 5, rows);

        MalformedFileException e = Assert.Throws<MalformedFileException>(() => model.Backend.LoadWeight(weight.Request, weight));

        Assert.Equal("Row 37 of the weight 'w' has a number that is not finite.", e.Message);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(16)]
    public void LoadWeight_TheByteThatNoConverterWrites_IsRefusedByRow(int columns)
    {
        using VulkanModel model = new();
        sbyte[] rows = new sbyte[40 * columns];
        rows[37 * columns + 2] = -128;
        var weight = TestWeight.Bytes("w", columns, rows, [.. Enumerable.Repeat(1f, 40)]);

        MalformedFileException e = Assert.Throws<MalformedFileException>(() => model.Backend.LoadWeight(weight.Request, weight));

        Assert.Equal("Row 37 of the weight 'w' has the value -128.", e.Message);
    }

    [Fact]
    public void LoadWeight_ASourceThatFailsOrATypeWithoutAProduct_LeavesTheBackendUsable()
    {
        using VulkanModel model = new();
        WeightRequest large = new("large", TensorType.F32, 5000, 256);
        foreach (Exception failure in new Exception[] { new IOException("gone"), new OperationCanceledException() })
            Assert.Same(failure, Assert.ThrowsAny<Exception>(() => model.Backend.LoadWeight(large, new FailingSource(failure))));
        Assert.Throws<NotSupportedException>(() =>
            model.Backend.LoadWeight(new("k", TensorType.I32, 4, 256), new FailingSource(new IOException()))
        );

        AddProduct(model, out GraphAxis axis, out GraphValue x);
        model.Compile();
        model.Set(x, model.Numbers(20));
        model.RunBoth(new AxisCount(axis, 2));
    }

    [Theory]
    [InlineData(3)]
    [InlineData(6000)]
    public void Run_AValueThatIsNotFinite_EndsWithTheNameOfTheNode(int outputs)
    {
        using VulkanModel model = new();
        GraphAxis axis = model.Builder.Axis("rows", 40);
        GraphValue x = model.Builder.Input("x", TensorType.F32, axis, 10);
        model.Builder.Output(model.Builder.Product("bytes", x, model.Weight("w", TensorType.I8Row, outputs, 10)));
        model.Builder.Product("floats", x, model.Weight("f", TensorType.F32, outputs, 10));
        VulkanPlan plan = model.Compile();
        AxisCount[] rows = [new(axis, 39)];

        foreach (float bad in new[] { float.NaN, float.NegativeInfinity })
        {
            model.Set(x, model.Numbers(390));
            plan.Floats(x)[389] = bad;
            NotFiniteNumberException e = Assert.Throws<NotFiniteNumberException>(() => plan.Run(rows, default));
            Assert.Equal("Product 'bytes' was given a value that is not finite.", e.Message);
            Assert.Throws<InvalidOperationException>(() => plan.Read(model.Graph!.Outputs[0]).Length);
        }

        model.Set(x, model.Numbers(390));
        model.RunBoth(rows);
    }

    [Theory]
    [InlineData(nameof(TensorType.F32), 3, 6)]
    [InlineData(nameof(TensorType.F32), 40, 6001)]
    [InlineData(nameof(TensorType.BF16), 40, 6001)]
    [InlineData(nameof(TensorType.I8Row), 3, 6)]
    [InlineData(nameof(TensorType.I8Row), 40, 6001)]
    [InlineData(nameof(TensorType.Q8_0), 3, 6)]
    [InlineData(nameof(TensorType.Q8_0), 40, 6001)]
    public void Run_AProductThatGivesAValueThatIsNotFinite_EndsWithItsName(string name, int count, int outputs)
    {
        TensorType type = Enum.Parse<TensorType>(name);
        using VulkanModel model = new();
        GraphAxis axis = model.Builder.Axis("rows", count);
        GraphValue x = model.Builder.Input("x", TensorType.F32, axis, 32);
        GraphValue bias = model.Builder.Constant("bias", outputs, Enumerable.Repeat(3.4e38f, outputs).ToArray());
        GraphValue logits = model.Builder.Product("logits", x, model.Weight("w", type, outputs, 32), bias);
        model.Builder.Output(model.Builder.SelectLargest("selection", logits, 1, 2));
        // What comes after it is given such a value, but is not to blame.
        model.Builder.Output(model.Builder.Product("next", logits, model.Weight("v", TensorType.F32, 3, outputs)));
        VulkanPlan plan = model.Compile();
        plan.Floats(x)[^1] = 8e37f;

        NotFiniteNumberException e = Assert.Throws<NotFiniteNumberException>(() => plan.Run([new(axis, count)], default));

        Assert.Equal("Product 'logits' gave a value that is not finite.", e.Message);
        Assert.Throws<InvalidOperationException>(() => plan.Read(model.Graph!.Outputs[0]).Length);
    }

    [Theory]
    [InlineData(8e37f, 1)]
    [InlineData(9e37f, 9)]
    [InlineData(3.4e38f, 1)]
    [InlineData(3.4e38f, 9)]
    public void Run_ARowWithAVeryLargeNumber_IsNotTakenAsZeros(float large, int count)
    {
        using VulkanModel model = new();
        GraphAxis axis = model.Builder.Axis("rows", count);
        GraphValue x = model.Builder.Input("x", TensorType.F32, axis, 32);
        model.Builder.Output(model.Builder.Product("blocks", x, model.Weight("b", TensorType.Q8_0, 6, 32)));
        model.Compile();
        float[] numbers = new float[count * 32];
        for (int row = 0; row < count; row++)
            numbers[(row * 32) + row] = large;
        model.Set(x, numbers);
        model.RunBoth(new AxisCount(axis, count));

        // The sum of whole numbers times the scale of the row is too large here, as it is on the processor.
        model.Builder.Output(model.Builder.Product("bytes", x, model.Weight("w", TensorType.I8Row, 6, 32)));
        VulkanPlan plan = model.Compile();
        numbers.CopyTo(plan.Floats(x));
        NotFiniteNumberException e = Assert.Throws<NotFiniteNumberException>(() => plan.Run([new(axis, count)], default));
        Assert.Equal("Product 'bytes' gave a value that is not finite.", e.Message);
    }

    [Fact]
    public void Run_CancelledOrWithAWrongIndex_LeavesThePlanUsable()
    {
        using VulkanModel model = new();
        GraphAxis axis = model.Builder.Axis("rows", 2);
        GraphValue ids = model.Builder.Input("ids", TensorType.I32, axis, 1);
        model.Builder.Output(model.Builder.GetRows("rows", model.Weight("w", TensorType.I8Row, 5, 6), ids));
        VulkanPlan plan = model.Compile();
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
    public void Plans_ShareTheMemoryOfARun_AndAreRecordedOnceForAllTheirRows()
    {
        using VulkanModel model = new();
        GraphAxis axis = model.Builder.Axis("rows", 16);
        GraphValue x = model.Builder.Input("x", TensorType.F32, axis, 64);
        GraphValue last = x;
        for (int i = 0; i < 20; i++)
            last = model.Builder.Add($"{i}", last, x);
        model.Builder.Output(last);
        VulkanPlan plan = model.Compile();
        // No more than two of the twenty results live at the same time.
        Assert.Equal(PlanCompiler.StatusBytes + 2L * 16 * 64 * sizeof(float), plan.ScratchBytes);
        foreach (int count in new[] { 16, 3, 0, 9 })
        {
            model.Set(x, model.Numbers(count * 64));
            if (count > 0)
                model.RunBoth(new AxisCount(axis, count));
            else
                plan.Run([new AxisCount(axis, 0)], CancellationToken.None);
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10; i++)
            plan.Run([new AxisCount(axis, 16)], CancellationToken.None);
        Assert.Equal((0, 1), (GC.GetAllocatedBytesForCurrentThread() - before, plan.Recordings));

        // A larger plan needs other memory, so the first one is recorded again.
        GraphBuilder larger = new();
        GraphAxis many = larger.Axis("rows", 500);
        GraphValue y = larger.Input("y", TensorType.F32, many, 64);
        GraphValue sum = larger.Add("sum", y, y);
        larger.Output(sum);
        using IComputePlan other = model.Backend.Compile(larger.Build(), model.Weights, model.States);
        other.Floats(y).Fill(1.5f);
        other.Run([new AxisCount(many, 500)], CancellationToken.None);
        Assert.False(other.Read(sum).ContainsAnyExcept(3f));
        Assert.Throws<InvalidOperationException>(() => plan.Read(last).Length);
        Assert.Throws<ArgumentException>(() => plan.Read(x).Length);
        Assert.Throws<ArgumentException>(() => plan.Integers(x).Length);
        model.Set(x, model.Numbers(16 * 64));
        model.RunBoth(new AxisCount(axis, 16));
        Assert.Equal(2, plan.Recordings);
    }

    [Fact]
    public void States_AreZerosAtFirst_AndTheirRowsCanBeCopied()
    {
        using VulkanModel model = new();
        GraphAxis axis = model.Builder.Axis("rows", 6);
        GraphValue x = model.Builder.Input("x", TensorType.F32, axis, 3);
        GraphValue targets = model.Builder.Input("targets", TensorType.I32, axis, 1);
        GraphValue ranges = model.Builder.Input("ranges", TensorType.I32, axis, 2);
        GraphValue state = model.State("s", TensorType.F16, 6, 3);
        // One key a query, so the result is that row of the state.
        GraphValue read = model.Builder.Attention("read", x, state, state, ranges, null, 1, 1, 3, 1);
        model.Builder.StoreRows("store", state, x, targets);
        model.Builder.Output(read);
        VulkanPlan plan = model.Compile();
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
        using VulkanModel other = new();
        Assert.Throws<ArgumentException>(() => other.Backend.CopyRows(bound, []));
    }

    [Fact]
    public void Compile_WhatIsNotItsOwnOrUnknown_IsRefused()
    {
        using VulkanModel model = new();
        AddProduct(model, out GraphAxis axis, out GraphValue x);
        ComputeGraph graph = model.Builder.Build();
        using VulkanModel other = new();
        Assert.Throws<ArgumentException>(() => other.Backend.Compile(graph, model.Weights, model.States));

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
    public void Run_ALargeGraph_IsCutIntoSubmissionsWithTheSameResults()
    {
        const int rows = 1500,
            width = 1024;
        using VulkanModel model = new();
        GraphAxis axis = model.Builder.Axis("rows", rows);
        GraphValue x = model.Builder.Input("x", TensorType.F32, axis, width);
        GraphValue y = model.Builder.Product("first", x, model.Weight("w", TensorType.I8Row, width, width));
        y = model.Builder.Product("second", y, model.Weight("v", TensorType.F16, width, width), null, Activation.Gelu);
        model.Builder.Output(y);
        VulkanPlan whole = model.Compile();
        Assert.Equal((1, 20e9), (whole.Submissions, model.Backend.MostWork));
        float[] numbers = model.Numbers(rows * width, 0.01f);
        numbers.CopyTo(whole.Floats(x));
        whole.Run([new AxisCount(axis, rows)], CancellationToken.None);
        float[] expected = whole.Read(y).ToArray();

        model.Backend.LimitWork(1);
        VulkanPlan cut = model.Compile();
        numbers.CopyTo(cut.Floats(x));
        cut.Run([new AxisCount(axis, rows)], CancellationToken.None);

        // 1.57 thousand million products a node, at half a thousand million each.
        Assert.Equal((8, 0.5e9), (cut.Submissions, model.Backend.MostWork));
        Assert.True(cut.Read(y).SequenceEqual(expected), "the parts gave other results");
        Assert.Throws<OperationCanceledException>(() => cut.Run([new AxisCount(axis, rows)], new CancellationToken(true)));
    }

    [Fact]
    public void ASubmissionThatTakesLong_MakesThoseOfLaterPlansShorter()
    {
        using FakeDriver driver = new(new FakeCard("card") { HasClock = true });
        using VulkanModel model = new(card: VulkanDevice.Open(driver.Loader, null).Data!);
        AddProduct(model, out GraphAxis axis, out _);
        VulkanPlan plan = model.Compile();
        AxisCount[] rows = [new(axis, 2)];

        driver.Milliseconds = 100;
        plan.Run(rows, default);
        Assert.Equal((100, 20e9), (plan.LastMilliseconds, model.Backend.MostWork));
        driver.Milliseconds = 101;
        plan.Run(rows, default);
        plan.Run(rows, default);
        Assert.Equal(10e9, model.Backend.MostWork);
        model.Compile().Run(rows, default);
        Assert.Equal(5e9, model.Backend.MostWork);
    }

    [Theory]
    [InlineData("vkQueueSubmit2")]
    [InlineData("vkWaitSemaphores")]
    public void ALostCard_EndsTheRun_AndGivesEverythingBack(string function)
    {
        using FakeDriver driver = new(new FakeCard("card"));
        VulkanModel model = new(card: VulkanDevice.Open(driver.Loader, null).Data!);
        AddProduct(model, out GraphAxis axis, out _);
        model.State("s", TensorType.F32, 5, 5);
        VulkanPlan plan = model.Compile();
        plan.Run([new(axis, 2)], default);
        driver.Results[function] = VkResult.VK_ERROR_DEVICE_LOST;

        ComputeDeviceException e = Assert.Throws<ComputeDeviceException>(() => plan.Run([new(axis, 2)], default));

        Assert.Equal($"card is lost: {function} gave VK_ERROR_DEVICE_LOST.", e.Message);
        Assert.Throws<InvalidOperationException>(() => plan.Read(model.Graph!.Outputs[0]).Length);
        Assert.Throws<ComputeDeviceException>(() => plan.Run([new(axis, 2)], default));
        plan.Dispose();
        model.Dispose();
        Assert.Equal((0, 0, 0, 0), (driver.LiveBuffers, driver.LiveAllocations, driver.LiveDevices, driver.LiveInstances));
    }

    [Fact]
    public void APlanThatIsDisposedWhileTheCardHangs_IsFreedWithTheBackend()
    {
        using FakeDriver driver = new(new FakeCard("card"));
        VulkanModel model = new(card: VulkanDevice.Open(driver.Loader, null).Data!);
        AddProduct(model, out GraphAxis axis, out _);
        VulkanPlan plan = model.Compile();
        driver.Results["vkWaitSemaphores"] = VkResult.VK_TIMEOUT;
        Assert.Throws<ComputeDeviceException>(() => plan.Run([new(axis, 2)], default));

        plan.Dispose();
        plan.Dispose();
        driver.Results.Clear();
        model.Dispose();

        Assert.Equal((0, 0, 0, 0), (driver.LiveBuffers, driver.LiveAllocations, driver.LiveDevices, driver.LiveInstances));
    }

    [Fact]
    public void AWeightOrStateOfAPlanThatIsBeingMade_IsNotGivenUp()
    {
        using FakeDriver driver = new(new FakeCard("card"));
        using VulkanModel model = new(card: VulkanDevice.Open(driver.Loader, null).Data!);
        AddProduct(model, out _, out _);
        model.State("s", TensorType.F32, 5, 5);
        foreach (IDisposable used in new IDisposable[] { model.Weights["w"], model.States["s"] })
        {
            Thread other = new(used.Dispose);
            lock (model.Backend.Card.Gate)
            {
                other.Start();
                Assert.True(SpinWait.SpinUntil(() => other.ThreadState.HasFlag(ThreadState.WaitSleepJoin), 10_000));
                Assert.False(IsDisposed(used));
            }

            Assert.True(other.Join(10_000));
            Assert.True(IsDisposed(used));
        }

        static bool IsDisposed(IDisposable used) => used is VulkanWeight { IsDisposed: true } or VulkanState { IsDisposed: true };
    }

    [Fact]
    public void WhyTooLarge_NamesWhatNeedsMoreThanTheCardGivesInOnePiece()
    {
        FakeCard card = new("card") { MemoryBytes = 8UL << 30 };
        using FakeDriver driver = new(card);
        using VulkanModel model = new(card: VulkanDevice.Open(driver.Loader, null).Data!);
        WeightRequest weight = new("w", TensorType.F32, 1 << 17, 2048);
        StateRequest state = new("s", TensorType.F16, 1 << 17, 4096);

        Assert.Null(model.Backend.WhyTooLarge([weight], [state]));
        Assert.Equal(
            "card gives at most 1073741824 bytes in one piece, but the weight 'w' needs 1073750016.",
            model.Backend.WhyTooLarge([weight with { Rows = (1 << 17) + 1 }], [state])
        );
        Assert.Equal(
            "card gives at most 1073741824 bytes in one piece, but the state 's' needs 1073750016.",
            model.Backend.WhyTooLarge([weight], [state with { Rows = (1 << 17) + 1 }])
        );
    }

    [Fact]
    public void WhyTooLarge_CountsTheWeightsTheStatesAndTheResults()
    {
        FakeCard card = new("card") { MemoryBytes = 1UL << 30, Budget = 1UL << 30 };
        using FakeDriver driver = new(card);
        using VulkanModel model = new(card: VulkanDevice.Open(driver.Loader, null).Data!);
        WeightRequest weight = new("w", TensorType.I8Row, 1 << 14, 1 << 15);
        StateRequest state = new("s", TensorType.F16, 1 << 12, 1 << 15);

        Assert.Null(model.Backend.WhyTooLarge([weight], [state]));
        Assert.Equal(
            "The model needs 1.1 GiB of memory, but may use 0.9 of the 1.0 GiB of card.",
            model.Backend.WhyTooLarge([weight, weight with { Rows = 1 << 13 }], [state])
        );
        Assert.Equal(
            "The graphics card's backend has no product for the weight 'w' of I32.",
            model.Backend.WhyTooLarge([weight with { Type = TensorType.I32 }], [])
        );
        Assert.Equal(
            "The weight 'w' has 288 columns, which are no whole blocks of Q4_K.",
            model.Backend.WhyTooLarge([new("w", TensorType.Q4_K, 4, 288)], [])
        );
        Assert.NotNull(model.Backend.WhyTooLarge([weight], [state with { Rows = int.MaxValue, Columns = int.MaxValue }]));
        Assert.Throws<ComputeDeviceException>(() =>
            model.Backend.CreateState(state with { Rows = int.MaxValue, Columns = int.MaxValue })
        );
    }

    [Fact]
    public void WhyTooLarge_OfAModel_CountsWhatItsLargestGraphNeeds()
    {
        const int rows = 4096,
            outputs = 65_000;
        ComputeGraph graph = Graph(rows, width: 8);
        FakeCard card = new("card") { MemoryBytes = 1200UL << 20, MaxAllocation = 2UL << 30 };
        using FakeDriver driver = new(card);
        using VulkanModel model = new(card: VulkanDevice.Open(driver.Loader, null).Data!);
        StateRequest state = new("s", TensorType.F32, 1 << 11, 1 << 15);
        model.State("keys", TensorType.F32, 5, 8);
        model.Weight("w", TensorType.I8Row, outputs, 8);

        long measured = PlanCompiler.MeasureScratch(model.Backend, graph);
        using var plan = (VulkanPlan)model.Backend.Compile(graph, model.Weights, model.States);

        Assert.Equal(plan.ScratchBytes, measured);
        Assert.True(measured > (long)rows * outputs * sizeof(float));
        Assert.Null(model.Backend.WhyTooLarge(new ModelMemory([], [state])));
        Assert.Null(model.Backend.WhyTooLarge(new ModelMemory([], []) { Graphs = [Graph(4, width: 8), graph] }));
        Assert.Equal(
            "The model needs 1.2 GiB of memory, but may use 1.1 of the 1.2 GiB of card.",
            model.Backend.WhyTooLarge(new ModelMemory([], [state]) { Graphs = [Graph(4, width: 8), graph] })
        );
        Assert.Equal(
            "Attention 'a': the graphics card's backend has heads of at most 1024 columns, not 2048.",
            model.Backend.WhyTooLarge(new ModelMemory([], []) { Graphs = [Graph(4, width: 2048)] })
        );

        static ComputeGraph Graph(int rows, int width)
        {
            GraphBuilder builder = new();
            GraphAxis axis = builder.Axis("rows", rows);
            GraphValue x = builder.Input("x", TensorType.F32, axis, width),
                ranges = builder.Input("ranges", TensorType.I32, axis, 2),
                keys = builder.State(new("keys", TensorType.F32, 5, width));
            GraphValue seen = builder.Attention("a", x, keys, keys, ranges, null, 1, 1, width, 1);
            GraphValue logits = builder.Product("logits", seen, builder.Weight(new("w", TensorType.I8Row, outputs, width)));
            builder.Output(builder.SelectLargest("selection", logits, 1, 2));
            return builder.Build();
        }
    }

    [Fact]
    public void Dispose_ReleasesPlansButNotTheMemoryUnderThem()
    {
        using VulkanModel model = new();
        AddProduct(model, out GraphAxis axis, out GraphValue x);
        VulkanPlan plan = model.Compile();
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
    public void Open_NamesTheCard_OrSaysWhyThereIsNone()
    {
        using FakeDriver driver = new(
            new FakeCard("one") { HasIntegerDots = true },
            new FakeCard("two") { Missing = "shaderFloat16" },
            new FakeCard("four") { HasIntegerDots = true, Missing = "shaderIntegerDotProduct" }
        );
        using VulkanBackend one = VulkanBackend.Open(driver.Loader, null).Data!,
            two = VulkanBackend.Open(driver.Loader, "two").Data!,
            four = VulkanBackend.Open(driver.Loader, "four").Data!;

        Assert.Equal(new ComputeDevice("one", "Vulkan", "Vulkan 1.3.0, 16-bit and integer products", null), one.Device);
        Assert.Equal(new ComputeDevice("two", "Vulkan", "Vulkan 1.3.0, 32-bit products", null), two.Device);
        Assert.Equal("Vulkan 1.3.0, 16-bit products", four.Device.Details);
        OperationResult<VulkanBackend> none = VulkanBackend.Open(driver.Loader, "three");
        Assert.False(none.Success || string.IsNullOrEmpty(none.Message));
    }

    private static void AddProduct(VulkanModel model, out GraphAxis axis, out GraphValue x)
    {
        axis = model.Builder.Axis("rows", 2);
        x = model.Builder.Input("x", TensorType.F32, axis, 10);
        model.Builder.Output(model.Builder.Product("bytes", x, model.Weight("w", TensorType.I8Row, 20, 10)));
    }

    private sealed class FailingSource(Exception failure) : IWeightSource
    {
        public void ReadRows(int firstRow, Span<byte> rows) => throw failure;

        public void ReadScales(int firstRow, Span<float> scales) => throw failure;
    }

    private sealed record StrangeNode : GraphNode
    {
        internal override IReadOnlyList<GraphValue> Operands => [];
    }
}
