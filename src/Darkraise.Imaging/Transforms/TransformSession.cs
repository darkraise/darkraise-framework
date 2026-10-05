using System.Collections.Immutable;
using Darkraise.Imaging.Compositing;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Transforms;

// The map family a Free-Transform session realizes (doc 08 §Free Transform pipeline). Affine drives from a
// latest-wins matrix; Homography (Distort & Perspective, X9) drives from four destination corners, solving a
// 4-point homography per Update. Both commit through the one PerTypeTransform path for a Layers target.
public enum TransformKind : byte
{
    Affine,
    Homography,
}

// What a transform gesture acts on (doc 08 §Public API sketch). Layers transforms whole layer subtrees
// (groups recurse); SelectionPixels floats the active selection's pixels off one raster source and
// transforms the float, leaving the rest of the layer put.
public abstract record TransformTarget
{
    private protected TransformTarget() { }

    public static TransformTarget Layers(ImmutableArray<LayerId> ids) => new LayersTarget(ids);

    public static TransformTarget SelectionPixels(LayerId sourceLayer) =>
        new SelectionPixelsTarget(sourceLayer);
}

internal sealed record LayersTarget(ImmutableArray<LayerId> Ids) : TransformTarget;

internal sealed record SelectionPixelsTarget(LayerId SourceLayer) : TransformTarget;

// Free-Transform descriptor (doc 08 §Free Transform pipeline, FR-XFRM-05). A standalone record rather than
// a subtype of the InteractiveDescriptor value struct (a readonly record struct can't be a base); the
// Interactive property supplies the latest-wins coalescing metadata the session machinery consumes.
public sealed record TransformDescriptor
{
    public required TransformTarget Target { get; init; }
    public TransformKind Kind { get; init; } // default Affine
    public ResampleFilter CommitFilter { get; init; } = ResampleFilter.Bicubic;

    /// <summary>
    /// The pyramid level the canvas is drawing at when the gesture starts. The session builds the target's
    /// tiles at that level in the background so the first drag does not pay for it; 0 builds nothing.
    /// </summary>
    public int PreviewLevelHint { get; init; }

    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Performance",
        "CA1822:Mark members as static",
        Justification = "Part of the TransformDescriptor instance surface (doc 08 §Public API sketch)."
    )]
    public InteractiveDescriptor Interactive =>
        new("Free Transform", InteractiveCoalescing.LatestWins);
}

/// <summary>A live Free Transform, Distort or Perspective gesture.</summary>
public interface ITransformSession : IInteractiveSession
{
    /// <summary>
    /// Whether this gesture may become a perspective one. False for a floating selection, and for any target
    /// holding content that composes only affine maps (text, shapes, placed layers).
    /// </summary>
    bool SupportsPerspective { get; }

    /// <summary>The background build of the target's tiles at the hinted level; complete when there is none.</summary>
    Task WarmUp { get; }
}

// Resolves and validates the transform at begin: targets, locks and transformability are checked before any
// mutation (doc 08 §Error handling), and a selection-pixels gesture pre-lifts its float and builds its cut
// once. It owns the gesture's level tile cache, which every preview revision also holds.
internal sealed class TransformHandler : IDisposable
{
    private const double SingularEpsilon = 1e-12;

    private readonly ImmutableArray<LayerId> _targets;
    private readonly FloatingPixels? _float;
    private readonly RectD _sourceBounds;
    private readonly ResampleFilter _commitFilter;
    private readonly ImmutableHashSet<LayerId> _mappedIds;
    private readonly ImmutableArray<TileSurface> _warmSurfaces;
    private readonly int _effectsOutset;
    private readonly LevelTileCache _cache;

    private TransformHandler(
        TransformKind kind,
        ImmutableArray<LayerId> targets,
        FloatingPixels? floatPixels,
        RectD sourceBounds,
        ResampleFilter commitFilter,
        ImmutableHashSet<LayerId> mappedIds,
        ImmutableArray<TileSurface> warmSurfaces,
        int effectsOutset,
        bool supportsPerspective,
        LevelTileCache cache
    )
    {
        Kind = kind;
        _targets = targets;
        _float = floatPixels;
        _sourceBounds = sourceBounds;
        _commitFilter = commitFilter;
        _mappedIds = mappedIds;
        _warmSurfaces = warmSurfaces;
        _effectsOutset = effectsOutset;
        SupportsPerspective = supportsPerspective;
        _cache = cache;
    }

    internal TransformKind Kind { get; }

