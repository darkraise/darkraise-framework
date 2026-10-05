using Darkraise.Imaging.Compositing;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Ops.Paint;

// doc 05 §Stroke tools — clone row. SourceLayer null selects the begin-revision composite (via
// CompositeSampler); otherwise the named layer's own surface, offset-aware, with out-of-content
// pixels reading as transparent. SampleAllLayers mirrors the app-facing "Sample: All Layers" toggle;
// today it carries no independent engine behavior beyond SourceLayer's nullness (an app layer always
// pairs SampleAllLayers=true with SourceLayer=null and SampleAllLayers=false with a concrete layer) —
// it is kept on the contract for the app layer's own UI state and for a future "current & below" mode
// (CompositeSampler.ReadCompositeRegion already exposes a belowNode seam for that).
public sealed record CloneOptions(
    PointD SourcePoint,
    LayerId? SourceLayer,
    bool Aligned,
    bool SampleAllLayers
)
{
    // Aligned-mode offset cache: SourcePoint − firstDabCenter, established at the first dab of the
    // first stroke that uses this CloneOptions instance and reused, unmodified, by every later stroke.
    //
    // Design note (doc 05 §Stroke tools, aligned-vs-non-aligned): one IInteractiveSession is one
    // stroke gesture (P2), so a per-stroke CloneApplier cannot itself carry state across strokes — a
    // brand new CloneApplier is constructed for every stroke by BrushStrokeHandler.Create. This offset
    // therefore lives on CloneOptions instead, which the app layer is expected to treat as a single
    // "clone gesture" handle: Stage 6 creates one CloneOptions on Alt-click (source pin) and passes
    // that SAME instance into every subsequent BrushStrokeDescriptor until the next Alt-click starts a
    // new gesture with a new CloneOptions. Non-aligned strokes never read this field — they re-derive
    // their offset from their own first dab every time (see CloneApplier.ResolveOffset).
    private PointD? _alignedOffset;

    internal PointD? AlignedOffset
    {
        get => _alignedOffset;
        set => _alignedOffset = value;
    }

    // Hand-written so the aligned-offset cache — mutable state that exists purely for cross-stroke
    // bookkeeping — never participates in value equality; two options with the same public contract
    // must compare equal regardless of whether a stroke has resolved the cache yet.
    public bool Equals(CloneOptions? other) =>
        other is not null
        && SourcePoint == other.SourcePoint
        && SourceLayer == other.SourceLayer
        && Aligned == other.Aligned
        && SampleAllLayers == other.SampleAllLayers;

    public override int GetHashCode() =>
        HashCode.Combine(SourcePoint, SourceLayer, Aligned, SampleAllLayers);
}

// Clone stamp (doc 05 §Stroke tools): per dab, samples the pinned begin revision at a constant offset
// from the destination and writes the sampled color into StrokeBuffers' content plane, with the same
// tip coverage accumulation every dab engine tool uses (C ← C + f·T·(1−C)). Source reads NEVER touch
// this stroke's own in-flight output — they read the DocumentRevision captured at BeginBrushStroke,
// before this handler's SurfaceWriter exists, so cloning a region onto itself (even overlapping,
// shifted) reproduces the original pixels rather than smearing a copy of a copy.
internal sealed class CloneApplier : IDabApplier
{
    private readonly DocumentRevision _begin;
    private readonly CompositeSampler _composite;
    private readonly int _stamp;
    private readonly CloneOptions _options;

    // Resolved ONCE here (constructor time), against the pinned begin revision, and reused by every
    // dab's Stamp call rather than re-resolved per dab — cheaper, and correct because _begin never
    // changes for the life of this applier. null means SourceLayer was unset (composite source).
    // BrushStrokeHandler.Create validates SourceLayer (when set) resolves to a RasterLayer in this
    // same begin revision BEFORE constructing this applier, and the single-writer gate plus this
    // pinned revision make it impossible for the layer to disappear or change kind mid-stroke — so a
    // set-but-unresolved SourceLayer here (falling through to the composite in Stamp) is unreachable
    // in practice. The null-coalesce to composite is kept only as a defensive fallback, not a
    // supported path.
    private readonly RasterLayer? _sourceLayer;
    private readonly PointI _targetOffset; // target layer-local -> canvas
    private readonly TileFormat _contentFormat;
    private PointD? _strokeOffset; // resolved at the first dab of THIS stroke (see ResolveOffset)

