using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats.Raw;
using Xunit;

namespace Darkraise.Imaging.Tests.Develop;

public sealed class CommitDevelopCommandTests
{
    private static DevelopParameters Brighter => Exposure(1);

    private static DevelopParameters Exposure(double ev) =>
        DevelopParameters.Defaults with
        {
            Tone = new ToneSettings { ExposureEv = ev },
        };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Commit_WritesTheParametersIntoDevelopState()
    {
        using var h = DevelopTestHarness.SingleLayerDocument(512, 512);
        await using var session = await h.Document.BeginDevelopAsync(Ct);
        await session.UpdateAsync(Brighter, Ct);
        await session.CommitAsync(Ct);
        Assert.Equal(Brighter, h.Document.CurrentRevision.Develop!.Parameters);
    }

    [Fact]
    public async Task Commit_TouchesOnlyTheBaseLayer()
    {
        using var h = DevelopTestHarness.DocumentWithLayerAbove(512, 512);
        var above = h.TopLayerId;
        await using var session = await h.Document.BeginDevelopAsync(Ct);
        await session.UpdateAsync(Brighter, Ct);
        var result = await session.CommitAsync(Ct);

        var touched = h.TouchedLayers(result);
        Assert.Equal(new[] { h.BaseLayerId }, touched);
        Assert.DoesNotContain(above, touched);
    }

    [Fact]
    public async Task Commit_IsExactlyOneHistoryEntry()
    {
        using var h = DevelopTestHarness.SingleLayerDocument(512, 512);
        int before = h.HistoryCount();
        await using var session = await h.Document.BeginDevelopAsync(Ct);
        await session.UpdateAsync(Brighter, Ct);
        await session.UpdateAsync(Exposure(2), Ct);
        await session.UpdateAsync(Brighter, Ct);
        await session.CommitAsync(Ct);
        Assert.Equal(before + 1, h.HistoryCount());
    }

    [Fact]
    public async Task Undo_RestoresBothParametersAndPixels()
    {
        using var h = DevelopTestHarness.SingleLayerDocument(512, 512);
        var originalPixel = h.SampleBasePixel();
        await using var session = await h.Document.BeginDevelopAsync(Ct);
        await session.UpdateAsync(Brighter, Ct);
        await session.CommitAsync(Ct);
        Assert.NotEqual(originalPixel, h.SampleBasePixel());

        await h.UndoAsync();
        Assert.Equal(originalPixel, h.SampleBasePixel());
        // Weaker than its name suggests, and deliberately so. Entering Develop seeds DevelopState with
        // a VOLATILE publish, so the seeded revision is never an undo anchor and this undo lands on the
        // revision the document opened with, which predates any develop state at all. So the only thing
        // this line can assert is that the undo target carries no develop parameters, which composites
        // exactly as the defaults do. Parameter restoration proper -- undoing onto a revision that DOES
        // carry develop state -- is pinned by Undo_AfterASecondCommit_RestoresTheEarlierParameters.
        Assert.Equal(0.0, h.DevelopExposureEv());
    }

    [Fact]
    public async Task Undo_AfterASecondCommit_RestoresTheEarlierParameters()
    {
        using var h = DevelopTestHarness.SingleLayerDocument(512, 512);
        await h.CommitDevelopAsync(Exposure(1));
        var afterFirst = h.SampleBasePixel();
        await h.CommitDevelopAsync(Exposure(2));
        Assert.NotEqual(afterFirst, h.SampleBasePixel());

        await h.UndoAsync();
        Assert.Equal(1.0, h.DevelopExposureEv());
        Assert.Equal(afterFirst, h.SampleBasePixel());
    }

    [Fact]
    public async Task Commit_WarnsWhenLayersSitAboveTheBase()
    {
        using var h = DevelopTestHarness.DocumentWithLayerAbove(512, 512);
        await using var session = await h.Document.BeginDevelopAsync(Ct);
        await session.UpdateAsync(Brighter, Ct);
        var result = await session.CommitAsync(Ct);
        Assert.Contains(result.Warnings, w => w.Code == DevelopWarning.BaseChangedUnderEdits);
    }

