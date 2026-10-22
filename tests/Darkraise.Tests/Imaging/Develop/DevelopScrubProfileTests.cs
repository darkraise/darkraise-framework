using System.Diagnostics;
using System.Runtime.InteropServices;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Tests.Develop;

// Where a develop scrub frame's time goes (v0.38 spec §3.1). Run by hand, in Release, with
// DARKRAISE_SCRUB_PROFILE=1, and read the file it writes; it measures time, so it asserts nothing. The level-2
// tiles of the 1600 x 1000 fit view run one at a time here, where the viewport runs them in parallel: this
// says where the work goes, and the bench rows say how long a frame takes.
public sealed class DevelopScrubProfileTests
{
    private const int Width = 6000;
    private const int Height = 4000;
    private const int Level = 2;
    private const int Repeats = 5;
    private const int S = TileFormat.TileSize;

    private static readonly DevelopParameters Colour = DevelopParameters.Defaults with
    {
        Tone = DevelopParameters.Defaults.Tone with { ExposureEv = 0.5 },
    };

    private static readonly DevelopParameters Detail = Colour with
    {
        Presence = new PresenceSettings { Clarity = 30, Dehaze = 20 },
        Detail = new DetailSettings
        {
            Sharpening = new SharpeningSettings { Amount = 60, Masking = 10 },
            NoiseReduction = new NoiseReductionSettings { Luminance = 30, Color = 25 },
        },
    };

    private static readonly DevelopParameters Texture = Detail with
    {
        Presence = Detail.Presence with { Texture = 50 },
        Detail = Detail.Detail with
        {
            NoiseReduction = Detail.Detail.NoiseReduction with
            {
                LuminanceDetail = 25,
                LuminanceContrast = 40,
                ColorDetail = 25,
                ColorSmoothness = 75,
            },
        },
    };

    [Fact]
    public void ProfileAScrubFrame()
    {
        Assert.SkipUnless(
            Environment.GetEnvironmentVariable("DARKRAISE_SCRUB_PROFILE") == "1",
            "a hand-run profile: set DARKRAISE_SCRUB_PROFILE=1"
        );
        var report = new List<string>
        {
            $"{DateTime.UtcNow:yyyy-MM-dd HH:mm} UTC, machine {Environment.MachineName}, {RuntimeInformation.FrameworkDescription}",
            $"fixture {Width} x {Height}, level {Level}, {Tiles().Count()} tiles, median of {Repeats} runs after one warm-up, ms",
        };
        using (var textured = DevelopTestHarness.WithPaintedSource(Width, Height, BenchTexture))
        {
            ProfileSpatial(textured, "detail", Detail, report);
            ProfileSpatial(textured, "texture", Texture, report);
        }
        using (var white = DevelopTestHarness.WithSolidSource(Width, Height, 255, 255, 255))
            ProfileColour(white, report);
        File.WriteAllLines(Path.Combine(Path.GetTempPath(), "v0.38-profile.txt"), report);
    }

    private static (byte B, byte G, byte R) BenchTexture(int x, int y)
    {
        uint hash = (uint)(x * 73856093) ^ (uint)(y * 19349663);
        hash ^= hash >> 13;
        hash *= 0x5bd1e995;
        hash ^= hash >> 15;
        int noise = (int)(hash % 25) - 12;
        int block = ((x / 509) + (y / 373)) % 2 == 0 ? 0 : 50;
        int ramp = 40 + 120 * x / Width + 40 * y / Height;
        int ripple = (int)(20 * Math.Sin(x * 0.21 + 3 * Math.Sin(y * 0.05)));
        int v = ramp + block + ripple + noise;
        return (Clamp(v * 4 / 5), Clamp(v), Clamp(v * 11 / 10));

        static byte Clamp(int v) => (byte)Math.Clamp(v, 0, 255);
    }

    private static IEnumerable<TileIndex> Tiles()
    {
        int across = (CoarseLevel.CeilShift(Width, Level) + S - 1) / S,
            down = (CoarseLevel.CeilShift(Height, Level) + S - 1) / S;
        for (int ty = 0; ty < down; ty++)
        for (int tx = 0; tx < across; tx++)
            yield return new TileIndex(tx, ty);
    }

    private static RectI Rect(TileIndex tile) => new(tile.X * S, tile.Y * S, S, S);

    private static double WarmCoarse(
        CompiledDevelopPlan plan,
        IDevelopLevelSource pyramid,
        PlanePool pool,
        CoarseTeam? team,
        CancellationToken ct
    )
    {
        var times = new List<double>();
        for (int run = 0; run <= Repeats; run++)
        {
            long start = Stopwatch.GetTimestamp();
            CoarsePass.Build(plan, pyramid, pool, team, ct);
            if (run > 0)
                times.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        }
        times.Sort();
        return times[times.Count / 2];
    }

