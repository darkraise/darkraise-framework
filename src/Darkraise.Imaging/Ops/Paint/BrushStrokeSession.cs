using System.Runtime.InteropServices;
using Darkraise.Imaging.Compositing;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Selections;
using Darkraise.Imaging.Selections.Commands;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Ops.Paint;

// The one interactive handler behind every stroke tool (doc 05 §Stroke pipeline). OnUpdate stabilizes,
// splines, and spaces incoming points into dabs (StrokeBuilder) and stamps their tip coverage into the
// StrokeBuffers; Commit composites that coverage against the PINNED begin revision exactly once. Because
// the composite always starts from the immutable baseline — never a prior preview — a stroke can never
// exceed its Opacity no matter how often dabs overlap (FR-TOOL-01, by construction).
internal sealed class BrushStrokeHandler
    : IInteractiveHandler,
        IInteractiveCommitTarget,
        IStrokePreviewSource,
        IDisposable
{
    private readonly DocumentRevision _baseline;
    private readonly BrushStrokeDescriptor _descriptor;
    private readonly LayerNode? _target; // resolved from the pinned baseline; null for the Quick Mask
    private readonly TileSurface _surface; // what the stroke writes: layer pixels or mask coverage
    private readonly PointI _surfaceOffset; // layer offset for pixels; mask.Offset for a mask
    private readonly bool _isMask;
    private readonly bool _isSelectionMask;
    private readonly byte _maskValue; // grayscale paint value; meaningless when !_isMask
    private readonly IDabApplier _applier;
    private readonly StrokeBuilder _builder;
    private readonly StrokeBuffers _buffers = new();
    private readonly List<Dab> _dabs = new();
    private readonly ColorRgba _color; // foreground for paint, background for erase-to-background

    // The latest preview surface. This handler owns one reference on every tile of it, and the next
    // preview starts from it, so a tile nothing has painted since is shared rather than copied.
    private TileSurface? _preview;

    private TileIndex[] _tailTiles = [];

    private readonly IDisposable? _ownedCompositor;

    private BrushStrokeHandler(
        DocumentRevision baseline,
        BrushStrokeDescriptor descriptor,
        RasterLayer target,
        IDabApplier applier,
        IDisposable? ownedCompositor
    )
    {
        _ownedCompositor = ownedCompositor;
        _baseline = baseline;
        _descriptor = descriptor;
        _target = target;
        _surface = target.Surface;
        _surfaceOffset = target.Offset;
        _isMask = false;
        _applier = applier;
        _builder = new StrokeBuilder(descriptor.Brush);
        _color =
            applier.Mode == PaintCompositeMode.EraseBackground
                ? descriptor.Background
                : descriptor.Foreground;
    }

    private BrushStrokeHandler(
        DocumentRevision baseline,
        BrushStrokeDescriptor descriptor,
        LayerNode target,
        LayerMask mask,
        IDabApplier applier,
        IDisposable? ownedCompositor
    )
    {
        _ownedCompositor = ownedCompositor;
        _baseline = baseline;
        _descriptor = descriptor;
        _target = target;
        _surface = mask.Surface.Surface;
        // A mask is canvas-anchored (MaskCommands.MaskBake), so the stroke's canvas-to-surface mapping
        // goes through the mask's own offset, not the layer's.
        _surfaceOffset = mask.Offset;
        _isMask = true;
        _applier = applier;
        _builder = new StrokeBuilder(descriptor.Brush);
        _color = descriptor.Foreground;
        // doc 05 §Targets: "grayscale paint values". HslMath.Luma601 is the engine's one luma definition
        // (Color/HslMath.cs:55). Evaluated ONCE here from constant inputs, so its float arithmetic cannot
        // vary per pixel or per JIT configuration — the per-pixel math below stays integer.
        var paint =
            applier.Mode == PaintCompositeMode.EraseAlpha
                ? default // doc 05: the eraser paints black on a mask
                : descriptor.Foreground;
        _maskValue = (byte)
            MathF.Round(HslMath.Luma601(paint.R / 255f, paint.G / 255f, paint.B / 255f) * 255f);
    }

    private BrushStrokeHandler(
        DocumentRevision baseline,
        BrushStrokeDescriptor descriptor,
        MaskSurface quickMask,
        IDabApplier applier,
        IDisposable? ownedCompositor
    )
    {
        _ownedCompositor = ownedCompositor;
        _baseline = baseline;
        _descriptor = descriptor;
        _target = null;
        _surface = quickMask.Surface;
        _surfaceOffset = default; // the selection is canvas-anchored by contract
        _isMask = true;
        _isSelectionMask = true;
        _applier = applier;
        _builder = new StrokeBuilder(descriptor.Brush);
        _color = descriptor.Foreground;
        // v0.34 D94: here the eraser removes the overlay a person sees, so it paints white, where on a layer
        // mask it paints black. PaintComposite.MaskTile reads only this value, never the applier's mode.
        var paint = descriptor.Foreground;
        _maskValue =
            applier.Mode == PaintCompositeMode.EraseAlpha
                ? (byte)255
                : (byte)
                    MathF.Round(
                        HslMath.Luma601(paint.R / 255f, paint.G / 255f, paint.B / 255f) * 255f
                    );
    }

    public DocumentRevision Fold(CommandContext ctx, TileSurface committed)
    {
        if (_isSelectionMask)
        {
            // Re-checked under the write gate, as the layer-mask fold re-checks its mask: an exit that landed
            // while this stroke was in flight must not be undone by the stroke's commit.
            var prior = ctx.Revision.Selection;
            var quickMask =
                prior.QuickMask
                ?? throw new InvalidSelectionOperationException(
                    SelectionErrorReason.NotInQuickMask,
                    QuickMaskMessages.TurnedOffMidStroke
                );
            return ctx.With(
                selection: prior with
                {
                    QuickMask = quickMask with { Mask = MaskSurface.FromSurface(committed) },
                }
            );
        }

        var target = _target!;
        var node =
            ctx.Revision.FindLayer(target.Id)
            ?? throw new InvalidLayerOperationException(
                LayerOperationError.UnknownLayer,
                $"No layer {target.Id.Value}."
            );
        return ctx.With(
            root: TreeOps.Replace(ctx.Revision.Root, node.Id, FoldNode(ctx, node, committed))
        );
    }

    private LayerNode FoldNode(CommandContext ctx, LayerNode node, TileSurface committed)
    {
        if (!_isMask)
        {
            var raster = (RasterLayer)node;
            return raster.WithSurface(committed, raster.Offset);
        }

        // Re-check under the write gate. The mask was resolved from the PINNED begin revision; a
        // concurrent DeleteLayerMaskCommand between begin and commit would otherwise see this fold
        // resurrect a mask the user deleted.
        if (node.Mask is null)
            throw new InvalidLayerOperationException(
                LayerOperationError.MaskStateInvalid,
                $"The mask on {node.Name} was removed while the stroke was in progress."
            );

        return node.WithCommon(
            node.Common with
            {
                Mask = node.Mask.With(surface: MaskSurface.FromSurface(committed)),
                ContentVersion = ctx.NextContentVersion(),
            }
        );
    }

    // Validation runs here, at BeginBrushStroke, BEFORE the session pins the baseline or mutates
    // anything (doc 05 §Error handling): a locked or non-raster target throws before any state changes.
    public static BrushStrokeHandler Create(
        DocumentRevision baseline,
        CompositeSampler composite,
        BrushStrokeDescriptor descriptor,
        IDisposable? ownedCompositor = null
    )
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        if (descriptor.Target.Kind == PaintTargetKind.AlphaChannel)
            // Still a validated seam (doc 05 §Targets): the alpha-channel target lands with FR-DOC-17.
            throw new NotSupportedException(
                $"Paint target {descriptor.Target.Kind} is not implemented in v1; only LayerPixels, LayerMask and SelectionMask are supported (doc 05 §Targets)."
            );

        if (descriptor.Target.Kind == PaintTargetKind.SelectionMask)
            return CreateSelectionMaskHandler(baseline, descriptor, ownedCompositor);

        if (descriptor.Target.Kind == PaintTargetKind.LayerMask)
            return CreateMaskHandler(baseline, descriptor, ownedCompositor);

        var layerId =
            descriptor.Target.Layer
            ?? throw new InvalidLayerOperationException(
                LayerOperationError.UnknownLayer,
                "A LayerPixels paint target requires a layer."
            );
        var node = baseline.FindLayer(layerId);
        if (node is null)
            throw new InvalidLayerOperationException(
                LayerOperationError.UnknownLayer,
                $"No layer {layerId.Value}."
            );
        if (node is not RasterLayer raster)
            throw new InvalidLayerOperationException(
                LayerOperationError.RasterizeUnsupported,
                $"Layer {node.Name} is not a raster layer; paint pixel targets require a rasterizable layer."
            );

        bool eraseToBackground = false;
        switch (descriptor.Tool)
        {
            case BrushToolKind.Brush:
            case BrushToolKind.Pencil:
                RequireUnlocked(raster, LayerLocks.Pixels);
                break;
            case BrushToolKind.Eraser:
                // The image-pixel lock forbids any pixel edit, erasing included. The transparency lock
                // is a deliberate carve-out (doc 05 open issue 2): rather than reject, the eraser paints
                // the background color, so it is not a LayerLockedException here.
                RequireUnlocked(raster, LayerLocks.Pixels);
                eraseToBackground = (raster.Locks & LayerLocks.Transparency) != 0;
                break;
            case BrushToolKind.CloneStamp:
            case BrushToolKind.HealingBrush:
                RequireUnlocked(raster, LayerLocks.Pixels);
                if (descriptor.CloneOptions is null)
                    throw new ArgumentException(
                        "BrushStrokeDescriptor.CloneOptions is required for the CloneStamp and HealingBrush tools.",
                        nameof(descriptor)
                    );
                // A named clone source must resolve to a raster layer in THIS begin revision, same as
                // the target-layer check above: a deleted or non-raster SourceLayer must error, not
                // silently fall through to cloning the whole composite (CloneApplier's null-source
                // dispatch would otherwise treat "unresolvable" the same as "deliberately unset").
                if (descriptor.CloneOptions.SourceLayer is { } sourceLayerId)
                {
                    var sourceNode = baseline.FindLayer(sourceLayerId);
                    if (sourceNode is null)
                        throw new InvalidLayerOperationException(
                            LayerOperationError.UnknownLayer,
                            $"No layer {sourceLayerId.Value}."
                        );
                    if (sourceNode is not RasterLayer)
                        throw new InvalidLayerOperationException(
                            LayerOperationError.RasterizeUnsupported,
                            $"Layer {sourceNode.Name} is not a raster layer; clone source requires a rasterizable layer."
                        );
                }
                break;
            default:
                throw new NotSupportedException(
                    $"Tool {descriptor.Tool} is not implemented (brush, pencil, eraser, clone stamp and healing brush only)."
                );
        }

        IDabApplier applier = descriptor.Tool switch
        {
            BrushToolKind.Brush => new PaintApplier(),
            BrushToolKind.Pencil => new PencilApplier(),
            BrushToolKind.CloneStamp or BrushToolKind.HealingBrush => new CloneApplier(
                baseline,
                composite,
                composite.TakeStamp(),
                descriptor.CloneOptions!,
                raster.Offset,
                raster.Surface.Format
            ),
            _ => new EraseApplier(eraseToBackground),
        };
        return new BrushStrokeHandler(baseline, descriptor, raster, applier, ownedCompositor);
    }

    // A mask stroke resolves the mask on any node type — an adjustment layer's built-in mask is the whole
    // point of this path (FR-DOC-06), and a group can carry one too (doc 02 §Layer masks).
    private static BrushStrokeHandler CreateMaskHandler(
        DocumentRevision baseline,
        BrushStrokeDescriptor descriptor,
        IDisposable? ownedCompositor
    )
    {
        if (descriptor.Tool is BrushToolKind.CloneStamp or BrushToolKind.HealingBrush)
            // doc 05 defines no grayscale meaning for a cloned BGRA sample, and CloneApplier samples
            // colour. Refused rather than guessed at.
            throw new NotSupportedException(
                "The clone stamp and healing brush cannot paint on a mask; use the brush, pencil or eraser."
            );

        var layerId =
            descriptor.Target.Layer
            ?? throw new InvalidLayerOperationException(
                LayerOperationError.UnknownLayer,
                "A LayerMask paint target requires a layer."
            );
        var node =
            baseline.FindLayer(layerId)
            ?? throw new InvalidLayerOperationException(
                LayerOperationError.UnknownLayer,
                $"No layer {layerId.Value}."
            );
        var mask =
            node.Mask
            ?? throw new InvalidLayerOperationException(
                LayerOperationError.MaskStateInvalid,
                $"Layer {node.Name} has no mask to paint on."
            );
        // The pixel and transparency locks govern layer CONTENT; a mask is not content. LayerLocks.All
        // means the layer is locked outright and does bind.
        if ((node.Locks & LayerLocks.All) == LayerLocks.All)
            throw new LayerLockedException(node.Locks, $"Layer {node.Name} is fully locked.");

        IDabApplier applier = descriptor.Tool switch
        {
            BrushToolKind.Brush => new PaintApplier(),
            BrushToolKind.Pencil => new PencilApplier(),
            BrushToolKind.Eraser => new EraseApplier(toBackground: false),
            _ => throw new NotSupportedException(
                $"Tool {descriptor.Tool} is not implemented (brush, pencil and eraser only on masks)."
            ),
        };
        return new BrushStrokeHandler(baseline, descriptor, node, mask, applier, ownedCompositor);
    }

    // FR-SEL-08: the Quick Mask is document state, so Target.Layer is ignored and no layer lock applies
    // (doc 05 §Targets).
    private static BrushStrokeHandler CreateSelectionMaskHandler(
        DocumentRevision baseline,
        BrushStrokeDescriptor descriptor,
        IDisposable? ownedCompositor
    )
    {
        if (descriptor.Tool is BrushToolKind.CloneStamp or BrushToolKind.HealingBrush)
            throw new NotSupportedException(
                "The clone stamp and healing brush cannot paint in Quick Mask; use the brush, pencil or eraser."
            );
        var quickMask =
            baseline.Selection.QuickMask
            ?? throw new InvalidSelectionOperationException(
                SelectionErrorReason.NotInQuickMask,
                QuickMaskMessages.NotOn
            );
        IDabApplier applier = descriptor.Tool switch
        {
            BrushToolKind.Brush => new PaintApplier(),
            BrushToolKind.Pencil => new PencilApplier(),
            BrushToolKind.Eraser => new EraseApplier(toBackground: false),
            _ => throw new NotSupportedException(
                $"Tool {descriptor.Tool} is not implemented (brush, pencil and eraser only in Quick Mask)."
            ),
        };
        return new BrushStrokeHandler(
            baseline,
            descriptor,
            quickMask.Mask,
            applier,
            ownedCompositor
        );
    }

    public void OnUpdate(in InteractiveInputValue input, InteractiveContext ctx)
    {
        if (input.Stroke is not { } point)
            return;
        // Points arrive in document space; dabs, coverage and the clone/heal reads are surface-local.
        // The offset is the pinned baseline's, so a move committed mid-stroke cannot shift the stroke.
        var p = point.DocumentPoint;
        _builder.Add(
            point with
            {
                DocumentPoint = new PointD(p.X - _surfaceOffset.X, p.Y - _surfaceOffset.Y),
            }
        );
        _dabs.Clear();
        _builder.Drain(_dabs);
        StampAll();
    }

    public TileSurface Commit(CommandContext ctx, out TileDeltaSet delta)
    {
        // Drain the pull-string stabilizer to the final input point and emit the held-back spline segment
        // (doc 05 §Stabilization, mouse-up). What this stamps is the tail no preview has shown.
        _dabs.Clear();
        _builder.Finish(_dabs);
        StampAll();
        _tailTiles = _buffers.TakeChanged();

        using var coverage = CoverageForStroke();
        var selection = new SelectionReader(coverage, _baseline.CanvasSize);
        if (_descriptor.Tool == BrushToolKind.HealingBrush)
            Heal(selection);
        using var writer = ctx.OpenWriter(_surface);
        foreach (var tile in _buffers.TouchedTiles)
            // GetTileSpan copy-on-writes the pinned baseline tile, so the span starts as the pre-stroke
            // pixels — never a preview's.
            CompositeTile(writer.GetTileSpan(tile), tile, selection);
        var dirty = DirtyCanvasRect();
        if (!dirty.IsEmpty)
            ctx.MarkDirty(dirty);
        return writer.Complete(out delta);
    }

    private SelectionCoverage CoverageForStroke() =>
        _isSelectionMask
            ? SelectionCoverage.Full(_baseline.CanvasSize)
            : SelectionCoverage.ForRevision(_baseline);

    // The healing brush's previews are the plain clone; the light matching runs once, here.
    private void Heal(SelectionReader selection)
    {
        if (_applier is not CloneApplier clone || clone.StrokeOffset is not { } offset)
            return; // no dab was stamped, so there is nothing to heal
        HealPass.Apply(
            _buffers,
            _surface.Format,
            _surfaceOffset,
            selection,
            new HealReads(
                _baseline,
                clone.Sampler,
                clone.CompositeStamp,
                (RasterLayer)_target!,
                clone.SourceLayer,
                offset
            )
        );
    }

    // The one composite of a touched tile: its span already holds the BASELINE pixels, and the stroke's
    // whole accumulated coverage is applied once. Commit and every preview go through here, so a preview
    // can differ from its commit only where coverage the preview had not seen yet lands — and, for the
    // healing brush, inside the healed region, which HealPass corrects at commit only.
    private void CompositeTile(Span<byte> span, TileIndex tile, SelectionReader selection)
    {
        var cov = _buffers.Tile(tile);
        float opacity = _descriptor.Brush.Opacity;
        if (_isMask)
        {
            PaintComposite.MaskTile(
                span,
                cov,
                _maskValue,
                opacity,
                tile,
                _surfaceOffset,
                selection
            );
            return;
        }
        // An Alpha8 mask surface has no 16-bit variant, so this is only meaningful here.
        bool is16 = _surface.Format.Depth == PixelDepth.Unorm16;
        PaintComposite.Tile(
            span,
            cov,
            _applier.Mode,
            opacity,
            _color,
            is16,
            tile,
            _surfaceOffset,
            selection,
            _buffers.ContentTile(tile)
        );
    }

    public bool HasPendingPreview => _buffers.HasChangedSincePreview;

    internal IReadOnlyList<TileIndex> TailTilesForTests => _tailTiles;

    // Interactive lane only — the drain job that stamps — so StrokeBuffers is never read while written.
    public DocumentCommand? BuildPreviewCommand(TileStore store)
    {
        var changed = _buffers.TakeChanged();
        if (changed.Length == 0)
            return null;
        TileSurface next;
        using (var coverage = CoverageForStroke())
        using (var writer = new SurfaceWriter(_preview ?? _surface, store))
        {
            var selection = new SelectionReader(coverage, _baseline.CanvasSize);
            foreach (var tile in changed)
            {
                var span = writer.GetTileSpan(tile);
                SeedFromBaseline(tile, span, store); // never from the previous preview: that compounds
                CompositeTile(span, tile, selection);
            }
            next = writer.Complete(out var delta);
            // This handler's own reference, taken before the writer's rent is dropped, so no tile is
            // briefly unowned; a preview's pre-images never enter history.
            next.AddRefAll();
            delta.ReleaseAfters();
            delta.Dispose();
        }
        var previous = _preview;
        _preview = next;
        previous?.ReleaseAll(); // only now: `next` holds every tile the two share
        return new StrokePreviewCommand(this, next, CanvasRectOf(changed));
    }

    private void SeedFromBaseline(TileIndex tile, Span<byte> span, TileStore store)
    {
        var baseRef = _surface.GetRef(tile);
        if (baseRef.Kind == TileRefKind.Buffer)
        {
            using var src = store.Pool.Lease(baseRef.BufferHandle);
            src.Pixels.CopyTo(span);
        }
        else
        {
            TileSurface.FillUniform(span, _surface.Format, baseRef.ResolveUniform(store.Interns));
        }
    }

    private RectI CanvasRectOf(TileIndex[] tiles)
    {
        const int T = TileFormat.TileSize;
        RectI union = default;
        foreach (var t in tiles)
        {
            var r = new RectI(t.X * T + _surfaceOffset.X, t.Y * T + _surfaceOffset.Y, T, T);
            union = union.IsEmpty ? r : RectI.Union(union, r);
        }
        return RectI.Intersect(
            union,
            new RectI(0, 0, _baseline.CanvasSize.Width, _baseline.CanvasSize.Height)
        );
    }

    public void Dispose()
    {
        _preview?.ReleaseAll();
        _preview = null;
        _ownedCompositor?.Dispose();
    }

    private void StampAll()
    {
        var surface = _surface.Size;
        foreach (var dab in _dabs)
            _applier.Stamp(dab, _buffers, surface);
    }

    private RectI DirtyCanvasRect()
    {
        var d = _buffers.DirtyRect;
        return d.IsEmpty
            ? default
            : new RectI(d.X + _surfaceOffset.X, d.Y + _surfaceOffset.Y, d.Width, d.Height);
    }

    private static void RequireUnlocked(RasterLayer raster, LayerLocks need)
    {
        if ((raster.Locks & need) != 0)
            throw new LayerLockedException(
                raster.Locks,
                $"Layer {raster.Name} is locked for {need}."
            );
    }
}

