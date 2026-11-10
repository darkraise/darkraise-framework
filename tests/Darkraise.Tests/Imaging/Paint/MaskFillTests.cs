using System.Collections.Immutable;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Ops.Paint;
using Darkraise.Imaging.Ops.Paint.Commands;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Selections;
using Darkraise.Imaging.Tiles;
using Xunit;
// Aliased for GradientFillTests' reason: Documents and Ops.Paint each have a GradientSpec and a GradientPlacement,
// and the fill commands take the Ops.Paint pair.
using GradientPlacement = Darkraise.Imaging.Ops.Paint.GradientPlacement;
using GradientSpec = Darkraise.Imaging.Ops.Paint.GradientSpec;

namespace Darkraise.Imaging.Tests.Paint;

/// <summary>With the mask as the target, Edit ▸ Fill, the bucket and the gradient write the mask in grey and leave the pixels alone.</summary>
public sealed class MaskFillTests
{
    private static readonly LayerId Id = new(1);
    private static readonly ColorRgba White = new(255, 255, 255, 255);
    private static readonly ColorRgba Black = new(0, 0, 0, 255);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static EngineRuntime NewEngine() =>
        global::Darkraise.Imaging.Testing.TestEngines.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });

    private static ulong Pack(ColorRgba c) => (ulong)c.B | ((ulong)c.G << 8) | ((ulong)c.R << 16) | ((ulong)c.A << 24);

    private static GradientSpec TwoStops(ColorRgba from, ColorRgba to) =>
        new([new ColorStop(0f, from, 0.5f), new ColorStop(1f, to, 0.5f)], []);

    private static Document MaskedDoc(EngineRuntime engine, SizeI size, SizeI? maskSize = null)
    {
        var mask = new LayerMask(
            MaskSurface.CreateUniform(maskSize ?? size, 255),
            255,
            new PointI(0, 0),
            enabled: true,
            linkedToLayer: true
        );
        var common = new LayerCommon(
            Id,
            "L1",
            true,
            1f,
            1f,
            BlendMode.Normal,
            LayerLocks.None,
            false,
            mask,
            LayerEffectStack.Empty,
            0
        );
        var layer = new RasterLayer(
            common,
            TileSurface.CreateUniform(size, TileFormat.Bgra8, Pack(White), engine.Store),
            new PointI(0, 0)
        );
        var root = GroupLayer.NewRoot(size).WithChildren(ImmutableArray.Create<LayerNode>(layer));
        var rev0 = new DocumentRevision(
            new RevisionId(0),
            size,
            72.0,
            ColorDepth.Bpc8,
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
        return new Document(engine, DocumentId.New(), rev0);
    }

    private static byte MaskAt(Document doc, int x, int y) =>
        new MaskTileReader(doc.CurrentRevision.FindLayer(Id)!.Mask!.Surface).At(x, y);

    private static uint PixelAt(Document doc, int x, int y)
    {
        var layer = (RasterLayer)doc.CurrentRevision.FindLayer(Id)!;
        if (layer.Surface.TryGetUniform(new TileIndex(x / TileFormat.TileSize, y / TileFormat.TileSize), out ulong uniform))
            return (uint)uniform;
        using var lease = layer.Surface.ReadTile(new TileIndex(x / TileFormat.TileSize, y / TileFormat.TileSize));
        int i = (((y % TileFormat.TileSize) * TileFormat.TileSize) + (x % TileFormat.TileSize)) * 4;
        return BitConverter.ToUInt32(lease.Pixels.Slice(i, 4));
    }

    [Fact]
    public async Task EditFill_OnTheMask_WritesGrey_AndLeavesThePixels()
    {
        await using var engine = NewEngine();
        using var doc = MaskedDoc(engine, new SizeI(64, 64));
        uint before = PixelAt(doc, 10, 10);

        var result = await doc.ExecuteAsync(new FillSelectionCommand(Id, Black, 1f, PaintTargetKind.LayerMask), null, Ct);

        Assert.True(result.Succeeded);
        Assert.Equal(0, MaskAt(doc, 10, 10));
        Assert.Equal(before, PixelAt(doc, 10, 10));
    }

    [Fact]
    public async Task EditFill_OnAMaskSmallerThanTheFilledArea_RefusesInsteadOfFillingPartOfIt()
    {
        await using var engine = NewEngine();
        using var doc = MaskedDoc(engine, new SizeI(64, 64), new SizeI(32, 32));

        var result = await doc.ExecuteAsync(new FillSelectionCommand(Id, Black, 1f, PaintTargetKind.LayerMask), null, Ct);

        Assert.False(result.Succeeded);
        Assert.Contains("mask", result.Failure!.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(255, MaskAt(doc, 10, 10));
    }

    [Fact]
    public async Task TheBucket_OnTheMask_FloodsTheMasksOwnGreys()
    {
        await using var engine = NewEngine();
        using var doc = MaskedDoc(engine, new SizeI(64, 64));

        var result = await doc.ExecuteAsync(
            new BucketFillCommand(Id, new PointI(5, 5), 0, true, false, false, Black, 1f, PaintTargetKind.LayerMask),
            null,
            Ct
        );

        Assert.True(result.Succeeded);
        Assert.Equal(0, MaskAt(doc, 60, 60));
    }

    [Fact]
    public async Task TheGradient_OnTheMask_RampsTheMask()
    {
        await using var engine = NewEngine();
        using var doc = MaskedDoc(engine, new SizeI(64, 64));
        var placement = new GradientPlacement
        {
            Shape = GradientShape.Linear,
            Start = new PointD(0, 32),
            End = new PointD(64, 32),
            Units = GradientUnits.Document,
        };

        var result = await doc.ExecuteAsync(
            new GradientFillCommand(Id, TwoStops(Black, White), placement, 1f, PaintTargetKind.LayerMask),
            null,
            Ct
        );

        Assert.True(result.Succeeded);
        Assert.True(MaskAt(doc, 2, 32) < 32);
        Assert.True(MaskAt(doc, 61, 32) > 223);
    }

    [Fact]
    public async Task AGradientDrag_OnTheMask_CommitsIntoTheMask_AndLeavesThePixels()
    {
        await using var engine = NewEngine();
        using var doc = MaskedDoc(engine, new SizeI(64, 64));
        uint before = PixelAt(doc, 32, 32);

        using (
            var drag = doc.BeginGradient(
                Id,
                TwoStops(Black, White),
                GradientShape.Linear,
                false,
                false,
                1f,
                PaintTargetKind.LayerMask
            )
        )
        {
            await drag.DragToAsync(new PointD(0, 32), new PointD(64, 32), Ct);
            Assert.True((await drag.CommitAsync(Ct)).Succeeded);
        }

        Assert.True(MaskAt(doc, 2, 32) < 32);
        Assert.True(MaskAt(doc, 61, 32) > 223);
        Assert.Equal(before, PixelAt(doc, 32, 32));
    }
}
