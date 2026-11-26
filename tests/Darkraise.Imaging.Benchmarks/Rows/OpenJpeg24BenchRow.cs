using System.Diagnostics;
using Darkraise.Imaging;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Imaging;

namespace Darkraise.Imaging.Benchmarks.Rows;

// NFR-03: full open time for a 24 MP JPEG. Synthesizes its own fixture (no 24MP JPEG lives in the
// asset corpus, and adding one would trip the LFS .gitattributes rule) rather than reading one from
// disk, so the row is self-contained and the corpus stays untouched.
public sealed class OpenJpeg24BenchRow : BenchRow
{
    private readonly int _width;
    private readonly int _height;
    private readonly int _coldRuns;

    public OpenJpeg24BenchRow(int width = 6000, int height = 4000, int coldRuns = 3)
    {
        _width = width;
        _height = height;
        _coldRuns = coldRuns;
    }

    public override string Id => "open.jpeg24";

    // Test-only proof of real work: Measure() otherwise returns just a BenchSample, so this is set
    // ONLY once a genuine OpenAsync round-trip has decoded a canvas of exactly this size -- a
    // hard-coded-sample stub Measure() leaves it null.
    public SizeI? LastOpenedCanvasSize { get; private set; }

    // DISCLOSED FIDELITY GAP (doc 10 §pass-criteria, NFR-03): there is no progressive/banded-decode
    // first-frame signal to hook -- the system decode is one synchronous call that blocks until full
    // decode+ingest. This row therefore measures FULL open time, a strictly stricter superset of
    // "first interactive frame." It is an honest upper-bound proxy for NFR-03, not a first-frame
    // measurement; do not read a pass here as evidence of first-frame latency.
    public override BenchSample Measure()
    {
        var size = new SizeI(_width, _height);
        byte[] pixels = GC.AllocateUninitializedArray<byte>(checked(_width * _height * 4));
        new Random(11).NextBytes(pixels);

        byte[] jpeg;
        using (var buffer = Darkraise.Imaging.Pixels.PixelBuffer.Wrap(pixels, size.Width, size.Height, Darkraise.Imaging.Pixels.PixelFormat.Bgra8, size.Width * 4))
        using (var output = new MemoryStream())
        {
            new Darkraise.Win32UI.Imaging.Codecs.WicJpegCodec().Encode(
                [new Darkraise.Imaging.Codecs.EncodeFrame(buffer)],
                output,
                new Darkraise.Imaging.Codecs.Jpeg.JpegEncoderOptions { Quality = 90 },
                CancellationToken.None
            );
            jpeg = output.ToArray();
        }

        string path = Path.Combine(Path.GetTempPath(), $"df-openbench-{Guid.NewGuid():N}.jpg");
        File.WriteAllBytes(path, jpeg);

        // Sync-over-async is safe here: this runs in the dfverify console / Verification.Core test
        // infra, never inside the app, so there is no SynchronizationContext to deadlock against.
        // NFR-19's "no .Result/.Wait in the app" does not apply to this test-infra code.
        EngineRuntime? engine = null;
        try
        {
            engine = BenchEngines.Create(new EngineOptions());
            var samples = new double[_coldRuns];
            for (int i = 0; i < _coldRuns; i++)
            {
                var sw = Stopwatch.StartNew();
                var open = engine.Documents.OpenAsync(path).GetAwaiter().GetResult();
                sw.Stop();
                LastOpenedCanvasSize = open.Document.CurrentRevision.CanvasSize;
                samples[i] = sw.Elapsed.TotalMilliseconds;
                engine.Documents.CloseAsync(open.Document.Id).GetAwaiter().GetResult();
            }
            Array.Sort(samples);
            // Value is the MEDIAN; the maximum is Worst, not P99. See TileBlendBenchRow.
            return new BenchSample(samples[samples.Length / 2], null, null, _coldRuns) { Worst = samples[^1] };
        }
        finally
        {
            engine?.DisposeAsync().AsTask().GetAwaiter().GetResult();
            File.Delete(path);
        }
    }
}