    internal PointD? StrokeOffset => _strokeOffset;
    internal CompositeSampler Sampler => _composite;
    internal int CompositeStamp => _stamp;
    internal RasterLayer? SourceLayer => _sourceLayer;

    public PaintCompositeMode Mode => PaintCompositeMode.CloneColor;

    public CloneApplier(
        DocumentRevision begin,
        CompositeSampler composite,
        int stamp,
        CloneOptions options,
        PointI targetOffset,
        TileFormat contentFormat
    )
    {
        _begin = begin;
        _composite = composite;
        _stamp = stamp;
        _options = options;
        _targetOffset = targetOffset;
        _contentFormat = contentFormat;
        _sourceLayer = options.SourceLayer is { } id ? begin.FindLayer(id) as RasterLayer : null;
    }

    public void Stamp(in Dab dab, StrokeBuffers bufs, SizeI surface)
    {
        var offset = ResolveOffset(dab);
        var bounds = TipStamp.Bounds(dab, surface);
        if (bounds.IsEmpty)
            return;

        // One source read per dab (not per pixel): the dab's destination footprint, translated to
        // canvas space and displaced by the stroke offset, expanded to the integer pixels the
        // per-pixel floor sample could possibly land on.
        double srcX0 = bounds.X + _targetOffset.X + offset.X;
        double srcY0 = bounds.Y + _targetOffset.Y + offset.Y;
        int sx0 = (int)Math.Floor(srcX0);
        int sy0 = (int)Math.Floor(srcY0);
        int sx1 = (int)Math.Floor(srcX0 + bounds.Width - 1) + 1; // exclusive
        int sy1 = (int)Math.Floor(srcY0 + bounds.Height - 1) + 1;
        var wantRegion = new RectI(sx0, sy0, sx1 - sx0, sy1 - sy0);

        var reader = _sourceLayer is { } layer
            ? CloneSourceReader.FromLayer(layer, wantRegion)
            : CloneSourceReader.FromComposite(_composite, _stamp, _begin, wantRegion);

        // A heap array, not stackalloc: Span<byte> is a ref struct and cannot be captured by the
        // per-pixel closure below.
        var pixel = new byte[_contentFormat.BytesPerPixel];
        TipStamp.Run(
            dab,
            bufs,
            surface,
            antiAliased: true,
            (x, y, _) =>
            {
                // Nearest-source-pixel, no filtering (doc 05): the offset is real-valued, so every
                // destination pixel floors its own displaced coordinate independently (P4's
                // ColorSampler pixel-addressing convention — floor(continuous) = pixel index).
                int cx = x + _targetOffset.X,
                    cy = y + _targetOffset.Y;
                int sx = (int)Math.Floor(cx + offset.X);
                int sy = (int)Math.Floor(cy + offset.Y);
                reader.Read(sx, sy, pixel);
                bufs.SetContent(x, y, _contentFormat, pixel);
            }
        );
    }

    // Aligned: resolved once (via CloneOptions.AlignedOffset) at the first dab of the first stroke and
    // reused verbatim by every later stroke that shares the same CloneOptions instance. Non-aligned:
    // resolved fresh at the first dab of every stroke — a brand-new CloneApplier per stroke gives this
    // for free, so there is nothing to reset.
    private PointD ResolveOffset(in Dab dab)
    {
        if (_strokeOffset is { } cached)
            return cached;

        var firstDabCanvas = new PointD(
            dab.Center.X + _targetOffset.X,
            dab.Center.Y + _targetOffset.Y
        );
        var derived = new PointD(
            _options.SourcePoint.X - firstDabCanvas.X,
            _options.SourcePoint.Y - firstDabCanvas.Y
        );
        var offset = _options.Aligned ? (_options.AlignedOffset ??= derived) : derived;
        _strokeOffset = offset;
        return offset;
    }
}

