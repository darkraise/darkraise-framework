using Darkraise.Imaging.Color;
using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Documents.Commands;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Ports;

public sealed class DocumentDevelopPortPreviewTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static DevelopParameters Brighter => DevelopParameters.Defaults with { Tone = new ToneSettings { ExposureEv = 0.5 } };

    private static async Task<(EngineRuntime Engine, Document Document, DocumentSurface Surface)> OpenDocumentAsync()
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
        return (engine, document, new DocumentSurface(engine.Documents, engine, document, a => a()));
    }

    private static async Task<(EngineRuntime Engine, DocumentSurface Surface)> OpenAsync()
    {
        var (engine, _, surface) = await OpenDocumentAsync();
        return (engine, surface);
    }

    [Fact]
    public async Task SetPreview_PostsTheMode_AndEveryLaterPostCarriesIt()
    {
        var (engine, surface) = await OpenAsync();
        await using var _ = engine;
        using var __ = surface;
        await using var port = (DocumentDevelopPort)await surface.BeginDevelopAsync(Ct);

        await port.SetPreviewAsync(SharpeningPreview.Masking);
        Assert.Equal(SharpeningPreview.Masking, port.LastPostedPreview);

        await port.UpdateAsync(Brighter);
        Assert.Equal(SharpeningPreview.Masking, port.LastPostedPreview);
        Assert.Equal(Brighter, port.Current);

        await port.SetPreviewAsync(SharpeningPreview.None);
        Assert.Equal(SharpeningPreview.None, port.LastPostedPreview);
        Assert.Equal(Brighter, port.Current);
    }

    [Fact]
    public async Task Compare_PostsNoPreview_AndHoldsTheModeUntilItEnds()
    {
        var (engine, surface) = await OpenAsync();
        await using var _ = engine;
        using var __ = surface;
        await using var port = (DocumentDevelopPort)await surface.BeginDevelopAsync(Ct);
        await port.UpdateAsync(Brighter);

        await port.SetCompareAsync(DevelopCompareMode.Before);
        Assert.Equal(SharpeningPreview.None, port.LastPostedPreview);

        await port.SetPreviewAsync(SharpeningPreview.Radius);
        Assert.Equal(SharpeningPreview.None, port.LastPostedPreview);

        await port.SetCompareAsync(DevelopCompareMode.Off);
        Assert.Equal(SharpeningPreview.Radius, port.LastPostedPreview);
    }

    [Fact]
    public async Task ACropPost_CarriesTheMode_ButNotWhileComparing()
    {
        var (engine, surface) = await OpenAsync();
        await using var _ = engine;
        using var __ = surface;
        await using var port = (DocumentDevelopPort)await surface.BeginDevelopAsync(Ct);
        await port.SetPreviewAsync(SharpeningPreview.Detail);

        await port.UpdateCropAsync(port.Crop, cropMode: false);
        Assert.Equal(SharpeningPreview.Detail, port.LastPostedPreview);

        await port.SetCompareAsync(DevelopCompareMode.Before);
        Assert.Equal(SharpeningPreview.None, port.LastPostedPreview);
        await port.UpdateCropAsync(port.Crop, cropMode: false);
        Assert.Equal(SharpeningPreview.None, port.LastPostedPreview);
    }

    [Fact]
    public async Task ACommit_DropsTheHeldMode()
    {
        var (engine, surface) = await OpenAsync();
        await using var _ = engine;
        using var __ = surface;
        await using var port = (DocumentDevelopPort)await surface.BeginDevelopAsync(Ct);
        await port.SetPreviewAsync(SharpeningPreview.Masking);
        await port.UpdateAsync(Brighter);
        Assert.Equal(SharpeningPreview.Masking, port.LatestPreview);

        var outcome = await port.CommitAsync(null, Ct);

        Assert.True(outcome.Committed);
        Assert.Equal(SharpeningPreview.None, port.LatestPreview);
    }

    [Fact]
    public async Task ACancel_DropsTheHeldMode()
    {
        var (engine, surface) = await OpenAsync();
        await using var _ = engine;
        using var __ = surface;
        await using var port = (DocumentDevelopPort)await surface.BeginDevelopAsync(Ct);
        await port.SetPreviewAsync(SharpeningPreview.Amount);

        await port.CancelAsync();

        Assert.Equal(SharpeningPreview.None, port.LatestPreview);
    }

    [Fact]
    public async Task ACommitAfterAPreview_PostsThePhotographFirst()
    {
        var (engine, surface) = await OpenAsync();
        await using var _ = engine;
        using var __ = surface;
        await using var port = (DocumentDevelopPort)await surface.BeginDevelopAsync(Ct);
        await port.SetPreviewAsync(SharpeningPreview.Masking);
        await port.SetCompareAsync(DevelopCompareMode.Before);

        await port.CommitAsync(null, Ct);

        // Leaving compare on the way into the commit re-posts the person's parameters, which must
        // already carry no preview.
        Assert.Equal(SharpeningPreview.None, port.LastPostedPreview);
    }

    [Fact]
    public async Task ClearingAPreviewThatIsNotHeld_PostsNothing_EvenAfterTheSessionHasEnded()
    {
        var (engine, surface) = await OpenAsync();
        await using var _ = engine;
        using var __ = surface;
        await using var port = (DocumentDevelopPort)await surface.BeginDevelopAsync(Ct);
        await port.SetPreviewAsync(SharpeningPreview.Masking);
        await port.CommitAsync(null, Ct);
        var posted = port.LastPostedPreview;
        Assert.Equal(SharpeningPreview.Masking, posted);

        await port.SetPreviewAsync(SharpeningPreview.None);

        Assert.Equal(SharpeningPreview.None, port.LatestPreview);
        Assert.Equal(posted, port.LastPostedPreview);
    }

    [Fact]
    public async Task ARefusedCommit_PutsThePersonsDevelopBackOnTheCanvas()
    {
        var (engine, document, surface) = await OpenDocumentAsync();
        await using var _ = engine;
        using var __ = surface;
        var locked = await document.ExecuteAsync(
            new SetLayerPropertiesCommand(
                document.CurrentRevision.Root.Children[0].Id,
                new LayerPropertyChanges(Locks: LayerLocks.Position)
            ),
            ct: Ct
        );
        Assert.True(locked.Succeeded, locked.Failure?.Message ?? "locking the base layer failed");
        await using var port = (DocumentDevelopPort)await surface.BeginDevelopAsync(Ct);
        await port.UpdateAsync(Brighter);
        // The 64 x 64 photograph sits on a 91-pixel square shifted by (13, 13); this frame moves it.
        await port.UpdateCropAsync(new DevelopCrop(0, new RectD(13 + 8, 13 + 8, 40, 40)), cropMode: false);

        var outcome = await port.CommitAsync(null, Ct);

        Assert.False(outcome.Committed);
        Assert.Equal(Brighter, document.CurrentRevision.Develop!.Parameters);
    }

    [Fact]
    public async Task ClearingAHeldPreview_AfterTheDocumentClosed_IsQuiet_ButSettingOneStillFails()
    {
        var (engine, document, surface) = await OpenDocumentAsync();
        await using var _ = engine;
        using var __ = surface;
        await using var port = (DocumentDevelopPort)await surface.BeginDevelopAsync(Ct);
        await port.SetPreviewAsync(SharpeningPreview.Masking);

        await engine.Documents.CloseAsync(document.Id);

        await Assert.ThrowsAnyAsync<InvalidOperationException>(() => port.SetPreviewAsync(SharpeningPreview.Radius));
        await port.SetPreviewAsync(SharpeningPreview.None);
    }
}
