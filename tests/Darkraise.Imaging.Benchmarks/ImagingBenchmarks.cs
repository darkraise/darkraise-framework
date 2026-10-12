using Darkraise.Imaging.Benchmarks.Rows;
using Darkraise.Imaging.Ops.Paint;

namespace Darkraise.Imaging.Benchmarks;

/// <summary>The engine's own benchmark rows and their targets, for the framework's runner and a host's.</summary>
public static class ImagingBenchmarks
{
    /// <summary>The engine rows' targets, shipped beside this assembly in every output that references it.</summary>
    public static string TargetsPath => Path.Combine(AppContext.BaseDirectory, "targets", "imaging-benchmarks.json");

    /// <summary>The engine rows, one per target in <see cref="TargetsPath"/>.</summary>
    public static IReadOnlyList<BenchRow> Rows() =>
        [
            new TileBlendBenchRow(),
            new OpenJpeg24BenchRow(),
            new HistoryJump50BenchRow(),
            new ExportEstimateBenchRow(),
            new ExportEstimateLatencyBenchRow(),
            new OpenPng24BenchRow(),
            new ExportPng24BenchRow(),
            new PanZoomFrameBenchRow(),
            new TransformPreviewBenchRow(),
            new TransformPreviewBenchRow(TransformPreviewVariant.ActualAffine),
            new TransformPreviewBenchRow(TransformPreviewVariant.FitPerspective),
            new InpaintFillBenchRow(),
            new InpaintSpotHealBenchRow(),
            new MoveDragBenchRow(),
            new RecompositeFullBenchRow(),
            new ThumbnailStormBenchRow(),
            new StrokePreviewBenchRow(),
            new StrokePreviewBenchRow(BrushToolKind.CloneStamp),
            new HealCommitBenchRow(),
            new HealCommitBenchRow(worstCase: true),
            new PanZoomFrameBenchRow(quickMask: true),
            new QuickMaskStrokeBenchRow(),
        ];
}
