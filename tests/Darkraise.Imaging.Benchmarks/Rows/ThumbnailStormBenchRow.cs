using System.Diagnostics;
using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Documents.Commands;
using Darkraise.Imaging.Effects;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Benchmarks.Rows;

// The layer-thumbnail regime the v0.10a findings named as unmeasured: a document with more live thumbnail
// keys than LayerThumbnailRenderer's cache holds, edited one layer at a time.
//
// WHY THE CLIFF IS THE POINT. LayerThumbnailRenderer caches by (id, ContentVersion, maxSize, mask) up to
// ThumbnailCacheLimit = 64 and then CLEARS THE WHOLE CACHE on the next insert rather than evicting one
// entry (LayerThumbnailRenderer.cs:60-62, :99-100). A masked layer holds two keys, so 32 masked layers
// already reach the limit and this row's 40 pass it comfortably. Past it, a policy that asks for every
// row's thumbnail at every settle point re-renders nearly all of them at full downsample cost, because the
// entries it would have hit were cleared partway through the previous pass. Downsampling is a box average
// over EVERY source pixel (Downsample/DownsampleMask), so that cost scales with canvas area, not with the
// 32 px thumbnail it produces.
//
// WHAT THE TWO ARMS ARE. The panel decides only WHICH thumbnails are asked for at a settle point; the cost
// lives entirely in the renderer, which is why this is an engine row rather than an app one.
//   * SCOPED   - the shipped policy since v0.10b: only the layer whose ContentVersion actually moved, both
//                of its lanes. This arm is what Value reports and what the target judges.
//   * UNSCOPED - v0.10a's policy: every row, both lanes, on every reproject. Measured in the same run,
//                against the same document and the same edits, and reported through
//                UnscopedMillisecondsPerSettle so the two numbers are comparable rather than being
//                compared across runs on different hardware.
//
// INFORMATIONAL, NOT GATED. No requirement names a budget for this regime; doc 12's 500 ms thumbnail
// deadline (FR-UI-05) is written against an ordinary document and is what the target is set to, so a
// failure here reads as "the storm regime now exceeds the ordinary-document budget" rather than as a
// requirement breach. GuiVerify's layer-thumbnail-deadline check remains the gate on the ordinary case.
//
// FIDELITY GAPS, disclosed rather than glossed. Every one makes this measurement CHEAPER than the
// operation it stands in for, so a passing number is not a claim that real documents are fine:
//  * Uniform layer and mask content. A photograph's tiles cost 8-14% more per tile (doc 14's v0.9 table),
//    and the downsample here reads a uniform tile through the same per-pixel path either way.
//  * A 2000x1500 canvas, not the 24 MP one the stall was found on. The variable under test is LAYER COUNT
//    past the cache cliff; area is held small deliberately so the row costs seconds rather than minutes.
//    Scaling to 24 MP multiplies both arms by roughly 8, and multiplies the GAP between them by the same.
//  * The renderer is driven directly, so LayerThumbnailQueue's debounce and pending-set dedupe are absent.
//    Both would reduce the unscoped arm under a burst of edits; neither removes the per-settle work this
//    row times, because a settle point is what remains AFTER the debounce coalesces.
//  * Single-threaded, matching the queue's own flush, which renders one request at a time.
public sealed class ThumbnailStormBenchRow : BenchRow
{
    private readonly int _width;
    private readonly int _height;
    private readonly int _layerCount;
    private readonly int _maxSize;
    private readonly int _steps;

    public ThumbnailStormBenchRow(int width = 2000, int height = 1500, int layerCount = 40, int maxSize = 32, int steps = 4)
    {
        _width = width;
        _height = height;
        _layerCount = layerCount;
        _maxSize = maxSize;
        _steps = steps;
    }

    public override string Id => "thumbnail.storm";

    /// <summary>Test-only proof of real work, as on the other engine rows: a stub leaves these null.</summary>
    public int? StepsMeasured { get; private set; }

    /// <summary>
    /// The same settle points measured under v0.10a's request-everything policy, in milliseconds. Kept
    /// beside Value rather than in a second row so the comparison is within one run on one machine.
    /// </summary>
    public double? UnscopedMillisecondsPerSettle { get; private set; }

