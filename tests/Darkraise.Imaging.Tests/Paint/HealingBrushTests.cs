using System.Collections.Immutable;
using System.Runtime.InteropServices;
using Darkraise.Imaging;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Documents.Commands;
using Darkraise.Imaging.Ops.Paint;
using Darkraise.Imaging.Selections;
using Darkraise.Imaging.Selections.Commands;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Paint;

// Paints every pixel of a raster layer from a function of its CANVAS coordinate. The function answers a
// grey level and an alpha in 0..1, so one picture definition serves 8- and 16-bit documents.
file sealed class PaintFunctionCommand(LayerId layer, Func<int, int, (double V, double A)> pixel)
    : DocumentCommand
{
    public override string DisplayName => "Paint function";

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        var node = (RasterLayer)ctx.Revision.FindLayer(layer)!;
        var size = node.Surface.Size;
        bool is16 = node.Surface.Format.Depth == PixelDepth.Unorm16;
        using var writer = ctx.OpenWriter(node.Surface);
        var (tilesX, tilesY) = TileMath.TileCount(size);
        for (int ty = 0; ty < tilesY; ty++)
        for (int tx = 0; tx < tilesX; tx++)
        {
            var span = writer.GetTileSpan(new TileIndex(tx, ty));
            var span16 = MemoryMarshal.Cast<byte, ushort>(span);
            for (int ly = 0; ly < 256; ly++)
            for (int lx = 0; lx < 256; lx++)
            {
                int x = tx * 256 + lx,
                    y = ty * 256 + ly;
                if (x >= size.Width || y >= size.Height)
                    continue;
                var (v, a) = pixel(x + node.Offset.X, y + node.Offset.Y);
                int idx = (ly * 256 + lx) * 4;
                if (is16)
                {
                    ushort g = To16(v),
                        al = To16(a);
                    span16[idx] = g;
                    span16[idx + 1] = g;
                    span16[idx + 2] = g;
                    span16[idx + 3] = al;
                }
                else
                {
                    byte g = To8(v),
                        al = To8(a);
                    span[idx] = g;
                    span[idx + 1] = g;
                    span[idx + 2] = g;
                    span[idx + 3] = al;
                }
            }
        }
        var surface = writer.Complete(out var delta);
        ctx.RecordDelta(delta);
        ctx.MarkWholeCanvas();
        return ctx.With(
            root: TreeOps.Replace(
                ctx.Revision.Root,
                node.Id,
                node.WithSurface(surface, node.Offset)
            )
        );
    }

    private static byte To8(double v) =>
        (byte)Math.Round(Math.Clamp(v, 0, 1) * 255, MidpointRounding.AwayFromZero);

    private static ushort To16(double v) =>
        (ushort)Math.Round(Math.Clamp(v, 0, 1) * 65535, MidpointRounding.AwayFromZero);
}

