using System.Diagnostics;
using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Selections;
using Darkraise.Imaging.Selections.Commands;
using Darkraise.Imaging.Viewports;

namespace Darkraise.Imaging.Benchmarks.Rows;

// NFR-04: pan and zoom must hold 60 fps, which is a 16.67 ms frame budget. The row reports FRAME TIME in
// milliseconds because the harness compares `sample.Value <= target.Target` with no direction concept, so a
// frames-per-second row would gate backwards and pass whenever the app was slow. SustainedFps carries the
// rate for human readers only; the gate reads the milliseconds.
//
// An ENGINE row, not an app row: pan and zoom are a viewport re-spec plus a composite, all of which the
// engine owns, so it hosts an EngineRuntime in-process rather than spawning Darkfoto.App.
//
// DISCLOSED FIDELITY GAP. The row IS gated -- its P99 reads 3.7-4.5 ms against the 16.67 ms budget, and it
// clears on the raw MAXIMUM too (5.2 ms), so the gate does not lean on the percentile being a percentile
// (see Measure() on how little that statistic actually discards) -- but the gap bounds what a PASS means:
//  * There is no window. The measured interval is `ViewportView.Update` → the resulting frame's delivery to
//    FrameAvailable, which excludes the blit and paint of that frame onto a real surface. Like tab.switch,
//    the number is a LOWER BOUND on the perceived frame time, not the NFR-04 figure.
//  * The gesture is stepped, not streamed: each step waits for its own frame before the next re-spec is
//    issued. A real gesture supersedes in-flight renders, so this measures per-frame production latency in
//    isolation rather than throughput under continuous input.
// Reading a pass here as evidence that NFR-04 holds would be wrong; the gate catches a REGRESSION in the
// frame-production path, and nothing more. A failure is real, a pass is not a proof.
//
// BUILD CONFIGURATION IS PART OF THE MEASUREMENT, and unlike the app rows this one cannot resolve its own
// binary — it composites in-process, so it inherits whatever configuration its host was built in. An
// unoptimized Darkraise.Imaging costs about 3x here, because RenderDirector's per-byte scalar tile copy
// dominates every frame; the ratio was established by a Debug/Release pair reading 41.1 ms against
// 10.1-14.0 ms as worst-of-60. Neither absolute figure is current -- this row now reads 3.7-4.5 ms as a
// Release P99 -- but the ratio is the load-bearing part: Measure() refuses to report a number from a Debug
// engine rather than publish one that is off by a factor.
public sealed class PanZoomFrameBenchRow : BenchRow
{
    private readonly int _width;
    private readonly int _height;
    private readonly int _steps;
    private readonly SizeI _output;
    private readonly bool _requireOptimizedEngine;
    private readonly bool _quickMask;

    public PanZoomFrameBenchRow(
        int width = 6000,
        int height = 4000,
        int steps = 60,
        int outputWidth = 1600,
        int outputHeight = 1000,
        bool requireOptimizedEngine = true,
        bool quickMask = false
    )
    {
        _width = width;
        _height = height;
        _steps = steps;
        _output = new SizeI(outputWidth, outputHeight);
        _requireOptimizedEngine = requireOptimizedEngine;
        _quickMask = quickMask;
    }

    public override string Id => _quickMask ? "panzoom.frame.quickmask" : "panzoom.frame";

    // Test-only proof of real work, mirroring the other rows: a stubbed Measure() returning a plausible
    // BenchSample leaves these null, and a gesture that never moved leaves ScaleRange at 0.
    public int? FramesMeasured { get; private set; }
    public double? ScaleRange { get; private set; }

    /// <summary>
    /// True when the loaded Darkraise.Imaging was JIT-optimizable. See <see cref="EngineBuildGuard"/>.
    /// </summary>
    public static bool EngineIsOptimized => EngineBuildGuard.EngineIsOptimized;

