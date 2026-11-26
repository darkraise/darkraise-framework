using System.Diagnostics;
using Darkraise.Imaging;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Ops.Paint.Inpainting;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Selections;
using Darkraise.Imaging.Selections.Commands;
using Darkraise.Win32UI.Imaging;

namespace Darkraise.Imaging.Benchmarks.Rows;

// FR-TOOL-10 / doc 05 §Threading: a content-aware fill of a square hole on a 24 MP photograph-like
// document, timed from ContentAwareFill.RunAsync to its committed result. Informational: doc 05 targets
// "low single-digit seconds" for a 1 MP hole on reference hardware, and this machine is not that.
//
// The fixture is random noise through a JPEG, as open.jpeg24's is, so every patch is real content and
// the search cannot short-cut on flat tiles. Each timed run is undone before the next, so every run
// fills the same picture.
//
// BUILD CONFIGURATION IS PART OF THE MEASUREMENT, as for panzoom.frame: see EngineBuildGuard.
public sealed class InpaintFillBenchRow : BenchRow
{
    private readonly int _width;
    private readonly int _height;
    private readonly int _hole;
    private readonly int _runs;
    private readonly bool _requireOptimizedEngine;

    public InpaintFillBenchRow(
        int width = 6000,
        int height = 4000,
        int hole = 500,
        int runs = 5,
        bool requireOptimizedEngine = true
    )
    {
        _width = width;
        _height = height;
        _hole = hole;
        _runs = runs;
        _requireOptimizedEngine = requireOptimizedEngine;
    }

    public override string Id => "inpaint.fill";

    public override BenchSample Measure()
    {
        if (_requireOptimizedEngine)
            EngineBuildGuard.RequireOptimizedEngine("Content-Aware Fill");
        string path = WriteNoiseJpeg(_width, _height);

        // Sync-over-async is safe here: this runs in the dfverify console and test infra, never inside
        // the app, so there is no SynchronizationContext to deadlock against.
        EngineRuntime? engine = null;
        try
        {
            engine = BenchEngines.Create(new EngineOptions());
            var doc = engine.Documents.OpenAsync(path).GetAwaiter().GetResult().Document;
            var layer = doc.CurrentRevision.Root.Children[0].Id;
            double x = (_width - _hole) / 2.0,
                y = (_height - _hole) / 2.0;
            doc.ExecuteAsync(
                    new SetSelectionShapeCommand(
                        new RectangleShape(new RectD(x, y, _hole, _hole)),
                        SelectionCombineMode.Replace,
                        antiAlias: false
                    )
                )
                .GetAwaiter()
                .GetResult();
            var request = new ContentAwareFillRequest(layer, false, 1f);

            Fill(doc, request); // warm-up
            var samples = new double[_runs];
            for (int i = 0; i < _runs; i++)
            {
                var sw = Stopwatch.StartNew();
                Fill(doc, request);
                sw.Stop();
                samples[i] = sw.Elapsed.TotalMilliseconds;
            }
            Array.Sort(samples);
            double p99 = samples[Math.Min(samples.Length - 1, (int)(samples.Length * 0.99))];
            return new BenchSample(samples[samples.Length / 2], p99, null, _runs) { Worst = samples[^1] };
        }
        finally
        {
            engine?.DisposeAsync().AsTask().GetAwaiter().GetResult();
            File.Delete(path);
        }
    }

    /// <summary>
    /// Random noise through a JPEG, written to a temporary file the caller deletes: every patch is real
    /// content, so the search cannot short-cut on flat tiles.
    /// </summary>
    internal static string WriteNoiseJpeg(int width, int height)
    {
        var size = new SizeI(width, height);
        byte[] pixels = GC.AllocateUninitializedArray<byte>(checked(width * height * 4));
        new Random(17).NextBytes(pixels);
        for (int i = 3; i < pixels.Length; i += 4)
            pixels[i] = 255;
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
        string path = Path.Combine(Path.GetTempPath(), $"df-inpaintbench-{Guid.NewGuid():N}.jpg");
        File.WriteAllBytes(path, jpeg);
        return path;
    }

    private static void Fill(Document doc, ContentAwareFillRequest request)
    {
        var result = ContentAwareFill.RunAsync(doc, request, null, default).GetAwaiter().GetResult();
        if (!result.Succeeded)
            throw new InvalidOperationException($"inpaint.fill: the fill was refused: {result.Failure?.Message}");
        doc.History.UndoAsync().GetAwaiter().GetResult();
    }
}
