using Darkraise.Imaging.Color;
using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Ports;

public sealed class DocumentDevelopPortThumbnailTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static DevelopParameters Darker => DevelopParameters.Defaults with { Tone = new ToneSettings { ExposureEv = -1 } };

    private static async Task<(EngineRuntime Engine, DocumentSurface Surface)> OpenAsync()
    {
        var engine = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );
        var document = await engine.Documents.CreateAsync(
            new SizeI(64, 64),
            72.0,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            Ct
        );
        return (engine, new DocumentSurface(engine.Documents, engine, document, a => a()));
    }

    [Fact]
    public async Task AThumbnail_IsTheDevelopedPictureAtTheAskedSize()
    {
        var (engine, surface) = await OpenAsync();
        await using var _ = engine;
        using var __ = surface;
        await using var port = await surface.BeginDevelopAsync(Ct);

        var plain = await port.RenderThumbnailAsync(DevelopParameters.Defaults, 32, Ct);
        var thumb = await port.RenderThumbnailAsync(Darker, 32, Ct);

        Assert.NotNull(plain);
        Assert.NotNull(thumb);
        Assert.True(thumb.HasContent);
        Assert.Equal(32, thumb.Width);
        Assert.Equal(32, thumb.Height);
        // White stays white at the defaults; one stop down it no longer is, and the session's own picture is untouched
        // by asking.
        Assert.Equal(255, plain.Bgra.Span[0]);
        Assert.True(thumb.Bgra.Span[0] < 255, $"the thumbnail is not darker than the white source: {thumb.Bgra.Span[0]}");
        Assert.Equal(DevelopParameters.Defaults, port.Current);
    }

    [Fact]
    public async Task ASwitchedOffSection_IsLeftOutOfTheThumbnail()
    {
        var (engine, surface) = await OpenAsync();
        await using var _ = engine;
        using var __ = surface;
        await using var port = await surface.BeginDevelopAsync(Ct);

        var on = await port.RenderThumbnailAsync(Darker, 32, Ct);
        var off = await port.RenderThumbnailAsync(Darker with { DisabledSections = DevelopSections.Tone }, 32, Ct);

        Assert.NotNull(on);
        Assert.NotNull(off);
        Assert.True(on.Bgra.Span[0] < 255);
        Assert.Equal(255, off.Bgra.Span[0]);
    }

    [Fact]
    public async Task ARepeatedRequest_IsServedFromTheSessionsCache()
    {
        var (engine, surface) = await OpenAsync();
        await using var _ = engine;
        using var __ = surface;
        await using var port = await surface.BeginDevelopAsync(Ct);

        var first = await port.RenderThumbnailAsync(Darker, 32, Ct);
        var again = await port.RenderThumbnailAsync(Darker, 32, Ct);

        Assert.NotNull(first);
        Assert.Same(first, again);
    }

    [Fact]
    public async Task ACancelledRequest_Throws()
    {
        var (engine, surface) = await OpenAsync();
        await using var _ = engine;
        using var __ = surface;
        await using var port = await surface.BeginDevelopAsync(Ct);
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => port.RenderThumbnailAsync(Darker, 32, cts.Token));
    }

    [Fact]
    public async Task APortWithoutThumbnails_AnswersNull()
    {
        IDocumentDevelopPort port = new FakeDevelopPort();

        Assert.Null(await port.RenderThumbnailAsync(Darker, 32, Ct));
    }
}
