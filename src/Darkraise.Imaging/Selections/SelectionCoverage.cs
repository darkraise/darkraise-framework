using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Selections;

public enum TileCoverageKind : byte
{
    None,
    Full,
    Partial,
}

// The single coverage reader every fill/adjustment/filter/paint consumes (doc 04 §Coverage contract,
// FR-SEL-01). No selection ⇒ full coverage everywhere, modeled as a null mask rather than a
// materialized uniform-255 surface so the common unselected path allocates nothing.
public sealed class SelectionCoverage : IDisposable
{
    private readonly MaskSurface? _mask;
    private readonly Lock _uniformGate = new();
    private TileBuffer? _uniformBuffer;
    private byte _uniformValue;

    private SelectionCoverage(MaskSurface? mask, RectI bounds)
    {
        _mask = mask;
        Bounds = bounds;
    }

    public RectI Bounds { get; }

    public bool IsFullEverywhere => _mask is null;

    public static SelectionCoverage ForRevision(DocumentRevision revision)
    {
        var active = revision.Selection.Active;
        return active.IsActive
            ? new SelectionCoverage(active.Mask, active.Bounds)
            : new SelectionCoverage(
                null,
                new RectI(0, 0, revision.CanvasSize.Width, revision.CanvasSize.Height)
            );
    }

    // The Quick Mask being painted IS the selection, so a stroke on it is clipped by nothing (doc 05 §Targets).
    internal static SelectionCoverage Full(SizeI canvas) =>
        new(null, new RectI(0, 0, canvas.Width, canvas.Height));

    // The mask is always canvas-sized (doc 04 §Selection representation), so its tile grid matches
    // the canvas grid every caller derives its TileIndex values from — no range check is needed here.
    public TileCoverageKind Classify(TileIndex index)
    {
        if (_mask is null)
            return TileCoverageKind.Full;
        if (_mask.Surface.TryGetUniform(index, out var value))
            return value switch
            {
                0 => TileCoverageKind.None,
                255 => TileCoverageKind.Full,
                _ => TileCoverageKind.Partial,
            };
        return TileCoverageKind.Partial; // non-uniform tile: conservative, no per-pixel scan
    }

    // Uniform tiles may come from a store-less MaskSurface.CreateUniform (no TileStore ⇒ no pool to
    // rent from), so falling through to TileSurface.ReadTile would NRE on Store!.Pool. Materialize
    // those ourselves instead — mirrors the guard in Compositing/MaskSampling.TileCache.Coverage8.
    public TileReadLease ReadTile(TileIndex index)
    {
        var mask = _mask ?? throw new InvalidOperationException("no mask; classify first");
        return mask.Surface.TryGetUniform(index, out var value)
            ? new TileReadLease(UniformBuffer((byte)value))
            : mask.Surface.ReadTile(index);
    }

    // One buffer shared by every uniform-tile lease this instance hands out: reads are concurrent,
    // so the fill happens once under lock and the buffer is never mutated afterward.
    private TileBuffer UniformBuffer(byte value)
    {
        lock (_uniformGate)
        {
            if (_uniformBuffer is null || _uniformValue != value)
            {
                var data = new byte[TileFormat.Alpha8.BytesPerTile];
                Array.Fill(data, value);
                _uniformBuffer = new TileBuffer
                {
                    Data = data,
                    Format = TileFormat.Alpha8,
                    IsSealed = true,
                };
                _uniformValue = value;
            }
            return _uniformBuffer;
        }
    }

    public void Dispose() { }
}

// The normative lerp shared by every consumer (doc 04 §Coverage contract): written = O + (R-O)*c/255.
public static class CoverageMath
{
    // Round-half-away-from-zero. A single "+127 then truncating /" bias rounds negative products
    // toward zero while positive ones round away from it, so a mirrored pair of operations (O,R)
    // and (R,O) at the same coverage would move by unequal amounts; flipping the bias sign with the
    // product keeps both directions symmetric. coverage is always byte-domain (0..255) regardless of
    // image depth; original/result may be 8- or 16-bit values, hence int rather than byte.
    public static int Apply(int original, int result, int coverage)
    {
        int product = (result - original) * coverage;
        int rounded = product >= 0 ? (product + 127) / 255 : (product - 127) / 255;
        return original + rounded;
    }
}
