using System.Collections.Immutable;
using System.Runtime.ExceptionServices;
using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Resampling;
using Darkraise.Imaging.Scheduling;
using Darkraise.Imaging.Selections;
using Darkraise.Imaging.Tiles;
using Darkraise.Imaging.Transforms;
using Darkraise.Imaging.Transforms.Commands;

namespace Darkraise.Imaging.Develop;

/// <summary>
/// Bakes the develop pipeline into the document's base layer (spec §3.6): one history entry that
/// writes the parameters into <see cref="DevelopState"/> and re-renders the base layer at level 0 --
/// exactly, never off a pyramid level -- from the pristine source.
/// <para>Run as a preview frame it publishes the parameters and nothing else; see
/// <see cref="CommandContext.IsPreview"/>.</para>
/// </summary>
public sealed class CommitDevelopCommand(DevelopSessionValue value) : DocumentCommand
{
    public CommitDevelopCommand(DevelopParameters parameters)
        : this(new DevelopSessionValue(parameters)) { }

    public override string DisplayName => "Develop";

    public DevelopSessionValue Value { get; } = value;

    public DevelopParameters Parameters => Value.Parameters;

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        Parameters.Validate();
        var state =
            ctx.Revision.Develop
            ?? throw new DevelopSourceUnavailableException(
                "This revision carries no develop state, so there is nothing to develop from. "
                    + "Enter Develop through Document.BeginDevelopAsync, which captures a source."
            );

        // A drag frame composites through DevelopCompositeProvider, which reads the parameters off the
        // revision it is handed and its pixels off the source pyramid. So the only thing a preview has
        // to publish is the parameters, and every other node -- the base layer included -- rides across
        // by reference. Rendering the base layer here would cost a full-resolution develop and a whole
        // cloned surface per frame, which is precisely the cost §3.5's pyramid exists to avoid, and
        // nothing on screen would read the result.
        if (ctx.IsPreview)
        {
            ctx.MarkWholeCanvas();
            if (Value.Crop is not { } pendingCrop)
                return ctx.With(develop: state with { Parameters = Parameters, Preview = Value.Preview });
            var (previewGeometry, previewCanvas, frame) = pendingCrop.Resolve(state, Value.CropMode);
            if (
                !Value.CropMode
                && previewCanvas == ctx.Revision.CanvasSize
                && DevelopCrop.SameMap(previewGeometry, state.Geometry, state.Source.Pixels.Size)
            )
                return ctx.With(develop: state with { Parameters = Parameters, Preview = Value.Preview });
            // A crop-mode square can be larger than the canvas it replaces; its tiles must repaint
            // too, and the baseline restore on cancel covers the same union (Document's restore).
            ctx.MarkDirty(new RectI(0, 0, previewCanvas.Width, previewCanvas.Height));
            return ctx.With(
                canvasSize: previewCanvas,
                develop: state with
                {
                    Parameters = Parameters,
                    Geometry = previewGeometry,
                    PreviewFrame = Value.CropMode ? frame : null,
                    Preview = Value.Preview,
                }
            );
        }

        var sourceSize = state.Source.Pixels.Size;
        if (sourceSize.Width <= 0 || sourceSize.Height <= 0)
            throw new DevelopSourceUnavailableException("This document's develop source has no pixels to develop from.");
        var baseLayer =
            ctx.Revision.FindLayer(state.BaseLayerId) as RasterLayer
            ?? throw new DevelopSourceUnavailableException(
                $"Develop's base layer {state.BaseLayerId.Value} is no longer a raster layer in this "
                    + "document, so there is nowhere to write the developed pixels."
            );
        ctx.EnsureUnlocked(baseLayer, LayerMutationKind.Pixels);