// FR-TOOL-09 (D86-D91). Every test drives a real Document.BeginBrushStroke gesture.
public sealed class HealingBrushTests
{
    private static readonly LayerId Background = new(1);
    private static readonly LayerId Retouch = new(2);
    private const int Size = 256;
    private const double Lit = 0.75;
    private const double Shadow = 0.30;
    private const double Radius = 15; // the strokes below use a 30 px hard brush

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static EngineRuntime NewEngine() =>
        EngineRuntime.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });

    // Period 9 in both axes: a clone offset that is a multiple of 9 lands the source's texture exactly in
    // phase with the target's, so only the base brightness differs between them.
    private static double Texture(int x, int y) =>
        0.06 * Math.Sin(2 * Math.PI * x / 9.0) * Math.Sin(2 * Math.PI * y / 9.0);

    // Lit on the left half, shadow on the right, both carrying the same texture.
    private static (double V, double A) LitAndShadow(int x, int y) =>
        ((x < Size / 2 ? Lit : Shadow) + Texture(x, y), 1.0);

    private static RasterLayer Raster(
        LayerId id,
        SizeI size,
        ColorDepth depth,
        TileStore store,
        PointI offset = default,
        LayerLocks locks = LayerLocks.None,
        bool transparent = false
    )
    {
        var format = DepthMath.ToTileFormat(depth, TileChannels.Bgra);
        ulong fill =
            transparent ? 0ul
            : depth == ColorDepth.Bpc8 ? 0xFF000000ul
            : 0xFFFF_0000_0000_0000ul;
        return new RasterLayer(
            new LayerCommon(
                id,
                $"L{id.Value}",
                true,
                1f,
                1f,
                BlendMode.Normal,
                locks,
                false,
                null,
                LayerEffectStack.Empty,
                0
            ),
            TileSurface.CreateUniform(size, format, fill, store),
            offset
        );
    }

    // Children bottom to top, as CloneStampTests.DocWith takes them.
    private static Document DocWith(EngineRuntime e, ColorDepth depth, params RasterLayer[] layers)
    {
        var canvas = new SizeI(Size, Size);
        var root = GroupLayer
            .NewRoot(canvas)
            .WithChildren(ImmutableArray.Create<LayerNode>(layers));
        var rev0 = new DocumentRevision(
            new RevisionId(0),
            canvas,
            72.0,
            depth,
            DocumentColorType.Rgb,
            ColorProfileId.SRgb,
            root,
            ImmutableArray<AlphaChannel>.Empty,
            ImmutableArray<Guide>.Empty,
            DocumentMetadata.Empty,
            DocumentSelection.Empty,
            null,
            0
        );
        return new Document(e, DocumentId.New(), rev0);
    }

    private static async Task Paint(
        Document doc,
        LayerId layer,
        Func<int, int, (double V, double A)> pixel
    ) =>
        Assert.True(
            (await doc.ExecuteAsync(new PaintFunctionCommand(layer, pixel), ct: Ct)).Succeeded
        );

    private static async Task<Document> LitShadowDoc(
        EngineRuntime e,
        ColorDepth depth = ColorDepth.Bpc8
    )
    {
        var doc = DocWith(e, depth, Raster(Background, new SizeI(Size, Size), depth, e.Store));
        await Paint(doc, Background, LitAndShadow);
        return doc;
    }

    private static CloneOptions From(double x, double y, LayerId? layer = null) =>
        new(new PointD(x, y), layer ?? Background, Aligned: true, SampleAllLayers: false);

    private static BrushStrokeDescriptor Heal(
        LayerId target,
        CloneOptions? clone,
        BrushToolKind tool = BrushToolKind.HealingBrush,
        PaintTargetKind kind = PaintTargetKind.LayerPixels
    ) =>
        new()
        {
            Tool = tool,
            Target = new PaintTarget(target, kind),
            CloneOptions = clone,
            Brush = new BrushParameters
            {
                DiameterPx = Radius * 2,
                Hardness = 1,
                Opacity = 1,
                Flow = 1,
                SpacingFraction = 0.1f,
            },
        };

    private static async Task Draw(
        Document doc,
        BrushStrokeDescriptor d,
        params (double X, double Y)[] points
    )
    {
        using var s = doc.BeginBrushStroke(d);
        foreach (var (x, y) in points)
            s.Update(
                InteractiveInput.Stroke(new StrokePoint(new PointD(x, y), 1f, PointerKind.Mouse, 0))
            );
        Assert.True((await s.CommitAsync(Ct)).Succeeded);
    }

    private static byte[] TileBytes(TileSurface s, TileIndex t)
    {
        if (s.TryGetUniform(t, out var uniform))
        {
            var bytes = new byte[s.Format.BytesPerTile];
            TileSurface.FillUniform(bytes, s.Format, uniform);
            return bytes;
        }
        using var lease = s.ReadTile(t);
        return lease.Pixels.ToArray();
    }

    // Grey level (the G channel) and alpha at a CANVAS coordinate, both 0..1.
    private static (double V, double A) Read(Document doc, LayerId layerId, int x, int y)
    {
        var layer = (RasterLayer)doc.CurrentRevision.FindLayer(layerId)!;
        int lx = x - layer.Offset.X,
            ly = y - layer.Offset.Y;
        var bytes = TileBytes(layer.Surface, new TileIndex(lx >> 8, ly >> 8));
        int idx = ((ly & 255) * 256 + (lx & 255)) * 4;
        if (layer.Surface.Format.Depth == PixelDepth.Unorm16)
        {
            var s = MemoryMarshal.Cast<byte, ushort>(bytes);
            return (s[idx + 1] / 65535.0, s[idx + 3] / 65535.0);
        }
        return (bytes[idx + 1] / 255.0, bytes[idx + 3] / 255.0);
    }

    private static byte[] LayerBytes(Document doc, LayerId layerId)
    {
        var s = ((RasterLayer)doc.CurrentRevision.FindLayer(layerId)!).Surface;
        var all = new List<byte>();
        for (int ty = 0; ty < s.TilesY; ty++)
        for (int tx = 0; tx < s.TilesX; tx++)
            all.AddRange(TileBytes(s, new TileIndex(tx, ty)));
        return all.ToArray();
    }

    // ── Admission ────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task AHealingBrushStroke_IsOneUndoStep_NamedHealingBrush()
    {
        await using var e = NewEngine();
        var doc = await LitShadowDoc(e);
        var original = LayerBytes(doc, Background);
        int before = doc.History.Snapshot.Entries.Length;

        await Draw(doc, Heal(Background, From(63, 128)), (198, 128), (222, 128));

        var entries = doc.History.Snapshot.Entries;
        Assert.Equal(before + 1, entries.Length);
        Assert.Equal("Healing Brush", entries[^1].DisplayName);
        Assert.NotEqual(original, LayerBytes(doc, Background));
        Assert.True((await doc.History.UndoAsync(Ct)).Succeeded);
        Assert.Equal(original, LayerBytes(doc, Background));
    }

    [Fact]
    public async Task AHealingBrush_OnAMask_IsRefused()
    {
        await using var e = NewEngine();
        var doc = await LitShadowDoc(e);
        Assert.True(
            (
                await doc.ExecuteAsync(
                    new AddLayerMaskCommand(Background, new MaskInitialContent.RevealAll()),
                    ct: Ct
                )
            ).Succeeded
        );

        Assert.Throws<NotSupportedException>(() =>
            doc.BeginBrushStroke(Heal(Background, From(63, 128), kind: PaintTargetKind.LayerMask))
        );
    }

    [Fact]
    public async Task AHealingBrush_WithoutCloneOptions_IsRefused()
    {
        await using var e = NewEngine();
        var doc = await LitShadowDoc(e);

        Assert.Throws<ArgumentException>(() => doc.BeginBrushStroke(Heal(Background, null)));
    }

    [Fact]
    public async Task AHealingBrush_OnAPixelLockedLayer_IsRefused()
    {
        await using var e = NewEngine();
        var doc = DocWith(
            e,
            ColorDepth.Bpc8,
            Raster(
                Background,
                new SizeI(Size, Size),
                ColorDepth.Bpc8,
                e.Store,
                locks: LayerLocks.Pixels
            )
        );

        Assert.Throws<LayerLockedException>(() =>
            doc.BeginBrushStroke(Heal(Background, From(63, 128)))
        );
    }

    [Fact]
    public async Task AHealingBrush_NamingAnUnknownSourceLayer_IsRefused()
    {
        await using var e = NewEngine();
        var doc = await LitShadowDoc(e);

        Assert.Throws<InvalidLayerOperationException>(() =>
            doc.BeginBrushStroke(Heal(Background, From(63, 128, new LayerId(99))))
        );
    }

    // ── The heal ─────────────────────────────────────────────────────────────────────────────────

    // The standard heal: a horizontal stroke in the shadow, cloned from the lit half 135 px to the left.
    // 135 = 15 × 9, so the source's texture is in phase with the target's.
    private static readonly (double X, double Y)[] InShadow = [(198, 128), (210, 128), (222, 128)];
    private const double InPhaseSourceX = 63; // 198 − 135
    private const double OutOfPhaseSourceX = 65; // 198 − 133: 133 is not a multiple of 9

    private static double DistanceToStroke(int x, int y, (double X, double Y)[] path)
    {
        double px = x + 0.5,
            py = y + 0.5,
            best = double.MaxValue;
        for (int i = 0; i + 1 < path.Length; i++)
        {
            var (ax, ay) = path[i];
            var (bx, by) = path[i + 1];
            double dx = bx - ax,
                dy = by - ay;
            double t = Math.Clamp(((px - ax) * dx + (py - ay) * dy) / (dx * dx + dy * dy), 0, 1);
            best = Math.Min(
                best,
                Math.Sqrt(Math.Pow(px - ax - t * dx, 2) + Math.Pow(py - ay - t * dy, 2))
            );
        }
        return best;
    }

    private static List<(int X, int Y)> Band((double X, double Y)[] path, double from, double to)
    {
        var band = new List<(int, int)>();
        for (int y = 0; y < Size; y++)
        for (int x = 0; x < Size; x++)
        {
            double d = DistanceToStroke(x, y, path);
            if (d >= from && d < to)
                band.Add((x, y));
        }
        return band;
    }

    private static (double Mean, double Sd) Stats(IEnumerable<double> values)
    {
        var v = values.ToArray();
        double mean = v.Average();
        return (mean, Math.Sqrt(v.Sum(x => (x - mean) * (x - mean)) / v.Length));
    }

    [Theory]
    [InlineData(ColorDepth.Bpc8)]
    [InlineData(ColorDepth.Bpc16)]
    public async Task AHeal_TakesTheLightOfWhereItLands_AndKeepsTheSourcesTexture(ColorDepth depth)
    {
        await using var e = NewEngine();
        var doc = await LitShadowDoc(e, depth);
        var inside = Band(InShadow, 0, Radius - 2);
        var surround = Band(InShadow, Radius + 1, Radius + 4);
        double surroundMean = Stats(surround.Select(p => Read(doc, Background, p.X, p.Y).V)).Mean;
        double sourceSd = Stats(inside.Select(p => LitAndShadow(p.X - 135, p.Y).V)).Sd;

        await Draw(doc, Heal(Background, From(InPhaseSourceX, 128)), InShadow);

        var healed = Stats(inside.Select(p => Read(doc, Background, p.X, p.Y).V));
        Assert.InRange(healed.Mean, surroundMean - 3 / 255.0, surroundMean + 3 / 255.0);
        Assert.InRange(healed.Sd / sourceSd, 0.85, 1.15);
    }

    // The healed texture keeps the source's spread when the textures are out of phase. The Python prototype
    // saw an unsmoothed heal inflate the spread by 13%; in the engine the ratio is 0.998 smoothed and 1.010
    // without the smoothing pass, so this test does not notice a skipped smoothing. The next test does.
    [Fact]
    public async Task AnOutOfPhaseHeal_KeepsTheSourcesTextureWithinFivePercent()
    {
        await using var e = NewEngine();
        var doc = await LitShadowDoc(e);
        var inside = Band(InShadow, 0, Radius - 2);
        var surround = Band(InShadow, Radius + 1, Radius + 4);
        double surroundMean = Stats(surround.Select(p => Read(doc, Background, p.X, p.Y).V)).Mean;
        double sourceSd = Stats(inside.Select(p => LitAndShadow(p.X - 133, p.Y).V)).Sd;

        await Draw(doc, Heal(Background, From(OutOfPhaseSourceX, 128)), InShadow);

        var healed = Stats(inside.Select(p => Read(doc, Background, p.X, p.Y).V));
        Assert.InRange(healed.Mean, surroundMean - 3 / 255.0, surroundMean + 3 / 255.0);
        Assert.InRange(healed.Sd / sourceSd, 0.95, 1.05);
    }

    // What the heal added to the plain clone (the healed pixel less the source's own) should be one
    // brightness, not texture. Out of phase, the raw ring error is texture, and carrying it inward unsmoothed
    // makes the correction wander along the edge: measured in the engine, the spread of the correction over
    // the band 9 to 13 px from the stroke is 0.0108 smoothed and 0.0148 without the smoothing pass. The
    // bound sits between the two.
    [Fact]
    public async Task TheRingErrorIsSmoothedBeforeItIsCarriedInward()
    {
        const int shift = 131; // 131 is not a multiple of 9, and sits further out of phase than 133
        await using var e = NewEngine();
        var doc = await LitShadowDoc(e);
        var edge = Band(InShadow, Radius - 6, Radius - 2);

        await Draw(doc, Heal(Background, From(198 - shift, 128)), InShadow);

        var correction = Stats(
            edge.Select(p => Read(doc, Background, p.X, p.Y).V - LitAndShadow(p.X - shift, p.Y).V)
        );
        Assert.True(
            correction.Sd < 0.0128,
            $"the correction's spread along the edge is {correction.Sd}"
        );
    }

    // A halo is a band of the wrong brightness along the edge. The band just inside the stroke must
    // average what the band just outside it does, on a flat target and on an out-of-phase texture.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AHeal_LeavesNoHaloAlongItsEdge(bool flatTarget)
    {
        await using var e = NewEngine();
        var doc = DocWith(
            e,
            ColorDepth.Bpc8,
            Raster(Background, new SizeI(Size, Size), ColorDepth.Bpc8, e.Store)
        );
        await Paint(
            doc,
            Background,
            (x, y) =>
                x < Size / 2 ? (Lit + Texture(x, y), 1.0)
                : flatTarget ? (Shadow, 1.0)
                : (Shadow + Texture(x, y), 1.0)
        );

        await Draw(doc, Heal(Background, From(OutOfPhaseSourceX, 128)), InShadow);

        double inner = Band(InShadow, Radius - 4, Radius - 1)
            .Average(p => Read(doc, Background, p.X, p.Y).V);
        double outer = Band(InShadow, Radius + 1, Radius + 4)
            .Average(p => Read(doc, Background, p.X, p.Y).V);
        Assert.InRange(inner - outer, -3 / 255.0, 3 / 255.0);
    }

    // D86's whole point: the pixels under the stroke are never a reference. Two pictures that differ only
    // by a dark blemish well inside the stroke heal to the same bytes. The source sits 135 px away, so it
    // never overlaps the stroke or its ring.
    [Fact]
    public async Task TheBlemishIsNeverReadAsAReference()
    {
        await using var e = NewEngine();
        var clean = await LitShadowDoc(e);
        var blemished = await LitShadowDoc(e);
        await Paint(
            blemished,
            Background,
            (x, y) =>
                Math.Pow(x + 0.5 - 210, 2) + Math.Pow(y + 0.5 - 128, 2) <= 25
                    ? (0.0, 1.0)
                    : LitAndShadow(x, y)
        );
        Assert.NotEqual(LayerBytes(clean, Background), LayerBytes(blemished, Background));

        await Draw(clean, Heal(Background, From(InPhaseSourceX, 128)), InShadow);
        await Draw(blemished, Heal(Background, From(InPhaseSourceX, 128)), InShadow);

        Assert.Equal(LayerBytes(clean, Background), LayerBytes(blemished, Background));
    }

    // D87: with Sample All Layers the heal reads the composite, and must read the BASELINE. Rendering the
    // published preview through the shared compositor puts preview pixels in its cache; a heal reading
    // through that cache would see them. The source sits 30 px along the stroke, so its reads overlap the
    // stroke's own painted pixels.
    [Fact]
    public async Task NoPreviewLeaksIntoTheHealsReads()
    {
        await using var e = NewEngine();
        (double, double)[] path = [(150, 128), (170, 128), (190, 128)];
        var clone = new CloneOptions(
            new PointD(180, 128),
            null,
            Aligned: true,
            SampleAllLayers: true
        );

        var previewed = await LitShadowDoc(e);
        using (var s = previewed.BeginBrushStroke(Heal(Background, clone)))
        {
            foreach (var (x, y) in path)
                s.Update(
                    InteractiveInput.Stroke(
                        new StrokePoint(new PointD(x, y), 1f, PointerKind.Mouse, 0)
                    )
                );
            await ((InteractiveSession)s).WaitForIdleForTests();
            using (
                previewed.Composite.ReadCompositeRegion(
                    previewed.CurrentRevision,
                    previewed.Composite.TakeStamp(),
                    new RectI(0, 0, Size, Size),
                    ct: Ct
                )
            ) { }
            Assert.True((await s.CommitAsync(Ct)).Succeeded);
        }

        var direct = await LitShadowDoc(e);
        await Draw(
            direct,
            Heal(
                Background,
                new CloneOptions(new PointD(180, 128), null, Aligned: true, SampleAllLayers: true)
            ),
            path
        );

        Assert.Equal(LayerBytes(direct, Background), LayerBytes(previewed, Background));
    }

    // The preview is the plain clone; the commit settles it. Inside the stroke the two differ; far from it
    // they are the same pixels.
    [Fact]
    public async Task TheCommitSettlesThePreview_AndLeavesTheRestAlone()
    {
        await using var e = NewEngine();
        var doc = await LitShadowDoc(e);
        double previewInside;
        byte[] preview;
        using (var s = doc.BeginBrushStroke(Heal(Background, From(InPhaseSourceX, 128))))
        {
            foreach (var (x, y) in InShadow)
                s.Update(
                    InteractiveInput.Stroke(
                        new StrokePoint(new PointD(x, y), 1f, PointerKind.Mouse, 0)
                    )
                );
            await ((InteractiveSession)s).WaitForIdleForTests();
            previewInside = Read(doc, Background, 205, 128).V;
            preview = LayerBytes(doc, Background);
            Assert.True((await s.CommitAsync(Ct)).Succeeded);
        }
        var committed = LayerBytes(doc, Background);

        Assert.InRange(previewInside, Lit - 0.1, Lit + 0.1); // the preview showed the lit clone
        Assert.InRange(Read(doc, Background, 205, 128).V, Shadow - 0.1, Shadow + 0.1); // healed
        // Every pixel beyond the brush's reach, including the tail's, is the same in both. The layer is
        // one 256 × 256 tile, so a pixel's four bytes sit at ((y * 256) + x) * 4.
        for (int y = 0; y < Size; y++)
        for (int x = 0; x < Size; x++)
        {
            if (DistanceToStroke(x, y, InShadow) <= Radius + 1)
                continue;
            int i = ((y * 256) + x) * 4;
            Assert.True(
                preview.AsSpan(i, 4).SequenceEqual(committed.AsSpan(i, 4)),
                $"({x},{y}) differs between the last preview and the commit"
            );
        }
    }

    // The selection ends at x = 210, inside the stroke. Right of x = 214 the target is much brighter. With
    // the selection term in the region, the ring stops at x = 213 and never sees the bright part, so every
    // selected pixel heals to its own shadow. Without it, the ring moves past the stroke's right end into
    // the bright part and pulls the selected pixels up.
    [Fact]
    public async Task ASelection_LimitsTheHeal_AndTheHealIsSeamlessAtItsEdge()
    {
        await using var e = NewEngine();
        var doc = DocWith(
            e,
            ColorDepth.Bpc8,
            Raster(Background, new SizeI(Size, Size), ColorDepth.Bpc8, e.Store)
        );
        await Paint(doc, Background, (x, y) => x >= 214 ? (0.95, 1.0) : LitAndShadow(x, y));
        Assert.True(
            (
                await doc.ExecuteAsync(
                    new SetSelectionShapeCommand(
                        new RectangleShape(new RectD(0, 0, 210, Size)),
                        SelectionCombineMode.Replace,
                        antiAlias: false
                    ),
                    ct: Ct
                )
            ).Succeeded
        );
        var original = Band(InShadow, 0, Radius + 4)
            .ToDictionary(p => p, p => Read(doc, Background, p.X, p.Y).V);

        await Draw(doc, Heal(Background, From(InPhaseSourceX, 128)), InShadow);

        foreach (var (p, before) in original)
        {
            double after = Read(doc, Background, p.X, p.Y).V;
            if (p.X >= 210)
                Assert.Equal(before, after); // outside the selection: untouched
            else
                // In phase, a heal reproduces the target, so every selected pixel, including those at the
                // selection's edge, stays within a few levels of what was there.
                Assert.InRange(after, before - 4 / 255.0, before + 4 / 255.0);
        }
    }

    [Fact]
    public async Task SampleAllLayers_HealsOntoAnEmptyLayer_MatchingThePictureBelow()
    {
        await using var e = NewEngine();
        var doc = DocWith(
            e,
            ColorDepth.Bpc8,
            Raster(Background, new SizeI(Size, Size), ColorDepth.Bpc8, e.Store),
            Raster(Retouch, new SizeI(Size, Size), ColorDepth.Bpc8, e.Store, transparent: true)
        );
        await Paint(doc, Background, LitAndShadow);
        // An empty layer holds only what the dabs painted, and they stop short of (222, 128): spacing
        // 0.1f × 30 is a hair over 3 px, so the eighth step from 198 overshoots 222 and the last dab
        // sits at x = 219. The opaque band is measured from the dabs, not the input path.
        (double X, double Y)[] painted = [(198, 128), (219, 128)];
        var inside = Band(painted, 0, Radius - 2);
        double surroundMean = Band(InShadow, Radius + 1, Radius + 4)
            .Average(p => Read(doc, Background, p.X, p.Y).V);

        await Draw(
            doc,
            Heal(
                Retouch,
                new CloneOptions(
                    new PointD(InPhaseSourceX, 128),
                    null,
                    Aligned: true,
                    SampleAllLayers: true
                )
            ),
            InShadow
        );

        Assert.All(inside, p => Assert.True(Read(doc, Retouch, p.X, p.Y).A >= 254 / 255.0));
        double healed = inside.Average(p => Read(doc, Retouch, p.X, p.Y).V);
        Assert.InRange(healed, surroundMean - 3 / 255.0, surroundMean + 3 / 255.0);
    }

    // The composite paints coverage that falls off the canvas on a layer larger than it, so the heal must
    // cover that part too. Shadow sits left of canvas x = 64 (including the 64 px off-canvas), lit to the
    // right; the source is 144 px (16 × 9) to the right. Stroke points and the source point are both in
    // document space.
    [Fact]
    public async Task AStrokeAcrossTheCanvasEdge_IsHealedOnBothSides()
    {
        await using var e = NewEngine();
        var offset = new PointI(-64, 0);
        var doc = DocWith(
            e,
            ColorDepth.Bpc8,
            Raster(Background, new SizeI(Size + 64, Size), ColorDepth.Bpc8, e.Store, offset)
        );
        await Paint(doc, Background, (x, y) => ((x < 64 ? Shadow : Lit) + Texture(x, y), 1.0));
        int[] xs = [-5, 15]; // canvas x: off the canvas, then on it
        var before = xs.Select(x => Read(doc, Background, x, 128).V).ToArray();

        // The source point is the stroke's first point, −10, plus 144.
        await Draw(doc, Heal(Background, From(134, 128)), (-10, 128), (5, 128), (20, 128));

        for (int i = 0; i < xs.Length; i++)
            Assert.InRange(
                Read(doc, Background, xs[i], 128).V,
                before[i] - 4 / 255.0,
                before[i] + 4 / 255.0
            );
    }

    // With nothing usable around the stroke (the reference is an empty layer), the heal leaves the clone.
    [Fact]
    public async Task WithNoUsableRing_TheHealIsExactlyTheClone()
    {
        await using var e = NewEngine();
        async Task<Document> Twin()
        {
            var d = DocWith(
                e,
                ColorDepth.Bpc8,
                Raster(Background, new SizeI(Size, Size), ColorDepth.Bpc8, e.Store),
                Raster(Retouch, new SizeI(Size, Size), ColorDepth.Bpc8, e.Store, transparent: true)
            );
            await Paint(d, Background, LitAndShadow);
            return d;
        }
        var healed = await Twin();
        var cloned = await Twin();

        await Draw(healed, Heal(Retouch, From(InPhaseSourceX, 128)), InShadow);
        await Draw(
            cloned,
            Heal(Retouch, From(InPhaseSourceX, 128), BrushToolKind.CloneStamp),
            InShadow
        );

        Assert.Equal(LayerBytes(cloned, Retouch), LayerBytes(healed, Retouch));
    }

    [Fact]
    public async Task TwoIdenticalHeals_GiveIdenticalBytes()
    {
        await using var e = NewEngine();
        var a = await LitShadowDoc(e);
        var b = await LitShadowDoc(e);

        await Draw(a, Heal(Background, From(OutOfPhaseSourceX, 128)), InShadow);
        await Draw(b, Heal(Background, From(OutOfPhaseSourceX, 128)), InShadow);

        Assert.Equal(LayerBytes(a, Background), LayerBytes(b, Background));
    }

    // The aligned offset is CloneApplier's, shared with the clone stamp: resolved at the first dab of the
    // first stroke, then reused by later strokes on the same CloneOptions.
    [Fact]
    public async Task AlignedHeals_KeepTheOffsetOfTheFirstStroke()
    {
        await using var e = NewEngine();
        var doc = await LitShadowDoc(e);
        var clone = From(InPhaseSourceX, 128);

        await Draw(doc, Heal(Background, clone), InShadow);
        await Draw(doc, Heal(Background, clone), (200, 160), (220, 160));

        Assert.Equal(new PointD(InPhaseSourceX - 198, 0), clone.AlignedOffset);
    }
}
