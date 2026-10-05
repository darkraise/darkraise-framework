using Darkraise.Imaging.Gpu;

namespace Darkraise.Imaging.Tests.Formats;

/// <summary>
/// Shared engine runtime for format tests. One runtime per test class keeps decode and encode cases
/// off the per-test construction cost while staying isolated between classes.
/// </summary>
public sealed class EngineFixture : IAsyncDisposable
{
    public EngineRuntime Runtime { get; } =
        EngineRuntime.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });

    public async ValueTask DisposeAsync() => await Runtime.DisposeAsync();
}
