using System.Collections.Immutable;
using System.Diagnostics;
using System.IO;
using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Compositing;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Documents.Commands;
using Darkraise.Imaging.Effects;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Text;
using Darkraise.Imaging.Tiles;
using Darkraise.Imaging.Transforms;
using Darkraise.Imaging.Vector;
using Xunit;
using EngineRectI = Darkraise.Imaging.Primitives.RectI;

namespace Darkraise.Imaging.Tests.Effects;

// Layer effects (doc 07 §Layer-effect rendering, FR-DOC-14): Drop Shadow / Outer Glow render below the
// content, Stroke over it, all from the layer's masked alpha and inside the layer's own opacity/blend unit.
// The direct-compositor cases pin the pixel mechanics (offset direction, knockout, band placement, moved-
// content follow, effect-only tiles, byte-invariance); the document cases pin the command, text-layer alpha,
// 16-bit, pool balance, and the self-basis goldens.
public sealed class LayerEffectTests
{
    private const int T = TileFormat.TileSize;
    private static readonly ColorRgba Red = new(220, 30, 30, 255);
    private static readonly ColorRgba Black = new(0, 0, 0, 255);
    private static readonly ColorRgba White = new(255, 255, 255, 255);
    private static readonly ColorRgba Blue = new(20, 40, 230, 255);
    private static readonly ColorRgba Yellow = new(255, 240, 0, 255);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // ── Drop Shadow: offset direction (135° → below-right), knockout/under ordering, toggle ──────────

    [Fact]
    public void DropShadow_RendersBelowRight_KnocksOutUnderContent_AndToggles()
    {
        var store = TileStore.CreateForTests(1L << 30);
        var square = new EngineRectI(100, 100, 40, 40);
        var shadow = new DropShadowEffect(
            Black,
            0.75f,
            DistancePx: 12,
            AngleDeg: 135,
            SizePx: 4,
            SpreadPct: 0,
            BlendMode.Normal,
            Enabled: true
        );
        var withFx = Composite(store, Uniform(0, White), Square(store, 1, square, Red, new LayerEffectStack([shadow])));

        // 135° casts the shadow down-and-right: a point off the bottom-right corner is darkened.
        Assert.True(R8(withFx, 142, 142) < 200, $"shadow expected below-right, R={R8(withFx, 142, 142)}");
        // Direction pin: the up-left side is never shadowed.
        Assert.True(R8(withFx, 92, 92) > 248, $"no shadow up-left, R={R8(withFx, 92, 92)}");
        // Knockout + under-ordering: opaque content shows its own color, no shadow leaks over it.
        Assert.True(R8(withFx, 118, 118) > 200 && G8(withFx, 118, 118) < 70, "inside stays red");

        var disabled = new LayerEffectStack([shadow]).WithDisabled(0);
        var off = Composite(store, Uniform(0, White), Square(store, 1, square, Red, disabled));
        Assert.True(R8(off, 142, 142) > 248, "toggling the shadow off removes it");
    }

    // ── Knockout is proportional to content alpha (× 1 − α): opaque fully knocks out, half-alpha halves ──

    [Fact]
    public void DropShadow_Knockout_ScalesWithContentAlpha()
    {
        var store = TileStore.CreateForTests(1L << 30);
        var square = new EngineRectI(100, 100, 44, 44);
        // Centered (distance 0) black shadow so it sits directly under the content.
        var shadow = new DropShadowEffect(Black, 1f, 0, 0, 8, 0, BlendMode.Normal, true);

        // Opaque content: shadow fully knocked out ⇒ center equals the content composited WITHOUT any shadow.
        int opaqueWith = R8(
            Composite(store, Uniform(0, White), Square(store, 1, square, Red, new LayerEffectStack([shadow]))),
            122,
            122
        );
        int opaqueNo = R8(Composite(store, Uniform(0, White), Square(store, 1, square, Red, LayerEffectStack.Empty)), 122, 122);
        Assert.Equal(opaqueNo, opaqueWith); // ZERO shadow contribution under opaque content

        // Half-alpha content: shadow only partly knocked out ⇒ the center is darker than with the shadow off.
        var semi = new ColorRgba(200, 200, 200, 128);
        int semiWith = R8(
            Composite(store, Uniform(0, White), Square(store, 1, square, semi, new LayerEffectStack([shadow]))),
            122,
            122
        );
        int semiNo = R8(Composite(store, Uniform(0, White), Square(store, 1, square, semi, LayerEffectStack.Empty)), 122, 122);
        Assert.True(semiWith < semiNo - 10, $"half-alpha content shows the shadow: {semiWith} vs {semiNo}");
    }