// Folds a prebuilt preview surface into the stroke's target. It runs only through
// Document.PreviewInteractiveAsync, so the revision it returns is volatile: shown, never recorded.
internal sealed class StrokePreviewCommand(
    BrushStrokeHandler handler,
    TileSurface preview,
    RectI dirty
) : DocumentCommand
{
    public override string DisplayName => "Stroke Preview";

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        var revision = handler.Fold(ctx, preview);
        if (!dirty.IsEmpty)
            ctx.MarkDirty(dirty);
        return revision;
    }
}

// Per-pixel selection sampler over the S2 SelectionCoverage contract (doc 04 §Coverage contract). None
// tiles skip entirely (0), Full tiles skip the mask read (255); only a Partial canvas tile is leased
// and materialized, cached so a run of pixels within one tile reads it once.
internal sealed class SelectionReader
{
    private readonly SelectionCoverage _coverage;
    private readonly int _canvasWidth,
        _canvasHeight;
    private TileIndex _cached = new(int.MinValue, int.MinValue);
    private TileCoverageKind _kind;
    private byte[]? _data;

    public SelectionReader(SelectionCoverage coverage, SizeI canvas)
    {
        _coverage = coverage;
        _canvasWidth = canvas.Width;
        _canvasHeight = canvas.Height;
    }

