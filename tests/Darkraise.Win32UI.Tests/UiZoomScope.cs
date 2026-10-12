namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Core;

/// <summary>Every test that moves the process-wide zoom runs here, serially, so no parallel test reads a
/// factor it did not set.</summary>
[CollectionDefinition("UiZoom", DisableParallelization = true)]
public sealed class UiZoomCollectionDefinition;

/// <summary>Sets <see cref="UiZoom.Factor"/> for one test and restores the previous value.</summary>
internal sealed class UiZoomScope : IDisposable
{
    private readonly float _previous = UiZoom.Factor;

    public UiZoomScope(float factor) => UiZoom.SetFactor(factor);

    public void Dispose() => UiZoom.SetFactor(_previous);
}
