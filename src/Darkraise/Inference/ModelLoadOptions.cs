using Darkraise.Inference.Vulkan.Native;

namespace Darkraise.Inference;

/// <summary>How a model is loaded.</summary>
public class ModelLoadOptions
{
    /// <summary>What the model runs on. The default is the processor.</summary>
    public DevicePreference Device { get; set; }

    /// <summary>
    /// A part of the graphics card's name; null takes the best one that is no processor. Without effect while
    /// <see cref="Device"/> is <see cref="DevicePreference.Cpu"/>.
    /// </summary>
    public string? GpuName { get; set; }

    /// <summary>The threads on the processor; 0, the default, takes two thirds of the logical processors.</summary>
    public int Threads { get; set; }

    /// <summary>
    /// Stores weights as 8-bit numbers while loading, where the file has 16 or 32 bits. The default is true on the processor and
    /// false on a graphics card.
    /// </summary>
    public bool? QuantizeWeights { get; set; }

    /// <summary>The sizes that a file may declare.</summary>
    public InferenceLimits Limits { get; set; } = InferenceLimits.Default;

    /// <summary>The library that graphics cards are found with; null for the one of the system.</summary>
    internal VulkanLoader? Vulkan { get; set; }

    /// <summary>What they say now, for a model that is loaded again after the caller may have changed them.</summary>
    internal ModelLoadOptions Copy() =>
        new()
        {
            Device = Device,
            GpuName = GpuName,
            Threads = Threads,
            QuantizeWeights = QuantizeWeights,
            Limits = Limits,
            Vulkan = Vulkan,
        };
}

/// <summary>What a model is to run on.</summary>
public enum DevicePreference
{
    /// <summary>The processor.</summary>
    Cpu,

    /// <summary>
    /// The graphics card, or the processor when there is none that fits; <see cref="ComputeDevice.FallbackReason"/> says why.
    /// </summary>
    PreferGpu,

    /// <summary>The graphics card, or loading fails.</summary>
    RequireGpu,
}