    public byte At(int canvasX, int canvasY)
    {
        if (_coverage.IsFullEverywhere)
            return 255;
        if ((uint)canvasX >= (uint)_canvasWidth || (uint)canvasY >= (uint)_canvasHeight)
            return 0; // outside the canvas is outside a canvas-bound selection
        var tile = new TileIndex(canvasX >> 8, canvasY >> 8);
        if (tile != _cached)
            Load(tile);
        return _kind switch
        {
            TileCoverageKind.None => 0,
            TileCoverageKind.Full => 255,
            _ => _data![((canvasY & 255) << 8) | (canvasX & 255)],
        };
    }

    private void Load(TileIndex tile)
    {
        _cached = tile;
        _kind = _coverage.Classify(tile);
        if (_kind != TileCoverageKind.Partial)
            return;
        using var lease = _coverage.ReadTile(tile);
        _data ??= new byte[TileFormat.Alpha8.BytesPerTile];
        lease.Pixels.CopyTo(_data);
    }
}

// Resolves the accumulated coverage of one layer-local tile against the pinned baseline pixels the tile
// span already holds (doc 05 §Composite rule). The math is pure integer/fixed-point end to end so a
// render is bit-identical across the Debug and Release JIT (a float source-over rounds AA-edge pixels
// differently per config, which silently breaks the self-basis goldens). The fully-selected result R is
// computed at target depth, then the selection lerp `written = O + (R−O)·c` is applied with
// CoverageMath.Apply, byte-exact against the doc-04 coverage contract (a uniform-c selection equals
// painting at proportional opacity). Alpha is carried at Unorm16 (W) precision; ea = Opacity·C is a
// Unorm16 fixed-point weight the composite consumes.
internal static class PaintComposite
{
    private const int W = 65535; // Unorm16 unit; the alpha/coverage fixed-point scale