    // ── Outer Glow appears outside the content and falls off with distance ───────────────────────────

    [Fact]
    public void OuterGlow_RendersOutsideContent_AndFallsOff()
    {
        var store = TileStore.CreateForTests(1L << 30);
        var square = new EngineRectI(100, 100, 44, 44);
        var glow = new OuterGlowEffect(Yellow, 1f, SizePx: 10, SpreadPct: 0, BlendMode.Normal, true);
        var buf = Composite(store, Uniform(0, Black), Square(store, 1, square, Red, new LayerEffectStack([glow])));

        // Just outside the right edge: the yellow glow lights up against the black backdrop.
        Assert.True(G8(buf, 145, 122) > 40, $"glow expected just outside, G={G8(buf, 145, 122)}");
        // Far outside (beyond the glow reach): backdrop stays black.
        Assert.True(G8(buf, 200, 122) < 15, $"glow must fall off, G={G8(buf, 200, 122)}");
        // Content still shows through (glow is under it).
        Assert.True(R8(buf, 120, 120) > 200 && G8(buf, 120, 120) < 70, "content over the glow");
    }

    // ── Stroke band placement per alignment, probed against the α = 0.5 isocontour ───────────────────

    [Theory]
    [InlineData(StrokeAlignment.Outside, 142, 137)] // band 0..w outside the edge; inside stays content
    [InlineData(StrokeAlignment.Inside, 137, 143)] // band −w..0 inside the edge; outside stays backdrop
    [InlineData(StrokeAlignment.Center, 140, 147)] // band −w/2..w/2 straddles the edge
    public void Stroke_Alignment_PlacesBandAcrossIsocontour(StrokeAlignment align, int bandX, int offBandX)
    {
        var store = TileStore.CreateForTests(1L << 30);
        // Square right edge (α = 0.5 contour) sits at x ≈ 140.
        var square = new EngineRectI(100, 100, 40, 40);
        var stroke = new StrokeEffect(new SolidPaint(Blue), 4, align, BlendMode.Normal, 1f, true);
        var buf = Composite(store, Uniform(0, White), Square(store, 1, square, Red, new LayerEffectStack([stroke])));

        Assert.True(IsBlue(buf, bandX, 120), $"{align}: expected blue stroke at x={bandX}");
        Assert.False(IsBlue(buf, offBandX, 120), $"{align}: no stroke at x={offBandX}");
    }

    [Theory]
    [InlineData(StrokeAlignment.Inside, 10)]
    [InlineData(StrokeAlignment.Center, 20)]
    public void Stroke_DrawsNothingAlongTheTileBordersInsideALargeLayer(StrokeAlignment align, float width)
    {
        var store = TileStore.CreateForTests(1L << 30);
        var canvas = new SizeI(3 * T, 3 * T);
        var stroke = new StrokeEffect(new SolidPaint(Blue), width, align, BlendMode.Normal, 1f, true);
        var stack = new LayerEffectStack([stroke]);
        var layer = Uniform(1, Red, canvas);
        LayerNode[] layers = [layer.WithCommon(Common(1, stack))];

        var middle = CompositeTile(store, canvas, new TileIndex(1, 1), layers);
        for (int i = 0; i < T * T; i++)
            Assert.Equal((Red.R, Red.G, Red.B), (middle[(i * 4) + 2], middle[(i * 4) + 1], middle[i * 4]));

        var corner = CompositeTile(store, canvas, new TileIndex(0, 0), layers);
        Assert.True(IsBlue(corner, 5, 100) && IsBlue(corner, 100, 5), "the layer's own edge keeps its stroke");
        Assert.False(IsBlue(corner, 14, 100));
        Assert.False(IsBlue(corner, T - 1, 100));
    }

    // ── Effects follow the content when it moves (FR-DOC-14 AC): re-rendered from the current alpha ──

