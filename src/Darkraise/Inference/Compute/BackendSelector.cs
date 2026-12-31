using Darkraise.Inference.Cpu;

namespace Darkraise.Inference.Compute;

/// <summary>What a model puts into a device's memory.</summary>
/// <param name="Weights">Its weights.</param>
/// <param name="States">What lives between runs.</param>
internal sealed record ModelMemory(IReadOnlyList<WeightRequest> Weights, IReadOnlyList<StateRequest> States);

/// <summary>The backend a model runs on. The caller disposes it.</summary>
/// <param name="Backend">The backend; nothing has been loaded.</param>
/// <param name="QuantizeWeights">Whether 16- and 32-bit weights of products become 8-bit rows for it.</param>
internal readonly record struct BackendChoice(IComputeBackend Backend, bool QuantizeWeights);

/// <summary>Chooses what a model runs on, before anything of it is loaded.</summary>
internal static class BackendSelector
{
    /// <summary>Opens what <see cref="ModelLoadOptions.Device"/> asks for.</summary>
    /// <inheritdoc cref="Select"/>
    internal static BackendChoice Open(ModelLoadOptions options, Func<bool, ModelMemory> memory) =>
        Select(
            options,
            memory,
            reason => new CpuBackend(options.Threads, fallbackReason: reason),
            () => OperationResult.Fail<IComputeBackend>("The engine cannot use graphics cards yet.")
        );

    /// <summary>Makes the choice that <see cref="ModelLoadOptions.Device"/> asks for.</summary>
    /// <param name="options">The caller's options.</param>
    /// <param name="memory">What the model needs, with its weights as 8-bit rows or as they are.</param>
    /// <param name="openCpu">Makes the backend of the processor; it gets the value of <see cref="ComputeDevice.FallbackReason"/>.</param>
    /// <param name="openGpu">Makes the backend of the graphics card, or says why there is none.</param>
    /// <exception cref="ComputeDeviceException">
    /// The caller requires a graphics card that is missing or too small, or the memory of the machine is too small.
    /// </exception>
    internal static BackendChoice Select(
        ModelLoadOptions options,
        Func<bool, ModelMemory> memory,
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
                ModelMemory onGpu = memory(quantize);
                OperationResult<IComputeBackend> opened = openGpu();
                if (opened is { Success: true, Data: { } gpu })
                {
                    whyNoGpu = WhyTooLarge(gpu, onGpu);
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
        ModelMemory onCpu = memory(rows);
        IComputeBackend cpu = openCpu(whyNoGpu);
        return WhyTooLarge(cpu, onCpu) is { } whyNoCpu
            ? throw new ComputeDeviceException(whyNoGpu is null ? whyNoCpu : $"{whyNoGpu} {whyNoCpu}")
            : new BackendChoice(cpu, rows);
    }

    // A backend that is not taken is disposed here, also when the question fails.
    private static string? WhyTooLarge(IComputeBackend backend, ModelMemory memory)
    {
        bool fits = false;
        try
        {
            string? reason = backend.WhyTooLarge(memory.Weights, memory.States);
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
