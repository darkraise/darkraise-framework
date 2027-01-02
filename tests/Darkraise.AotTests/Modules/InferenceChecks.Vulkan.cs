using System.Buffers.Binary;
using System.IO.Compression;
using Darkraise.Inference;
using Darkraise.Inference.Compute;
using Darkraise.Inference.Cpu;
using Darkraise.Inference.Vulkan;
using Darkraise.Inference.Vulkan.Device;
using Darkraise.Inference.Vulkan.Native;
using Darkraise.Inference.Vulkan.Shaders;

namespace Darkraise.AotTests.Modules;

internal static partial class InferenceChecks
{
    private static void RegisterVulkan(List<Check> checks)
    {
        checks.Add(new("Inference/Vulkan/Native", "a machine without a driver has no graphics card, and says why", NoDriver));
        checks.Add(new("Inference/Vulkan/Device", "a graphics card gives back what it was sent", UploadAndRead));
        checks.Add(new("Inference/Vulkan/Shaders", "compiled shaders are read from their file", Shaders));
        checks.Add(new("Inference/Vulkan/Plans", "a graph gives on a graphics card what it gives on the processor", OnBoth));
        checks.Add(
            new("Inference/Vulkan/Plans", "every block type gives on a graphics card what it gives on the processor", Language)
        );
        checks.Add(
            new("Inference/Vulkan/Plans", "a cut text has the same bits in the nodes that keep something of it", Recurrent)
        );
    }

    private static void NoDriver(CheckContext context)
    {
        VulkanLoader loader = new(_ => 0);
        context.Require(GpuDevices.List(loader).Count == 0, "a card is listed without a driver");
        OperationResult<VulkanDevice> opened = VulkanDevice.Open(loader, null);
        context.Require(opened is { Success: false, Message.Length: > 0 }, $"opening a card without a driver gave {opened}");
    }

    // Most machines that run this have no card. Then only the answer is checked.
    private static void UploadAndRead(CheckContext context)
    {
        IReadOnlyList<GpuDevice> cards = GpuDevices.List();
        GpuDevice? usable = cards.FirstOrDefault(card => card.WhyUnusable is null);
        OperationResult<VulkanDevice> opened = VulkanDevice.Open(VulkanLoader.Installed, usable?.Name);
        if (usable is null)
        {
            context.Require(!opened.Success, "a card was opened, but none of the list can be used");
            context.Require(
                Environment.GetEnvironmentVariable("DARKRAISE_VULKAN_REQUIRE") != "1",
                $"a graphics card is required: {opened.Message}"
            );
            return;
        }

        context.Require(opened.Success, $"{usable} cannot be opened: {opened.Message}");
        using VulkanDevice device = opened.Data!;
        byte[] sent = new byte[VulkanMemory.StagingBytes * 2 + 4321],
            received = new byte[sent.Length];
        context.Random(9).NextBytes(sent);
        using VulkanRegion region = device.Memory.Allocate(sent.Length, "the check");
        device.Memory.Upload(region, 1, (piece, offset) => sent.AsSpan((int)offset, piece.Length).CopyTo(piece));
        device.Memory.Read(region, 0, received);
        context.Require(sent.AsSpan().SequenceEqual(received), "what came back is different");
    }

