namespace Darkraise.Inference;

/// <summary>The graphics cards that a model could run on.</summary>
public static class GpuDevices
{
    /// <summary>Empty on a machine without a Vulkan driver, which is not an error.</summary>
    public static IReadOnlyList<GpuDevice> List() => [];
}

/// <summary>A graphics card, and whether a model can run on it.</summary>
/// <param name="Name">The name that its driver gives.</param>
/// <param name="ApiVersion">The version of Vulkan that the driver supports.</param>
/// <param name="MemoryBytes">The card's own memory.</param>
/// <param name="FreeMemoryBytes">What of it this program may still use.</param>
/// <param name="WhyUnusable">What the card or its driver lacks; null when a model can run on it.</param>
public sealed record GpuDevice(string Name, Version ApiVersion, long MemoryBytes, long FreeMemoryBytes, string? WhyUnusable);
