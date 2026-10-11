using Darkraise.Win32UI.Imaging;

namespace Darkraise.Imaging.Benchmarks;

/// <summary>Engines for the rows: every backend a row did not set is the Windows one.</summary>
internal static class BenchEngines
{
    public static EngineRuntime Create(EngineOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return EngineRuntime.Create(options.UseWindowsImaging());
    }
}
