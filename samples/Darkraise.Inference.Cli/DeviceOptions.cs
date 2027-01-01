namespace Darkraise.Inference.Cli;

/// <summary>The options that say what a model runs on.</summary>
internal sealed class DeviceOptions
{
    private readonly int? _threads;
    private readonly DevicePreference _device;

    internal DeviceOptions(CommandLine line)
    {
        _threads = line.TakeNumber("--threads");
        bool prefersGpu = line.TakeFlag("--gpu");
        _device =
            line.TakeFlag("--require-gpu") ? DevicePreference.RequireGpu
            : prefersGpu ? DevicePreference.PreferGpu
            : DevicePreference.Cpu;
    }

    internal void Configure(ModelLoadOptions options)
    {
        options.Threads = _threads ?? options.Threads;
        options.Device = _device;
    }

    /// <summary>Tells on the standard error why a model does not run as it was asked to.</summary>
    internal static void Report(ComputeDevice? device)
    {
        if (device?.FallbackReason is { } reason)
            Console.Error.WriteLine($"darklm: {reason}");
    }
}
