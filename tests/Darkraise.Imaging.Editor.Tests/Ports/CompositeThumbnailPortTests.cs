using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Primitives;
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
    public async Task ASurfaceWithNoEngineBehindIt_AnswersNull()
    {
        IDocumentSurface surface = new FakeDocumentSurface();

        Assert.Null(await surface.RenderCompositeThumbnailAsync(64, Ct));
    }
}
