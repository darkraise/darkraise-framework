namespace Darkraise.Tests.Games.DontStarve.Anim;

using Darkraise.Games.DontStarve.Anim;
using Darkraise.Games.DontStarve.Anim.Export;
using Darkraise.Games.DontStarve.Anim.Render;
using Darkraise.Games.DontStarve.Formats;
using Darkraise.Imaging.Formats.Png;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;

public sealed class AnimExportTests
{
    private const string NothingToExport = "Nothing to export: the chosen frames draw nothing.";

    private sealed class Pages(params KtexLevel?[] pages) : IAtlasPages
    {
        public KtexLevel? Page(int index) => index < pages.Length ? pages[index] : null;
    }

    private sealed class CountingSource(Dictionary<uint, ResolvedSymbol> map) : IAnimSymbolSource
    {
        public int Calls { get; private set; }

        public ResolvedSymbol? Resolve(uint symbolHash)
        {
            Calls++;
            return map.TryGetValue(symbolHash, out var r) ? r : null;
        }
    }

    private static (CountingSource Source, AnimExportScene Scene) NewScene(
        IReadOnlySet<uint>? hiddenSymbols = null,
        ColourCube? cube = null
    )
    {
        var map = new Dictionary<uint, ResolvedSymbol>();
        void Add(string name, float w, float h, KtexLevel page)
        {
            var (build, symbol) = AnimCompositorTests.Quad(name, w, h);
            map[symbol.NameHash] = new ResolvedSymbol(build, symbol, new Pages(page), name);
        }
        Add("red", 4, 4, AnimCompositorTests.Solid(255, 0, 0));
        Add("ghost", 4, 4, AnimCompositorTests.Solid(0, 0, 128, 128));
        Add("white", 4, 4, AnimCompositorTests.Solid(255, 255, 255));
        Add("wide", 6120, 3000, AnimCompositorTests.Solid(255, 0, 0));
        var source = new CountingSource(map);
        return (source, new AnimExportScene(source, hiddenSymbols ?? new HashSet<uint>(), new HashSet<uint>(), cube, _ => null));
    }

    private static AnimElement El(string symbol, float tx = 0, float ty = 0) => AnimCompositorTests.Element(symbol, tx, ty);

    private static AnimFrame Frame(params AnimElement[] elements)
    {
        var frame = new AnimFrame();
        frame.Elements.AddRange(elements);
        return frame;
    }

    private static Animation Anim(params AnimFrame[] frames)
    {
        var anim = new Animation { Name = "idle", FrameRate = 30 };
        anim.Frames.AddRange(frames);
        return anim;
    }

    // Seven frames: 0 red at the origin, 1 red moved, 2 empty, 3 ghost over red, 4 off-grid red, 5 red, 6 ghost.
    private static Animation Slide() =>
        Anim(
            Frame(El("red")),
            Frame(El("red", 10, 5)),
            Frame(),
            Frame(El("ghost", 3.3f, -1.7f), El("red", 1, 0.4f)),
            Frame(El("red", -4.5f, 2.25f)),
            Frame(El("red", 7, -3)),
            Frame(El("ghost", -2.2f, 6.1f))
        );

    private static AnimExportBounds Measure(AnimExportScene scene, params Animation[] variants) =>
        AnimExportBounds.Measure(scene, variants, CancellationToken.None);

    private static AnimCanvasPlan PlanOf(AnimExportScene scene, Animation v, int[] frames, float scale = 1f)
    {
        var (plan, refusal) = Measure(scene, v).Plan(v, frames, new AnimExportSize(scale, null));
        Assert.Null(refusal);
        return plan!;
    }

    private static ColourCube RedOnlyCube()
    {
        var px = new byte[1024 * 32 * 4];
        for (int g = 0; g < 32; g++)
        for (int b = 0; b < 32; b++)
        for (int r = 0; r < 32; r++)
        {
            int i = (g * 1024 + b * 32 + r) * 4;
            (px[i], px[i + 1], px[i + 2], px[i + 3]) = ((byte)(r * 255 / 31), 0, 0, 255);
        }
        return ColourCube.FromKtex(KtexFile.FromLevels(KtexPixelFormat.Rgba, [new KtexLevel(1024, 32, px)]));
    }