    public static void Tile(
        Span<byte> dst,
        ushort[] coverage,
        PaintCompositeMode mode,
        float opacity,
        ColorRgba color,
        bool is16,
        TileIndex tile,
        PointI offset,
        SelectionReader selection,
        byte[]? content = null
    )
    {
        var dst16 = is16 ? MemoryMarshal.Cast<byte, ushort>(dst) : default;
        // Content-plane view (Clone's per-pixel sampled color), parallel to dst/dst16 above — same
        // "4 slots per pixel" indexing regardless of depth (doc 05 §Dab engine & stroke buffers).
        var content16 =
            is16 && content is not null ? MemoryMarshal.Cast<byte, ushort>(content) : default;
        // Foreground/background at target depth; the 8-bit ColorRgba widens to 16-bit exactly (×257).
        int colB = is16 ? DepthMath.Expand8To16(color.B) : color.B;
        int colG = is16 ? DepthMath.Expand8To16(color.G) : color.G;
        int colR = is16 ? DepthMath.Expand8To16(color.R) : color.R;
        int opq = (int)MathF.Round(opacity * W); // Opacity as a Unorm16 weight, once per tile
        int baseX = (tile.X << 8) + offset.X;
        int baseY = (tile.Y << 8) + offset.Y;

        for (int ly = 0; ly < 256; ly++)
        for (int lx = 0; lx < 256; lx++)
        {
            int cIdx = (ly << 8) | lx;
            int cu = coverage[cIdx];
            if (cu == 0)
                continue;
            byte sel = selection.At(baseX + lx, baseY + ly);
            if (sel == 0)
                continue;

            int p = cIdx * 4;
            int preB = is16 ? dst16[p] : dst[p];
            int preG = is16 ? dst16[p + 1] : dst[p + 1];
            int preR = is16 ? dst16[p + 2] : dst[p + 2];
            int preA = is16 ? dst16[p + 3] : dst[p + 3];

            int ea = (int)(((long)opq * cu + 32767) / W); // effective alpha Opacity·C in Unorm16
            int rB,
                rG,
                rR,
                rA;
            switch (mode)
            {
                case PaintCompositeMode.EraseAlpha:
                    rB = preB;
                    rG = preG;
                    rR = preR;
                    rA = (int)(((long)preA * (W - ea) + W / 2) / W); // out.α = pre.α·(1 − Opacity·C)
                    break;
                case PaintCompositeMode.EraseBackground:
                    // Transparency locked: paint the background color, alpha preserved (doc 05 issue 2).
                    rB = LerpToward(preB, colB, ea);
                    rG = LerpToward(preG, colG, ea);
                    rR = LerpToward(preR, colR, ea);
                    rA = preA;
                    break;
                case PaintCompositeMode.CloneColor:
                {
                    int cb = 0,
                        cg = 0,
                        cr = 0,
                        ca = 0;
                    if (content is not null)
                    {
                        if (is16)
                        {
                            cb = content16[p];
                            cg = content16[p + 1];
                            cr = content16[p + 2];
                            ca = content16[p + 3];
                        }
                        else
                        {
                            cb = content[p];
                            cg = content[p + 1];
                            cr = content[p + 2];
                            ca = content[p + 3];
                        }
                    }
                    OverContent(
                        ea,
                        cb,
                        cg,
                        cr,
                        ca,
                        preB,
                        preG,
                        preR,
                        preA,
                        is16,
                        out rB,
                        out rG,
                        out rR,
                        out rA
                    );
                    break;
                }
                default: // PaintColor: straight-alpha over of the opaque foreground (Normal-mode over)
                    Over(
                        ea,
                        colB,
                        colG,
                        colR,
                        preB,
                        preG,
                        preR,
                        preA,
                        is16,
                        out rB,
                        out rG,
                        out rR,
                        out rA
                    );
                    break;
            }

            int wB = sel == 255 ? rB : CoverageMath.Apply(preB, rB, sel);
            int wG = sel == 255 ? rG : CoverageMath.Apply(preG, rG, sel);
            int wR = sel == 255 ? rR : CoverageMath.Apply(preR, rR, sel);
            int wA = sel == 255 ? rA : CoverageMath.Apply(preA, rA, sel);

            if (is16)
            {
                dst16[p] = (ushort)wB;
                dst16[p + 1] = (ushort)wG;
                dst16[p + 2] = (ushort)wR;
                dst16[p + 3] = (ushort)wA;
            }
            else
            {
                dst[p] = (byte)wB;
                dst[p + 1] = (byte)wG;
                dst[p + 2] = (byte)wR;
                dst[p + 3] = (byte)wA;
            }
        }
    }

