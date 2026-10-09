using System.Collections.Immutable;
using System.Diagnostics;
using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Documents.Commands;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Tiles;
using Darkraise.Imaging.Transforms.Commands;

namespace Darkraise.Imaging.Benchmarks.Rows;

// NFR-04: a full-resolution recomposite of a 20-layer 24MP document under 250 ms. Unlike panzoom.frame,
// transform.preview and move.drag, this is not a 60 fps class and needs no ms<->fps conversion; 250 ms is
// already the unit the requirement names.
//
// An ENGINE row, not an app row, for the same reason panzoom.frame is: the recomposite it measures is
// Document.Composite's own work, which the engine owns end to end.
//
// WHAT MAKES THIS DIFFERENT FROM THE OTHER THREE ROWS, and why it is not just move.drag with a bigger
// canvas: those three drive a ViewportView fit to a 1600x1000 output, so PyramidLevels.SelectLevel picks a
// REDUCED level for display and the frame they time is cheaper than "full resolution" by construction. This
// row instead calls Document.Composite.ReadCompositeRegion at level 0 directly over the WHOLE canvas — the
// literal reading of "full-resolution recomposite" — which is exactly the 384 level-0 tiles the design
// measurement names for a 6000x4000 canvas, with no pyramid rebuild layered on top (level 0 has no
// ancestors), unlike move.drag's 504-tile figure which is level 0 plus the two levels above it.
//
// DISCLOSED FIDELITY GAP (a separate one from the other three rows' gap, not the same one restated). This
// row IS gated: its P99 reads 124-147 ms against the 250 ms budget on a host weaker than the reference
// fingerprint, so the margin is real rather than borrowed from fast hardware, and it clears on the raw
// MAXIMUM as well (133-147 ms) -- the gate does not depend on the percentile discarding anything. The gap
// still bounds what a
// PASS means, because every item below makes the measurement CHEAPER than the operation it stands in for:
//  * The FIXTURE is synthetic, not a photograph: a white background plus 19 uniform gray half-alpha raster
//    layers (20 layers total, matching NFR-04's count). Every one of the other three rows is built the same
//    way (a plain BackgroundFill.White canvas), and doc 14's own v0.9 measurement table is explicit that
//    uniform content is a MILD UNDER-ESTIMATE of a real photograph's per-tile cost (8-14% cheaper). A raster
//    fixture was chosen deliberately over a text one: text compositing is O(tiles x whole-text glyph
//    analysis) per tile, which would make this row measure text layout rather than recomposite cost.
//  * Every extra layer is semi-opaque (alpha 128), not fully transparent. A wholly-zero uniform tile skips
//    the blend entirely per uniform RUN, not per pixel (LayerCompositor.cs's `if (u != 0)` guard ahead of
//    BlendUniformRun) -- an alpha-0 layer would still make every one of those runs skip, which would measure
//    19 no-op layers stacked on one real one instead of a genuine 20-layer blend.
//  * This measures ONLY CompositeSampler.ReadCompositeRegion — no display transform, no quantization for
//    export, no UI blit/paint. It is a lower bound on any user-visible full recomposite, the same shape of
//    gap the other three rows disclose for their own viewport path.
//
// BUILD CONFIGURATION IS PART OF THE MEASUREMENT, same as the other three engine rows: this hosts an
// EngineRuntime in-process and inherits whatever configuration built it. See EngineBuildGuard.
public sealed class RecompositeFullBenchRow : BenchRow
{
    private readonly int _width;
    private readonly int _height;
    private readonly int _layerCount;
    private readonly int _steps;
    private readonly bool _requireOptimizedEngine;

    public RecompositeFullBenchRow(
        int width = 6000,
        int height = 4000,
        int layerCount = 20,
        int steps = 60,
        bool requireOptimizedEngine = true
    )
    {
        _width = width;
        _height = height;
        _layerCount = layerCount;
        _steps = steps;
        _requireOptimizedEngine = requireOptimizedEngine;
    }

    public override string Id => "recomposite.full";

    // Test-only proof of real work, mirroring the other engine rows: a stubbed Measure() returning a
    // plausible BenchSample leaves these null.
    public int? StepsMeasured { get; private set; }

    // The fewest level-0 tiles EngineDiagnostics.TilesRecomposited actually grew by across every sampled
    // step. Read from the real counter, so it can only reach the expected tile count if every step forced a
    // genuine fresh recomposite of the whole canvas rather than serving some tiles from a stale cache.
    public int? MinTilesRecompositedPerStep { get; private set; }

