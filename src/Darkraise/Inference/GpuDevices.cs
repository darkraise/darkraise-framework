using Darkraise.Inference.Vulkan.Device;
using Darkraise.Inference.Vulkan.Native;

namespace Darkraise.Inference;

/// <summary>The graphics cards that a model could run on.</summary>
public static class GpuDevices
{
    /// <summary>
    /// Empty on a machine without a Vulkan driver, which is not an error. A driver that computes on the processor is listed
    /// too, but a model runs on it only when <see cref="ModelLoadOptions.GpuName"/> names it.
    /// </summary>
    public static IReadOnlyList<GpuDevice> List() => List(VulkanLoader.Installed);

    internal static IReadOnlyList<GpuDevice> List(VulkanLoader loader)
    {
        if (VulkanInstance.Open(loader) is not { Success: true, Data: { } instance })
            return [];
        using (instance)
            return
            [
                .. instance.Devices.Select(device => new GpuDevice(
                    device.Name,
                    device.ApiVersion,
                    device.MemoryBytes,
                    device.ReadFreeMemory(),
                    device.WhyUnusable
                )),
            ];
    }
}

/// <summary>A graphics card, and whether a model can run on it.</summary>
/// <param name="Name">The name that its driver gives.</param>
/// <param name="ApiVersion">The version of Vulkan that the driver supports.</param>
/// <param name="MemoryBytes">The card's own memory.</param>
/// <param name="FreeMemoryBytes">What of it this program may still use.</param>
/// <param name="WhyUnusable">What the card or its driver lacks; null when a model can run on it.</param>
public sealed record GpuDevice(string Name, Version ApiVersion, long MemoryBytes, long FreeMemoryBytes, string? WhyUnusable);
