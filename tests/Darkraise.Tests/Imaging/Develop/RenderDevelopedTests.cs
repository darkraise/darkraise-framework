using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats.Export;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Tests.Develop;

/// <summary>
/// Export As and Copy Merged from inside Develop (D134) read a revision the commit would publish, baked while the session
/// still holds the document's interactive slot and never published.
/// </summary>
public sealed class RenderDevelopedTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static DevelopParameters Brighter => DevelopParameters.Defaults with { Tone = new ToneSettings { ExposureEv = 1 } };

    private static DevelopCrop Straightened => new(4, new RectD(64 + 90, 128 + 70, 300, 200));

    private static FlattenedImage FlattenCurrent(DevelopTestHarness h)
    {
        using var pin = h.Document.PinForComposite();
        return h.Engine.Export.FlattenToRgba8(pin.Revision, Ct);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task TheDetachedBake_IsPixelEqualToWhatEditInEditorPublishes(bool cropMode, bool layerAbove)
    {
        using var h = layerAbove
            ? DevelopTestHarness.DocumentWithLayerAbove(512, 384)
            : DevelopTestHarness.TexturedDocument(512, 384);
        await using var session = await h.Document.BeginDevelopAsync(Ct);
        await session.UpdateAsync(new DevelopSessionValue(Brighter, Straightened, cropMode), Ct);

        FlattenedImage detached;
        using (var bake = await h.Document.RenderDevelopedAsync(Brighter, Straightened, Ct))
            detached = h.Engine.Export.FlattenToRgba8(bake.Revision, Ct);
        var result = await session.CommitAsync(Ct);

        Assert.True(result.Succeeded, result.Failure?.Message ?? "the bake was refused");
        var published = FlattenCurrent(h);
        Assert.Equal(new SizeI(300, 200), detached.Size);
        Assert.Equal(published.Size, detached.Size);
        Assert.True(published.Rgba.AsSpan().SequenceEqual(detached.Rgba), "the detached bake differs from the committed one");
    }

    [Fact]
    public async Task TheSessionsPreviewBaselineAndHistory_AreUntouched()
    {
        using var h = DevelopTestHarness.TexturedDocument(512, 384);
        uint before = h.SampleBasePixel();
        int history = h.HistoryCount();
        await using var session = await h.Document.BeginDevelopAsync(Ct);
        await session.UpdateAsync(new DevelopSessionValue(Brighter, Straightened, false), Ct);
        var preview = h.Document.CurrentRevision;
        var previewTiles = DevelopFollowsGeometryTests.CanvasTiles(h.Document);

        using (await h.Document.RenderDevelopedAsync(Brighter, Straightened, Ct)) { }

        Assert.Same(preview, h.Document.CurrentRevision);
        var after = DevelopFollowsGeometryTests.CanvasTiles(h.Document);
        Assert.Equal(previewTiles.Length, after.Length);
        for (int t = 0; t < after.Length; t++)
            Assert.True(previewTiles[t].AsSpan().SequenceEqual(after[t]), $"preview tile {t} changed under the bake");
        Assert.Equal(history, h.HistoryCount());

        await session.CancelAsync();

        Assert.Equal(before, h.SampleBasePixel());
        Assert.Equal(0.0, h.DevelopExposureEv());
        Assert.Equal(history, h.HistoryCount());
    }

    [Fact]
    public async Task ACancelledBake_Throws_AndTheSessionStillCommits()
    {
        using var h = DevelopTestHarness.TexturedDocument(512, 384);
        await using var session = await h.Document.BeginDevelopAsync(Ct);
        await session.UpdateAsync(new DevelopSessionValue(Brighter), Ct);
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            h.Document.RenderDevelopedAsync(Brighter, null, cancelled.Token)
        );

        var result = await session.CommitAsync(Ct);
        Assert.True(result.Succeeded, result.Failure?.Message ?? "the bake was refused");
    }

    [Fact]
    public async Task Dispose_ReleasesTheOneReferenceItHolds()
    {
        using var h = DevelopTestHarness.TexturedDocument(512, 384);
        await using var session = await h.Document.BeginDevelopAsync(Ct);
        await session.UpdateAsync(new DevelopSessionValue(Brighter), Ct);
        var bake = await h.Document.RenderDevelopedAsync(Brighter, null, Ct);
        var revision = bake.Revision;

        Assert.Equal(1, revision.RefCount);
        bake.Dispose();
        bake.Dispose();

        Assert.Equal(0, revision.RefCount);
    }

    [Fact]
    public async Task ADocumentNeverDeveloped_Refuses()
    {
        using var h = DevelopTestHarness.TexturedDocument(512, 384);

        await Assert.ThrowsAsync<DevelopSourceUnavailableException>(() => h.Document.RenderDevelopedAsync(Brighter, null, Ct));
    }
}
