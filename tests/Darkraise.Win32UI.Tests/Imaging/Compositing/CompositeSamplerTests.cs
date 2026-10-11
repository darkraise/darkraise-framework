using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Compositing;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Compositing;

file sealed class FillTileCommand(TileIndex tile, byte value) : DocumentCommand
{
    public override string DisplayName => "Fill";

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        var node = (RasterLayer)ctx.Revision.Root.Children[0];
        using var w = ctx.OpenWriter(node.Surface);
        w.GetTileSpan(tile).Fill(value);
        var s = w.Complete(out var delta);
        ctx.RecordDelta(delta);
        ctx.MarkDirty(new RectI(tile.X * 256, tile.Y * 256, 256, 256));
        return ctx.With(root: TreeOps.Replace(ctx.Revision.Root, node.Id, node.WithSurface(s, node.Offset)));
    }
}

public sealed class CompositeSamplerTests
{
    [Fact]
    public async Task ReadCompositeRegion_ReturnsWholeTreeComposite()
    {
        await using var e = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 1, Gpu = GpuMode.Off }
        );
        var doc = await e.Documents.CreateAsync(
            new SizeI(1024, 1024),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.Transparent,
            TestContext.Current.CancellationToken
        );
        await doc.ExecuteAsync(new FillTileCommand(new TileIndex(0, 0), 0x9A), ct: TestContext.Current.CancellationToken);
        using var lease = doc.Composite.ReadCompositeRegion(
            doc.CurrentRevision,
            doc.Composite.TakeStamp(),
            new RectI(0, 0, 4, 4),
            ct: TestContext.Current.CancellationToken
        );
        Assert.Equal(TileFormat.Bgra8, lease.Format);
        Assert.Equal(4 * 4 * 4, lease.Pixels.Length); // 4×4 BGRA8 region
        Assert.Equal(0x9A, lease.Pixels[0]);
    }

    [Fact]
    public async Task ReadCompositeRegion_AbovePyramidBase_IsNotSupported()
    {
        await using var e = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 1, Gpu = GpuMode.Off }
        );
        var doc = await e.Documents.CreateAsync(
            new SizeI(512, 512),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            TestContext.Current.CancellationToken
        );
        Assert.Throws<NotSupportedException>(() =>
            doc.Composite.ReadCompositeRegion(
                doc.CurrentRevision,
                doc.Composite.TakeStamp(),
                new RectI(0, 0, 4, 4),
                level: 1,
                ct: TestContext.Current.CancellationToken
            )
        );
    }
}
