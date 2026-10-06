using System.Collections.Immutable;
using Darkraise.Imaging.Adjustments;
using Darkraise.Imaging.Documents;

namespace Darkraise.Imaging.Editor.Ports;

/// <summary>
/// One layer row, flattened. The panel never holds a live LayerNode: RasterLayer needs a real
/// TileSurface (and therefore a TileStore) and LayerNode.Common is internal to the engine, so a row
/// model over engine nodes cannot be built in a test (port canon, H2-01). Opacity is the engine's
/// 0..1 scale.
/// </summary>
public readonly record struct LayerRowInfo(
    LayerId Id,
    LayerId ParentId,
    int Depth,
    string Name,
    bool IsVisible,
    float Opacity,
    BlendMode Blend,
    LayerLocks Locks,
    bool HasMask,
    bool ClipsToBelow,
    int EffectCount,
    bool IsGroup,
    // Null for every layer that is not an adjustment. Both are engine records rather than nodes, so a row
    // stays constructible in a test without a Document (port canon, H2-01).
    AdjustmentKind? Adjustment = null,
    AdjustmentParameters? Parameters = null,
    // The mask's own state, so the row can paint the disabled slash and the link badge without reaching
    // past the port. Both are false when HasMask is false; a caller must check HasMask first — a false
    // MaskEnabled or MaskLinked never means "there is a disabled/unlinked mask", it may mean no mask at all.
    bool MaskEnabled = false,
    bool MaskLinked = false,
    // The engine's own cache key for both thumbnail lanes (LayerThumbnailRenderer keys on
    // (id, ContentVersion, maxSize, mask), and a mask edit bumps the layer's version), which is what
    // lets a panel ask only for the rows that actually moved. Zero for a row a test builds without
    // one: a projection is the only thing that can supply a real version.
    ulong ContentVersion = 0,
    // A pixel layer, as opposed to a group, an adjustment, text or a shape: what Apply Layer Mask needs
    // (ApplyLayerMaskCommand refuses anything else). True for a row a test builds without saying.
    bool IsRaster = true
)
{
    public bool HasPixelLock => (Locks & LayerLocks.Pixels) != 0;
    public bool HasPositionLock => (Locks & LayerLocks.Position) != 0;
    public bool HasEffects => EffectCount > 0;

    /// <summary>Keyed on the kind: the kind is what selects a form spec, so the kind is what decides.</summary>
    public bool IsAdjustment => Adjustment is not null;
}

/// <summary>Top-to-bottom display order; Changed is raised on the UI thread.</summary>
public interface ILayerTreeSource
{
    ImmutableArray<LayerRowInfo> Rows { get; }
    event Action? Changed;
}

/// <summary>
/// The layer-opacity drag (FR-UI-05), session-scoped the way <see cref="IAdjustmentScrubPort"/> is.
/// Separate from <see cref="ILayerEditPort"/> because a drag is a continuous gesture that must show
/// transient previews and collapse into ONE undo entry, which a discrete command cannot express.
///
/// <para>Opacity here is the engine's 0..1 scale, not a percentage — the panel converts at its own
/// edge so there is one conversion rather than one per call site.</para>
///
/// <para><b>Synchronous, unlike the adjustment port's <c>BeginAsync</c>.</b> The engine's
/// <c>Document.BeginInteractive</c> is synchronous, and a slider's drag handler is too; wrapping the
/// open in a Task would add an await that nothing can ever yield at.</para>
/// </summary>
public interface ILayerScrubPort
{
    /// <summary>Throws if a gesture is already live: the engine allows one per document.</summary>
    ILayerOpacityScrubSession BeginOpacity(LayerId layer);
}

/// <summary>
/// Mirrors <c>InteractiveSession&lt;float&gt;</c>. Commit throws when no value ever landed, and
/// disposing an uncommitted session rolls it back to the baseline and releases the document's single
/// interactive slot.
/// </summary>
public interface ILayerOpacityScrubSession : IAsyncDisposable
{
    Task UpdateAsync(float opacity, CancellationToken ct = default);
    Task<CommandResult> CommitAsync(CancellationToken ct = default);
    Task CancelAsync();
}

/// <summary>
/// Command execution plus doc 11 step grouping. DocumentCommand and CommandResult are constructible
/// outside the engine, so this port needs no substitute types.
/// </summary>
public interface ILayerEditPort
{
    Task<CommandResult> ExecuteAsync(DocumentCommand command, CancellationToken ct = default);

    /// <summary>Brackets a composite edit into one undo entry; dispose closes it.</summary>
    IDisposable BeginHistoryGroup(string displayName);
}