    [Fact]
    public async Task Commit_DoesNotWarnOnASingleLayerDocument()
    {
        using var h = DevelopTestHarness.SingleLayerDocument(512, 512);
        await using var session = await h.Document.BeginDevelopAsync(Ct);
        await session.UpdateAsync(Brighter, Ct);
        var result = await session.CommitAsync(Ct);
        Assert.DoesNotContain(result.Warnings, w => w.Code == DevelopWarning.BaseChangedUnderEdits);
    }

    [Fact]
    public async Task Commit_DoesNotWarnWhenTheBasePixelsDidNotMove()
    {
        // A layer above is only half the warning: the base has to actually change under it. An AsShot
        // white balance ignores its own temperature, so these parameters differ from the defaults on
        // the record while compiling to a byte-for-byte passthrough. The develop state changes, not
        // one pixel does, and no warning is owed.
        using var h = DevelopTestHarness.DocumentWithLayerAbove(512, 512);
        var quiet = DevelopParameters.Defaults with
        {
            WhiteBalance = new WhiteBalanceSettings { TemperatureK = 5000 },
        };
        var originalPixel = h.SampleBasePixel();

        await using var session = await h.Document.BeginDevelopAsync(Ct);
        await session.UpdateAsync(quiet, Ct);
        var result = await session.CommitAsync(Ct);

        Assert.Equal(originalPixel, h.SampleBasePixel());
        Assert.Equal(quiet, h.Document.CurrentRevision.Develop!.Parameters);
        Assert.DoesNotContain(result.Warnings, w => w.Code == DevelopWarning.BaseChangedUnderEdits);
    }

    [Fact]
    public async Task Commit_WarnsWhenTheBaseLayerWasEditedSinceCapture()
    {
        // Develop keeps its pristine capture across commits -- that is what makes the parameters
        // re-editable instead of compounding -- so a second commit rewrites the whole base layer from
        // that capture and anything painted onto the layer in between is gone. Silent data loss unless
        // the commit says so, and on a single-layer document BaseChangedUnderEdits never fires.
        using var h = DevelopTestHarness.SingleLayerDocument(512, 512);
        await h.CommitDevelopAsync(Exposure(1));
        await h.PaintOnTheBaseLayerAsync();

        var result = await h.CommitDevelopAsync(Exposure(2));
        Assert.Contains(result.Warnings, w => w.Code == DevelopWarning.BaseLayerEditsDiscarded);
    }

    [Fact]
    public async Task Commit_DoesNotWarnWhenTheBaseLayerIsUntouchedBetweenCommits()
    {
        // The other half, and the half that keeps the warning worth reading. A commit finds the base
        // layer holding either the pristine capture (nothing committed yet) or exactly what the last
        // develop commit wrote there, and neither of those discards anything.
        using var h = DevelopTestHarness.SingleLayerDocument(512, 512);
        var first = await h.CommitDevelopAsync(Exposure(1));
        Assert.DoesNotContain(
            first.Warnings,
            w => w.Code == DevelopWarning.BaseLayerEditsDiscarded
        );

        var second = await h.CommitDevelopAsync(Exposure(2));
        Assert.DoesNotContain(
            second.Warnings,
            w => w.Code == DevelopWarning.BaseLayerEditsDiscarded
        );
    }

    [Fact]
    public async Task Cancel_LeavesNoHistoryAndRestoresTheBaseline()
    {
        using var h = DevelopTestHarness.SingleLayerDocument(512, 512);
        var originalPixel = h.SampleBasePixel();
        int before = h.HistoryCount();

        await using (var session = await h.Document.BeginDevelopAsync(Ct))
        {
            await session.UpdateAsync(Brighter, Ct);
            await session.CancelAsync();
        }

        Assert.Equal(before, h.HistoryCount());
        Assert.Equal(originalPixel, h.SampleBasePixel());
    }

    [Fact]
    public async Task BeginDevelop_OnALockedBaseLayer_IsRefusedBeforeTheGestureStarts()
    {
        // A pixel lock found only at commit accepts the whole drag first and refuses at the very end,
        // after the work is done. Refusing at entry has to leave the document reusable too: the
        // baseline pin and the single-gesture slot are both taken before CreateHandler runs, so a
        // refusal that did not unwind them would wedge every later gesture on this document.
        using var h = DevelopTestHarness.SingleLayerDocument(512, 512);
        await h.SetBaseLayerLocksAsync(LayerLocks.Pixels);

        await Assert.ThrowsAsync<LayerLockedException>(() => h.Document.BeginDevelopAsync(Ct));

        await h.SetBaseLayerLocksAsync(LayerLocks.None);
        await using var session = await h.Document.BeginDevelopAsync(Ct);
        await session.CancelAsync();
    }