    private static void ProfileSpatial(DevelopTestHarness h, string name, DevelopParameters look, List<string> report)
    {
        var ct = TestContext.Current.CancellationToken;
        var plan = CompiledDevelopPlan.Compile(look, PixelDepth.Unorm8, Matrix3.SRgbToXyz);
        var pool = new PlanePool();
        using var pyramid = h.CreateSourcePyramid();
        long coarseStart = Stopwatch.GetTimestamp();
        var coarse = CoarsePass.Build(plan, pyramid, pool, ct);
        report.Add($"{name} coarse build (once per key) {Stopwatch.GetElapsedTime(coarseStart).TotalMilliseconds:0.0}");
        report.Add($"{name} coarse build, warm, serial {WarmCoarse(plan, pyramid, pool, team: null, ct):0.0}");
        using (var team = CoarseTeam.Create())
            report.Add($"{name} coarse build, warm, on a team {WarmCoarse(plan, pyramid, pool, team, ct):0.0}");
        int margin = SpatialTileRenderer.MarginAt(plan.Spatial, Level);
        var dst = new byte[TileFormat.Bgra8.BytesPerTile];
        var runs = new List<Dictionary<string, double>>();
        for (int run = 0; run <= Repeats; run++)
        {
            var steps = new Dictionary<string, double>(StringComparer.Ordinal);
            foreach (var tile in Tiles())
            {
                long mark = Stopwatch.GetTimestamp();
                SpatialTileRenderer.RenderRegion(
                    plan,
                    pyramid,
                    coarse,
                    Level,
                    Rect(tile),
                    dst,
                    S * 4,
                    pool,
                    ct,
                    trace: step =>
                    {
                        long now = Stopwatch.GetTimestamp();
                        Add(steps, step, Stopwatch.GetElapsedTime(mark, now).TotalMilliseconds);
                        mark = now;
                    }
                );
                Add(steps, "front lookup", Time(() => FrontLookups(pyramid, Rect(tile), margin, ct)));
                Add(steps, "back lookup", Time(() => BackLookups(pyramid, Rect(tile), dst, ct)));
            }
            if (run > 0)
                runs.Add(steps);
        }
        foreach (string step in runs[0].Keys)
            report.Add($"{name} {step} {Median(runs.Select(r => r[step])):0.0}");
    }

    private static void ProfileColour(DevelopTestHarness h, List<string> report)
    {
        var ct = TestContext.Current.CancellationToken;
        var plan = CompiledDevelopPlan.Compile(Colour, PixelDepth.Unorm8, Matrix3.SRgbToXyz);
        using var pyramid = h.CreateSourcePyramid();
        var dst = new byte[TileFormat.Bgra8.BytesPerTile];
        var runs = new List<double>();
        for (int run = 0; run <= Repeats; run++)
        {
            double ms = 0;
            foreach (var tile in Tiles())
            {
                using var lease = pyramid.GetTile(Level, tile, ct);
                long start = Stopwatch.GetTimestamp();
                for (int y = 0; y < S; y++)
                    plan.ProcessRow(lease.Pixels.Slice(y * S * 4, S * 4), dst.AsSpan(y * S * 4, S * 4));
                ms += Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            }
            if (run > 0)
                runs.Add(ms);
        }
        report.Add($"colour row loop {Median(runs):0.0}");
    }

    // LevelPixels.ReadFront's tile fetch alone, over the region and its margin.
    private static int FrontLookups(IDevelopLevelSource source, RectI region, int margin, CancellationToken ct)
    {
        using var pixels = new LevelPixels(source, Level, ct);
        int sum = 0;
        for (int j = 0; j < region.Height + 2 * margin; j++)
        for (int i = 0; i < region.Width + 2 * margin; i++)
            sum += pixels.ClampedPixel(region.X - margin + i, region.Y - margin + j)[0];
        return sum;
    }

    // WriteBack's ClampedPixel and Slice alone, over the region.
    private static int BackLookups(IDevelopLevelSource source, RectI region, byte[] dst, CancellationToken ct)
    {
        using var pixels = new LevelPixels(source, Level, ct);
        int sum = 0;
        for (int j = 0; j < region.Height; j++)
        for (int i = 0; i < region.Width; i++)
        {
            var target = dst.AsSpan(j * S * 4 + i * 4, 4);
            target[3] = pixels.ClampedPixel(region.X + i, region.Y + j)[3];
            sum += target[3];
        }
        return sum;
    }

    private static double Time(Func<int> work)
    {
        long start = Stopwatch.GetTimestamp();
        GC.KeepAlive(work());
        return Stopwatch.GetElapsedTime(start).TotalMilliseconds;
    }

    private static void Add(Dictionary<string, double> steps, string step, double ms) =>
        steps[step] = steps.GetValueOrDefault(step) + ms;

    private static double Median(IEnumerable<double> values)
    {
        var sorted = values.Order().ToArray();
        return sorted[(sorted.Length - 1) / 2];
    }
}
