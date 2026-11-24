using System.Collections.Immutable;
using System.Diagnostics;
using Darkraise.Imaging;
using Darkraise.Imaging.Compositing;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Transforms;
using Darkraise.Imaging.Viewports;
using Darkraise.Win32UI.Imaging;

namespace Darkraise.Imaging.Benchmarks.Rows;

// FR-XFRM-05 says Free Transform's interactive preview must "meet NFR-04", but NFR-04's own interaction
// matrix (docs/requirements.md) names only dab latency, pan/zoom, slider scrub, and recomposite — it carries
// no transform-preview row. Per the decision-log ruling, the CLASS still binds even though the matrix omits
// the row: this benchmark (and move.drag) is pinned to the same 60 fps interactive class panzoom.frame and
// the spike rows already use, i.e. a 16.67 ms frame budget, expressed in milliseconds rather than fps for
// the same reason PanZoomFrameBenchRow documents: BenchmarkHarness compares `sample.Value <= target.Target`
// with no direction concept, so an fps row would pass exactly when the app got slower.
//
// An ENGINE row, not an app row: BeginTransform, Update, and the resulting preview all run inside
// Darkraise.Imaging, so this hosts an EngineRuntime in-process rather than spawning Darkfoto.App — mirrors
// panzoom.frame's process-driving approach exactly, differing only in the gesture driven.
//
// WHAT THIS TIMES. From IInteractiveSession.Update to delivery of the frame that shows it, on a viewport attached
// to a 24 MP photograph-like document, stepped: each step waits for the preview-quality
// frame that shows it, so the refine pass that follows a step cannot stand in for the next one. The preview draws the target
// through its map at the viewport's pyramid level, so this is the cost a person dragging a handle sees, minus the
// blit onto a real window.
//
// THE WARM-UP IS ITS OWN FIGURE. Ctrl+T builds the target's tiles at the viewport's level in the background. The
// row waits for that before stepping, reports its duration as WarmUpMs, and so keeps it out of the P99, which is
// the second-largest of the samples and would otherwise be set by the first step alone.
//
// THE CONTENT IS NOT UNIFORM. The old row transformed a uniform white layer, which a preview that shortcuts
// uniform tiles would draw for free. This row opens a JPEG of smooth gradients under noise, so every tile is real.
//
// BUILD CONFIGURATION IS PART OF THE MEASUREMENT, same as panzoom.frame: this row inherits whatever
// configuration hosted it. See EngineBuildGuard.
public enum TransformPreviewVariant
{
    FitAffine,
    ActualAffine,
    FitPerspective,
}

public sealed class TransformPreviewBenchRow : BenchRow
{
    private readonly TransformPreviewVariant _variant;
    private readonly int _width;
    private readonly int _height;
    private readonly int _steps;
    private readonly SizeI _output;
    private readonly bool _requireOptimizedEngine;

    public TransformPreviewBenchRow(
        TransformPreviewVariant variant = TransformPreviewVariant.FitAffine,
        int width = 6000,
        int height = 4000,
        int steps = 60,
        int outputWidth = 1600,
        int outputHeight = 1000,
        bool requireOptimizedEngine = true
    )
    {
        _variant = variant;
        _width = width;
        _height = height;
        _steps = steps;
        _output = new SizeI(outputWidth, outputHeight);
        _requireOptimizedEngine = requireOptimizedEngine;
    }

    public override string Id =>
        _variant switch
        {
            TransformPreviewVariant.ActualAffine => "transform.preview.actual",
            TransformPreviewVariant.FitPerspective => "transform.preview.perspective",
            _ => "transform.preview",
        };

    public int? FramesMeasured { get; private set; }
    public double? ShapeRange { get; private set; }
    public double? WarmUpMs { get; private set; }
    public double? MedianMs { get; private set; }