    internal bool SupportsPerspective { get; }

    internal static bool IsInvertible(in Matrix3x2D matrix) =>
        Math.Abs(matrix.Determinant) >= SingularEpsilon;

    // A homography resamples raster pixels; text, shapes and placed content refuse it through their own
    // transform adapter, and a group can take it only if every descendant can.
    internal static bool SupportsHomography(LayerNode node) =>
        node switch
        {
            RasterLayer => true,
            GroupLayer g => g.Children.All(SupportsHomography),
            _ => false,
        };

    internal static bool SupportsPerspectiveFor(
        DocumentRevision revision,
        TransformTarget target
    ) =>
        target is LayersTarget lt
        && !lt.Ids.IsDefaultOrEmpty
        && lt.Ids.All(id => revision.FindLayer(id) is { } node && SupportsHomography(node));

    public static TransformHandler Create(
        DocumentRevision baseline,
        TransformDescriptor desc,
        TileStore store
    )
    {
        ArgumentNullException.ThrowIfNull(desc.Target);

        switch (desc.Target)
        {
            case LayersTarget lt:
            {
                if (lt.Ids.IsDefaultOrEmpty)
                    throw new InvalidTransformException(
                        TransformErrorReason.EmptyTarget,
                        "Free Transform requires at least one target layer."
                    );
                var mapped = ImmutableHashSet.CreateBuilder<LayerId>();
                var surfaces = ImmutableArray.CreateBuilder<TileSurface>();
                int outset = 0;
                bool perspective = true;
                foreach (var id in lt.Ids)
                {
                    if (id == LayerId.Root)
                        throw new InvalidLayerOperationException(
                            LayerOperationError.ModifyRoot,
                            "cannot transform the root"
                        );
                    var node =
                        baseline.FindLayer(id)
                        ?? throw new InvalidLayerOperationException(
                            LayerOperationError.UnknownLayer,
                            $"No layer {id.Value}."
                        );
                    ValidateSubtree(node);
                    Collect(node, mapped, surfaces, ref outset);
                    perspective &= SupportsHomography(node);
                }
                if (desc.Kind == TransformKind.Homography && !perspective)
                    throw new InvalidTransformException(
                        TransformErrorReason.TargetNotTransformable,
                        "Distort and Perspective work on raster layers and groups of them; rasterize this layer first."
                    );
                var bounds = TransformGeometry.GetContentBounds(baseline, lt.Ids);
                return new TransformHandler(
                    desc.Kind,
                    lt.Ids,
                    null,
                    bounds,
                    desc.CommitFilter,
                    mapped.ToImmutable(),
                    surfaces.ToImmutable(),
                    outset,
                    perspective,
                    new LevelTileCache(store)
                );
            }
            case SelectionPixelsTarget spt:
            {
                // Perspective distortion of a floating selection is not modelled yet (the float cut/merge
                // and coverage-follow are affine-only); reject at begin with a typed rejection the app turns
                // into a rasterize prompt, rather than deep inside commit. Layer-target perspective is live.
                if (desc.Kind == TransformKind.Homography)
                    throw new InvalidTransformException(
                        TransformErrorReason.TargetNotTransformable,
                        "Perspective transforms of a floating selection are not supported; transform the "
                            + "whole layer, or rasterize the selection first."
                    );
                var active = baseline.Selection.Active;
                if (!active.IsActive)
                    throw new InvalidTransformException(
                        TransformErrorReason.EmptyTarget,
                        "Transforming selection pixels requires an active selection."
                    );
                if (baseline.FindLayer(spt.SourceLayer) is not RasterLayer src)
                    throw new InvalidLayerOperationException(
                        LayerOperationError.RasterizeUnsupported,
                        "Transforming selection pixels requires a raster source layer."
                    );
                if ((src.Locks & LayerLocks.Pixels) != 0)
                    throw new LayerLockedException(
                        src.Locks,
                        $"Layer {src.Name} is locked for Pixels."
                    );
                var floatPixels = FloatingPixels.Lift(baseline, spt.SourceLayer, store);
                try
                {
                    floatPixels.BuildCut(baseline, store);
                }
                catch
                {
                    floatPixels.Dispose();
                    throw;
                }
                var b = active.Bounds;
                return new TransformHandler(
                    desc.Kind,
                    default,
                    floatPixels,
                    new RectD(b.X, b.Y, b.Width, b.Height),
                    desc.CommitFilter,
                    ImmutableHashSet<LayerId>.Empty,
                    ImmutableArray.Create(floatPixels.Pixels, floatPixels.Cut!, src.Surface),
                    Effects.LayerEffectRenderer.MeasureOutset(src.Effects, 1.0),
                    false,
                    new LevelTileCache(store)
                );
            }
            default:
                throw new InvalidTransformException(
                    TransformErrorReason.TargetNotTransformable,
                    "Unknown transform target."
                );
        }
    }

