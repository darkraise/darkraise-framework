using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Ops.Paint.Inpainting;
using Xunit;

namespace Darkraise.Imaging.Tests.Paint.Inpainting;

/// <summary>
/// The inpainting core on generated scenes, each with a measured pass condition (spec §5.1). The object
/// being removed is a magenta block that appears nowhere else, so any trace of it in the result fails.
/// </summary>
public sealed class InpainterTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private delegate (float R, float G, float B) Scene(int x, int y);

    private static InpaintRequest Request(
        int w,
        int h,
        Scene scene,
        (int X, int Y, int W, int H) hole,
        InpaintOptions? options = null
    )
    {
        var rgba = new float[w * h * 4];
        var holeMask = new byte[w * h];
        var available = new byte[w * h];
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            int i = y * w + x;
            var (r, g, b) = scene(x, y);
            rgba[i * 4] = r;
            rgba[i * 4 + 1] = g;
            rgba[i * 4 + 2] = b;
            rgba[i * 4 + 3] = 1f;
            available[i] = 1;
            if (x >= hole.X && x < hole.X + hole.W && y >= hole.Y && y < hole.Y + hole.H)
            {
                holeMask[i] = 1;
                rgba[i * 4] = 1f;
                rgba[i * 4 + 1] = 0f;
                rgba[i * 4 + 2] = 1f;
            }
        }
        return new InpaintRequest(w, h, rgba, holeMask, available, options ?? new InpaintOptions());
    }

    private static float Channel(ushort[] px, int w, int x, int y, int c) =>
        px[(y * w + x) * 4 + c] / 65535f;

    private static float Noise(ulong seed, int x, int y) =>
        InpaintHash.Range(InpaintHash.Mix(seed, x, y, 0, 0, 0), 0, 1000) / 1000f;

    [Fact]
    public void AFlatColourFillsToExactlyThatColour()
    {
        var req = Request(96, 96, (_, _) => (0.4f, 0.6f, 0.2f), (40, 40, 16, 16));

        var px = Inpainter.Run(req, null, Ct);

        for (int y = 40; y < 56; y++)
        for (int x = 40; x < 56; x++)
        {
            Assert.Equal((ushort)Math.Round(0.4f * 65535.0), px[(y * 96 + x) * 4]);
            Assert.Equal((ushort)Math.Round(0.6f * 65535.0), px[(y * 96 + x) * 4 + 1]);
            Assert.Equal((ushort)Math.Round(0.2f * 65535.0), px[(y * 96 + x) * 4 + 2]);
            Assert.Equal((ushort)65535, px[(y * 96 + x) * 4 + 3]);
        }
    }

    [Fact]
    public void AHorizontalGradientContinuesAcrossTheHole()
    {
        const int w = 128;
        var req = Request(w, 96, (x, _) => (x / 127f, 0.5f, 1f - x / 127f), (54, 38, 20, 20));

        var px = Inpainter.Run(req, null, Ct);

        for (int y = 38; y < 58; y++)
        for (int x = 54; x < 74; x++)
            Assert.InRange(MathF.Abs(Channel(px, w, x, y, 0) - x / 127f), 0f, 2f / 255f);
    }

    [Fact]
    public void VerticalStripesComeBackWithTheirPeriod()
    {
        const int w = 160,
            h = 160;
        Scene stripes = (x, _) => (x % 12 < 6 ? 0.9f : 0.1f, 0.5f, 0.5f);
        var req = Request(w, h, stripes, (60, 60, 40, 40));

        var px = Inpainter.Run(req, null, Ct);

        double err = 0;
        int n = 0;
        for (int y = 60; y < 100; y++)
        for (int x = 60; x < 100; x++)
        {
            err += MathF.Abs(Channel(px, w, x, y, 0) - stripes(x, y).R);
            n++;
        }
        Assert.True(err / n < 6.0 / 255.0, $"mean absolute error {err / n * 255:F2}/255");
    }

    [Fact]
    public void ANoiseTextureKeepsItsStatisticsAndHasNoSeam()
    {
        const int w = 192,
            h = 192;
        Scene noise = (x, y) =>
        {
            float v = Noise(99, x, y);
            return (v, v * 0.5f + 0.25f, 1f - v);
        };
        var req = Request(w, h, noise, (64, 64, 64, 64));

        var px = Inpainter.Run(req, null, Ct);

        static (double Mean, double Sd) Stats(IEnumerable<float> v)
        {
            var a = v.ToArray();
            double m = a.Average();
            return (m, Math.Sqrt(a.Select(x => (x - m) * (x - m)).Average()));
        }
        var inside = Stats(
            from y in Enumerable.Range(64, 64)
            from x in Enumerable.Range(64, 64)
            select Channel(px, w, x, y, 0)
        );
        var outside = Stats(
            from y in Enumerable.Range(0, 48)
            from x in Enumerable.Range(0, w)
            select noise(x, y).R
        );
        Assert.InRange(inside.Mean, outside.Mean * 0.9, outside.Mean * 1.1);
        Assert.InRange(inside.Sd, outside.Sd * 0.9, outside.Sd * 1.1);

        double texStep = (
            from y in Enumerable.Range(0, 48)
            from x in Enumerable.Range(0, w - 1)
            select Math.Abs(noise(x + 1, y).R - noise(x, y).R)
        ).Average();
        double seam = (
            from y in Enumerable.Range(64, 64)
            select Math.Abs(Channel(px, w, 64, y, 0) - Channel(px, w, 63, y, 0))
        ).Average();
        Assert.True(
            seam <= 1.5 * texStep,
            $"seam step {seam:F3} against texture step {texStep:F3}"
        );
    }

    [Fact]
    public void TheOutputDoesNotDependOnThreadCount()
    {
        Scene noise = (x, y) =>
        {
            float v = Noise(5, x, y);
            return (v, v, v);
        };
        InpaintRequest Make(int threads) =>
            Request(
                128,
                128,
                noise,
                (40, 40, 48, 48),
                new InpaintOptions { MaxDegreeOfParallelism = threads }
            );

        var one = Inpainter.Run(Make(1), null, Ct);
        var many = Inpainter.Run(Make(8), null, Ct);
        var again = Inpainter.Run(Make(8), null, Ct);

        Assert.Equal(one, many);
        Assert.Equal(many, again);
    }

    [Fact]
    public void AHoleTouchingTheEdgeStillFills()
    {
        const int w = 96;
        var req = Request(w, 96, (_, _) => (0.3f, 0.3f, 0.3f), (0, 30, 20, 20));

        var px = Inpainter.Run(req, null, Ct);

        Assert.Equal((ushort)Math.Round(0.3f * 65535.0), px[(40 * w + 0) * 4]);
    }

    [Fact]
    public void NothingToSampleRefuses()
    {
        var req = Request(32, 32, (_, _) => (0.5f, 0.5f, 0.5f), (0, 0, 32, 32));

        var ex = Assert.Throws<InpaintException>(() => Inpainter.Run(req, null, Ct));
        Assert.Equal(InpaintErrorReason.NothingToSample, ex.Reason);
    }

    [Fact]
    public void AnAlreadyCancelledTokenThrowsBeforeAnyWork()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var req = Request(64, 64, (_, _) => (0.5f, 0.5f, 0.5f), (20, 20, 16, 16));

        Assert.ThrowsAny<OperationCanceledException>(() => Inpainter.Run(req, null, cts.Token));
    }

    [Fact]
    public void CancellingDuringALevelStopsTheRun()
    {
        using var cts = new CancellationTokenSource();
        var progress = new SyncProgress(p =>
        {
            if (p.Phase.StartsWith("Level", StringComparison.Ordinal))
                cts.Cancel();
        });
        var req = Request(128, 128, (x, _) => (x / 127f, 0.5f, 0.5f), (40, 40, 48, 48));

        Assert.ThrowsAny<OperationCanceledException>(() => Inpainter.Run(req, progress, cts.Token));
    }

    [Fact]
    public void ProgressRunsFromAnalyzingToBlending()
    {
        var phases = new List<string>();
        var req = Request(96, 96, (_, _) => (0.5f, 0.5f, 0.5f), (40, 40, 16, 16));

        Inpainter.Run(req, new SyncProgress(p => phases.Add(p.Phase)), Ct);

        Assert.Equal("Analyzing", phases[0]);
        Assert.Contains(phases, p => p.StartsWith("Level 1 of", StringComparison.Ordinal));
        Assert.Equal("Blending", phases[^1]);
    }

    private sealed class SyncProgress(Action<OperationProgress> onReport)
        : IProgress<OperationProgress>
    {
        public void Report(OperationProgress value) => onReport(value);
    }
}