    public override BenchSample Measure()
    {
        if (_requireOptimizedEngine)
            EngineBuildGuard.RequireOptimizedEngine("Free Transform");

        string path = WritePhotograph();
        EngineRuntime? engine = null;
        ViewportView? viewport = null;
        try
        {
            engine = BenchEngines.Create(new EngineOptions());
            var doc = engine.Documents.OpenAsync(path).GetAwaiter().GetResult().Document;
            var targetId = doc.CurrentRevision.Root.Children[0].Id;

            using var arrived = new ManualResetEventSlim(false);
            bool previewOnly = false;
            void OnFrame(ViewportFrameLease lease)
            {
                bool counts = !Volatile.Read(ref previewOnly) || lease.IsPreviewQuality;
                lease.Dispose();
                if (counts)
                    arrived.Set();
            }

            double scale;
            RectD visible;
            if (_variant == TransformPreviewVariant.ActualAffine)
            {
                scale = 1.0;
                visible = new RectD(
                    (_width - _output.Width) / 2.0,
                    (_height - _output.Height) / 2.0,
                    _output.Width,
                    _output.Height
                );
            }
            else
            {
                scale = Math.Min((double)_output.Width / _width, (double)_output.Height / _height);
                visible = new RectD(0, 0, _width, _height);
            }
            viewport = doc.CreateViewport(new ViewportSpec(visible, scale, _output, MonitorProfileId.Default));
            viewport.FrameAvailable += OnFrame;
            viewport.RequestFullFrame();
            WaitForFrame(arrived, step: -1);

            bool perspective = _variant == TransformPreviewVariant.FitPerspective;
            long warmBegin = Stopwatch.GetTimestamp();
            using var session = doc.BeginTransform(
                new TransformDescriptor
                {
                    Target = TransformTarget.Layers(ImmutableArray.Create(targetId)),
                    Kind = perspective ? TransformKind.Homography : TransformKind.Affine,
                    PreviewLevelHint = PyramidLevels.SelectLevel(scale),
                }
            );
            if (!session.WarmUp.Wait(TimeSpan.FromSeconds(60)))
                throw new InvalidOperationException($"{Id}: the warm-up did not finish within 60 s.");
            WarmUpMs = Stopwatch.GetElapsedTime(warmBegin).TotalMilliseconds;

            // Untimed: the warm-up only builds tiles, so the per-pixel preview code would otherwise be
            // JIT-compiled inside the first timed step.
            Volatile.Write(ref previewOnly, true);
            arrived.Reset();
            session.Update(
                perspective
                    ? InteractiveInput.HomographyCorners(QuadAt(Phase(1)))
                    : InteractiveInput.AffineMatrix(MatrixAt(Phase(1)))
            );
            WaitForFrame(arrived, step: -1);

            var samples = new double[_steps];
            double minT = double.MaxValue,
                maxT = double.MinValue;
            for (int i = 0; i < _steps; i++)
            {
                arrived.Reset();
                double t = Phase(i + 1);
                minT = Math.Min(minT, t);
                maxT = Math.Max(maxT, t);
                var input = perspective
                    ? InteractiveInput.HomographyCorners(QuadAt(t))
                    : InteractiveInput.AffineMatrix(MatrixAt(t));
                long begin = Stopwatch.GetTimestamp();
                session.Update(input);
                WaitForFrame(arrived, i);
                samples[i] = Stopwatch.GetElapsedTime(begin).TotalMilliseconds;
            }
            session.Cancel();

            FramesMeasured = _steps;
            ShapeRange = maxT - minT;
            double mean = samples.Average();
            int slowest = Array.IndexOf(samples, samples.Max());
            Array.Sort(samples);
            MedianMs = samples[samples.Length / 2];
            // Value is the P99 sample, which for every count this row runs at is the second-largest: one
            // outlier is discarded, no more. Worst carries the maximum.
            double p99 = samples[(int)Math.Floor(0.99 * (samples.Length - 1))];
            Console.WriteLine(
                FormattableString.Invariant(
                    $"INFO {Id} median={MedianMs:F2}ms warmUp={WarmUpMs:F0}ms samples={samples.Length} slowestStep={slowest}"
                )
            );
            return new BenchSample(p99, p99, mean > 0 ? 1000.0 / mean : null, _steps) { Worst = samples[^1] };
        }
        finally
        {
            viewport?.Dispose();
            engine?.DisposeAsync().AsTask().GetAwaiter().GetResult();
            try
            {
                File.Delete(path);
            }
            catch (IOException) { }
        }
    }

    // Identity -> peak -> identity as a triangle wave over the run: a regression confined to the way back
    // would not move a gesture that only ever grew.
    private double Phase(int step)
    {
        double phase = _steps <= 1 ? 0 : 2.0 * step / _steps;
        return phase <= 1 ? phase : 2 - phase;
    }

    private Matrix3x2D MatrixAt(double t)
    {
        var centre = new PointD(_width / 2.0, _height / 2.0);
        double scale = 1.0 + (t * 0.5);
        return Matrix3x2D.Rotation(t * 20 * Math.PI / 180, centre) * Matrix3x2D.Scale(scale, scale, centre);
    }

    // The two top corners pulled toward each other by up to a fifth of the width: a perspective pull.
    private QuadD QuadAt(double t)
    {
        double pinch = t * _width / 5.0;
        return new QuadD(
            new PointD(pinch, 0),
            new PointD(_width - pinch, 0),
            new PointD(_width, _height),
            new PointD(0, _height)
        );
    }

    private string WritePhotograph()
    {
        var size = new SizeI(_width, _height);
        byte[] pixels = GC.AllocateUninitializedArray<byte>(checked(_width * _height * 4));
        var noise = new Random(27);
        for (int y = 0; y < _height; y++)
        for (int x = 0; x < _width; x++)
        {
            int o = ((y * _width) + x) * 4;
            int n = noise.Next(-12, 13);
            pixels[o] = (byte)Math.Clamp((x * 255 / _width) + n, 0, 255);
            pixels[o + 1] = (byte)Math.Clamp((y * 255 / _height) + n, 0, 255);
            pixels[o + 2] = (byte)Math.Clamp(((x + y) * 255 / (_width + _height)) + n, 0, 255);
            pixels[o + 3] = 255;
        }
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
        string path = Path.Combine(Path.GetTempPath(), $"df-transformbench-{Guid.NewGuid():N}.jpg");
        File.WriteAllBytes(path, jpeg);
        return path;
    }

    private static void WaitForFrame(ManualResetEventSlim arrived, int step)
    {
        // Bounded so a wedged render fails the row loudly instead of hanging the whole benchmark run.
        if (!arrived.Wait(TimeSpan.FromSeconds(30)))
            throw new InvalidOperationException($"The Free Transform viewport produced no frame within 30 s (step {step}).");
    }
}