    [Fact]
    public void DropShadow_FollowsMovedContent()
    {
        var store = TileStore.CreateForTests(1L << 30);
        var square = new EngineRectI(80, 100, 40, 40); // right edge at x = 120
        var shadow = new DropShadowEffect(Black, 1f, 20, 180, 4, 0, BlendMode.Normal, true); // casts right
        var fx = new LayerEffectStack([shadow]);

        var atRest = Composite(store, Uniform(0, White), Square(store, 1, square, Red, fx, offset: new PointI(0, 0)));
        var moved = Composite(store, Uniform(0, White), Square(store, 1, square, Red, fx, offset: new PointI(40, 0)));

        // At rest the shadow sits just right of the content (visible band ≈ x[120,140)); a +40 move carries
        // both the content and its shadow +40, so the shadow now lands at x≈170 and x≈130 is clear of it.
        Assert.True(R8(atRest, 130, 120) < 210, "shadow present at rest");
        Assert.True(R8(atRest, 170, 120) > 248, "no shadow far-right at rest");
        Assert.True(R8(moved, 170, 120) < 210, "shadow follows the moved content");
    }

    // ── Content-free tile within the outset still renders the shadow (the classic missed-tile bug) ──

    [Fact]
    public void DropShadow_RendersOnContentFreeTile_WithinOutset()
    {
        var store = TileStore.CreateForTests(1L << 30);
        var canvas = new SizeI(2 * T, T);
        // Content lives entirely in tile (0,0) near its right edge; the shadow is cast rightward into tile (1,0).
        var square = new EngineRectI(220, 110, 30, 40);
        var shadow = new DropShadowEffect(Black, 1f, 40, 180, 6, 0, BlendMode.Normal, true);
        var children = new LayerNode[]
        {
            Uniform(0, White, canvas),
            Square(store, 1, square, Red, new LayerEffectStack([shadow]), canvas: canvas),
        };
        var buf = CompositeTile(store, canvas, new TileIndex(1, 0), children);

        // Tile (1,0) has no content of its own, yet the shadow spilled in: a darkened pixel near canvas x≈270.
        Assert.True(R8(buf, 270 - T, 130) < 210, $"effect-only tile must render the shadow, R={R8(buf, 270 - T, 130)}");
        Assert.True(R8(buf, 500 - T, 130) > 248, "far side of the tile is untouched backdrop");
    }

    // ── MeasureOutset bounds the actual rendered extent, and reads 0 for empty/disabled stacks ──────

    [Fact]
    public void MeasureOutset_BoundsRenderedExtent_AndZeroWhenInert()
    {
        Assert.Equal(0, LayerEffectRenderer.MeasureOutset(LayerEffectStack.Empty, 1.0));
        var disabled = new DropShadowEffect(Black, 1f, 12, 135, 4, 0, BlendMode.Normal, false);
        Assert.Equal(0, LayerEffectRenderer.MeasureOutset(new LayerEffectStack([disabled]), 1.0));

        var store = TileStore.CreateForTests(1L << 30);
        var square = new EngineRectI(100, 100, 40, 40);
        var shadow = new DropShadowEffect(Black, 1f, 12, 135, 4, 0, BlendMode.Normal, true);
        int outset = LayerEffectRenderer.MeasureOutset(new LayerEffectStack([shadow]), 1.0);
        var buf = Composite(store, Uniform(0, White), Square(store, 1, square, Red, new LayerEffectStack([shadow])));

        // The furthest shadowed pixel to the bottom-right must lie within the reported outset of the content.
        int maxX = square.Right - 1,
            maxY = square.Bottom - 1;
        for (int y = 0; y < T; y++)
        for (int x = 0; x < T; x++)
            if (R8(buf, x, y) < 240 && (x >= square.Right || y >= square.Bottom))
            {
                maxX = Math.Max(maxX, x);
                maxY = Math.Max(maxY, y);
            }
        Assert.True(maxX <= square.Right + outset, $"extent {maxX} within outset {outset} of edge {square.Right}");
        Assert.True(maxY <= square.Bottom + outset, $"extent {maxY} within outset {outset} of edge {square.Bottom}");
    }

    // ── A disabled-effect stack composites byte-identically to the no-effects path (unit-path invariance) ─

    [Fact]
    public void DisabledEffect_CompositesByteIdentical_ToNoEffects()
    {
        var store = TileStore.CreateForTests(1L << 30);
        var square = new EngineRectI(90, 90, 60, 60);
        var disabled = new LayerEffectStack([new DropShadowEffect(Black, 1f, 12, 135, 4, 0, BlendMode.Normal, false)]);
        var viaUnit = Composite(
            store,
            Uniform(0, White),
            Square(store, 1, square, Red, disabled, opacity: 0.6f, mode: BlendMode.Multiply)
        );
        var direct = Composite(
            store,
            Uniform(0, White),
            Square(store, 1, square, Red, LayerEffectStack.Empty, opacity: 0.6f, mode: BlendMode.Multiply)
        );
        Assert.Equal(direct, viaUnit);
    }

