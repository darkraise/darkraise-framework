using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Export;
using Darkraise.Imaging.Formats.Wic;
using Darkraise.Imaging.Testing;

namespace Darkraise.Imaging.Benchmarks.Rows;

// FR-FILE-17: pre-flight PNG size estimate vs. the real export it estimates.
//
// DISCLOSED GAP: EstimateSizeAsync and ExportAsync share the identical private Encode() path
// (ExportService.cs:61-67), so estimate == actual ALWAYS -- delta is 0.0 by construction. This row is
// therefore a REGRESSION GUARD that the estimate stays exact, NOT an accuracy measurement of an
// independent pre-flight estimator (no such estimator exists this stage).
public sealed class ExportEstimateBenchRow : BenchRow
{
    private readonly ReferenceDocumentKind _kind;

    public ExportEstimateBenchRow(ReferenceDocumentKind kind = ReferenceDocumentKind.Canvas24MpSingleLayer)
    {
        _kind = kind;
    }

    public override string Id => "export.estimate";

    // Test-only proof of real work: set ONLY from an actual EstimateSizeAsync/File.Length pair, so a
    // hard-coded-sample stub Measure() (which would vacuously return delta 0.0 without calling Encode
    // at all) leaves these null.
    public long? LastEstimateBytes { get; private set; }
    public long? LastActualBytes { get; private set; }

    public override BenchSample Measure()
    {
        EngineRuntime? engine = null;
        string? path = null;
        try
        {
            engine = global::Darkraise.Imaging.Testing.TestEngines.Create(new EngineOptions());
            var doc = ReferenceDocumentFactory.CreateAsync(_kind, engine).GetAwaiter().GetResult();

            using var factory = new WicFactory();
            var svc = new ExportService(new WicEncoder(factory), engine.Color);
            var settings = new ExportSettings(
                FileFormat.Png,
                new PngOptions(PixelDepthOption.Bpc8, Alpha: true),
                Resize: null,
                Metadata: MetadataPolicy.StripAll,
                ColorMode: ExportColorMode.ConvertToSRgb
            );
            var rev = doc.CurrentRevision;

            long estimate = svc.EstimateSizeAsync(rev, settings, default).GetAwaiter().GetResult();

            path = Path.Combine(Path.GetTempPath(), $"df-exportbench-{Guid.NewGuid():N}.png");
            svc.ExportAsync(rev, path, settings, null, default).GetAwaiter().GetResult();
            long actual = new FileInfo(path).Length;

            LastEstimateBytes = estimate;
            LastActualBytes = actual;

            double delta = actual == 0 ? 0.0 : Math.Abs(estimate - actual) / (double)actual;
            return new BenchSample(delta, null, null, Samples: 1);
        }
        finally
        {
            if (path is not null)
                File.Delete(path);
            engine?.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
    }
}
