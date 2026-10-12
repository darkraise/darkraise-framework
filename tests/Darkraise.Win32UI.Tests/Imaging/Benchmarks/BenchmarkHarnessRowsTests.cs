using Darkraise.Imaging.Benchmarks;
using Darkraise.Imaging.Benchmarks.Rows;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkraise.Imaging.Tests.Benchmarks;

// Anti-vacuity coverage: BenchmarkHarnessTests.cs's FixedRow proves the harness plumbing works against a
// scripted BenchSample; these cases prove the engine rows do REAL engine work instead of returning a
// hard-coded sample. Every row exposes a test-only diagnostic property that stays null unless the genuine
// engine call it names actually ran, so a no-op Measure() stub fails the Assert.NotNull below before its
// value is ever inspected.
[Collection(BenchmarkRowsCollectionDefinition.Name)]
public sealed class BenchmarkHarnessRowsTests
{
    // Every row's Gated flag pinned in one place, so a flip anywhere in imaging-benchmarks.json fails a test
    // before it fails (or silently stops failing) a bench run. The per-row cases below carry the reasoning
    // and the measured P99 behind each verdict; this table exists so no row can change its gating quietly
    // just because nobody wrote a case for it.
    private static readonly Dictionary<string, bool> PinnedGating = new(StringComparer.Ordinal)
    {
        ["blend.tile"] = true,
        ["open.jpeg24"] = true,
        ["history.jump50"] = true,
        ["export.estimate"] = true,
        ["export.estimate.ms"] = true,
        ["open.png24"] = true,
        ["export.png24"] = true,
        ["panzoom.frame"] = true,
        ["transform.preview"] = false,
        ["transform.preview.actual"] = false,
        ["transform.preview.perspective"] = false,
        ["move.drag"] = false,
        ["recomposite.full"] = true,
        ["thumbnail.storm"] = false,
        // NOT GATED: first measurement, informational until it runs on reference hardware.
        ["stroke.preview"] = false,
        ["clone.preview"] = false,
        // NOT GATED: v0.33's first measurement of the heal pass, informational until it runs on reference
        // hardware.
        ["heal.commit"] = false,
        ["heal.commit.worst"] = false,
        // NOT GATED: v0.34's first measurements of Quick Mask, informational until they run on reference
        // hardware.
        ["panzoom.frame.quickmask"] = false,
        ["quickmask.stroke"] = false,
        ["inpaint.fill"] = false,
        ["inpaint.spotheal"] = false,
    };

    private static BenchmarkTargets ShippedTargets() => BenchmarkTargets.Load(ImagingBenchmarks.TargetsPath);

    [Fact]
    public void ExportEstimateLatency_TimesARealEstimate()
    {
        var row = new ExportEstimateLatencyBenchRow(width: 64, height: 48, runs: 1);

        var sample = row.Measure();

        Assert.Equal(1, sample.Samples);
        Assert.True(sample.Value > 0.0);
        Assert.NotNull(row.LastEstimateBytes);
        Assert.True(row.LastEstimateBytes!.Value > 0);
    }

    [Fact]
    public void OpenPng24_OpensARealPng()
    {
        var row = new OpenPng24BenchRow(width: 64, height: 48, coldRuns: 1);

        var sample = row.Measure();

        Assert.Equal(1, sample.Samples);
        Assert.Equal(new SizeI(64, 48), row.LastOpenedCanvasSize);
    }

    [Fact]
    public void ExportPng24_WritesARealPng()
    {
        var row = new ExportPng24BenchRow(width: 64, height: 48, runs: 1);

        var sample = row.Measure();

        Assert.Equal(1, sample.Samples);
        Assert.NotNull(row.LastExportBytes);
        Assert.True(row.LastExportBytes!.Value > 0);
    }

    [Fact]
    public void EveryRowsGatedFlagIsPinned()
    {
        var targets = ShippedTargets();

        // Asserted as a whole map rather than row by row so the failure message names every drifted row at
        // once instead of stopping at the first.
        var actual = PinnedGating.Keys.ToDictionary(id => id, id => targets.For(id).Gated, StringComparer.Ordinal);
        Assert.Equal(PinnedGating, actual);
    }

