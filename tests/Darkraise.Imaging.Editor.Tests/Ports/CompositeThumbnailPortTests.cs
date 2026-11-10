using System.Collections.Immutable;
using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Viewports;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Ports;

public sealed class CompositeThumbnailPortTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task TheEngineSurface_RendersTheWholeComposite()
    {
        await using var engine = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );
        var document = await engine.Documents.CreateAsync(
            new SizeI(400, 200),
            72.0,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            Ct
        );
        using var surface = new DocumentSurface(engine.Documents, engine, document, a => a());

        var thumbnail = await surface.RenderCompositeThumbnailAsync(64, Ct);

        Assert.NotNull(thumbnail);
        Assert.True(thumbnail!.HasContent);
        Assert.Equal(64, thumbnail.Width);
        Assert.Equal(32, thumbnail.Height);
    }

    [Fact]
    public async Task TheEngineSurface_NeverEnlargesADocumentSmallerThanMaxSize()
    {
        await using var engine = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );
        var document = await engine.Documents.CreateAsync(
            new SizeI(40, 20),
            72.0,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            Ct
        );
        using var surface = new DocumentSurface(engine.Documents, engine, document, a => a());

        var thumbnail = await surface.RenderCompositeThumbnailAsync(64, Ct);

        Assert.Equal((40, 20), (thumbnail!.Width, thumbnail.Height));
    }

    [Fact]
    public async Task TheEngineSurface_ForwardsACancelledToken()
    {
        await using var engine = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );
        var document = await engine.Documents.CreateAsync(
            new SizeI(400, 200),
            72.0,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            Ct
        );
        using var surface = new DocumentSurface(engine.Documents, engine, document, a => a());
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => surface.RenderCompositeThumbnailAsync(64, cancelled.Token));
    }

    [Fact]
    public async Task ASurfaceWithNoEngineBehindIt_AnswersNull()
    {
        IDocumentSurface surface = new BareSurface();

        Assert.Null(await surface.RenderCompositeThumbnailAsync(64, Ct));
    }

    /// <summary>
    /// Leaves <see cref="IDocumentSurface.RenderCompositeThumbnailAsync"/> to the interface's default body, as a host's
    /// own surface may; the shipped fake implements the member, so it cannot reach that body.
    /// </summary>
    private sealed class BareSurface : IDocumentSurface
    {
        public DocumentId Id => throw new NotSupportedException();
        public SizeI CanvasSize => throw new NotSupportedException();
        public double Ppi => throw new NotSupportedException();
        public ImmutableArray<Guide> Guides => throw new NotSupportedException();
        public ImmutableArray<Slice> Slices => throw new NotSupportedException();
        public ColorDepth Depth => throw new NotSupportedException();
        public ColorProfileId Profile => throw new NotSupportedException();
        public bool IsDirty => throw new NotSupportedException();
        public string? SourceFingerprint => throw new NotSupportedException();

        public event Action? DirtyChanged
        {
            add { }
            remove { }
        }

        public event Action? SlicesChanged
        {
            add { }
            remove { }
        }

        public ILayerTreeSource Layers => throw new NotSupportedException();
        public ILayerEditPort Edit => throw new NotSupportedException();
        public ILayerThumbnailRenderer Thumbnails => throw new NotSupportedException();
        public IDocumentPaintPort Paint => throw new NotSupportedException();
        public IDocumentSelectionPort Selection => throw new NotSupportedException();
        public IDocumentTransformPort Transform => throw new NotSupportedException();
        public IDocumentTextPort Text => throw new NotSupportedException();
        public IDocumentShapePort Shapes => throw new NotSupportedException();
        public IDocumentGradientPort Gradient => throw new NotSupportedException();
        public IDocumentSavePort Save => throw new NotSupportedException();
        public IExportPort Export => throw new NotSupportedException();
        public IHistoryFeed History => throw new NotSupportedException();
        public IAdjustmentScrubPort Scrub => throw new NotSupportedException();
        public ILayerScrubPort LayerScrub => throw new NotSupportedException();
        public IHistogramPort Histogram => throw new NotSupportedException();
        public IInpaintPort Inpaint => throw new NotSupportedException();

        public Task<IDocumentDevelopPort> BeginDevelopAsync(CancellationToken ct = default) => throw new NotSupportedException();

        public IFrameSource CreateFrameSource(in ViewportSpec spec) => throw new NotSupportedException();

        public Task CloseAsync() => throw new NotSupportedException();
    }
}