    // Independent of the implementation: the compositor's own output placed on the canvas by its origin, composited
    // over the background with the integer rule, then converted to straight alpha in double arithmetic.
    private static byte[] Reference(AnimExportScene scene, Animation v, int frame, AnimCanvasPlan plan, Bgr? background)
    {
        var render = AnimCompositor.Compose(
            new AnimRenderInput
            {
                Animation = v,
                Frame = frame,
                Symbols = scene.Symbols,
                Scale = plan.Scale,
                HiddenSymbols = scene.HiddenSymbols,
                HiddenLayers = scene.HiddenLayers,
                Cube = scene.Cube,
            },
            CancellationToken.None
        );
        var canvas = new byte[plan.Width * plan.Height * 4];
        if (render.Width > 0)
        {
            int dx = -render.OriginX - (int)plan.Left,
                dy = -render.OriginY - (int)plan.Top;
            Assert.True(
                dx >= 0 && dy >= 0 && dx + render.Width <= plan.Width && dy + render.Height <= plan.Height,
                "the composed frame lies inside the canvas"
            );
            for (int y = 0; y < render.Height; y++)
                Array.Copy(render.Bgra, y * render.Width * 4, canvas, ((y + dy) * plan.Width + dx) * 4, render.Width * 4);
        }
        if (background is { } bg)
            for (int i = 0; i < canvas.Length; i += 4)
            {
                int inverse = 255 - canvas[i + 3];
                canvas[i] = (byte)(canvas[i] + (bg.B * inverse + 127) / 255);
                canvas[i + 1] = (byte)(canvas[i + 1] + (bg.G * inverse + 127) / 255);
                canvas[i + 2] = (byte)(canvas[i + 2] + (bg.R * inverse + 127) / 255);
                canvas[i + 3] = 255;
            }
        var straight = new byte[canvas.Length];
        for (int i = 0; i < canvas.Length; i += 4)
        {
            int a = canvas[i + 3];
            if (a == 0)
                continue;
            for (int c = 0; c < 3; c++)
                straight[i + c] = (byte)Math.Min(255.0, Math.Floor(canvas[i + c] * 255.0 / a + 0.5));
            straight[i + 3] = (byte)a;
        }
        return straight;
    }

    [Fact]
    public void ToStraight_RoundsHalfUp_ZeroesTransparent_AndClampsInvalidPremultiplied()
    {
        byte[] premultiplied = [0, 0, 0, 0, 9, 9, 9, 0, 100, 50, 10, 128, 1, 0, 0, 2, 3, 0, 0, 2, 200, 100, 0, 255];
        var straight = new byte[premultiplied.Length];

        AnimExportRenderer.ToStraight(premultiplied, straight);

        Assert.Equal(
            new byte[] { 0, 0, 0, 0, 0, 0, 0, 0, 199, 100, 20, 128, 128, 0, 0, 2, 255, 0, 0, 2, 200, 100, 0, 255 },
            straight
        );
        Assert.Throws<ArgumentException>(() => AnimExportRenderer.ToStraight(new byte[8], new byte[4]));
    }

    [Fact]
    public void Plan_SingleFrame_IsTheFramesOwnOutwardRoundedBounds()
    {
        var (_, scene) = NewScene();
        var v = Anim(Frame(El("red", 10.3f, -6.6f)));

        var plan = PlanOf(scene, v, [0]);

        var own = AnimCompositor.Compose(new AnimRenderInput { Animation = v, Symbols = scene.Symbols }, CancellationToken.None);
        Assert.Equal(new AnimCanvasPlan(5, 5, 1f, 8f, -9f), plan);
        Assert.Equal((own.Width, own.Height, -own.OriginX, -own.OriginY), (plan.Width, plan.Height, 8, -9));
    }