    // The pin table must cover the whole file, not an arbitrary subset: a row ADDED to imaging-benchmarks.json
    // without a pin would otherwise be gated (or not) with nothing asserting it.
    [Fact]
    public void EveryRowInTheTargetsFileHasAPinnedGatedFlag()
    {
        Assert.Equal(
            ShippedTargets().RowIds.OrderBy(x => x, StringComparer.Ordinal),
            PinnedGating.Keys.OrderBy(x => x, StringComparer.Ordinal)
        );
    }

    [Fact]
    public void OpenJpeg24_ColdOpensASmallSyntheticJpeg_AndReportsCanvasSize()
    {
        var row = new OpenJpeg24BenchRow(width: 200, height: 200, coldRuns: 3);

        var sample = row.Measure();

        Assert.True(double.IsFinite(sample.Value));
        Assert.True(sample.Value > 0.0);
        Assert.Equal(3, sample.Samples);
        Assert.NotNull(row.LastOpenedCanvasSize);
        Assert.Equal(new SizeI(200, 200), row.LastOpenedCanvasSize!.Value);
    }

    [Fact]
    public void HistoryJump50_BuildsExactEntryCount_AndJumpMovesTheCursor()
    {
        var row = new HistoryJump50BenchRow(steps: 5);

        var sample = row.Measure();

        Assert.True(double.IsFinite(sample.Value));
        Assert.True(sample.Value >= 0.0);
        Assert.Equal(1, sample.Samples);
        Assert.NotNull(row.EntriesBuilt);
        Assert.Equal(5, row.EntriesBuilt!.Value);
        Assert.NotNull(row.CursorIndexAfterJump);
        Assert.Equal(0, row.CursorIndexAfterJump!.Value);
    }

    [Fact]
    public void ExportEstimate_IsExactByConstruction_AgainstARealEncode()
    {
        var row = new ExportEstimateBenchRow(ReferenceDocumentKind.Canvas4x4Synthetic);

        var sample = row.Measure();

        Assert.Equal(1, sample.Samples);
        Assert.Equal(0.0, sample.Value);
        Assert.NotNull(row.LastEstimateBytes);
        Assert.NotNull(row.LastActualBytes);
        Assert.True(row.LastEstimateBytes!.Value > 0);
        Assert.Equal(row.LastEstimateBytes!.Value, row.LastActualBytes!.Value);
    }

    [Fact]
    public void PanZoomFrame_IsRegisteredWithTheSixtyFpsFrameBudget()
    {
        var targets = BenchmarkTargets.Load(ImagingBenchmarks.TargetsPath);

        var target = targets.For("panzoom.frame");

        // The value, not merely the presence: 16.67 ms IS the 60 fps budget NFR-04 asks for, and a row
        // registered with any other number would gate against something else entirely.
        Assert.Equal(16.67, target.Target, precision: 3);
        // GATED. Measured P99 is 3.7-4.5 ms against 16.67, a margin wide enough to survive hardware this
        // row has never run on. Flipping this to false silently stops the only frame-production
        // regression detector this version has, so the flag is pinned by value, not merely read.
        Assert.True(target.Gated);
    }