    // Every node of a translator, with a product for each way to cut one into groups.
    private static void OnBoth(CheckContext context)
    {
        GpuDevice? usable = GpuDevices.List().FirstOrDefault(card => card.WhyUnusable is null);
        if (usable is null)
            return;
        const int rows = 20,
            width = 32,
            wide = 8200;
        GraphBuilder builder = new();
        GraphAxis tokens = builder.Axis("tokens", rows + 1);
        GraphValue ids = builder.Input("ids", TensorType.I32, tokens, 1),
            ranges = builder.Input("ranges", TensorType.I32, tokens, 2);
        GraphValue norm = builder.Weight(new("norm", TensorType.F32, 1, width)),
            state = builder.State(new("cache", TensorType.F16, rows, width));
        GraphValue x = builder.GetRows("embedding", builder.Weight(new("embedding", TensorType.F32, rows, width)), ids, 2);
        GraphValue y = builder.Product("up", x, builder.Weight(new("up", TensorType.F32, wide, width)), null, Activation.Swish);
        y = builder.Product("down", y, builder.Weight(new("down", TensorType.F32, width, wide)));
        x = builder.AddNormalize("norm", x, y, norm, norm, 1e-5f);
        builder.StoreRows("cache", state, x, ids);
        x = builder.Add("sum", x, builder.Attention("attention", x, state, state, ranges, ids, 4, 4, width / 4, 0.35f));
        GraphValue last = builder.SelectRows("last", x, ids);
        builder.Output(last);
        ComputeGraph graph = builder.Build();

        using CpuBackend processor = new(2);
        using VulkanBackend card = VulkanBackend.Open(VulkanLoader.Installed, usable.Name).Data!;
        RequireNear(context, card, RunOn(processor), RunOn(card), 1e-3f);

        float[] RunOn(IComputeBackend backend)
        {
            Random random = new(8);
            Dictionary<string, IComputeWeight> weights = [];
            foreach (WeightRequest request in graph.Weights)
                weights[request.Name] = backend.LoadWeight(request, new FloatSource(random, request.Rows, request.Columns));
            using IComputePlan plan = backend.Compile(
                graph,
                weights,
                graph.States.ToDictionary(request => request.Name, backend.CreateState)
            );
            for (int i = 0; i < rows; i++)
            {
                plan.Integers(ids)[i] = i;
                plan.Integers(ranges)[2 * i + 1] = i + 1;
            }

            plan.Run([new(tokens, rows)], CancellationToken.None);
            return plan.Read(last).ToArray();
        }
    }

    // The nodes that only language models have, with as many rows as a prompt and then with one.
    private static void Language(CheckContext context)
    {
        GpuDevice? usable = GpuDevices.List().FirstOrDefault(card => card.WhyUnusable is null);
        if (usable is null)
            return;
        // With fewer rows of four heads the card would not take the shader for shared keys.
        const int most = 128,
            window = 20,
            width = 256,
            headWidth = 64;
        TensorType[] types =
        [
            TensorType.Q8_0,
            TensorType.Q4_0,
            TensorType.Q5_0,
            TensorType.Q5_1,
            TensorType.Q4_K,
            TensorType.Q5_K,
            TensorType.Q6_K,
            TensorType.BF16,
        ];
        using CpuBackend processor = new(2);
        using VulkanBackend card = VulkanBackend.Open(VulkanLoader.Installed, usable.Name).Data!;
        foreach (int rows in new[] { most, 1 })
        {
            GraphBuilder builder = new();
            GraphAxis tokens = builder.Axis("tokens", rows);
            GraphValue ids = builder.Input("ids", TensorType.I32, tokens, 1),
                ranges = builder.Input("ranges", TensorType.I32, tokens, 2),
                windows = builder.Input("windows", TensorType.I32, tokens, 2),
                origins = builder.Input("origins", TensorType.I32, tokens, 1),
                norm = builder.Constant("norm", width, Enumerable.Range(0, width).Select(i => 1 + i / 100f).ToArray()),
                frequencies = builder.Constant(
                    "frequencies",
                    headWidth / 2,
                    Enumerable.Range(0, headWidth / 2).Select(i => MathF.Pow(1e4f, -2f * i / headWidth)).ToArray()
                ),
                state = builder.State(new("cache", TensorType.F16, most, width));
            GraphValue x = builder.GetRows("embedding", builder.Weight(new("table", TensorType.Q8_0, most, width)), ids, 1);
            GraphValue sum = x;
            foreach (TensorType type in types)
                sum = builder.Add(
                    $"{type} sum",
                    sum,
                    builder.Product($"{type}", x, builder.Weight(new($"{type}", type, width, width)))
                );
            GraphValue y = builder.Normalize("norm", sum, norm, 1e-6f, width);
            y = builder.Multiply("gated", y, builder.Unary("gate", sum, UnaryKind.Swish));
            y = builder.Rotate("turned", y, ids, frequencies, headWidth);
            builder.StoreRows("cache", state, y, ids);
            GraphValue near = builder.Attention("window", y, state, state, windows, null, 4, 4, headWidth, 0.01f, origins);
            y = builder.Attention("attention", y, state, state, ranges, null, 4, 4, headWidth, 0.01f);
            y = builder.Unary("bent", builder.Add("attended", y, near), UnaryKind.GeluTanh);
            builder.Output(y);
            ComputeGraph graph = builder.Build();
            // Without products of 8-bit numbers the card does not round what it multiplies.
            RequireNear(context, card, RunOn(processor), RunOn(card), card.UsesIntegers ? 1e-3f : 0.1f);

            float[] RunOn(IComputeBackend backend)
            {
                Random random = new(8);
                using IComputePlan plan = backend.Compile(
                    graph,
                    graph.Weights.ToDictionary(
                        request => request.Name,
                        request => backend.LoadWeight(request, new BlockSource(random, request))
                    ),
                    graph.States.ToDictionary(request => request.Name, backend.CreateState)
                );
                for (int i = 0; i < rows; i++)
                {
                    plan.Integers(ids)[i] = i;
                    plan.Integers(ranges)[2 * i + 1] = i + 1;
                    plan.Integers(windows)[2 * i] = Math.Max(0, i + 1 - window);
                    plan.Integers(windows)[2 * i + 1] = Math.Min(i + 1, window);
                }

                plan.Run([new(tokens, rows)], CancellationToken.None);
                return plan.Read(y).ToArray();
            }
        }
    }