    // The Alpha8 sibling of Tile (doc 05 §Targets: "Mask/channel/selection-mask targets use the Alpha8
    // tile format and grayscale paint values"). One slot per pixel rather than four, and a single lerp
    // rather than a straight-alpha over — a mask has no alpha channel to composite against, so
    // `out = pre + (value - pre)·Opacity·C·Sel` is the whole rule. The math is integer/fixed-point for
    // the same reason Tile's is: a float lerp rounds differently across the Debug and Release JIT and
    // would break the self-basis goldens.
    public static void MaskTile(
        Span<byte> dst,
        ushort[] coverage,
        byte value,
        float opacity,
        TileIndex tile,
        PointI offset,
        SelectionReader selection
    )
    {
        int opq = (int)MathF.Round(opacity * W);
        int baseX = (tile.X << 8) + offset.X;
        int baseY = (tile.Y << 8) + offset.Y;

        for (int ly = 0; ly < 256; ly++)
        for (int lx = 0; lx < 256; lx++)
        {
            int cIdx = (ly << 8) | lx;
            int cu = coverage[cIdx];
            if (cu == 0)
                continue;
            byte sel = selection.At(baseX + lx, baseY + ly);
            if (sel == 0)
                continue;

            int pre = dst[cIdx];
            int ea = (int)(((long)opq * cu + 32767) / W); // Opacity·C as a Unorm16 weight
            int r = LerpToward(pre, value, ea);
            dst[cIdx] = (byte)(sel == 255 ? r : CoverageMath.Apply(pre, r, sel));
        }
    }

