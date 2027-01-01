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
        float[] expected = RunOn(processor),
            actual = RunOn(card);
        float largest = expected.Max(Math.Abs),
            off = expected.Zip(actual, (a, b) => Math.Abs(a - b)).Max();
        context.Require(off <= 1e-3f * largest, $"{card.Device} is {off} off, where the largest number is {largest}");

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