    // A text in one run and in two, on the processor and, where there is one, on a card.
    private static void Recurrent(CheckContext context)
    {
        const int rows = 21,
            cut = 8,
            heads = 4,
            keyHeads = 2,
            width = 64,
            taps = 4,
            keys = keyHeads * width,
            values = heads * width;
        GraphBuilder builder = new();
        GraphAxis tokens = builder.Axis("tokens", rows),
            texts = builder.Axis("texts", 1);
        GraphValue x = builder.Input("x", TensorType.F32, tokens, keys + values),
            runs = builder.Input("runs", TensorType.I32, texts, 4);
        GraphValue y = builder.Convolve(
            "convolved",
            x,
            builder.Weight(new("taps", TensorType.F32, x.Columns, taps)),
            builder.State(new("inputs", TensorType.F32, 2, (taps - 1) * x.Columns)),
            runs
        );
        GraphValue key = builder.Normalize(
                "key",
                builder.Slice("key", y, 0, keys),
                builder.Constant("norm", width, Enumerable.Repeat(1 / MathF.Sqrt(width), width).ToArray()),
                1e-6f,
                width
            ),
            gates = builder.Slice("gates", y, 0, heads);
        y = builder.DeltaRule(
            "learned",
            key,
            key,
            builder.Slice("value", y, keys, values),
            builder.Unary("write", gates, UnaryKind.Sigmoid),
            gates,
            builder.Constant("rates", heads, new[] { -0.1f, -0.5f, -1, -2 }),
            builder.State(new("matrices", TensorType.F32, 2, heads * width * width)),
            runs,
            keyHeads,
            heads,
            width,
            HeadSharing.Neighbours
        );
        builder.Output(y);
        ComputeGraph graph = builder.Build();
        Random random = context.Random(10);
        float[] numbers = [.. Enumerable.Range(0, rows * x.Columns).Select(_ => random.NextSingle() * 4 - 2)];

        using CpuBackend processor = new(2);
        float[] expected = RunOn(processor);
        GpuDevice? usable = GpuDevices.List().FirstOrDefault(card => card.WhyUnusable is null);
        if (usable is null)
            return;
        using VulkanBackend card = VulkanBackend.Open(VulkanLoader.Installed, usable.Name).Data!;
        RequireNear(context, card, expected, RunOn(card), 1e-3f);

        float[] RunOn(IComputeBackend backend)
        {
            WeightRequest request = graph.Weights[0];
            using IComputePlan plan = backend.Compile(
                graph,
                new Dictionary<string, IComputeWeight>
                {
                    [request.Name] = backend.LoadWeight(request, new FloatSource(new Random(8), request.Rows, request.Columns)),
                },
                graph.States.ToDictionary(state => state.Name, backend.CreateState)
            );
            float[] whole = Run(0, rows, -1, 0),
                before = Run(0, cut, -1, 0),
                behind = Run(cut, rows - cut, 0, 1);
            context.Require(
                whole.AsSpan().SequenceEqual([.. before, .. behind]),
                $"a cut text has other bits on {backend.GetType().Name}"
            );
            return whole;

            float[] Run(int first, int count, int source, int target)
            {
                numbers.AsSpan(first * x.Columns, count * x.Columns).CopyTo(plan.Floats(x));
                new[] { 0, count, source, target }.CopyTo(plan.Integers(runs));
                plan.Run([new(tokens, count), new(texts, 1)], CancellationToken.None);
                return plan.Read(y).ToArray();
            }
        }
    }