    // Every node the gesture moves, the raster surfaces worth warming, and the widest effect halo among them.
    private static void Collect(
        LayerNode node,
        ImmutableHashSet<LayerId>.Builder mapped,
        ImmutableArray<TileSurface>.Builder surfaces,
        ref int outset
    )
    {
        mapped.Add(node.Id);
        outset = Math.Max(outset, Effects.LayerEffectRenderer.MeasureOutset(node.Effects, 1.0));
        if (node is RasterLayer r)
            surfaces.Add(r.Surface);
        if (node is GroupLayer g)
            foreach (var child in g.Children)
                Collect(child, mapped, surfaces, ref outset);
    }

    // Solve the 4-point homography carrying the pinned source content quad (the content-bounds corners) onto
    // the destination corners of the current gesture. Degeneracy throws InvalidTransformException
    // (DegenerateQuad); the session catches it and drops the Update silently.
    internal Homography SolveHomography(in QuadD destCorners)
    {
        double x0 = _sourceBounds.X,
            y0 = _sourceBounds.Y,
            x1 = _sourceBounds.X + _sourceBounds.Width,
            y1 = _sourceBounds.Y + _sourceBounds.Height;
        var sourceQuad = new QuadD(
            new PointD(x0, y0),
            new PointD(x1, y0),
            new PointD(x1, y1),
            new PointD(x0, y1)
        );
        return TransformGeometry.SolveHomography(sourceQuad, destCorners);
    }

    // A null homography (no valid quad was ever set) yields a command that fails typed at Apply, so the
    // commit surfaces a failed CommandResult rather than throwing (doc 08 §Distort & Perspective).
    public DocumentCommand BuildHomographyCommand(Homography? homography) =>
        new LayerHomographyTransformCommand(_targets, homography, _commitFilter);

    // A full transform resamples pixels AND relocates the layer, so BOTH the Pixels and Position locks
    // forbid it (doc 02 §Locks; doc 08 lock-enforcement matrix). A group's descendants are all resampled by
    // the same map, so a locked or untransformable descendant faults the whole gesture at begin.
    private static void ValidateSubtree(LayerNode node)
    {
        if ((node.Locks & (LayerLocks.Position | LayerLocks.Pixels)) != 0)
            throw new LayerLockedException(
                node.Locks,
                $"Layer {node.Name} is locked against transform (Position/Pixels)."
            );
        switch (node)
        {
            case RasterLayer:
                break;
            case GroupLayer g:
                foreach (var child in g.Children)
                    ValidateSubtree(child);
                break;
            default:
                if (!PerTypeTransform.IsTransformable(node))
                    throw new InvalidTransformException(
                        TransformErrorReason.TargetNotTransformable,
                        $"Layer {node.Name} carries content that cannot be transformed without "
                            + "rasterizing; the app offers a rasterize."
                    );
                break;
        }
    }

    public DocumentCommand BuildCommand(in Matrix3x2D matrix) =>
        _float is { } f
            ? new FloatTransformCommand(f, matrix, _commitFilter)
            : new LayerTransformCommand(_targets, matrix, _commitFilter);

    internal TransformPreview CreatePreview(SizeI canvas, in PreviewMap map) =>
        _float is { } f
            ? TransformPreview.ForFloat(canvas, f, _effectsOutset, map, _cache)
            : TransformPreview.ForLayers(
                canvas,
                _mappedIds,
                _sourceBounds,
                _effectsOutset,
                map,
                _cache
            );

    /// <summary>Builds every tile of the target's surfaces at <paramref name="level"/>, stopping on cancel.</summary>
    internal void WarmUp(int level, CancellationToken ct)
    {
        foreach (var surface in _warmSurfaces)
        {
            var source = LevelSource.Color(surface);
            var extent = new SizeI(
                LevelTileCache.Extent(surface.Size.Width, level),
                LevelTileCache.Extent(surface.Size.Height, level)
            );
            var (tilesX, tilesY) = TileMath.TileCount(extent);
            for (int ty = 0; ty < tilesY; ty++)
            for (int tx = 0; tx < tilesX; tx++)
            {
                ct.ThrowIfCancellationRequested();
                var index = new TileIndex(tx, ty);
                if (!_cache.TryGetUniform(source, level, index, out _))
                    _cache.GetTile(source, level, index, ct).Dispose();
            }
        }
    }

