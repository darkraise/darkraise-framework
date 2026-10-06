using Darkraise.Imaging.Adjustments;
using Darkraise.Imaging.Documents;

namespace Darkraise.Imaging.Editor.Ports;

/// <summary>
/// Opens one adjustment scrub. Document.BeginInteractive&lt;TValue&gt; is synchronous and throws when a
/// gesture is already live; the port is asynchronous so the app can refuse or queue instead of
/// surfacing that throw, and so the whole seam is fakeable without a Document.
/// </summary>
public interface IAdjustmentScrubPort
{
    Task<IAdjustmentScrubSession> BeginAsync(LayerId layer, CancellationToken ct = default);
}

/// <summary>
/// Mirrors InteractiveSession&lt;AdjustmentParameters&gt;. Commit throws when no value ever landed, and
/// disposing an uncommitted session rolls it back to the baseline.
/// </summary>
public interface IAdjustmentScrubSession : IAsyncDisposable
{
    Task UpdateAsync(AdjustmentParameters value, CancellationToken ct = default);
    Task<CommandResult> CommitAsync(CancellationToken ct = default);
    Task CancelAsync();
}

/// <summary>The Levels/Curves underlay (doc 06). HistogramData carries IsPreviewQuality; surface it.</summary>
public interface IHistogramPort
{
    Task<HistogramData> ComputeAsync(HistogramRequest request, CancellationToken ct = default);
}