    // Anti-vacuity for the pan/zoom row: a Measure() that returned a plausible BenchSample without
    // driving the engine leaves FramesMeasured null, and one whose gesture never moved would leave
    // ScaleRange at zero. Both are asserted by value.
    [Fact]
    public void PanZoomFrame_DrivesARealViewportGesture_AndTimesEveryFrame()
    {
        // The Debug-engine guard is waived here on purpose: this case proves the gesture drives real
        // compositing, and the timings it produces are never recorded anywhere.
        var row = new PanZoomFrameBenchRow(width: 1200, height: 800, steps: 6, requireOptimizedEngine: false);

        var sample = row.Measure();

        Assert.True(double.IsFinite(sample.Value));
        Assert.True(sample.Value > 0.0); // a zero frame time would mean nothing was composited
        Assert.Equal(6, sample.Samples);
        Assert.NotNull(row.FramesMeasured);
        Assert.Equal(6, row.FramesMeasured!.Value);
        Assert.NotNull(row.ScaleRange);
        Assert.True(row.ScaleRange!.Value > 0.0); // the gesture really zoomed, not just panned
        Assert.NotNull(sample.SustainedFps);
        Assert.True(sample.SustainedFps!.Value > 0.0);
        // Value IS the P99, not the maximum: a row that quietly went back to reporting its worst sample
        // would be judged on a statistic the gating decision was never made against.
        Assert.NotNull(sample.P99);
        Assert.Equal(sample.P99!.Value, sample.Value);
        Assert.NotNull(sample.Worst);
        Assert.True(sample.Worst!.Value >= sample.Value);
    }

    // A Debug engine reads about 3x long, which is the difference between reporting NFR-04 as met and
    // reporting a 2.3x miss that does not exist. The row must refuse rather than publish that number.
    //
    // Forces the guard's answer via EngineBuildGuard.ForceOptimized rather than skipping when the host
    // happens to be optimized: CI builds Release exclusively, so a skip-when-optimized test would never
    // once exercise this throw there, and a deleted call to RequireOptimizedEngine in Measure() would leave
    // CI green.
    [Fact]
    public void PanZoomFrame_RefusesToMeasureAgainstAnUnoptimizedEngine()
    {
        using var _ = EngineBuildGuard.ForceOptimized(false);
        var row = new PanZoomFrameBenchRow(width: 256, height: 256, steps: 1);

        var error = Assert.Throws<InvalidOperationException>(() => row.Measure());
        Assert.Contains("Debug build", error.Message, StringComparison.Ordinal);
    }

    // FR-XFRM-05 says Free Transform's preview must "meet NFR-04", but NFR-04's own matrix carries no
    // transform-preview row — the class (60 fps / 16.67 ms), not a number NFR-04 states, is what binds.
    [Fact]
    public void TransformPreview_IsRegisteredWithTheSixtyFpsFrameBudget()
    {
        var targets = BenchmarkTargets.Load(ImagingBenchmarks.TargetsPath);

        foreach (string id in new[] { "transform.preview", "transform.preview.actual", "transform.preview.perspective" })
        {
            var target = targets.For(id);

            Assert.Equal(16.67, target.Target, precision: 3);
            Assert.False(target.Gated);
        }
    }

    [Theory]
    [InlineData(TransformPreviewVariant.FitAffine, "transform.preview")]
    [InlineData(TransformPreviewVariant.ActualAffine, "transform.preview.actual")]
    [InlineData(TransformPreviewVariant.FitPerspective, "transform.preview.perspective")]
    public void TransformPreview_DrivesARealGesture_AndTimesEveryFrame(TransformPreviewVariant variant, string id)
    {
        // The Debug-engine guard is waived: this proves the gesture drives real previews, and the timings it
        // produces are never recorded anywhere.
        var row = new TransformPreviewBenchRow(variant, width: 1200, height: 800, steps: 6, requireOptimizedEngine: false);

        var sample = row.Measure();

        Assert.Equal(id, row.Id);
        Assert.True(double.IsFinite(sample.Value) && sample.Value > 0.0);
        Assert.Equal(6, sample.Samples);
        Assert.Equal(6, row.FramesMeasured);
        Assert.True(row.ShapeRange > 0.0); // the gesture really changed the picture's shape
        Assert.NotNull(row.WarmUpMs);
        Assert.NotNull(row.MedianMs);
        Assert.Equal(sample.P99!.Value, sample.Value);
        Assert.True(sample.Worst!.Value >= sample.Value);
    }

