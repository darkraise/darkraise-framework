using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Develop;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Ports;

public sealed class DocumentDevelopPortTests
{
    [Fact]
    public async Task Update_ThenCommit_ReportsTheParametersItCommitted()
    {
        var port = new FakeDevelopPort();
        var p = DevelopParameters.Defaults with { Tone = new ToneSettings { ExposureEv = 1 } };
        await port.UpdateAsync(p);
        var outcome = await port.CommitAsync(null, TestContext.Current.CancellationToken);
        Assert.Equal(p, port.Current);
        Assert.True(outcome.Committed);
    }

    [Fact]
    public async Task Commit_SurfacesTheBaseChangedWarning()
    {
        var port = new FakeDevelopPort { WarnBaseChanged = true };
        await port.UpdateAsync(
            DevelopParameters.Defaults with
            {
                Tone = new ToneSettings { ExposureEv = 1 },
            }
        );
        var outcome = await port.CommitAsync(null, TestContext.Current.CancellationToken);
        Assert.True(outcome.BaseChangedUnderEdits);
    }

    [Fact]
    public async Task Cancel_RestoresTheParametersTheSessionOpenedWith()
    {
        var port = new FakeDevelopPort();
        var opened = port.Current;
        await port.UpdateAsync(
            DevelopParameters.Defaults with
            {
                Tone = new ToneSettings { ExposureEv = 2 },
            }
        );
        await port.CancelAsync();
        Assert.Equal(opened, port.Current);
    }

    /// <summary>
    /// The second warning Task 8 added alongside BaseChangedUnderEdits (spec §3.7): a commit that
    /// rewrote the base layer from Develop's pristine capture, discarding a stroke painted on that same
    /// layer since. Asserts the OTHER flag stays false so a broken mapping that aliases both warnings to
    /// one bool cannot pass this test.
    /// </summary>
    [Fact]
    public async Task Commit_SurfacesTheBaseLayerEditsDiscardedWarning()
    {
        var port = new FakeDevelopPort { WarnBaseLayerEditsDiscarded = true };
        await port.UpdateAsync(
            DevelopParameters.Defaults with
            {
                Tone = new ToneSettings { ExposureEv = 1 },
            }
        );
        var outcome = await port.CommitAsync(null, TestContext.Current.CancellationToken);
        Assert.True(outcome.BaseLayerEditsDiscarded);
        Assert.False(outcome.BaseChangedUnderEdits);
    }

    /// <summary>
    /// The two warnings fire from independent conditions in CommitDevelopCommand (a node above the base,
    /// and the base layer being edited since capture) and commonly co-occur — a multi-layer document
    /// that painted on its base since the last develop commit trips both at once. DevelopCommitOutcome
    /// must carry both, not the most recent one a naive single-field implementation would keep.
    /// </summary>
    [Fact]
    public async Task Commit_CanSurfaceBothWarningsAtOnce()
    {
        var port = new FakeDevelopPort
        {
            WarnBaseChanged = true,
            WarnBaseLayerEditsDiscarded = true,
        };
        await port.UpdateAsync(
            DevelopParameters.Defaults with
            {
                Tone = new ToneSettings { ExposureEv = 1 },
            }
        );
        var outcome = await port.CommitAsync(null, TestContext.Current.CancellationToken);
        Assert.True(outcome.BaseChangedUnderEdits);
        Assert.True(outcome.BaseLayerEditsDiscarded);
    }
}
