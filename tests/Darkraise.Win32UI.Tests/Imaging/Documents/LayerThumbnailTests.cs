using Darkraise.Imaging;
using Darkraise.Imaging.Adjustments;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Documents.Commands;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Documents;

file sealed class FillHalvesCommand(byte leftValue, byte rightValue) : DocumentCommand
{
    public override string DisplayName => "FillHalves";

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        var node = (RasterLayer)ctx.Revision.Root.Children[0];
        using var w = ctx.OpenWriter(node.Surface);
        const int T = TileFormat.TileSize;
        var span = w.GetTileSpan(new TileIndex(0, 0));
        for (int y = 0; y < T; y++)
        for (int x = 0; x < T; x++)
        {
            var value = x < T / 2 ? leftValue : rightValue;
            int o = (y * T + x) * 4;
            span[o] = value;
            span[o + 1] = value;
            span[o + 2] = value;
            span[o + 3] = value;
        }
        var s = w.Complete(out var delta);
        ctx.RecordDelta(delta);
        ctx.MarkDirty(new RectI(0, 0, T, T));
        return ctx.With(root: TreeOps.Replace(ctx.Revision.Root, node.Id, node.WithSurface(s, node.Offset)));
    }
}

public sealed class LayerThumbnailTests
{
    [Fact]
    public async Task RasterLayer_ThumbnailFitsMaxSize_HasContent()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var e = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );
        var doc = await e.Documents.CreateAsync(
            new SizeI(400, 200),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            ct
        );
        var id = doc.CurrentRevision.Root.Children[0].Id;
        var t = await doc.Thumbnails.RenderLayerThumbnailAsync(id, 64, ct);
        Assert.True(t.HasContent);
        Assert.Equal(64, t.Width); // long edge = maxSize
        Assert.Equal(32, t.Height);
        Assert.Equal(t.Width * t.Height * 4, t.Bgra.Length);
    }

    [Fact]
    public async Task AdjustmentLayer_HasNoContentRaster()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var e = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );
        var doc = await e.Documents.CreateAsync(
            new SizeI(64, 64),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            ct
        );
        var adj = new AdjustmentLayer(
            new LayerCommon(
                new LayerId(40),
                "inv",
                true,
                1f,
                1f,
                BlendMode.Normal,
                LayerLocks.None,
                false,
                null,
                LayerEffectStack.Empty,
                0
            ),
            AdjustmentKind.Invert,
            new InvertParameters()
        );
        await doc.ExecuteAsync(new AddLayerCommand(adj, LayerInsertion.AboveTop), null, ct);
        var t = await doc.Thumbnails.RenderLayerThumbnailAsync(new LayerId(40), 64, ct);
        Assert.False(t.HasContent);
    }

    [Fact]
    public async Task RasterLayer_PaintedTile_ThumbnailAveragesEachHalf()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var e = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );
        var doc = await e.Documents.CreateAsync(
            new SizeI(256, 256),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            ct
        );
        await doc.ExecuteAsync(new FillHalvesCommand(0x40, 0xC0), ct: ct);
        var id = doc.CurrentRevision.Root.Children[0].Id;
        var t = await doc.Thumbnails.RenderLayerThumbnailAsync(id, 8, ct);
        Assert.True(t.HasContent);
        Assert.Equal(8, t.Width);
        Assert.Equal(8, t.Height);
        for (int y = 0; y < 8; y++)
        {
            for (int x = 0; x < 4; x++)
                AssertPixelInRange(t.Bgra, y, x, 0x3F, 0x41);
            for (int x = 4; x < 8; x++)
                AssertPixelInRange(t.Bgra, y, x, 0xBF, 0xC1);
        }
    }

    [Fact]
    public async Task MaskThumbnail_OfARevealAllMask_IsWhite()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var e = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );
        var doc = await e.Documents.CreateAsync(
            new SizeI(64, 64),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            ct
        );
        var id = doc.CurrentRevision.Root.Children[0].Id;
        await doc.ExecuteAsync(new AddLayerMaskCommand(id, new MaskInitialContent.RevealAll()), ct: ct);

        var thumb = await doc.Thumbnails.RenderMaskThumbnailAsync(id, 16, ct);

        Assert.True(thumb.HasContent);
        var bgra = thumb.Bgra.Span;
        Assert.Equal(255, bgra[0]); // B
        Assert.Equal(255, bgra[1]); // G
        Assert.Equal(255, bgra[2]); // R
        Assert.Equal(255, bgra[3]); // A — a mask thumbnail is opaque
    }

    [Fact]
    public async Task MaskThumbnail_OfAHideAllMask_IsBlack()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var e = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );
        var doc = await e.Documents.CreateAsync(
            new SizeI(64, 64),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            ct
        );
        var id = doc.CurrentRevision.Root.Children[0].Id;
        await doc.ExecuteAsync(new AddLayerMaskCommand(id, new MaskInitialContent.HideAll()), ct: ct);

        var thumb = await doc.Thumbnails.RenderMaskThumbnailAsync(id, 16, ct);

        var bgra = thumb.Bgra.Span;
        Assert.Equal(0, bgra[0]);
        Assert.Equal(0, bgra[1]);
        Assert.Equal(0, bgra[2]);
        Assert.Equal(255, bgra[3]);
    }

    [Fact]
    public async Task MaskThumbnail_OfALayerWithNoMask_HasNoContent()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var e = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );
        var doc = await e.Documents.CreateAsync(
            new SizeI(64, 64),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            ct
        );
        var id = doc.CurrentRevision.Root.Children[0].Id;

        var thumb = await doc.Thumbnails.RenderMaskThumbnailAsync(id, 16, ct);

        Assert.False(thumb.HasContent);
    }

    // The renderer caches on (id, ContentVersion, maxSize); a mask thumbnail and a layer thumbnail
    // share all three for the same layer, so without a fourth discriminator in the cache key one
    // request would return the other's cached bitmap. Ask for both, at the same id and maxSize, with
    // plainly different pixel values on each side, so any collision shows up as a false pass.
    [Fact]
    public async Task LayerThumbnailAndMaskThumbnail_ForSameIdAndSize_Differ()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var e = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );
        var doc = await e.Documents.CreateAsync(
            new SizeI(256, 256),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            ct
        );
        var id = doc.CurrentRevision.Root.Children[0].Id;
        await doc.ExecuteAsync(new FillHalvesCommand(0x40, 0x40), ct: ct); // layer pixels: flat 0x40
        await doc.ExecuteAsync(new AddLayerMaskCommand(id, new MaskInitialContent.RevealAll()), ct: ct); // mask coverage: flat 0xFF

        var layerThumb = await doc.Thumbnails.RenderLayerThumbnailAsync(id, 16, ct);
        var maskThumb = await doc.Thumbnails.RenderMaskThumbnailAsync(id, 16, ct);

        Assert.True(layerThumb.HasContent);
        Assert.True(maskThumb.HasContent);
        Assert.Equal(0x40, layerThumb.Bgra.Span[0]);
        Assert.Equal(0xFF, maskThumb.Bgra.Span[0]);
        Assert.False(layerThumb.Bgra.Span.SequenceEqual(maskThumb.Bgra.Span));
    }

    private static void AssertPixelInRange(ReadOnlyMemory<byte> bgra, int y, int x, byte lo, byte hi)
    {
        int o = (y * 8 + x) * 4;
        var span = bgra.Span;
        for (int c = 0; c < 4; c++)
            Assert.InRange(span[o + c], lo, hi);
    }
}