    // See PanZoomFrame_RefusesToMeasureAgainstAnUnoptimizedEngine for why this forces the guard rather
    // than skipping when the host happens to be optimized.
    [Fact]
    public void TransformPreview_RefusesToMeasureAgainstAnUnoptimizedEngine()
    {
        using var _ = EngineBuildGuard.ForceOptimized(false);
        var row = new TransformPreviewBenchRow(width: 256, height: 256, steps: 1);

        var error = Assert.Throws<InvalidOperationException>(() => row.Measure());
        Assert.Contains("Debug build", error.Message, StringComparison.Ordinal);
    }

    // FR-XFRM-09 says the Move tool must drag "live at NFR-04 frame rates", but NFR-04's own matrix carries
    // no move-drag row — the class (60 fps / 16.67 ms), not a number NFR-04 states, is what binds.
    [Fact]
    public void MoveDrag_IsRegisteredWithTheSixtyFpsFrameBudget()
    {
        var targets = BenchmarkTargets.Load(ImagingBenchmarks.TargetsPath);

        var target = targets.For("move.drag");

        Assert.Equal(16.67, target.Target, precision: 3);
        // NOT gated: measured P99 is ~20.5-21.5 ms against 16.67. Only 23-29% over, which is exactly the
        // margin that invites a hopeful gate; it is over on the friendliest honest statistic, so it stays
        // informational. See MoveDragBenchRow's header.
        Assert.False(target.Gated);
    }

    // Anti-vacuity: a Measure() that returned a plausible BenchSample without driving the engine leaves
    // FramesMeasured null; a drag that never actually moved leaves both delta ranges at zero.
    [Fact]
    public void MoveDrag_DrivesARealMoveGesture_AndTimesEveryFrame()
    {
        // The Debug-engine guard is waived here on purpose: this case proves the gesture drives real
        // compositing, and the timings it produces are never recorded anywhere.
        var row = new MoveDragBenchRow(width: 1200, height: 800, steps: 6, requireOptimizedEngine: false);

        var sample = row.Measure();

        Assert.True(double.IsFinite(sample.Value));
        Assert.True(sample.Value > 0.0); // a zero frame time would mean nothing was composited
        Assert.Equal(6, sample.Samples);
        Assert.NotNull(row.FramesMeasured);
        Assert.Equal(6, row.FramesMeasured!.Value);
        Assert.NotNull(row.DeltaXRange);
        Assert.True(row.DeltaXRange!.Value > 0.0); // the gesture really moved on x
        Assert.NotNull(row.DeltaYRange);
        Assert.True(row.DeltaYRange!.Value > 0.0); // the gesture really moved on y
        Assert.NotNull(sample.SustainedFps);
        Assert.True(sample.SustainedFps!.Value > 0.0);
        // Value IS the P99, not the maximum: a row that quietly went back to reporting its worst sample
        // would be judged on a statistic the gating decision was never made against.
        Assert.NotNull(sample.P99);
        Assert.Equal(sample.P99!.Value, sample.Value);
        Assert.NotNull(sample.Worst);
        Assert.True(sample.Worst!.Value >= sample.Value);
    }

    // See PanZoomFrame_RefusesToMeasureAgainstAnUnoptimizedEngine for why this forces the guard rather
    // than skipping when the host happens to be optimized.
    [Fact]
    public void MoveDrag_RefusesToMeasureAgainstAnUnoptimizedEngine()
    {
        using var _ = EngineBuildGuard.ForceOptimized(false);
        var row = new MoveDragBenchRow(width: 256, height: 256, steps: 1);

        var error = Assert.Throws<InvalidOperationException>(() => row.Measure());
        Assert.Contains("Debug build", error.Message, StringComparison.Ordinal);
    }

    // NFR-04 names the full-resolution recomposite budget as 250 ms directly (not an fps figure), so
    // unlike the 60 fps rows there is no ms<->fps conversion to check here -- just the raw number.
    [Fact]
    public void ThumbnailStorm_IsRegisteredAgainstTheThumbnailDeadline()
    {
        var targets = BenchmarkTargets.Load(ImagingBenchmarks.TargetsPath);

        var target = targets.For("thumbnail.storm");

        // FR-UI-05's 500 ms thumbnail deadline, borrowed as a yardstick rather than as a budget this
        // regime is held to. NOT GATED: no requirement names a budget for a document past the renderer's
        // cache cliff, and the row exists to measure that regime rather than to fail a build over it.
        Assert.Equal(500.0, target.Target, precision: 3);
        Assert.False(target.Gated);
    }

