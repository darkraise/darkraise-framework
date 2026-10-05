using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Ops.Paint.Inpainting;
using Darkraise.Imaging.Primitives;
using Xunit;
using static Darkraise.Imaging.Tests.Paint.Inpainting.InpaintTestDocs;

namespace Darkraise.Imaging.Tests.Paint.Inpainting;

/// <summary>
/// Spot heal (FR-TOOL-08) against a real document: the area a stroke heals, what stays bit-for-bit, how a
/// selection restricts it, and the refusals it adds to content-aware fill's.
/// </summary>
public sealed class SpotHealTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // Across the magenta object (40..56, 40..56): at heal radius 9 the capsule covers x 35..61, y 39..57.
    private static readonly PointD[] AcrossTheObject = [new(44, 48), new(52, 48)];

    private static SpotHealRequest Req(
        uint target,
        PointD[]? path = null,
        double radius = 9,
        float hardness = 1f,
        bool all = false,
        InpaintOptions? options = null
    ) => new(new LayerId(target), path ?? AcrossTheObject, radius, hardness, all, options);

    [Theory]
    [InlineData(10, 1f)]
    [InlineData(3, 1f)]
    [InlineData(40, 1f)]
    public void AHardBrushHealsExactlyItsRadius(double radius, float hardness) =>
        Assert.Equal(radius, SpotHeal.HealRadius(radius, hardness), 2);

    [Fact]
    public void ASofterBrushHealsAWiderArea()
    {
        double hard = SpotHeal.HealRadius(10, 1f);
        double mid = SpotHeal.HealRadius(10, 0.5f);
        double soft = SpotHeal.HealRadius(10, 0f);

        Assert.True(mid > hard, $"{mid} should exceed {hard}");
        Assert.True(soft > mid, $"{soft} should exceed {mid}");
        // The tip's one-pixel rim pulls half coverage in to 9.72 (the skirt alone would put it at
        // 10.89), then one feather radius σ = 5 is added.
        Assert.Equal(14.72, mid, 2);
    }

    [Fact]
    public async Task TheStrokeRemovesTheObjectAndNothingBeyondItsRadiusChanges()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(160, 160);
        var doc = DocWith(engine, canvas, Striped(1, canvas, engine.Store));
        // Inside the working rectangle (the band reaches 27 px past the capsule) but outside the capsule.
        (int X, int Y)[] untouched = [(48, 58), (48, 59), (33, 48), (63, 48), (36, 40), (60, 56)];
        var before = untouched.Select(p => Px(doc, 1, p.X, p.Y)).ToArray();

        var result = await SpotHeal.RunAsync(doc, Req(1), null, Ct);

        Assert.True(result.Succeeded, result.Failure?.Message);
        for (int y = 40; y < 56; y++)
        for (int x = 40; x < 56; x++)
            Assert.NotEqual(Magenta, Px(doc, 1, x, y));
        Assert.Equal(before, untouched.Select(p => Px(doc, 1, p.X, p.Y)).ToArray());
    }

    [Fact]
    public async Task OneClickHealsADisc()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(160, 160);
        var doc = DocWith(engine, canvas, Striped(1, canvas, engine.Store));
        var outside = Px(doc, 1, 48, 60);

        var result = await SpotHeal.RunAsync(
            doc,
            Req(1, path: [new(48, 48)], radius: 12),
            null,
            Ct
        );

        Assert.True(result.Succeeded, result.Failure?.Message);
        Assert.NotEqual(Magenta, Px(doc, 1, 48, 48));
        Assert.NotEqual(Magenta, Px(doc, 1, 41, 41));
        Assert.Equal(outside, Px(doc, 1, 48, 60));
    }

    [Fact]
    public async Task OneUndoRestoresThePictureAndHistoryNamesTheHeal()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(160, 160);
        var doc = DocWith(engine, canvas, Striped(1, canvas, engine.Store));

        await SpotHeal.RunAsync(doc, Req(1), null, Ct);

        Assert.Equal("Spot Healing", doc.History.Snapshot.Entries[^1].DisplayName);
        Assert.True((await doc.History.UndoAsync(Ct)).Succeeded);
        Assert.Equal(Magenta, Px(doc, 1, 45, 45));
    }

    [Fact]
    public async Task ASelectionLimitsTheHealToItsInside()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(160, 160);
        var doc = DocWith(engine, canvas, Striped(1, canvas, engine.Store));
        await Select(doc, new RectD(20, 20, 28, 60));

        var result = await SpotHeal.RunAsync(doc, Req(1), null, Ct);

        Assert.True(result.Succeeded, result.Failure?.Message);
        Assert.NotEqual(Magenta, Px(doc, 1, 44, 48));
        Assert.Equal(Magenta, Px(doc, 1, 50, 48));
    }

    [Fact]
    public async Task ASelectionKeepsSamplesInsideIt()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(160, 160);
        var doc = DocWith(engine, canvas, Striped(1, canvas, engine.Store));
        // Everything inside the selection but outside the stroke is magenta, so a heal that respects
        // the selection has nothing else to sample from. Radius 2 leaves the selection's corners whole
        // 7x7 patches to sample; at 3 every patch would touch the hole.
        await Select(doc, new RectD(40, 40, 16, 16));

        var result = await SpotHeal.RunAsync(doc, Req(1, path: [new(48, 48)], radius: 2), null, Ct);

        Assert.True(result.Succeeded, result.Failure?.Message);
        Assert.Equal(Magenta, Px(doc, 1, 48, 48));
    }

    [Fact]
    public async Task WithNothingInsideTheSelectionToSampleTheHealIsRefused()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(160, 160);
        var doc = DocWith(engine, canvas, Striped(1, canvas, engine.Store));
        // At radius 3 every 7x7 patch inside the 16-pixel selection touches the hole. The stripes just
        // outside would serve, so a heal that sampled outside the selection would succeed.
        await Select(doc, new RectD(40, 40, 16, 16));

        var result = await SpotHeal.RunAsync(doc, Req(1, path: [new(48, 48)], radius: 3), null, Ct);

        Assert.Equal("NothingToSample", result.Failure!.Code);
        Assert.Equal("There is nothing around the spot to heal it from.", result.Failure.Message);
    }

    [Theory]
    [InlineData(20, 60)]
    [InlineData(2.5, 14)] // floored at two patches, so even a tiny spot has whole patches to sample
    [InlineData(4.1, 14)]
    [InlineData(10.2, 31)]
    public void TheSampleBandIsThreeBrushRadii(double radius, int band) =>
        Assert.Equal(band, SpotHeal.SampleBand(radius, new InpaintOptions()));

    [Fact]
    public async Task SampleAllLayersWritesOnlyTheEmptyLayerInsideTheStroke()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(160, 160);
        var doc = DocWith(
            engine,
            canvas,
            Striped(1, canvas, engine.Store),
            Empty(2, canvas, engine.Store)
        );
        var baseBefore = Px(doc, 1, 45, 45);

        var result = await SpotHeal.RunAsync(doc, Req(2, all: true), null, Ct);

        Assert.True(result.Succeeded, result.Failure?.Message);
        Assert.Equal(255, Px(doc, 2, 45, 45).A);
        Assert.NotEqual(Magenta, Px(doc, 2, 45, 45));
        Assert.Equal(0, Px(doc, 2, 48, 59).A);
        Assert.Equal(0, Px(doc, 2, 10, 10).A);
        Assert.Equal(baseBefore, Px(doc, 1, 45, 45));
    }

    [Fact]
    public async Task TheResultDoesNotDependOnThreadCount()
    {
        async Task<(int, int, int, int)[]> Heal(int threads)
        {
            await using var engine = NewEngine();
            var canvas = new SizeI(160, 160);
            var doc = DocWith(engine, canvas, Striped(1, canvas, engine.Store));
            var options = new InpaintOptions { MaxDegreeOfParallelism = threads };
            await SpotHeal.RunAsync(doc, Req(1, options: options), null, Ct);
            var pixels = new List<(int, int, int, int)>();
            for (int y = 36; y < 60; y++)
            for (int x = 34; x < 62; x++)
                pixels.Add(Px(doc, 1, x, y));
            return [.. pixels];
        }

        Assert.Equal(await Heal(1), await Heal(4));
    }

    [Fact]
    public async Task AStrokeEntirelyOutsideTheSelectionIsRefused()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(160, 160);
        var doc = DocWith(engine, canvas, Striped(1, canvas, engine.Store));
        await Select(doc, new RectD(100, 100, 20, 20));
        int entries = doc.History.Snapshot.Entries.Length;

        var result = await SpotHeal.RunAsync(doc, Req(1), null, Ct);

        Assert.Equal("OutsideSelection", result.Failure!.Code);
        Assert.Equal(entries, doc.History.Snapshot.Entries.Length);
    }

    [Fact]
    public async Task AStrokeOffTheCanvasIsRefused()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(160, 160);
        var doc = DocWith(engine, canvas, Striped(1, canvas, engine.Store));

        var result = await SpotHeal.RunAsync(doc, Req(1, path: [new(400, 400)]), null, Ct);

        Assert.Equal("OutsideSelection", result.Failure!.Code);
    }

    [Fact]
    public async Task ARefusalNamesTheHealNotTheFill()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(160, 160);
        var doc = DocWith(engine, canvas, Striped(1, canvas, engine.Store));

        var result = await SpotHeal.RunAsync(
            doc,
            Req(1),
            null,
            afterCompute: () => Select(doc, new RectD(0, 0, 10, 10)),
            Ct
        );

        Assert.Equal("DocumentChanged", result.Failure!.Code);
        Assert.Contains("heal", result.Failure.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Fill", result.Failure.Message, StringComparison.Ordinal);
        Assert.Equal(Magenta, Px(doc, 1, 45, 45));
    }

    [Fact]
    public async Task InDevelopTheHealRefuses()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(160, 160);
        var doc = DocWith(engine, canvas, Striped(1, canvas, engine.Store));
        await using var develop = await doc.BeginDevelopAsync(Ct);

        var result = await SpotHeal.RunAsync(doc, Req(1), null, Ct);

        Assert.Equal("InDevelop", result.Failure!.Code);
        Assert.Contains("Spot Healing", result.Failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnEmptyPathOrANonPositiveRadiusIsAnArgumentError()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(160, 160);
        var doc = DocWith(engine, canvas, Striped(1, canvas, engine.Store));

        await Assert.ThrowsAsync<ArgumentException>(() =>
            SpotHeal.RunAsync(doc, Req(1, path: []), null, Ct)
        );
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            SpotHeal.RunAsync(doc, Req(1, radius: 0), null, Ct)
        );
    }

    [Theory]
    [InlineData(1, 7.3)]
    [InlineData(2, 0.8)]
    [InlineData(3, 19.5)]
    public async Task TheStrokeAreaIsExactlyThePixelsWithinTheRadiusOfThePath(
        int seed,
        double radius
    )
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(120, 100);
        var doc = DocWith(engine, canvas, Empty(1, canvas, engine.Store));
        var random = new Random(seed);
        var path = Enumerable
            .Range(0, 12)
            .Select(_ => new PointD(random.NextDouble() * 140 - 10, random.NextDouble() * 120 - 10))
            .ToArray();
        // Includes a repeated point and a vertical and a horizontal segment.
        path =
        [
            .. path,
            path[^1],
            new(path[^1].X, path[^1].Y + 9),
            new(path[^1].X + 9, path[^1].Y + 9),
        ];
        var region = new SpotHeal.StrokeRegion(path, radius);
        region.HoleBounds(doc.CurrentRevision);

        for (int y = 0; y < canvas.Height; y++)
        for (int x = 0; x < canvas.Width; x++)
        {
            double best = double.PositiveInfinity;
            for (int s = 0; s < path.Length - 1; s++)
                best = Math.Min(best, Distance(new PointD(x + 0.5, y + 0.5), path[s], path[s + 1]));
            // Pixels within a hair of the edge may round either way.
            if (Math.Abs(best - radius) < 1e-9)
                continue;
            Assert.True(
                region.IsHole(x, y, 255) == best <= radius,
                $"({x},{y}) at {best:F4} from the path, radius {radius}"
            );
        }
    }

    [Fact]
    public async Task AHugeBrushDraggedFarOffTheCanvasRasterizesOnlyTheCanvas()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(3000, 3000);
        var doc = DocWith(engine, canvas, Empty(1, canvas, engine.Store));
        var path = Enumerable
            .Range(0, 2000)
            .Select(i => new PointD(-20_000 + i * 25.0, 1500 + (i % 7)))
            .ToArray();
        var region = new SpotHeal.StrokeRegion(path, SpotHeal.HealRadius(2500, 0f));
        var watch = System.Diagnostics.Stopwatch.StartNew();

        var bounds = region.HoleBounds(doc.CurrentRevision);
        bool centre = region.IsHole(1500, 1500, 255);

        Assert.Equal(new RectI(0, 0, 3000, 3000), bounds);
        Assert.True(centre);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), $"took {watch.Elapsed}");
    }

    private static double Distance(PointD p, PointD a, PointD b)
    {
        double dx = b.X - a.X,
            dy = b.Y - a.Y,
            len2 = dx * dx + dy * dy;
        double t = len2 > 0 ? Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / len2, 0, 1) : 0;
        double ex = p.X - a.X - t * dx,
            ey = p.Y - a.Y - t * dy;
        return Math.Sqrt(ex * ex + ey * ey);
    }
}