    // Drops only the handler's own references: a preview revision still pinned by a render keeps its own
    // references on the cache and on the float's and cut's tiles, and the last of those frees them.
    public void Dispose()
    {
        _cache.Release();
        _float?.Dispose();
    }
}

// The Free-Transform gesture, driven by InteractiveInput.AffineMatrix and, for Distort and Perspective, by
// InteractiveInput.HomographyCorners. Update is non-blocking and never throws; previews rebuild from the pinned
// baseline (no compounding); commit folds the final map into one undo step.
internal sealed class TransformSession : ITransformSession
{
    private readonly Document _doc;
    private readonly TransformHandler _handler;
    private readonly Lock _gate = new();
    private readonly CancellationTokenSource _warmCancel = new();
    private Matrix3x2D _latestMatrix = Matrix3x2D.Identity;
    private Homography _latestHomography;
    private bool _hasValidHomography;
    private int _kind;
    private int _hasLatest;
    private int _draining;
    private int _terminal;

    // Test seam: replaces the command the commit runs. Null in production.
    internal Func<DocumentCommand, DocumentCommand>? CommitCommandForTests;

    internal TransformSession(Document doc, TransformHandler handler, int previewLevelHint)
    {
        _doc = doc;
        _handler = handler;
        _kind = (int)handler.Kind;
        WarmUp =
            previewLevelHint > 0
                ? Task.Run(() => handler.WarmUp(previewLevelHint, _warmCancel.Token))
                : Task.CompletedTask;
    }

    public bool SupportsPerspective => _handler.SupportsPerspective;

    public Task WarmUp { get; }

    // One-way: an affine gesture becomes a perspective one on its first valid quad and never goes back.
    private TransformKind Kind => (TransformKind)Volatile.Read(ref _kind);

    public void Update(in InteractiveInputValue input)
    {
        if (Volatile.Read(ref _terminal) != 0)
            return;

        if (input.HomographyCorners is { } corners)
        {
            if (Kind == TransformKind.Affine && !_handler.SupportsPerspective)
                return;
            // A crossed or concave quad solves to a map whose horizon tears the picture. The last valid
            // preview stands, exactly as for a collinear quad (doc 08 §Update / X8 convention).
            if (!TransformGeometry.IsConvexQuad(corners))
                return;
            Homography homography;
            try
            {
                homography = _handler.SolveHomography(corners);
            }
            catch (InvalidTransformException)
            {
                return;
            }
            lock (_gate)
            {
                _latestHomography = homography;
                _hasValidHomography = true;
                Volatile.Write(ref _kind, (int)TransformKind.Homography);
            }
            Volatile.Write(ref _hasLatest, 1);
            ScheduleDrain();
            return;
        }

        if (input.AffineMatrix is not { } matrix || Kind == TransformKind.Homography)
            return;
        // Non-invertible matrices are dropped silently; the last valid preview stands (doc 08 §Update).
        if (!TransformHandler.IsInvertible(matrix))
            return;
        lock (_gate)
            _latestMatrix = matrix;
        Volatile.Write(ref _hasLatest, 1);
        ScheduleDrain();
    }

    private TransformPreviewCommand CurrentPreviewCommand()
    {
        PreviewMap map;
        lock (_gate)
            map =
                Kind == TransformKind.Homography
                    ? PreviewMap.Perspective(_latestHomography)
                    : PreviewMap.Affine(_latestMatrix);
        return new TransformPreviewCommand(_handler, map);
    }

    private DocumentCommand CurrentCommitCommand()
    {
        DocumentCommand command;
        if (Kind == TransformKind.Homography)
        {
            Homography? homography;
            lock (_gate)
                homography = _hasValidHomography ? _latestHomography : null;
            command = _handler.BuildHomographyCommand(homography);
        }
        else
        {
            Matrix3x2D matrix;
            lock (_gate)
                matrix = _latestMatrix;
            command = _handler.BuildCommand(matrix);
        }
        return CommitCommandForTests?.Invoke(command) ?? command;
    }

    private void ScheduleDrain()
    {
        if (Interlocked.Exchange(ref _draining, 1) == 1)
            return;
        _ = DrainLoopAsync();
    }