// One dab's source pixels, read once from the pinned begin revision (never in-flight writes) and
// indexed by canvas coordinate. Pixels outside the requested region — outside the canvas for a
// composite source, or outside a named layer's own content — read as transparent (all-zero straight
// BGRA): cloning from transparent source pixels erases the destination toward transparency at the
// stroke's own opacity (PaintComposite's CloneColor mode; doc 05, matching Photoshop's clone-stamp
// behavior over a layer's transparent regions), rather than leaving the destination unchanged.
internal readonly struct CloneSourceReader
{
    private readonly RectI _region; // canvas space; default/empty when nothing overlaps content
    private readonly byte[]? _pixels;
    private readonly int _stride;
    private readonly int _bpp;

    private CloneSourceReader(RectI region, byte[]? pixels, int stride, int bpp)
    {
        _region = region;
        _pixels = pixels;
        _stride = stride;
        _bpp = bpp;
    }

    public static CloneSourceReader FromComposite(
        CompositeSampler sampler,
        int stamp,
        DocumentRevision begin,
        RectI wantCanvasRegion
    )
    {
        var canvas = new RectI(0, 0, begin.CanvasSize.Width, begin.CanvasSize.Height);
        var region = RectI.Intersect(wantCanvasRegion, canvas);
        if (region.IsEmpty)
            return new CloneSourceReader(default, null, 0, 0);
        using var lease = sampler.ReadCompositeRegion(begin, stamp, region);
        return new CloneSourceReader(
            region,
            lease.Pixels.ToArray(),
            lease.Stride,
            lease.Format.BytesPerPixel
        );
    }

    public static CloneSourceReader FromLayer(RasterLayer layer, RectI wantCanvasRegion)
    {
        var layerCanvasBounds = new RectI(
            layer.Offset.X,
            layer.Offset.Y,
            layer.Surface.Size.Width,
            layer.Surface.Size.Height
        );
        var region = RectI.Intersect(wantCanvasRegion, layerCanvasBounds);
        if (region.IsEmpty)
            return new CloneSourceReader(default, null, 0, 0);

        int bpp = layer.Surface.Format.BytesPerPixel;
        int stride = region.Width * bpp;
        var buf = new byte[stride * region.Height];
        var localRegion = new RectI(
            region.X - layer.Offset.X,
            region.Y - layer.Offset.Y,
            region.Width,
            region.Height
        );
        const int tileSize = TileFormat.TileSize;
        foreach (var tile in TileMath.TilesCovering(localRegion))
        {
            var tileRectLocal = new RectI(tile.X * tileSize, tile.Y * tileSize, tileSize, tileSize);
            var overlap = RectI.Intersect(tileRectLocal, localRegion);
            if (overlap.IsEmpty)
                continue;
            using var lease = layer.Surface.ReadTile(tile);
            for (int y = overlap.Y; y < overlap.Bottom; y++)
            {
                int srcOff =
                    ((y - tileRectLocal.Y) * tileSize + (overlap.X - tileRectLocal.X)) * bpp;
                int dstOff =
                    (y + layer.Offset.Y - region.Y) * stride
                    + (overlap.X + layer.Offset.X - region.X) * bpp;
                lease
                    .Pixels.Slice(srcOff, overlap.Width * bpp)
                    .CopyTo(buf.AsSpan(dstOff, overlap.Width * bpp));
            }
        }
        return new CloneSourceReader(region, buf, stride, bpp);
    }

    public void Read(int canvasX, int canvasY, Span<byte> dst)
    {
        if (
            _pixels is null
            || canvasX < _region.X
            || canvasY < _region.Y
            || canvasX >= _region.Right
            || canvasY >= _region.Bottom
        )
        {
            dst.Clear(); // outside content/canvas — transparent (doc 05 clone semantics)
            return;
        }
        int off = (canvasY - _region.Y) * _stride + (canvasX - _region.X) * _bpp;
        _pixels.AsSpan(off, _bpp).CopyTo(dst);
    }
}