    [Fact]
    public void Plan_MultiFrame_IsTheUnionOfTheNonEmptyFrames_ScaledThenRoundedOutward()
    {
        var (_, scene) = NewScene();
        var v = Slide();

        Assert.Equal(new AnimCanvasPlan(14, 9, 1f, -2f, -2f), PlanOf(scene, v, [0, 1, 2]));
        Assert.Equal(new AnimCanvasPlan(21, 14, 1.5f, -3f, -3f), PlanOf(scene, v, [0, 1], 1.5f));
    }

    [Fact]
    public void Plan_EveryChosenFrameEmpty_IsRefused()
    {
        var (_, scene) = NewScene();
        var (_, hiddenScene) = NewScene(hiddenSymbols: new HashSet<uint> { KleiHash.Of("red") });
        var v = Anim(Frame(El("red")), Frame(), Frame(El("nope")));

        AssertRefused(Measure(scene, v).Plan(v, [1], new AnimExportSize(1, null)));
        AssertRefused(Measure(scene, v).Plan(v, [1, 2], new AnimExportSize(1, null)));
        AssertRefused(Measure(hiddenScene, v).Plan(v, [0], new AnimExportSize(1, null)));
    }

    private static void AssertRefused((AnimCanvasPlan? Plan, string? Refusal) result)
    {
        Assert.Null(result.Plan);
        Assert.Equal(NothingToExport, result.Refusal);
    }

    [Fact]
    public void Plan_OverFourThousandNinetySix_IsRefusedWithTheComputedSize_AndALowerScaleFits()
    {
        var (_, scene) = NewScene();
        var v = Anim(Frame(El("wide")));
        var measured = Measure(scene, v);

        var (plan, refusal) = measured.Plan(v, [0], new AnimExportSize(1, null));

        Assert.Null(plan);
        Assert.Equal("The export would be 6,120 × 3,000 pixels; the largest edge allowed is 4,096. Lower the scale.", refusal);
        var (half, halfRefusal) = measured.Plan(v, [0], new AnimExportSize(0.5f, null));
        Assert.Null(halfRefusal);
        Assert.Equal((3060, 1500), (half!.Width, half.Height));
    }

    [Theory]
    [InlineData(1024)]
    [InlineData(1000)]
    [InlineData(97)]
    [InlineData(4096)]
    public void Plan_MaxDimension_GivesTheTargetOrOnePixelLess(int target)
    {
        var (_, scene) = NewScene();
        var v = Anim(Frame(El("wide", 0.37f, 0.21f)));

        var (plan, refusal) = Measure(scene, v).Plan(v, [0], new AnimExportSize(1, target));

        Assert.Null(refusal);
        Assert.InRange(Math.Max(plan!.Width, plan.Height), target - 1, target);
        Assert.InRange(plan.Scale, 1e-6f, target / 6120f + 1e-6f);
    }

    [Fact]
    public void Plan_MaxDimensionAboveTheLimit_IsRefusedByTheSameRule()
    {
        var (_, scene) = NewScene();
        var v = Anim(Frame(El("wide")));

        var (plan, refusal) = Measure(scene, v).Plan(v, [0], new AnimExportSize(1, 5000));

        Assert.Null(plan);
        Assert.StartsWith("The export would be ", refusal, StringComparison.Ordinal);
        Assert.EndsWith("pixels; the largest edge allowed is 4,096. Lower the scale.", refusal, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0f, null)]
    [InlineData(-1f, null)]
    [InlineData(1f, 0)]
    public void Plan_ANonPositiveSize_Throws(float scale, int? maxDimension)
    {
        var (_, scene) = NewScene();
        var v = Anim(Frame(El("red")));
        var measured = Measure(scene, v);

        Assert.Throws<ArgumentOutOfRangeException>(() => measured.Plan(v, [0], new AnimExportSize(scale, maxDimension)));
        Assert.Throws<ArgumentOutOfRangeException>(() => measured.Plan(v, [3], new AnimExportSize(1, null)));
        Assert.ThrowsAny<ArgumentException>(() => measured.Frame(Anim(Frame()), 0));
    }