    private static void RequireNear(CheckContext context, VulkanBackend card, float[] expected, float[] actual, float tolerance)
    {
        float largest = expected.Max(Math.Abs),
            off = expected.Zip(actual, (a, b) => Math.Abs(a - b)).Max();
        context.Require(off <= tolerance * largest, $"{card.Device} is {off} off, where the largest number is {largest}");
    }

    /// <summary>Random numbers in blocks whose scales are small.</summary>
    private sealed class BlockSource : IWeightSource
    {
        private readonly byte[] _rows;
        private readonly int _rowBytes;

        internal BlockSource(Random random, WeightRequest request)
        {
            _rowBytes = (int)request.Type.RowBytes(request.Columns);
            _rows = new byte[request.Rows * _rowBytes];
            random.NextBytes(_rows);
            bool isPlain = request.Type == TensorType.BF16;
            int block = isPlain ? sizeof(ushort) : request.Type.BlockBytes();
            for (int i = 0; i < _rows.Length; i += block)
            {
                Span<byte> bytes = _rows.AsSpan(i, block);
                if (isPlain)
                    BinaryPrimitives.WriteUInt16LittleEndian(
                        bytes,
                        (ushort)(BitConverter.SingleToUInt32Bits(random.NextSingle() - 0.5f) >> 16)
                    );
                else if (request.Type == TensorType.Q6_K)
                    BinaryPrimitives.WriteHalfLittleEndian(bytes[^2..], (Half)1e-4f);
                else
                    BinaryPrimitives.WriteHalfLittleEndian(bytes, (Half)(request.Type.BlockColumns() == 32 ? 0.01f : 1e-3f));
                if (request.Type is TensorType.Q5_1 or TensorType.Q4_K or TensorType.Q5_K)
                    BinaryPrimitives.WriteHalfLittleEndian(bytes[2..], (Half)(request.Type == TensorType.Q5_1 ? -0.1f : 1e-3f));
            }
        }

        public void ReadRows(int firstRow, Span<byte> rows) => _rows.AsSpan(firstRow * _rowBytes, rows.Length).CopyTo(rows);

        public void ReadScales(int firstRow, Span<float> scales) => throw new NotSupportedException();
    }

    private static void Shaders(CheckContext context)
    {
        byte[] name = [3, .. "add"u8];
        using MemoryStream file = new();
        using (GZipStream packed = new(file, CompressionLevel.Fastest, leaveOpen: true))
            packed.Write([
                .. "DRSH"u8,
                1,
                0,
                0,
                0,
                .. name,
                .. new byte[32],
                1,
                0,
                0,
                0,
                .. name,
                5,
                0,
                0,
                0,
                .. new byte[19],
                7,
            ]);
        file.Position = 0;
        ShaderModules modules = ShaderModules.Read(file);
        context.Require(
            modules.Sources["add"].Length == 32 && modules.Words["add"] is [0, 0, 0, 0, 7u << 24],
            $"the module has the words {string.Join(' ', modules.Words["add"])}"
        );
    }
}