        var source = state.Source.Pixels;
        var target = baseLayer.Surface;
        // The source must still be what this layer can hold, and the layer must still have the shape
        // Develop last left it in. Entry repairs a stale shape by re-capturing (D114), so a refusal here
        // is reachable only by a command run outside a session.
        bool reshaped = state.BaseShape is { } recorded ? DevelopBaseShape.Of(baseLayer) != recorded : target.Size != source.Size;
        if (source.Format != target.Format || target.Format != ctx.Revision.Format || reshaped)
            throw new DevelopSourceUnavailableException(
                "The develop source no longer matches the base layer it was captured from, so it "
                    + "cannot be rendered into that layer. Leave Develop and enter it again to "
                    + "capture a fresh source."
            );

        var geometry = state.Geometry;
        var canvas = ctx.Revision.CanvasSize;
        if (Value.Crop is { } crop)
        {
            var (pending, pendingCanvas, _) = crop.Resolve(state, cropMode: false);
            bool moves = pendingCanvas != canvas || !DevelopCrop.SameMap(pending, state.Geometry, source.Size);
            // Leaving crop mode with Enter snaps a frame moved there to whole pixels, so a commit taken from inside
            // crop mode does the same; a frame nobody moved keeps the edges it was committed with.
            if (moves && Value.CropMode)
            {
                (pending, pendingCanvas, _) = (crop with { Frame = DevelopCrop.SnapInward(crop.Frame) }).Resolve(
                    state,
                    cropMode: false
                );
                moves = pendingCanvas != canvas || !DevelopCrop.SameMap(pending, state.Geometry, source.Size);
            }
            if (moves)
            {
                ctx.EnsureUnlocked(baseLayer, LayerMutationKind.Position);
                geometry = pending;
                canvas = pendingCanvas;
            }
        }
        bool moved = !ReferenceEquals(geometry, state.Geometry);
        var root = ctx.Revision.Root;
        var channels = ctx.Revision.AlphaChannels;
        var selection = ctx.Revision.Selection;
        var guides = ctx.Revision.Guides;
        var slices = ctx.Revision.Slices;
        if (moved)
        {
            var d = geometry.ToDocument(source.Size) * state.Geometry.ToDocument(source.Size).Invert();
            (root, channels, selection, guides, slices) = MoveDocument(ctx, d, canvas, state.BaseLayerId);
            baseLayer = (RasterLayer)TreeOps.Find(root, state.BaseLayerId)!;
        }

        // The camera comes from the SAME state the preview provider was installed from, so a commit
        // bakes the picture that was on screen. A commit that skipped it would write camera-space
        // pixels under a preview that had been neutralised.
        var plan = CompiledDevelopPlan.Compile(
            Parameters,
            target.Format.Depth,
            ctx.Color.TryGetProfile(ctx.Revision.Profile, out var profile) ? profile.RgbToXyz : Matrix3.SRgbToXyz,
            // Through the SAME resolution the preview provider used, not the embedded matrix: a commit
            // bakes what was on screen, and with a profile chosen those two are different pictures.
            camera: DevelopColorSource.For(state.Source, Parameters, state.CameraProfiles)
        );
        var (next, offset, delta) = Bake(ctx, state, plan, baseLayer, geometry, new RectD(0, 0, canvas.Width, canvas.Height));
        ctx.RecordDelta(delta);

        // Develop keeps its pristine capture across commits, so this commit just rewrote the whole
        // base layer from it. If the layer held neither that capture (nothing committed yet) nor the
        // pixels the last develop commit produced, someone else wrote it in between and those pixels
        // are now gone -- silent data loss unless it is said out loud. Independent of the warning
        // below: a single-layer document loses the stroke just the same.
        if (delta.Count > 0 && !ReferenceEquals(target, state.Source.Pixels) && !ReferenceEquals(target, state.CommittedPixels))
            ctx.AddWarning(
                new OperationWarning(
                    DevelopWarning.BaseLayerEditsDiscarded,
                    "Committing replaced the base layer from the pixels Develop captured, discarding "
                        + "edits made to that layer since. Undo restores them."
                )
            );

        if (delta.Count > 0 && HasNodeAbove(ctx.Revision, state.BaseLayerId))
            ctx.AddWarning(
                new OperationWarning(
                    DevelopWarning.BaseChangedUnderEdits,
                    "Layers above the base were edited against its previous pixels, so they may read "
                        + "differently now that the developed image is underneath them."
                )
            );

