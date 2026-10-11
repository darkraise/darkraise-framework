using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tests.Develop;
using Xunit;

namespace Darkraise.Imaging.Tests.Documents;

public sealed class PreviewCanvasSizeTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed class ResizeDescriptor : IInteractiveDescriptor<SizeI>
    {
        public string DisplayName => "Resize Preview";

        public IInteractiveHandler<SizeI> CreateHandler(DocumentRevision baseline) => new Handler();

        private sealed class Handler : IInteractiveHandler<SizeI>
        {
            public DocumentCommand BuildCommand(SizeI value) => new ResizeCommand(value);
        }
    }

    private sealed class ResizeCommand(SizeI size) : DocumentCommand
    {
        public override string DisplayName => "Resize Preview";

        protected internal override DocumentRevision Apply(CommandContext ctx)
        {
            ctx.MarkWholeCanvas();
            ctx.MarkDirty(new RectI(0, 0, size.Width, size.Height));
            return ctx.With(canvasSize: size);
        }
    }

    [Fact]
    public async Task APreviewThatGrowsTheCanvas_IsPublishedAndRenders()
    {
        using var h = DevelopTestHarness.SingleLayerDocument(512, 512);
        await using var session = h.Document.BeginInteractive(new ResizeDescriptor());
        await session.UpdateAsync(new SizeI(1024, 768), Ct);

        Assert.Equal(new SizeI(1024, 768), h.Document.CurrentRevision.CanvasSize);
        byte[] outside = DevelopTestHarness.PreviewTileOf(h.Document, new TileIndex(3, 2));
        Assert.Equal(256 * 256 * 4, outside.Length);
    }

    [Fact]
    public async Task CancellingAPreviewThatGrewTheCanvas_RepaintsTheGrownArea()
    {
        using var h = DevelopTestHarness.SingleLayerDocument(512, 512);
        var regions = new List<RectI>();
        var session = h.Document.BeginInteractive(new ResizeDescriptor());
        await session.UpdateAsync(new SizeI(1024, 768), Ct);
        h.Document.Changed += (_, e) => regions.Add(e.DirtyRegion);

        await session.DisposeAsync();

        Assert.Equal(new SizeI(512, 512), h.Document.CurrentRevision.CanvasSize);
        Assert.Contains(regions, r => r.Width >= 1024 && r.Height >= 768);
    }

    [Fact]
    public async Task APreviewThatShrinksTheCanvas_RestoresTheWholeBaseline()
    {
        using var h = DevelopTestHarness.SingleLayerDocument(512, 512);
        var regions = new List<RectI>();
        var session = h.Document.BeginInteractive(new ResizeDescriptor());
        await session.UpdateAsync(new SizeI(256, 128), Ct);
        h.Document.Changed += (_, e) => regions.Add(e.DirtyRegion);

        await session.DisposeAsync();

        Assert.Equal(new SizeI(512, 512), h.Document.CurrentRevision.CanvasSize);
        Assert.Contains(regions, r => r.Width >= 512 && r.Height >= 512);
    }
}