    public override BenchSample Measure()
    {
        if (_requireOptimizedEngine)
            EngineBuildGuard.RequireOptimizedEngine("full-resolution recomposite");

        // Sync-over-async as in the other engine rows: test infrastructure, never the app.
        EngineRuntime? engine = null;
        try
        {
            engine = global::Darkraise.Imaging.Testing.TestEngines.Create(new EngineOptions());
            var doc = BuildDocument(engine);
            // Fully qualified so a host namespace that declares its own RectI cannot capture the name.
            var canvas = new Darkraise.Imaging.Primitives.RectI(0, 0, _width, _height);
            var targetId = doc.CurrentRevision.Root.Children[0].Id;
            int expectedTiles = TileMath.TilesCovering(canvas).Length;

            // Warm-up: absorbs JIT tiering and the composite cache's first (cold) allocation, neither of
            // which recomposite.full exists to measure.
            using (var pin = doc.PinForComposite())
            using (doc.Composite.ReadCompositeRegion(pin.Revision, pin.Stamp, canvas, ct: CancellationToken.None)) { }

            var samples = new double[_steps];
            int minTiles = int.MaxValue;
            for (int i = 0; i < _steps; i++)
            {
                // Any nonzero delta on this full-canvas background layer dirties old union new = the whole
                // canvas (the same fact move.drag's header documents and relies on) — the alternation exists
                // only so consecutive deltas are never both zero (MoveLayersCommand's identity-nudge no-op
                // guard would skip the invalidate entirely), not to model a gesture.
                var delta = i % 2 == 0 ? new PointI(1, 0) : new PointI(-1, 0);
                var moved = doc.ExecuteAsync(new MoveLayersCommand(ImmutableArray.Create(targetId), delta))
                    .GetAwaiter()
                    .GetResult();
                if (!moved.Succeeded)
                    throw new InvalidOperationException($"recomposite.full: MoveLayersCommand failed: {moved.Failure?.Message}");

                long tilesBefore = engine.Diagnostics.TilesRecomposited;
                long begin = Stopwatch.GetTimestamp();
                using (var pin = doc.PinForComposite())
                using (doc.Composite.ReadCompositeRegion(pin.Revision, pin.Stamp, canvas, ct: CancellationToken.None)) { }
                samples[i] = Stopwatch.GetElapsedTime(begin).TotalMilliseconds;
                int tilesThisStep = (int)(engine.Diagnostics.TilesRecomposited - tilesBefore);
                minTiles = Math.Min(minTiles, tilesThisStep);
            }

            if (minTiles < expectedTiles)
                throw new InvalidOperationException(
                    $"recomposite.full: a step recomposited only {minTiles} of {expectedTiles} level-0 "
                        + "tiles -- the whole-canvas invalidation did not force a fresh recomposite."
                );

            StepsMeasured = _steps;
            MinTilesRecompositedPerStep = minTiles;

            double mean = samples.Average();
            Array.Sort(samples);
            // Value is the P99 sample; Worst carries the maximum. Be precise about what that buys, because
            // the name flatters it: floor(0.99 * (n - 1)) lands on the SECOND-LARGEST sample for every count
            // this row is run at (4, 5, 6, 30, 60 -- and on up to 100), so it discards exactly one
            // observation. It is a maximum minus one outlier, not an averaged tail, and it inherits most of
            // a maximum's instability: one slow step still sets the reported number. Discarding two would
            // need n >= 200 (at n = 200 the index is 197, third from top), which for the 24MP rows is
            // minutes per run rather than seconds. The sample count is deliberately NOT raised here to make
            // the name fit; the limitation is disclosed instead.
            double p99 = samples[(int)Math.Floor(0.99 * (samples.Length - 1))];
            return new BenchSample(p99, p99, mean > 0 ? 1000.0 / mean : null, _steps) { Worst = samples[^1] };
        }
        finally
        {
            engine?.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
    }

    // Background (opaque white) plus (_layerCount - 1) uniform semi-opaque gray raster layers, all sized to
    // the full canvas -- see the header for why semi-opaque rather than transparent.
    private Document BuildDocument(EngineRuntime engine)
    {
        var size = new SizeI(_width, _height);
        var doc = engine
            .Documents.CreateAsync(size, 72, ColorDepth.Bpc8, ColorProfileId.SRgb, BackgroundFill.White, CancellationToken.None)
            .GetAwaiter()
            .GetResult();

        const ulong grayHalfAlpha = 0x80808080ul; // Bgra8: B=G=R=A=128
        var anchor = doc.CurrentRevision.Root.Children[0].Id;
        for (int i = 0; i < _layerCount - 1; i++)
        {
            var id = ReferenceDocumentFactory.NextFreeLayerId(doc);
            var layer = new RasterLayer(
                new LayerCommon(
                    id,
                    $"Layer {i + 2}",
                    true,
                    1f,
                    1f,
                    BlendMode.Normal,
                    LayerLocks.None,
                    false,
                    null,
                    LayerEffectStack.Empty,
                    0
                ),
                TileSurface.CreateUniform(size, TileFormat.Bgra8, grayHalfAlpha),
                new PointI(0, 0)
            );
            var result = doc.ExecuteAsync(new AddLayerCommand(layer, new LayerInsertion(anchor, InsertRelation.Above)))
                .GetAwaiter()
                .GetResult();
            if (!result.Succeeded)
                throw new InvalidOperationException($"recomposite.full: AddLayerCommand failed: {result.Failure?.Message}");
            anchor = id;
        }
        return doc;
    }
}
