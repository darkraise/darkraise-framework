using Darkraise.Inference;
using Darkraise.Inference.Vulkan.Device;
using Darkraise.Inference.Vulkan.Native;

namespace Darkraise.Tests.Inference.Vulkan;

/// <summary>
/// The graphics card of this machine, or a driver that computes on the processor. Without either a test is skipped, or fails
/// when <c>DARKRAISE_VULKAN_REQUIRE</c> is 1.
/// </summary>
internal static class RealCard
{
    /// <summary>What puts a model on the card.</summary>
    internal static ModelLoadOptions Options()
    {
        using VulkanDevice card = Open();
        return new ModelLoadOptions { Device = DevicePreference.RequireGpu, GpuName = card.Physical.Name };
    }

    internal static VulkanDevice Open()
    {
        OperationResult<VulkanDevice> opened = VulkanDevice.Open(VulkanLoader.Installed, null);
        if (!opened.Success && GpuDevices.List().FirstOrDefault(card => card.WhyUnusable is null) is { } emulated)
            opened = VulkanDevice.Open(VulkanLoader.Installed, emulated.Name);
        if (Environment.GetEnvironmentVariable("DARKRAISE_VULKAN_REQUIRE") != "1")
            Assert.SkipUnless(opened.Success, opened.Message!);
        return opened.Data ?? throw new InvalidOperationException(opened.Message);
    }
}