    // Straight-alpha "over" of an opaque foreground with effective alpha `ea` (Unorm16) onto a backdrop
    // (BlendMath Normal-mode semantics, integer): outA = ea + preA·(1−ea); outC = (ea·fg + (1−ea)·preA·pre)/outA.
    // Internal rather than private: RasterFill shares this exact arithmetic so a fill and a brush
    // stroke can never disagree about what "over" means at a soft edge.
    internal static void Over(
        int ea,
        int fgB,
        int fgG,
        int fgR,
        int preB,
        int preG,
        int preR,
        int preA,
        bool is16,
        out int outB,
        out int outG,
        out int outR,
        out int outA
    )
    {
        int pA = is16 ? preA : preA * 257; // preA in Unorm16
        int pAeff = (int)(((long)pA * (W - ea) + W / 2) / W); // preA·(1−ea)
        int outAW = ea + pAeff;
        if (outAW <= 0)
        {
            outB = preB;
            outG = preG;
            outR = preR;
            outA = is16 ? 0 : 0;
            return;
        }
        outB = (int)(((long)ea * fgB + (long)pAeff * preB + outAW / 2) / outAW);
        outG = (int)(((long)ea * fgG + (long)pAeff * preG + outAW / 2) / outAW);
        outR = (int)(((long)ea * fgR + (long)pAeff * preR + outAW / 2) / outAW);
        outA = is16 ? outAW : (outAW * 255 + W / 2) / W;
    }

