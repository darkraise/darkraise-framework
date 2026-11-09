using Darkraise.Imaging.Develop;
using Xunit;

namespace Darkraise.Imaging.Tests.Develop;

/// <summary>The engine seam for the paint test a commit applies, asked before a session opens.</summary>
public sealed class BaseLayerChangedSinceDevelopTests
{
    private static DevelopParameters Exposure(double ev) =>
        DevelopParameters.Defaults with
        {
            Tone = new ToneSettings { ExposureEv = ev },
        };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void ADocumentNeverDeveloped_HasNothingToWarnAbout()
    {
        using var h = DevelopTestHarness.SingleLayerDocument(256, 256);
        Assert.False(h.Document.BaseLayerChangedSinceDevelop);
    }

    [Fact]
    public async Task AfterACommit_AnUntouchedBaseLayerIsDevelopsOwn()
    {
        using var h = DevelopTestHarness.SingleLayerDocument(256, 256);
        await h.CommitDevelopAsync(Exposure(1));
        Assert.False(h.Document.BaseLayerChangedSinceDevelop);
    }

    [Fact]
    public async Task PaintOnTheBaseLayerAfterACommit_IsSeen()
    {
        using var h = DevelopTestHarness.SingleLayerDocument(256, 256);
        await h.CommitDevelopAsync(Exposure(1));
        await h.PaintOnTheBaseLayerAsync();
        Assert.True(h.Document.BaseLayerChangedSinceDevelop);
    }

    [Fact]
    public async Task DevelopingTheOriginal_OpensWithTheEarlierSettings()
    {
        using var h = DevelopTestHarness.SingleLayerDocument(256, 256);
        await h.CommitDevelopAsync(Exposure(1));
        await h.PaintOnTheBaseLayerAsync();

        await using var session = await h.Document.BeginDevelopAsync(Ct);

        Assert.Equal(Exposure(1), h.Document.CurrentRevision.Develop!.Parameters);
    }

    [Fact]
    public async Task StartingFromThePictureAsItIsNow_KeepsThePaint_AndNeverDevelopsItTwice()
    {
        using var h = DevelopTestHarness.SingleLayerDocument(256, 256);
        await h.CommitDevelopAsync(Exposure(1));
        await h.PaintOnTheBaseLayerAsync();
        var painted = h.SampleBasePixel();

        await using (var session = await h.Document.BeginDevelopFromCurrentAsync(Ct))
        {
            Assert.Equal(DevelopParameters.Defaults, h.Document.CurrentRevision.Develop!.Parameters);
            Assert.IsType<EmbeddedSource>(h.Document.CurrentRevision.Develop!.Source);
            Assert.False(h.Document.LastDevelopEntryRecaptured);
            Assert.False(h.Document.BaseLayerChangedSinceDevelop);
        }

        Assert.Equal(painted, h.SampleBasePixel());
    }
}
