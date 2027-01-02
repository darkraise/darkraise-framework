using Darkraise.Inference.Cpu;
using Darkraise.Inference.Vulkan;
using Darkraise.Inference.Vulkan.Native;

namespace Darkraise.Inference.Compute;

/// <summary>What a model puts into a device's memory.</summary>
/// <param name="Weights">Its weights.</param>
/// <param name="States">What lives between runs.</param>
internal sealed record ModelMemory(IReadOnlyList<WeightRequest> Weights, IReadOnlyList<StateRequest> States)
{
    /// <summary>The largest graph of each kind that it runs, whose results need memory too.</summary>
    internal IReadOnlyList<ComputeGraph> Graphs { get; init; } = [];
}

/// <summary>The backend a model runs on. The caller disposes it.</summary>
/// <param name="Backend">The backend; nothing has been loaded.</param>
/// <param name="QuantizeWeights">Whether 16- and 32-bit weights of products become 8-bit rows for it.</param>
internal readonly record struct BackendChoice(IComputeBackend Backend, bool QuantizeWeights);

/// <summary>Chooses what a model runs on, before anything of it is loaded.</summary>
internal static class BackendSelector
{
    /// <summary>Opens what <see cref="ModelLoadOptions.Device"/> asks for.</summary>
    /// <inheritdoc cref="Select"/>
    /// <param name="options">The caller's options.</param>
    /// <param name="memory">What the model needs on a backend, with its weights as 8-bit rows or as they are.</param>
    /// <param name="generationThreads">The threads of the processor for plans with a few rows; 0 for four at most.</param>
    /// <param name="usesHalves">Whether a graphics card may compute products with 16 bits, which is faster and less exact.</param>
    internal static BackendChoice Open(
        ModelLoadOptions options,
        Func<IComputeBackend, bool, ModelMemory> memory,
        int generationThreads = 0,
        bool usesHalves = true
    ) =>
        Select(
            options,
            memory,
            reason => new CpuBackend(options.Threads, generationThreads, reason),
            () =>
            {
                OperationResult<VulkanBackend> opened = VulkanBackend.Open(
                    options.Vulkan ?? VulkanLoader.Installed,
                    options.GpuName,
                    usesHalves
                );
                return opened is { Success: true, Data: { } card }
                    ? OperationResult.Ok<IComputeBackend>(card)
                    : OperationResult.Fail<IComputeBackend>(opened.Message!);
            }
        );

    /// <summary>Makes the choice that <see cref="ModelLoadOptions.Device"/> asks for.</summary>
    /// <param name="options">The caller's options.</param>
    /// <param name="memory">What the model needs on a backend, with its weights as 8-bit rows or as they are.</param>
    /// <param name="openCpu">Makes the backend of the processor; it gets the value of <see cref="ComputeDevice.FallbackReason"/>.</param>
    /// <param name="openGpu">Makes the backend of the graphics card, or says why there is none.</param>
    /// <exception cref="ComputeDeviceException">
    /// The caller requires a graphics card that is missing or too small, or the memory of the machine is too small.
    /// </exception>
    internal static BackendChoice Select(
        ModelLoadOptions options,
        Func<IComputeBackend, bool, ModelMemory> memory,
        Func<string?, IComputeBackend> openCpu,
        Func<OperationResult<IComputeBackend>> openGpu
    )
    {
        string? whyNoGpu = null;
        switch (options.Device)
        {
            case DevicePreference.Cpu:
                break;
            case DevicePreference.PreferGpu:
            case DevicePreference.RequireGpu:
                bool quantize = options.QuantizeWeights ?? false;
                OperationResult<IComputeBackend> opened = openGpu();
                if (opened is { Success: true, Data: { } gpu })
                {
                    whyNoGpu = WhyTooLarge(gpu, memory, quantize);
                    if (whyNoGpu is null)
                        return new BackendChoice(gpu, quantize);
                }
                else
                {
                    whyNoGpu = opened.Message ?? "There is no graphics card that the engine can use.";
                }

                if (options.Device == DevicePreference.RequireGpu)
                    throw new ComputeDeviceException(whyNoGpu);
                break;
            default:
                throw new ArgumentException($"The device preference {options.Device} is unknown.", nameof(options));
        }

        bool rows = options.QuantizeWeights ?? true;
        IComputeBackend cpu = openCpu(whyNoGpu);
        return WhyTooLarge(cpu, memory, rows) is { } whyNoCpu
            ? throw new ComputeDeviceException(whyNoGpu is null ? whyNoCpu : $"{whyNoGpu} {whyNoCpu}")
            : new BackendChoice(cpu, rows);
    }

    // A backend that is not taken is disposed here, also when the question fails.
    private static string? WhyTooLarge(IComputeBackend backend, Func<IComputeBackend, bool, ModelMemory> memory, bool quantize)
    {
        bool fits = false;
        try
        {
            string? reason = backend.WhyTooLarge(memory(backend, quantize));
            fits = reason is null;
            return reason;
        }
        finally
        {
            if (!fits)
                backend.Dispose();
        }
    }
}