    // Over() generalized to a per-pixel content color that carries its own straight alpha `contentA`
    // (P3 clone stamp), rather than assuming an always-opaque foreground. The new contribution's weight
    // is ea·contentA (the stamp's coverage AND the sampled source pixel both have to let paint through),
    // while the backdrop still decays by the stamp's own (1−ea) regardless of contentA — so this is a
    // strict generalization, not a different rule: contentA = max (opaque source) reduces algebraically
    // to Over() above (eaSrc = ea, pAeff unchanged), and contentA = 0 (fully transparent source) reduces
    // to EraseAlpha's out.α = pre.α·(1−ea) with RGB untouched — cloning transparent source pixels erases
    // the destination toward transparency at the stroke's opacity, matching Photoshop's clone stamp over
    // a layer's transparent regions (doc 05; this is the deliberate transparent-source semantics, not the
    // "no visible change" a naive contentA-scaled-only reading would produce).
    private static void OverContent(
        int ea,
        int contentB,
        int contentG,
        int contentR,
        int contentA,
        int preB,
        int preG,
        int preR,
        int preA,
        bool is16,
        out int outB,
        out int outG,
        out int outR,
        out int outA
    )
    {
        int pA = is16 ? preA : preA * 257; // preA in Unorm16
        int cA = is16 ? contentA : contentA * 257; // contentA in Unorm16
        int eaSrc = (int)(((long)ea * cA + W / 2) / W); // ea·contentA — the new contribution's weight
        int pAeff = (int)(((long)pA * (W - ea) + W / 2) / W); // preA·(1−ea) — decays regardless of contentA
        int outAW = eaSrc + pAeff;
        if (outAW <= 0)
        {
            outB = preB;
            outG = preG;
            outR = preR;
            outA = 0;
            return;
        }
        outB = (int)(((long)eaSrc * contentB + (long)pAeff * preB + outAW / 2) / outAW);
        outG = (int)(((long)eaSrc * contentG + (long)pAeff * preG + outAW / 2) / outAW);
        outR = (int)(((long)eaSrc * contentR + (long)pAeff * preR + outAW / 2) / outAW);
        outA = is16 ? outAW : (outAW * 255 + W / 2) / W;
    }

    // pre + (target − pre)·ea/W with symmetric rounding (used by erase-to-background).
    private static int LerpToward(int pre, int target, int ea)
    {
        long d = (long)(target - pre) * ea;
        int r = d >= 0 ? (int)((d + W / 2) / W) : -(int)((-d + W / 2) / W);
        return pre + r;
    }
}