    [Fact]
    public void Measure_FillsTheCacheOnce_AndPlanNeverResolvesASymbolAgain()
    {
        var (source, scene) = NewScene();
        var v = Slide();
        var measured = Measure(scene, v);
        int afterMeasure = source.Calls;

        Assert.True(afterMeasure > 0);
        foreach (float scale in new[] { 0.5f, 1f, 1.37f, 2f })
            Assert.NotNull(measured.Plan(v, [0, 1, 3], new AnimExportSize(scale, null)).Plan);
        Assert.NotNull(measured.Plan(v, [0, 1], new AnimExportSize(1, 64)).Plan);

        Assert.Equal(afterMeasure, source.Calls);
        Assert.Equal(
            AnimCompositor.BoundsF(
                new AnimRenderInput
                {
                    Animation = v,
                    Frame = 3,
                    Symbols = scene.Symbols,
                }
            ),
            measured.Frame(v, 3)
        );
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => AnimExportBounds.Measure(scene, [v], cancelled.Token));
    }

    [Fact]
    public void Frames_SingleFrame_EqualsComposeAtItsOwnBoundsAfterStraightConversion_AndSurvivesPng()
    {
        var (_, scene) = NewScene();
        var v = Anim(Frame(El("ghost", 3.3f, -1.7f), El("red", 1, 0.4f)));
        var plan = PlanOf(scene, v, [0]);

        var frame = Assert.Single(AnimExportRenderer.Frames(scene, v, [0], plan, null, CancellationToken.None));

        var own = AnimCompositor.Compose(new AnimRenderInput { Animation = v, Symbols = scene.Symbols }, CancellationToken.None);
        Assert.Equal((0, 0), (frame.Frame, frame.Misses));
        Assert.Equal((own.Width, own.Height), (plan.Width, plan.Height));
        Assert.Equal(Reference(scene, v, 0, plan, null), frame.BgraStraight);
        bool straightGhost = false;
        for (int i = 0; i < frame.BgraStraight.Length; i += 4)
            straightGhost |=
                frame.BgraStraight[i + 3] is >= 120 and <= 136 && frame.BgraStraight[i] >= 250 && frame.BgraStraight[i + 2] == 0;
        Assert.True(straightGhost, "a half-transparent blue pixel keeps its straight colour");
        var sink = new MemoryRasterSink();
        PngDecoder.Decode(
            PngEncoder.Encode(frame.BgraStraight, new SizeI(plan.Width, plan.Height), TileFormat.Bgra8),
            sink,
            CancellationToken.None
        );
        Assert.Equal(new SizeI(plan.Width, plan.Height), sink.Size);
        Assert.Equal(frame.BgraStraight, sink.Pixels);
    }

    [Fact]
    public void Frames_Sequence_AllShareOneCanvas_AndEachIsComposePlacedByItsOrigin()
    {
        var (_, scene) = NewScene();
        var v = Slide();
        int[] chosen = [2, 3, 4, 5, 6];
        var plan = PlanOf(scene, v, chosen, 1.37f);

        var frames = AnimExportRenderer.Frames(scene, v, chosen, plan, null, CancellationToken.None).ToList();

        Assert.Equal(chosen, frames.Select(f => f.Frame));
        Assert.All(frames, f => Assert.Equal(plan.Width * plan.Height * 4, f.BgraStraight.Length));
        foreach (var f in frames)
            Assert.Equal(Reference(scene, v, f.Frame, plan, null), f.BgraStraight);
        Assert.All(frames[0].BgraStraight, b => Assert.Equal(0, b));
        Assert.Contains(frames[1].BgraStraight, b => b != 0);
        Assert.Equal(1.37f, plan.Scale);
    }

    [Fact]
    public void Frames_Background_IsCompositedBeforeConversion_GivingOpaqueOutput()
    {
        var (_, scene) = NewScene();
        var v = Anim(Frame(El("ghost", 3.3f, -1.7f)), Frame(El("red", 20, 0)));
        var plan = PlanOf(scene, v, [0, 1]);
        var background = new Bgr(10, 20, 30);

        var frames = AnimExportRenderer.Frames(scene, v, [0, 1], plan, background, CancellationToken.None).ToList();

        foreach (var f in frames)
        {
            Assert.Equal(Reference(scene, v, f.Frame, plan, background), f.BgraStraight);
            for (int i = 3; i < f.BgraStraight.Length; i += 4)
                Assert.Equal(255, f.BgraStraight[i]);
        }
        Assert.Equal(new byte[] { 10, 20, 30, 255 }, frames[1].BgraStraight[..4]);
    }

    [Fact]
    public void Frames_ApplyTheScenesColourCube_AndCountCompositorMisses()
    {
        var (_, plain) = NewScene();
        var (_, cubed) = NewScene(cube: RedOnlyCube());
        var v = Anim(Frame(El("white")), Frame(El("nope"), El("red")));
        var plan = PlanOf(cubed, v, [0, 1]);

        var frames = AnimExportRenderer.Frames(cubed, v, [0, 1], plan, null, CancellationToken.None).ToList();

        Assert.Equal(Reference(cubed, v, 0, plan, null), frames[0].BgraStraight);
        Assert.NotEqual(
            AnimExportRenderer.Frames(plain, v, [0], plan, null, CancellationToken.None).Single().BgraStraight,
            frames[0].BgraStraight
        );
        Assert.Equal(new byte[] { 0, 0, 255, 255 }, frames[0].BgraStraight[((plan.Width * 2 + 2) * 4)..][..4]);
        Assert.Equal((0, 1), (frames[0].Misses, frames[1].Misses));
    }

    [Fact]
    public void FrameCropped_EqualsTheFullFrameCroppedToItsBounds()
    {
        var (_, scene) = NewScene();
        var sheared = El("red", 3.3f, -1.7f) with { A = 1f, B = 0.35f, C = 0.5f, D = 1f };
        var mirrored = El("ghost", -2.2f, 4.1f) with { A = -1.2f, B = 0.1f, C = 0f, D = 0.9f };
        var v = Anim(Frame(sheared, mirrored, El("white", 9, 6)), Frame(), Frame(mirrored));
        var plan = PlanOf(scene, v, [0, 1, 2], 1.37f);

        foreach (int index in new[] { 0, 2 })
        {
            var full = AnimExportRenderer.Frames(scene, v, [index], plan, null, CancellationToken.None).Single().BgraStraight;

            var (bounds, cropped) = AnimExportRenderer.FrameCropped(scene, v, index, plan, CancellationToken.None)!.Value;

            Assert.InRange(bounds.Width * bounds.Height, 1, plan.Width * plan.Height - 1);
            Assert.Equal(bounds.Width * bounds.Height * 4, cropped.Length);
            var expected = new byte[cropped.Length];
            for (int y = 0; y < bounds.Height; y++)
                Array.Copy(full, ((bounds.Y + y) * plan.Width + bounds.X) * 4, expected, y * bounds.Width * 4, bounds.Width * 4);
            Assert.True(expected.AsSpan().SequenceEqual(cropped), "the cropped bytes equal the full frame cut to the bounds");
            for (int y = 0; y < plan.Height; y++)
            for (int x = 0; x < plan.Width; x++)
                if (!bounds.Contains(new PointI(x, y)))
                    Assert.Equal(0, full[(y * plan.Width + x) * 4 + 3]);
        }
        Assert.Null(AnimExportRenderer.FrameCropped(scene, v, 1, plan, CancellationToken.None));
    }

    [Fact]
    public void Frames_StopBeforeTheNextFrame_WhenCancelled()
    {
        var (_, scene) = NewScene();
        var v = Slide();
        var plan = PlanOf(scene, v, [0, 1, 3]);
        using var cts = new CancellationTokenSource();
        using var frames = AnimExportRenderer.Frames(scene, v, [0, 1, 3], plan, null, cts.Token).GetEnumerator();

        Assert.True(frames.MoveNext());
        cts.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(() => frames.MoveNext());
    }
}