    public override BenchSample Measure()
    {
        if (_requireOptimizedEngine)
            EngineBuildGuard.RequireOptimizedEngine("pan/zoom");

        // Sync-over-async as in OpenJpeg24BenchRow: test infrastructure, never the app, so NFR-19 does not
        // apply and there is no SynchronizationContext to deadlock against.
        EngineRuntime? engine = null;
        ViewportView? viewport = null;
        try
        {
            engine = global::Darkraise.Imaging.Testing.TestEngines.Create(new EngineOptions());
            var doc = engine
                .Documents.CreateAsync(
                    new SizeI(_width, _height),
                    72,
                    ColorDepth.Bpc8,
                    ColorProfileId.SRgb,
                    BackgroundFill.White,
                    CancellationToken.None
                )
                .GetAwaiter()
                .GetResult();
            if (_quickMask)
            {
                // A soft-edged selection, so the overlay pass reads non-uniform mask tiles along its edge as
                // well as uniform ones inside and out.
                Run(
                    doc,
                    new SetSelectionShapeCommand(
                        new EllipseShape(new RectD(_width * 0.25, _height * 0.25, _width * 0.5, _height * 0.5)),
                        SelectionCombineMode.Replace,
                        featherRadius: 8
                    )
                );
                Run(doc, new EnterQuickMaskCommand(new ColorRgba(255, 0, 0, 255), 0.5f));
            }

            using var arrived = new ManualResetEventSlim(false);
            void OnFrame(ViewportFrameLease lease)
            {
                lease.Dispose();
                arrived.Set();
            }

            double fit = Math.Min((double)_output.Width / _width, (double)_output.Height / _height);
            double minScale = 0,
                maxScale = 0;

            viewport = doc.CreateViewport(SpecAt(0, fit, out _));
            viewport.FrameAvailable += OnFrame;
            viewport.RequestFullFrame();
            WaitForFrame(arrived, step: -1); // warm-up frame; timing it would measure first-composite cost

            var samples = new double[_steps];
            for (int i = 0; i < _steps; i++)
            {
                arrived.Reset();
                var spec = SpecAt(i + 1, fit, out double scale);
                minScale = i == 0 ? scale : Math.Min(minScale, scale);
                maxScale = i == 0 ? scale : Math.Max(maxScale, scale);

                long begin = Stopwatch.GetTimestamp();
                viewport.Update(spec);
                WaitForFrame(arrived, i);
                samples[i] = Stopwatch.GetElapsedTime(begin).TotalMilliseconds;
            }

            FramesMeasured = _steps;
            ScaleRange = maxScale - minScale;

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
            viewport?.Dispose();
            engine?.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
    }

    // A stepped gesture that both pans and zooms: the scale sweeps fit → 1:1 → fit as a triangle wave over
    // the whole run, and the origin walks by co-prime strides so consecutive steps never re-request an
    // already-composited region. The return leg is load-bearing, not symmetry for its own sake — zooming
    // out raises the pyramid level and evicts on the way back to fit, and a regression confined to that
    // direction would not move a monotonic zoom-in at all.
    private ViewportSpec SpecAt(int step, double fit, out double scale)
    {
        double phase = _steps <= 1 ? 0 : 2.0 * step / _steps;
        double t = phase <= 1 ? phase : 2 - phase;
        scale = fit + t * (1.0 - fit);
        double regionWidth = _output.Width / scale;
        double regionHeight = _output.Height / scale;
        double x = Span(_width - regionWidth, step * 137);
        double y = Span(_height - regionHeight, step * 89);
        return new ViewportSpec(new RectD(x, y, regionWidth, regionHeight), scale, _output, MonitorProfileId.Default);
    }

    private static double Span(double range, int offset) => range <= 0 ? 0 : offset % range;

    private static void WaitForFrame(ManualResetEventSlim arrived, int step)
    {
        // Bounded so a wedged render fails the row loudly instead of hanging the whole benchmark run.
        if (!arrived.Wait(TimeSpan.FromSeconds(30)))
            throw new InvalidOperationException($"The pan/zoom viewport produced no frame within 30 s (step {step}).");
    }

    private static void Run(Document doc, DocumentCommand command)
    {
        var result = doc.ExecuteAsync(command).GetAwaiter().GetResult();
        if (!result.Succeeded)
            throw new InvalidOperationException($"{command.DisplayName} failed: {result.Failure?.Message}");
    }
}