        var node = baseLayer
            .WithSurface(next, offset)
            .WithCommon(baseLayer.Common with { ContentVersion = ctx.NextContentVersion() });
        ctx.MarkWholeCanvas();
        ctx.MarkDirty(new RectI(0, 0, canvas.Width, canvas.Height));
        // Without a pending crop this is base-layer-only by construction, not by inspection (spec
        // §3.6): Replace rebuilds the spine down to the base layer and hands every other node -- and so
        // every other surface -- to the next revision as the same object, under the copy-on-write the
        // whole revision model is built on. A crop moves the other layers first, in MoveDocument.
        return ctx.With(
            root: TreeOps.Replace(root, state.BaseLayerId, node),
            channels: channels,
            selection: selection,
            guides: guides,
            slices: slices,
            canvasSize: canvas,
            develop: state with
            {
                Parameters = Parameters,
                Geometry = geometry,
                CommittedPixels = next,
                // The same fact as CommittedPixels in a form that survives a save: after a reopen the
                // reference is gone, and only a content identity can still tell "the base layer is
                // what Develop left there" from "someone painted over it".
                CommittedPixelsHash = DevelopPixelDigest.OfSurface(next),
                BaseShape = new DevelopBaseShape(offset, next.Size, next.Format),
                PreviewFrame = null,
                Preview = SharpeningPreview.None,
            }
        );
    }

    private static (
        GroupLayer Root,
        ImmutableArray<AlphaChannel> Channels,
        DocumentSelection Selection,
        ImmutableArray<Guide> Guides,
        ImmutableArray<Slice> Slices
    ) MoveDocument(CommandContext ctx, Matrix3x2D d, SizeI newCanvas, LayerId baseLayerId)
    {
        var rev = ctx.Revision;
        if (IsWholeTranslation(d, out int dx, out int dy))
        {
            var moved = CanvasReanchor.Remap(
                ctx,
                rev.Root,
                rev.AlphaChannels,
                rev.Selection,
                rev.Guides,
                rev.CanvasSize,
                newCanvas,
                dx,
                dy,
                extensionColor: null
            );
            var shifted = SliceTransforms.Crop(rev.Slices, dx, dy, newCanvas);
            return (moved.Root, moved.Channels, moved.Selection, moved.Guides, shifted);
        }
        var dest = new RectI(0, 0, newCanvas.Width, newCanvas.Height);
        var root = new ArbitraryRotate.Walker(ctx, d, ResampleFilter.Bicubic, baseLayerId).Rewrite(rev.Root);
        var channels = ArbitraryRotate.TransformChannels(ctx, d, dest, ResampleFilter.Bicubic, rev.AlphaChannels);
        var selection = ArbitraryRotate.TransformSelection(ctx, d, dest, rev.Selection);
        bool turns = Math.Abs(d.M12) > 1e-12 || Math.Abs(d.M21) > 1e-12;
        if (turns && rev.Guides.Length > 0)
            ctx.AddWarning(
                new OperationWarning(
                    "GuidesDroppedOnRotate",
                    "Guides were removed because straightening does not keep them axis-aligned."
                )
            );
        if (turns && rev.Slices.Length > 0)
            ctx.AddWarning(
                new OperationWarning(
                    "SlicesDroppedOnRotate",
                    "Slices were removed because straightening does not keep them axis-aligned."
                )
            );
        var guides = turns
            ? ImmutableArray<Guide>.Empty
            : rev
                .Guides.Select(g => g with { Position = g.Position + (g.Orientation == GuideOrientation.Vertical ? d.Tx : d.Ty) })
                .ToImmutableArray();
        var slices = turns ? ImmutableArray<Slice>.Empty : SliceTransforms.Crop(rev.Slices, dx, dy, newCanvas);
        return (root, channels, selection, guides, slices);
    }

    private static bool IsWholeTranslation(Matrix3x2D d, out int dx, out int dy)
    {
        dx = (int)Math.Round(d.Tx);
        dy = (int)Math.Round(d.Ty);
        return Math.Abs(d.M11 - 1) < 1e-12
            && Math.Abs(d.M22 - 1) < 1e-12
            && Math.Abs(d.M12) < 1e-12
            && Math.Abs(d.M21) < 1e-12
            && Math.Abs(d.Tx - dx) < 1e-9
            && Math.Abs(d.Ty - dy) < 1e-9;
    }

    private static void Develop(
        CompiledDevelopPlan plan,
        TileSurface source,
        TileIndex index,
        byte[] destination,
        int stride,
        VignettePlacement placement
    )
    {
        using var lease = source.ReadTile(index);
        for (int y = 0; y < TileFormat.TileSize; y++)
            plan.ProcessRow(
                lease.Pixels.Slice(y * stride, stride),
                destination.AsSpan(y * stride, stride),
                placement,
                index.X * TileFormat.TileSize,
                index.Y * TileFormat.TileSize + y
            );
    }

    /// <summary>
    /// Develops one band (row of tiles) at a time in parallel, then hands the band's tiles to
    /// <paramref name="keep"/> in order on the calling thread (D108). The fan-out is on the .NET thread
    /// pool, never the engine's WorkerPool: a command already runs on that pool's Refine lane, and with
    /// one worker a fan-out there would wait on itself. Keeping and progress stay on the calling thread,
    /// so the tile writer is never called concurrently.
    /// </summary>
    internal static void DevelopInBands(
        int tilesX,
        int tilesY,
        int bytesPerTile,
        Action<TileIndex, byte[]> develop,
        Action<TileIndex, byte[]> keep,
        Action<double>? progress,
        CancellationToken ct
    )
    {
        var band = new byte[tilesX][];
        for (int i = 0; i < tilesX; i++)
            band[i] = new byte[bytesPerTile];
        var options = new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount, CancellationToken = ct };
        int total = tilesX * tilesY,
            done = 0;
        for (int ty = 0; ty < tilesY; ty++)
        {
            ct.ThrowIfCancellationRequested();
            int row = ty;
            try
            {
                CancellableParallel.For(0, tilesX, options, tx => develop(new TileIndex(tx, row), band[tx]));
            }
            catch (AggregateException ae)
            {
                // The command runner turns a ImagingException into a CommandResult failure, which
                // an aggregate would bypass; an engine failure outranks a concurrent cancellation.
                var inner = ae.Flatten().InnerExceptions;
                var engine = inner.OfType<ImagingException>().FirstOrDefault();
                if (engine is not null)
                    ExceptionDispatchInfo.Capture(engine).Throw();
                if (inner.All(e => e is OperationCanceledException))
                    ExceptionDispatchInfo.Capture(inner[0]).Throw();
                throw;
            }
            for (int tx = 0; tx < tilesX; tx++)
            {
                keep(new TileIndex(tx, ty), band[tx]);
                progress?.Invoke(++done / (double)total);
            }
        }
    }

    /// <summary>
    /// Develops the base layer through <paramref name="geometry"/> (spec §3.4). One rule for its shape:
    /// after any bake it covers <c>geometry.BaseBounds(source)</c>. At identity with the layer still in
    /// that shape this is the v0.35 commit exactly; otherwise every tile goes through
    /// <see cref="DevelopRegionRenderer"/>, the same function the preview renders with.
    /// </summary>
    private static (TileSurface Next, PointI Offset, TileDeltaSet Delta) Bake(
        CommandContext ctx,
        DevelopState state,
        CompiledDevelopPlan plan,
        RasterLayer baseLayer,
        DevelopGeometry geometry,
        RectD frame
    )
    {
        const int S = TileFormat.TileSize;
        var source = state.Source.Pixels;
        var target = baseLayer.Surface;
        int bpp = target.Format.BytesPerPixel;
        int stride = S * bpp;
        var bounds = geometry.BaseBounds(source.Size);
        var origin = new PointI(bounds.X, bounds.Y);
        var size = new SizeI(bounds.Width, bounds.Height);
        bool inPlace = baseLayer.Offset == origin && target.Size == size;
        bool v035 = inPlace && geometry.IsIdentity;

        // The spatial stage reads across tiles and needs the coarse level, which only a pyramid holds
        // (spec §3.3, D108); the region renderer reads through one too. This one is the bake's own, so
        // a commit never reads a preview's cache.
        var pyramid = plan.HasSpatial || !v035 ? new DevelopSourcePyramid(source, ctx.Store) : null;
        try
        {
            var coarse =
                pyramid is not null && plan.Spatial.HasCoarse
                    ? CoarsePass.Build(plan, pyramid, PlanePool.Shared, ctx.Cancellation)
                    : null;
            var surface = inPlace ? target : TileSurface.CreateUniform(size, target.Format, 0ul, ctx.Store);
            var placement = new VignettePlacement(0, Matrix3x2D.Identity, frame);
            using var writer = ctx.OpenWriter(surface);
            DevelopInBands(
                surface.TilesX,
                surface.TilesY,
                target.Format.BytesPerTile,
                (index, developed) =>
                {
                    if (v035 && pyramid is not null)
                        SpatialTileRenderer.RenderTile(
                            plan,
                            pyramid,
                            coarse,
                            0,
                            index,
                            developed,
                            PlanePool.Shared,
                            ctx.Cancellation,
                            placement: placement
                        );
                    else if (v035)
                        Develop(plan, source, index, developed, stride, placement);
                    else
                        DevelopRegionRenderer.Render(
                            plan,
                            pyramid!,
                            coarse,
                            geometry,
                            frame,
                            0,
                            new RectI(origin.X + index.X * S, origin.Y + index.Y * S, S, S),
                            developed,
                            stride,
                            PlanePool.Shared,
                            ctx.Cancellation
                        );
                },
                (index, developed) =>
                {
                    // Only a tile whose pixels actually MOVED becomes a delta. That is what makes an
                    // empty delta set mean "the base layer is unchanged" -- the condition the warnings
                    // rest on -- and it keeps a passthrough commit from cloning the surface for nothing.
                    if (v035 ? Matches(target, index, developed) : inPlace && MatchesWithin(target, index, developed))
                        return;
                    if (!inPlace && developed.AsSpan().IndexOfAnyExcept((byte)0) < 0)
                        return;
                    developed.CopyTo(writer.GetTileSpan(index));
                },
                fraction => ctx.Progress?.Report(new OperationProgress(fraction, "Develop")),
                ctx.Cancellation
            );
            var next = writer.Complete(out var delta);
            return (next, origin, delta);
        }
        finally
        {
            pyramid?.Dispose();
        }
    }

    // A resampled tile's padding past the surface edge is transparent while the stored one may hold
    // anything, so only the pixels inside the surface decide whether the tile changed.
    private static bool MatchesWithin(TileSurface surface, TileIndex index, byte[] candidate)
    {
        const int S = TileFormat.TileSize;
        int bpp = surface.Format.BytesPerPixel;
        int w = Math.Min(S, surface.Size.Width - index.X * S),
            h = Math.Min(S, surface.Size.Height - index.Y * S);
        using var lease = surface.ReadTile(index);
        for (int y = 0; y < h; y++)
            if (!lease.Pixels.Slice(y * S * bpp, w * bpp).SequenceEqual(candidate.AsSpan(y * S * bpp, w * bpp)))
                return false;
        return true;
    }

    private static bool Matches(TileSurface surface, TileIndex index, byte[] candidate)
    {
        using var lease = surface.ReadTile(index);
        return lease.Pixels.SequenceEqual(candidate);
    }

    // Develop's base layer is the bottom-most child of the root (spec §3.7), so "above" is every root
    // child stacked after it. A base layer nested inside a group is a shape Develop never seeds, and
    // the honest answer there is the cautious one: warn.
    private static bool HasNodeAbove(DocumentRevision revision, LayerId baseLayerId)
    {
        var children = revision.Root.Children;
        for (int i = 0; i < children.Length; i++)
            if (children[i].Id == baseLayerId)
                return i < children.Length - 1;
        return true;
    }
}