    /// <summary>Live thumbnail keys the fixture holds, against the renderer's 64-entry limit.</summary>
    public int? LiveKeys { get; private set; }

    public override BenchSample Measure()
    {
        EngineRuntime? engine = null;
        try
        {
            engine = global::Darkraise.Imaging.Testing.TestEngines.Create(new EngineOptions());
            var doc = BuildDocument(engine);
            var renderer = new LayerThumbnailRenderer(doc);
            var ids = doc.CurrentRevision.Root.Children.Select(c => c.Id).ToArray();

            // Warm-up on a layer no arm edits first, so JIT tiering and the first allocation land outside
            // both timed arms.
            Render(renderer, ids[0], mask: false);
            Render(renderer, ids[0], mask: true);

            var scoped = new double[_steps];
            for (int i = 0; i < _steps; i++)
            {
                var edited = ids[i % ids.Length];
                Edit(doc, edited);
                long begin = Stopwatch.GetTimestamp();
                Render(renderer, edited, mask: false);
                Render(renderer, edited, mask: true);
                scoped[i] = Stopwatch.GetElapsedTime(begin).TotalMilliseconds;
            }

            var unscoped = new double[_steps];
            for (int i = 0; i < _steps; i++)
            {
                Edit(doc, ids[i % ids.Length]);
                long begin = Stopwatch.GetTimestamp();
                foreach (var id in ids)
                {
                    Render(renderer, id, mask: false);
                    Render(renderer, id, mask: true);
                }
                unscoped[i] = Stopwatch.GetElapsedTime(begin).TotalMilliseconds;
            }

            StepsMeasured = _steps;
            UnscopedMillisecondsPerSettle = unscoped.Average();
            LiveKeys = ids.Length * 2;

            double worst = scoped.Max();
            // The harness reports one number per row, and the unscoped arm is the whole reason this row
            // exists, so it is printed here rather than being visible only to a test. Nothing parses bench
            // output; the INFO prefix matches GuiVerify's own diagnostic lines.
            Console.WriteLine(
                $"INFO thumbnail.storm {_layerCount} masked layers at {_width}x{_height} "
                    + $"({LiveKeys} keys vs the renderer's 64): scoped {scoped.Average():F1} ms per "
                    + $"settle, unscoped {UnscopedMillisecondsPerSettle:F1} ms "
                    + $"({UnscopedMillisecondsPerSettle / scoped.Average():F1}x)"
            );
            return new BenchSample(scoped.Average(), null, null, _steps) { Worst = worst };
        }
        finally
        {
            engine?.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
    }

    private void Render(LayerThumbnailRenderer renderer, LayerId id, bool mask)
    {
        var task = mask
            ? renderer.RenderMaskThumbnailAsync(id, _maxSize, CancellationToken.None)
            : renderer.RenderLayerThumbnailAsync(id, _maxSize, CancellationToken.None);
        task.AsTask().GetAwaiter().GetResult();
    }

    // One layer's content version moves and no other's does — the shape of every ordinary edit, and the
    // only thing the scoped policy keys on. Effects are metadata, so this costs nothing to apply and the
    // timed work stays the downsample rather than the command.
    private static void Edit(Document doc, LayerId id)
    {
        var result = doc.ExecuteAsync(new SetLayerEffectsCommand(id, LayerEffectStack.Empty)).GetAwaiter().GetResult();
        if (!result.Succeeded)
            throw new InvalidOperationException($"thumbnail.storm: SetLayerEffectsCommand failed: {result.Failure?.Message}");
    }

    // Every layer masked, because a mask doubles the key count and so halves the layer count at which the
    // cache cliff is reached: this is the regime the findings named, not a worst case invented for it.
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
                    new LayerMask(
                        MaskSurface.CreateUniform(size, 200),
                        defaultValue: 200,
                        offset: new PointI(0, 0),
                        enabled: true,
                        linkedToLayer: true
                    ),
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
                throw new InvalidOperationException($"thumbnail.storm: AddLayerCommand failed: {result.Failure?.Message}");
            anchor = id;
        }
        return doc;
    }
}