    // Anti-vacuity plus the comparison the row exists for. Deliberately tiny (a 64x48 canvas), because
    // what this case pins is that BOTH arms ran and that the scoped one asks for strictly less work --
    // not any particular millisecond figure, which belongs to a real bench run on real hardware.
    [Fact]
    public void ThumbnailStorm_MeasuresBothPolicies_AndTheScopedArmCostsLess()
    {
        var row = new ThumbnailStormBenchRow(width: 64, height: 48, layerCount: 40, maxSize: 8, steps: 2);

        var sample = row.Measure();

        Assert.True(double.IsFinite(sample.Value));
        Assert.True(sample.Value > 0.0);
        Assert.Equal(2, sample.Samples);
        Assert.NotNull(row.StepsMeasured);
        Assert.Equal(2, row.StepsMeasured!.Value);
        // 40 layers, every one masked: 80 live keys against ThumbnailCacheLimit = 64, so the fixture is
        // genuinely past the cliff the row is named for rather than merely large.
        Assert.NotNull(row.LiveKeys);
        Assert.Equal(80, row.LiveKeys!.Value);
        Assert.NotNull(row.UnscopedMillisecondsPerSettle);
        // The unscoped arm renders 40 layers and 40 masks per settle point where the scoped arm renders
        // one of each, and past the cliff it cannot serve those from cache. A row whose two arms had
        // silently become the same policy fails here.
        Assert.True(
            row.UnscopedMillisecondsPerSettle!.Value > sample.Value,
            $"unscoped {row.UnscopedMillisecondsPerSettle!.Value:F3} ms should exceed scoped " + $"{sample.Value:F3} ms"
        );
    }

    [Fact]
    public void RecompositeFull_IsRegisteredWithTheNfr04Budget()
    {
        var targets = BenchmarkTargets.Load(ImagingBenchmarks.TargetsPath);

        var target = targets.For("recomposite.full");

        Assert.Equal(250.0, target.Target, precision: 3);
        // GATED. Measured P99 is 124-147 ms against 250, on a host weaker than the reference fingerprint,
        // so the margin is not borrowed from fast hardware.
        Assert.True(target.Gated);
    }

    // Anti-vacuity: a Measure() that returned a plausible BenchSample without driving the engine leaves
    // StepsMeasured and MinTilesRecompositedPerStep null; a 256x256 canvas is exactly one level-0 tile, so
    // a genuine fresh recomposite on every one of the 4 steps recomposites exactly 1 tile every time.
    [Fact]
    public void RecompositeFull_DrivesARealFullResolutionRecomposite_AndTimesEveryStep()
    {
        // The Debug-engine guard is waived here on purpose: this case proves the recomposite drives real
        // engine work, and the timings it produces are never recorded anywhere.
        var row = new RecompositeFullBenchRow(width: 256, height: 256, layerCount: 3, steps: 4, requireOptimizedEngine: false);

        var sample = row.Measure();

        Assert.True(double.IsFinite(sample.Value));
        Assert.True(sample.Value > 0.0); // a zero recomposite time would mean nothing was composited
        Assert.Equal(4, sample.Samples);
        Assert.NotNull(row.StepsMeasured);
        Assert.Equal(4, row.StepsMeasured!.Value);
        Assert.NotNull(row.MinTilesRecompositedPerStep);
        Assert.Equal(1, row.MinTilesRecompositedPerStep!.Value); // the one level-0 tile a 256x256 canvas covers
        Assert.NotNull(sample.SustainedFps);
        Assert.True(sample.SustainedFps!.Value > 0.0);
        // Value IS the P99, not the maximum: a row that quietly went back to reporting its worst sample
        // would be judged on a statistic the gating decision was never made against.
        Assert.NotNull(sample.P99);
        Assert.Equal(sample.P99!.Value, sample.Value);
        Assert.NotNull(sample.Worst);
        Assert.True(sample.Worst!.Value >= sample.Value);
    }