    // ── 16-bit smoke: the shadow renders on a 16-bit document ───────────────────────────────────────

    [Fact]
    public void DropShadow_RendersOn16BitDocument()
    {
        var store = TileStore.CreateForTests(1L << 30);
        var square = new EngineRectI(100, 100, 44, 44);
        var shadow = new DropShadowEffect(Black, 1f, 12, 135, 4, 0, BlendMode.Normal, true);
        var buf = Composite16(store, Uniform16(0, White), Square16(store, 1, square, Red, new LayerEffectStack([shadow])));

        Assert.True(R16(buf, 152, 152) < 60000, $"16-bit shadow expected below-right, R={R16(buf, 152, 152)}");
        Assert.True(R16(buf, 92, 92) > 65000, "no shadow up-left at 16-bit");
    }

    // ── Command validation (mirrors SetAdjustmentParametersCommand's up-front range checks) ─────────

    [Fact]
    public async Task SetLayerEffectsCommand_ValidatesRanges_AndRejectsGradientStroke()
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e);
        var id = await AddRedSquareShape(doc);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            doc.ExecuteAsync(
                new SetLayerEffectsCommand(
                    id,
                    new LayerEffectStack([new DropShadowEffect(Black, 2f, 4, 135, 4, 0, BlendMode.Normal, true)])
                ),
                ct: Ct
            )
        );
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            doc.ExecuteAsync(
                new SetLayerEffectsCommand(
                    id,
                    new LayerEffectStack([new DropShadowEffect(Black, 1f, -1, 135, 4, 0, BlendMode.Normal, true)])
                ),
                ct: Ct
            )
        );
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            doc.ExecuteAsync(
                new SetLayerEffectsCommand(
                    id,
                    new LayerEffectStack([new OuterGlowEffect(Yellow, 1f, 1_000_000, 0, BlendMode.Normal, true)])
                ),
                ct: Ct
            )
        );
        var gradient = new GradientPaint(
            new Darkraise.Imaging.Ops.Paint.GradientSpec(
                ImmutableArray<Darkraise.Imaging.Ops.Paint.ColorStop>.Empty,
                ImmutableArray<Darkraise.Imaging.Ops.Paint.AlphaStop>.Empty
            ),
            new Darkraise.Imaging.Ops.Paint.GradientPlacement()
        );
        await Assert.ThrowsAsync<NotSupportedException>(() =>
            doc.ExecuteAsync(
                new SetLayerEffectsCommand(
                    id,
                    new LayerEffectStack([new StrokeEffect(gradient, 3, StrokeAlignment.Outside, BlendMode.Normal, 1f, true)])
                ),
                ct: Ct
            )
        );
    }

    // ── Cost: a tile at the largest effect, cancellation inside one, memory of several at a time ─────

    // Each pass works on what the tile reads of it. Over the whole region that reaches into the tile, a blur of this
    // size alone takes minutes, and the passes more than a gigabyte.
    [Theory]
    [InlineData(1f)]
    [InlineData(0f)]
    public void ATileAtTheLargestEffect_StaysCheap(float spread)
    {
        const double Max = LayerEffect.MaxLengthPx;
        var canvas = new SizeI(3 * T, 3 * T);
        var stack = new LayerEffectStack([
            new DropShadowEffect(Black, 1f, Max, 135, Max, spread, BlendMode.Normal, true),
            new OuterGlowEffect(Yellow, 1f, Max, spread, BlendMode.Normal, true),
            new StrokeEffect(new SolidPaint(Blue), Max, StrokeAlignment.Inside, BlendMode.Normal, 1f, true),
        ]);
        foreach (var effect in stack.Effects)
            effect.Validate();
        var store = TileStore.CreateForTests(1L << 30);
        var layer = Square(store, 1, new EngineRectI(300, 300, 150, 150), Red, stack, canvas: canvas);

        long allocated = GC.GetAllocatedBytesForCurrentThread();
        long start = Stopwatch.GetTimestamp();
        CompositeTile(store, canvas, new TileIndex(1, 1), [layer]);

        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - allocated, 0, 200L << 20);
        Assert.InRange(Stopwatch.GetElapsedTime(start).TotalSeconds, 0, 20);
    }

    [Fact]
    public void AnEffect_StopsInsideATile_WhenItIsCancelled()
    {
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        LayerEffect[] effects =
        [
            new DropShadowEffect(Black, 1f, 20, 135, 20, 0, BlendMode.Normal, true),
            new OuterGlowEffect(Yellow, 1f, 20, 0.5f, BlendMode.Normal, true),
            new StrokeEffect(new SolidPaint(Blue), 20, StrokeAlignment.Outside, BlendMode.Normal, 1f, true),
        ];
        foreach (var effect in effects)
        {
            var stack = new LayerEffectStack([effect]);
            int outset = LayerEffectRenderer.MeasureOutset(stack, 1);
            var cover = new CoverField(T + (2 * outset), T + (2 * outset));
            var context = new EffectRenderContext(cover, outset, new float[T * T * 4], stack, 1, cancel.Token);
            Assert.Throws<OperationCanceledException>(() =>
            {
                LayerEffectRenderer.RenderBelowContent(in context);
                LayerEffectRenderer.RenderAboveContent(in context);
            });
        }
        var store = TileStore.CreateForTests(1L << 30);
        Assert.Throws<OperationCanceledException>(() =>
            CompositeTile(store, new SizeI(T, T), new TileIndex(0, 0), [Uniform(0, White)], ct: cancel.Token)
        );
    }

    [Fact]
    public async Task WorkGate_LetsInWhatFits_AndLargerWorkAlone()
    {
        var gate = new WorkGate(10);
        gate.Enter(6, Ct);
        gate.Enter(4, Ct);
        using var cancel = new CancellationTokenSource();
        var refused = Task.Run(() => gate.Enter(1, cancel.Token), Ct);
        var alone = Task.Run(() => gate.Enter(50, Ct), Ct);
        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => refused);

        gate.Leave(6);
        await Task.Delay(50, Ct);
        Assert.False(alone.IsCompleted);
        gate.Leave(4);
        await alone.WaitAsync(TimeSpan.FromSeconds(30), Ct);
    }

    [Theory]
    [InlineData(4)]
    [InlineData(496.6698)] // the rounding of the outer taps adds up to more than the center tap
    [InlineData(500)]
    public void TheBlurKernel_IsAWeightedMean(double sigma)
    {
        var kernel = LayerEffectRenderer.BuildKernel(sigma, (int)Math.Ceiling(3 * sigma));
        Assert.Equal(65536, kernel.Sum());
        Assert.All(kernel, tap => Assert.True(tap >= 0));
        Assert.Equal(Enumerable.Reverse(kernel), kernel);
    }

    // The definition itself: every contour pixel's distance, then the whole kernel in two dimensions.
    [Theory]
    [InlineData(6, 0.5f)]
    [InlineData(3, 1f)]
    [InlineData(5, 0f)]
    public void OuterGlow_MatchesItsDefinition(double size, float spread)
    {
        var store = TileStore.CreateForTests(1L << 30);
        var square = new EngineRectI(100, 110, 12, 9);
        var soft = Red with { A = 160 }; // above one half, so that the contour lies off its pixels
        var glow = new OuterGlowEffect(White, 1f, size, spread, BlendMode.Normal, true);
        var buf = Composite(store, Uniform(0, Black), Square(store, 1, square, soft, new LayerEffectStack([glow])));

        double alpha = soft.A / 255.0,
            sigma = size / 2;
        var contour = new List<PointI>();
        for (int y = square.Y - 1; y <= square.Bottom; y++)
        for (int x = square.X - 1; x <= square.Right; x++)
        {
            bool inside = square.Contains(new PointI(x, y));
            PointI[] around = [new(x - 1, y), new(x + 1, y), new(x, y - 1), new(x, y + 1)];
            if (around.Any(p => square.Contains(p) != inside))
                contour.Add(new PointI(x, y));
        }
        double Dilated(int x, int y)
        {
            bool inside = square.Contains(new PointI(x, y));
            if (spread == 0)
                return inside ? alpha : 0;
            double nearest = double.MaxValue,
                offset = 0;
            foreach (var p in contour)
            {
                double squares = ((x - p.X) * (x - p.X)) + ((y - p.Y) * (y - p.Y));
                if (squares < nearest)
                    (nearest, offset) = (squares, Math.Abs(0.5 - (square.Contains(p) ? alpha : 0)));
            }
            double distance = Math.Sqrt(nearest) + offset;
            return Math.Clamp(0.5 + ((size * spread) - (inside ? -distance : distance)), 0, 1);
        }
        int radius = (int)Math.Ceiling(3 * sigma);
        var dilated = new Dictionary<(int, int), double>();
        for (int y = 80; y < 150; y++)
        for (int x = 90 - radius; x < 96 + radius; x++)
            dilated[(x, y)] = Dilated(x, y);
        for (int y = 95; y < 130; y += 7)
        for (int x = 90; x < 96; x++)
        {
            double sum = 0,
                whole = 0;
            for (int dy = -radius; dy <= radius; dy++)
            for (int dx = -radius; dx <= radius; dx++)
            {
                double weight = Math.Exp(-((dx * dx) + (dy * dy)) / (2 * sigma * sigma));
                whole += weight;
                sum += weight * dilated[(x + dx, y + dy)];
            }
            Assert.InRange(G8(buf, x, y), (255 * sum / whole) - 1.5, (255 * sum / whole) + 1.5);
        }
    }

    // ── Text layer with a drop shadow: the T6 parametric arm feeds the alpha (item 7) ───────────────

    [Fact]
    public async Task TextLayer_DropShadow_CastsFromGlyphAlpha()
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e);
        using (var s = doc.BeginTextEdit(TextEditDescriptor.NewPointText(new PointD(30, 40), Style(48, Black))))
        {
            s.InsertText("Hg");
            await s.CommitAsync(Ct);
        }
        var id = doc.CurrentRevision.Root.Children[^1].Id;

        // A red shadow offset well clear of the black glyphs — its red pixels prove the glyph alpha drove it.
        var shadow = new DropShadowEffect(new ColorRgba(230, 20, 20, 255), 1f, 22, 315, 3, 0, BlendMode.Normal, true);
        await doc.ExecuteAsync(new SetLayerEffectsCommand(id, new LayerEffectStack([shadow])), ct: Ct);

        var img = RenderProbe.RenderRegion(doc, new EngineRectI(0, 0, 200, 120), ct: Ct);
        int reddish = 0;
        for (int y = 0; y < img.Height; y++)
        for (int x = 0; x < img.Width; x++)
            if (img.SampleAt(x, y, 0) > 150 && img.SampleAt(x, y, 1) < 90 && img.SampleAt(x, y, 2) < 90)
                reddish++;
        Assert.True(reddish > 20, $"text drop shadow expected red pixels, got {reddish}");
    }

    // ── Pool balance: an effect-bearing composite leaks no store tiles after close ──────────────────

    [Fact]
    public async Task EffectComposite_ThenClose_ReturnsPoolToZero()
    {
        await using var e = NewEngine();
        var pool = e.Store.Pool;
        Assert.Equal(0, pool.ResidentBytes);
        var doc = await NewDoc(e);
        var id = await AddRedSquareShape(doc);
        await doc.ExecuteAsync(
            new SetLayerEffectsCommand(
                id,
                new LayerEffectStack([
                    new DropShadowEffect(Black, 0.8f, 10, 135, 5, 0.2f, BlendMode.Normal, true),
                    new OuterGlowEffect(Yellow, 0.7f, 8, 0, BlendMode.Screen, true),
                    new StrokeEffect(new SolidPaint(Blue), 3, StrokeAlignment.Outside, BlendMode.Normal, 1f, true),
                ])
            ),
            ct: Ct
        );

        using (
            var lease = doc.Composite.ReadCompositeRegion(
                doc.CurrentRevision,
                doc.Composite.TakeStamp(),
                new EngineRectI(0, 0, 200, 160),
                ct: Ct
            )
        )
            Assert.True(lease.Pixels.Length > 0);
        Assert.True(pool.ResidentBytes > 0);

        await e.Documents.CloseAsync(doc.Id);
        Assert.Equal(0, pool.ResidentBytes);
    }

    // ── Self-basis goldens (doc 07 open issue 2: no Photoshop parity) ───────────────────────────────

    [Fact]
    public Task Golden_DropShadow() =>
        RunEffectGolden("drop-shadow", new DropShadowEffect(Black, 0.8f, 12, 135, 8, 0.15f, BlendMode.Normal, true));

    [Fact]
    public Task Golden_OuterGlow() =>
        RunEffectGolden("outer-glow", new OuterGlowEffect(Yellow, 0.9f, 12, 0.2f, BlendMode.Normal, true));

    [Fact]
    public Task Golden_Stroke() =>
        RunEffectGolden("stroke", new StrokeEffect(new SolidPaint(Blue), 5, StrokeAlignment.Outside, BlendMode.Normal, 1f, true));

    private static async Task RunEffectGolden(string name, LayerEffect effect)
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e);
        var id = await AddRedSquareShape(doc);
        await doc.ExecuteAsync(new SetLayerEffectsCommand(id, new LayerEffectStack([effect])), ct: Ct);
        var actual = RenderProbe.RenderRegion(doc, new EngineRectI(0, 0, 200, 160), ct: Ct);

        var assets = VerificationAssets.Locate();
        var dir = Path.Combine(assets.Root, "effects");
        var path = Path.Combine(dir, $"{name}-8.png");
        if (!File.Exists(path))
        {
            Directory.CreateDirectory(dir);
            Png.Encode(actual, path);
            return;
        }
        var expected = Png.Decode(path);
        var tol = assets.Tolerances.For("effects", name, BitDepth.Eight);
        var diff = ImageCompare.Diff(actual, expected, tol);
        Assert.True(diff.Pass, $"effects/{name}: maxDelta={diff.MaxDelta} meanDelta={diff.MeanDelta}");
    }

    // ── Helpers ─────────────────────────────────────────────────────────────────────────────────────

    private static EngineRuntime NewEngine() =>
        global::Darkraise.Imaging.Testing.TestEngines.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });

    private static Task<Document> NewDoc(EngineRuntime e) =>
        e.Documents.CreateAsync(new SizeI(200, 160), 72, ColorDepth.Bpc8, ColorProfileId.SRgb, BackgroundFill.White, Ct);

    private static TextStyle Style(double sizePt, ColorRgba color) =>
        new()
        {
            FontFamily = "Segoe UI",
            Weight = new FontWeight(700),
            Style = Darkraise.Imaging.Text.FontStyle.Normal,
            SizePt = sizePt,
            Color = color,
            Alignment = TextAlignment.Left,
        };

    private static async Task<LayerId> AddRedSquareShape(Document doc)
    {
        using var s = doc.BeginShapeCreate(
            new ShapeCreateDescriptor(ShapeKind.Rectangle, new SolidPaint(Red), Stroke: null),
            new PointD(70, 55)
        );
        await s.DragToAsync(new PointD(130, 105), constrain: false, fromCenter: false, TestContext.Current.CancellationToken);
        await s.CommitAsync(Ct);
        return doc.CurrentRevision.Root.Children[^1].Id;
    }

    private static LayerCommon Common(
        uint id,
        LayerEffectStack effects,
        float opacity = 1f,
        BlendMode mode = BlendMode.Normal,
        LayerMask? mask = null
    ) => new(new LayerId(id), $"L{id}", true, opacity, 1f, mode, LayerLocks.None, false, mask, effects, id);

    private static RasterLayer Uniform(uint id, ColorRgba c, SizeI? canvas = null)
    {
        var size = canvas ?? new SizeI(T, T);
        var store = TileStore.CreateForTests(1L << 20);
        return new RasterLayer(
            Common(id, LayerEffectStack.Empty),
            TileSurface.CreateUniform(size, TileFormat.Bgra8, Pack8(c), store),
            new PointI(0, 0)
        );
    }

    private static RasterLayer Uniform16(uint id, ColorRgba c)
    {
        var store = TileStore.CreateForTests(1L << 20);
        return new RasterLayer(
            Common(id, LayerEffectStack.Empty),
            TileSurface.CreateUniform(new SizeI(T, T), TileFormat.Bgra16, Pack16(c), store),
            new PointI(0, 0)
        );
    }

    private static RasterLayer Square(
        TileStore store,
        uint id,
        EngineRectI square,
        ColorRgba color,
        LayerEffectStack effects,
        float opacity = 1f,
        BlendMode mode = BlendMode.Normal,
        LayerMask? mask = null,
        PointI offset = default,
        SizeI? canvas = null
    )
    {
        var size = canvas ?? new SizeI(T, T);
        var surface = TileSurface.CreateUniform(size, TileFormat.Bgra8, 0ul, store);
        using (var w = new SurfaceWriter(surface, store))
        {
            foreach (var tile in TileMath.TilesCovering(square))
            {
                var span = w.GetTileSpan(tile);
                span.Clear();
                int tileX0 = tile.X * T,
                    tileY0 = tile.Y * T;
                int x0 = Math.Max(square.X, tileX0),
                    x1 = Math.Min(square.Right, tileX0 + T);
                int y0 = Math.Max(square.Y, tileY0),
                    y1 = Math.Min(square.Bottom, tileY0 + T);
                for (int y = y0; y < y1; y++)
                for (int x = x0; x < x1; x++)
                {
                    int i = (((y - tileY0) * T) + (x - tileX0)) * 4;
                    span[i] = color.B;
                    span[i + 1] = color.G;
                    span[i + 2] = color.R;
                    span[i + 3] = color.A;
                }
            }
            surface = w.Complete(out var d);
            d.Dispose();
        }
        return new RasterLayer(Common(id, effects, opacity, mode, mask), surface, offset);
    }

    private static RasterLayer Square16(TileStore store, uint id, EngineRectI square, ColorRgba color, LayerEffectStack effects)
    {
        var surface = TileSurface.CreateUniform(new SizeI(T, T), TileFormat.Bgra16, 0ul, store);
        using (var w = new SurfaceWriter(surface, store))
        {
            var span = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, ushort>(w.GetTileSpan(new TileIndex(0, 0)));
            span.Clear();
            for (int y = square.Y; y < square.Bottom; y++)
            for (int x = square.X; x < square.Right; x++)
            {
                int i = ((y * T) + x) * 4;
                span[i] = (ushort)(color.B * 257);
                span[i + 1] = (ushort)(color.G * 257);
                span[i + 2] = (ushort)(color.R * 257);
                span[i + 3] = (ushort)(color.A * 257);
            }
            surface = w.Complete(out var d);
            d.Dispose();
        }
        return new RasterLayer(Common(id, effects), surface, new PointI(0, 0));
    }

    private static ulong Pack8(ColorRgba c) => (uint)c.B | ((uint)c.G << 8) | ((uint)c.R << 16) | ((uint)c.A << 24);

    private static ulong Pack16(ColorRgba c) =>
        (ulong)(uint)(c.B * 257)
        | ((ulong)(uint)(c.G * 257) << 16)
        | ((ulong)(uint)(c.R * 257) << 32)
        | ((ulong)(uint)(c.A * 257) << 48);

    private static byte[] Composite(TileStore store, params LayerNode[] children) =>
        CompositeTile(store, new SizeI(T, T), new TileIndex(0, 0), children, TileFormat.Bgra8);

    private static byte[] Composite16(TileStore store, params LayerNode[] children) =>
        CompositeTile(store, new SizeI(T, T), new TileIndex(0, 0), children, TileFormat.Bgra16);

    private static byte[] CompositeTile(
        TileStore store,
        SizeI canvas,
        TileIndex tile,
        LayerNode[] children,
        TileFormat format = default,
        CancellationToken ct = default
    )
    {
        var fmt = format == default ? TileFormat.Bgra8 : format;
        var depth = fmt.Depth == PixelDepth.Unorm16 ? ColorDepth.Bpc16 : ColorDepth.Bpc8;
        var rev = DocumentRevision.CreateInitial(
            new RevisionId(0),
            canvas,
            72,
            depth,
            ColorProfileId.SRgb,
            GroupLayer.NewRoot(canvas).WithChildren(children.ToImmutableArray())
        );
        var comp = new LayerCompositor(fmt, TestEngines.Text);
        var dst = new byte[T * T * fmt.BytesPerPixel];
        comp.CompositeRootTile(rev, tile, dst, ct);
        return dst;
    }

    private static int R8(byte[] bgra, int x, int y) => bgra[(((y * T) + x) * 4) + 2];

    private static int G8(byte[] bgra, int x, int y) => bgra[(((y * T) + x) * 4) + 1];

    private static int B8(byte[] bgra, int x, int y) => bgra[((y * T) + x) * 4];

    private static int R16(byte[] buf, int x, int y) =>
        System.Runtime.InteropServices.MemoryMarshal.Cast<byte, ushort>(buf)[(((y * T) + x) * 4) + 2];

    private static bool IsBlue(byte[] bgra, int x, int y) => B8(bgra, x, y) > 150 && R8(bgra, x, y) < 120 && G8(bgra, x, y) < 120;
}