    [Fact]
    public async Task APreviewFrame_PublishesParametersWithoutRedevelopingTheBaseLayer()
    {
        // A drag frame composites through the develop provider, which reads its parameters off the
        // revision it is handed and its pixels off the source pyramid. Re-rendering the base layer for
        // a preview would cost a full-resolution develop AND a freshly cloned surface on every frame,
        // the exact cost the pyramid in spec section 3.5 exists to avoid, and nothing on screen would
        // ever look at the result.
        using var h = DevelopTestHarness.SingleLayerDocument(512, 512);
        await using var session = await h.Document.BeginDevelopAsync(Ct);
        var baseline = h.BaseLayerNode();

        await session.UpdateAsync(Brighter, Ct);
        Assert.Equal(1.0, h.DevelopExposureEv());
        Assert.Same(baseline, h.BaseLayerNode());

        await session.CommitAsync(Ct);
        Assert.NotSame(baseline, h.BaseLayerNode());
    }

    [Fact]
    public async Task ASecondCommit_DevelopsFromThePristineSource()
    {
        // Develop parameters are absolute over the pristine source, never a delta on whatever the base
        // layer happens to hold, so winding exposure back to zero must return the original pixels
        // exactly. A commit that developed the ALREADY-developed base layer would brighten twice and
        // could never come back.
        using var h = DevelopTestHarness.SingleLayerDocument(512, 512);
        var originalPixel = h.SampleBasePixel();

        await h.CommitDevelopAsync(Exposure(1));
        Assert.NotEqual(originalPixel, h.SampleBasePixel());

        await h.CommitDevelopAsync(DevelopParameters.Defaults);
        Assert.Equal(originalPixel, h.SampleBasePixel());
    }

    [Fact]
    public async Task ReEnteringDevelopAfterACommit_KeepsThePristineSource()
    {
        using var h = DevelopTestHarness.SingleLayerDocument(512, 512);
        var pristine = h.BaseSurface;

        await h.CommitDevelopAsync(Exposure(1));
        Assert.NotSame(pristine, h.BaseRasterSurface()); // the commit really did replace the pixels

        await using var session = await h.Document.BeginDevelopAsync(Ct);
        var state = h.Document.CurrentRevision.Develop!;
        Assert.Same(pristine, Assert.IsType<EmbeddedSource>(state.Source).Pixels);
        Assert.Equal(1.0, state.Parameters.Tone.ExposureEv);
        await session.CancelAsync();
    }

    // CommitDevelopCommand's own guard was the fourth site the raw-develop-source change touched, and
    // nothing exercised it directly before this test: ARawSourcedDocument_EntersDevelop
    // (InteractiveSessionTests) pins only BeginDevelopAsync's guard, which runs on ENTRY, not on commit.
    // Drives a real commit rather than pinning the guard in isolation -- BaseRasterForTests returns the
    // exact surface the base layer already holds, so the Format/Size checks right after the guard pass
    // trivially and the commit proceeds to actually develop the raw source's pixels into the base layer,
    // which is the stronger claim: not merely "not refused" but "did the work".
    [Fact]
    public async Task ARawSourcedDocument_CommitsInsteadOfBeingRefused()
    {
        using var h = DevelopTestHarness.SingleLayerDocument(512, 512);
        var camera = new RawCameraColor(
            [2.0f, 1.0f, 1.5f, 1.0f],
            [1f, 1f, 1f, 1f],
            [1f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 1f, 0f],
            "Sony",
            "ILCE-6400"
        );
        h.Document.SeedDevelopSourceForTests(
            new RawFileSource(
                "C:/photos/IMG_0001.ARW",
                new string('a', 64),
                h.Document.BaseRasterForTests(),
                camera
            )
        );
        var originalPixel = h.SampleBasePixel();

        var result = await h.CommitDevelopAsync(Exposure(1));

        Assert.True(result.Succeeded);
        Assert.NotEqual(originalPixel, h.SampleBasePixel());
    }
}