    // See PanZoomFrame_RefusesToMeasureAgainstAnUnoptimizedEngine for why this forces the guard rather
    // than skipping when the host happens to be optimized.
    [Fact]
    public void RecompositeFull_RefusesToMeasureAgainstAnUnoptimizedEngine()
    {
        using var _ = EngineBuildGuard.ForceOptimized(false);
        var row = new RecompositeFullBenchRow(width: 256, height: 256, steps: 1);

        var error = Assert.Throws<InvalidOperationException>(() => row.Measure());
        Assert.Contains("Debug build", error.Message, StringComparison.Ordinal);
    }

    // Anti-vacuity: a Measure() that returned a plausible sample without driving a stroke leaves
    // PublishesMeasured null.
    [Theory]
    [InlineData(Darkraise.Imaging.Ops.Paint.BrushToolKind.Brush)]
    [InlineData(Darkraise.Imaging.Ops.Paint.BrushToolKind.CloneStamp)]
    public void StrokePreview_DrivesARealStroke_AndTimesEveryPublish(Darkraise.Imaging.Ops.Paint.BrushToolKind tool)
    {
        var row = new StrokePreviewBenchRow(
            tool,
            width: 1024,
            height: 1024,
            points: 40,
            warmupSteps: 5,
            requireOptimizedEngine: false
        );

        var sample = row.Measure();

        Assert.True(double.IsFinite(sample.Value) && sample.Value > 0.0);
        Assert.Equal(40 - 2 - 5, sample.Samples); // point 0 publishes untimed, point 1 has no dab; five warm up
        Assert.Equal(40 - 2 - 5, row.PublishesMeasured);
        Assert.NotNull(sample.Worst);
        Assert.True(sample.Worst!.Value >= sample.Value);
    }

    [Fact]
    public void InpaintFillRowProducesASample()
    {
        var row = new InpaintFillBenchRow(width: 256, height: 256, hole: 32, runs: 1, requireOptimizedEngine: false);

        var sample = row.Measure();

        Assert.Equal("inpaint.fill", row.Id);
        Assert.True(sample.Value > 0);
    }

    [Fact]
    public void InpaintSpotHealRowProducesASample()
    {
        var row = new InpaintSpotHealBenchRow(width: 256, height: 256, radius: 8, runs: 1, requireOptimizedEngine: false);

        var sample = row.Measure();

        Assert.Equal("inpaint.spotheal", row.Id);
        Assert.True(sample.Value > 0);
    }

    [Fact]
    public void HealCommitRowProducesASample()
    {
        var row = new HealCommitBenchRow(width: 512, height: 512, runs: 1, requireOptimizedEngine: false);

        var sample = row.Measure();

        Assert.Equal("heal.commit", row.Id);
        Assert.True(double.IsFinite(sample.Value));
        Assert.NotNull(row.HealAllocatedBytes);
        Assert.Equal("heal.commit.worst", new HealCommitBenchRow(worstCase: true).Id);
    }

    [Fact]
    public void QuickMaskRowsProduceASample()
    {
        var stroke = new QuickMaskStrokeBenchRow(width: 512, height: 512, runs: 1, requireOptimizedEngine: false);
        var strokeSample = stroke.Measure();
        Assert.Equal("quickmask.stroke", stroke.Id);
        Assert.True(double.IsFinite(strokeSample.Value));
        Assert.NotNull(stroke.QuickMaskStrokeMs);

        var frame = new PanZoomFrameBenchRow(
            width: 512,
            height: 512,
            steps: 4,
            outputWidth: 256,
            outputHeight: 256,
            requireOptimizedEngine: false,
            quickMask: true
        );
        Assert.Equal("panzoom.frame.quickmask", frame.Id);
        Assert.True(double.IsFinite(frame.Measure().Value));
        Assert.Equal(4, frame.FramesMeasured);
    }
}
