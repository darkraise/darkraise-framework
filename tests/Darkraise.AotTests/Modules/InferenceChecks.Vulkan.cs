using System.IO.Compression;
using Darkraise.Inference;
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