    private async Task DrainLoopAsync()
    {
        try
        {
            while (Interlocked.Exchange(ref _hasLatest, 0) == 1)
            {
                // Update's own _terminal check does not hold the gate, so an input can land after the
                // commit or cancel began. It is consumed rather than left pending, because
                // DrainToQuiescenceAsync waits for _hasLatest to clear, but never published: a preview
                // after the commit started would be an orphan draft over the committed picture.
                if (Volatile.Read(ref _terminal) != 0)
                    continue;
                var preview = CurrentPreviewCommand();
                try
                {
                    await _doc.PreviewInteractiveAsync(preview, CancellationToken.None)
                        .ConfigureAwait(false);
                }
                catch
                {
                    // A preview must never surface (doc 00: Update is non-blocking and never throws);
                    // the last good preview stands and CommitAsync re-validates strictly.
                }
            }
        }
        finally
        {
            Volatile.Write(ref _draining, 0);
            if (Volatile.Read(ref _hasLatest) == 1)
                ScheduleDrain();
        }
    }

    public async Task<CommandResult> CommitAsync(CancellationToken ct = default)
    {
        if (Interlocked.Exchange(ref _terminal, 1) != 0)
            throw new InvalidOperationException("the transform session is already closed");
        bool committing = false;
        try
        {
            await StopWarmUpAsync().ConfigureAwait(false);
            await DrainToQuiescenceAsync(ct).ConfigureAwait(false);
            var command = CurrentCommitCommand();
            committing = true;
            var result = await _doc.CommitInteractiveAsync(command, ct).ConfigureAwait(false);
            // A refused commit republishes the baseline without announcing it, which was harmless while a
            // preview was the baseline's own pixels. A preview is a draft now: drop it and repaint.
            if (!result.Succeeded)
                await _doc.RepaintWholeCanvasAsync().ConfigureAwait(false);
            return result;
        }
        catch
        {
            if (committing)
            {
                await _doc.RepaintWholeCanvasAsync().ConfigureAwait(false);
            }
            else
            {
                // A cancelled wait can leave a preview in flight; it must land before the rollback, or it
                // would publish a draft over the restored baseline from a handler about to be disposed.
                await DrainToQuiescenceAsync(CancellationToken.None).ConfigureAwait(false);
                await _doc.RollbackInteractiveAsync().ConfigureAwait(false);
            }
            throw;
        }
        finally
        {
            _handler.Dispose();
            _warmCancel.Dispose();
        }
    }

    public void Cancel() => CancelAsync().GetAwaiter().GetResult();

    private async Task CancelAsync()
    {
        if (Interlocked.Exchange(ref _terminal, 1) != 0)
            return;
        try
        {
            await StopWarmUpAsync().ConfigureAwait(false);
            await DrainToQuiescenceAsync(CancellationToken.None).ConfigureAwait(false);
            await _doc.RollbackInteractiveAsync().ConfigureAwait(false);
        }
        finally
        {
            _handler.Dispose();
            _warmCancel.Dispose();
        }
    }

    public void Dispose()
    {
        if (Volatile.Read(ref _terminal) != 0)
            return;
        Cancel();
    }

    // The warm-up reads the float and the cut, which the handler frees, so it has to have stopped first.
    private async Task StopWarmUpAsync()
    {
        _warmCancel.Cancel();
        try
        {
            await WarmUp.ConfigureAwait(false);
        }
        catch
        {
            // Best effort: whatever it did not build, the first render builds lazily.
        }
    }

    private async Task DrainToQuiescenceAsync(CancellationToken ct)
    {
        while (Volatile.Read(ref _hasLatest) == 1 || Volatile.Read(ref _draining) == 1)
            await Task.Delay(1, ct).ConfigureAwait(false);
    }
}

// The live preview: the pinned baseline carrying the gesture's map, and a dirty mark over everything the map
// can change. No pixel work happens here; the compositor draws the moved picture from the preview it carries.
internal sealed class TransformPreviewCommand(TransformHandler handler, PreviewMap map)
    : DocumentCommand
{
    public override string DisplayName => "Free Transform";

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        var preview = handler.CreatePreview(ctx.Revision.CanvasSize, map);
        try
        {
            if (!preview.Region.IsEmpty)
                ctx.MarkDirty(preview.Region);
            return ctx.WithTransformPreview(preview);
        }
        finally
        {
            preview.Release(); // the revision holds its own reference
        }
    }
}
