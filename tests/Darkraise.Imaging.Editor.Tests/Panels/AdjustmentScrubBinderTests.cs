using Darkraise.Imaging.Editor.Panels;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Adjustments;
using Darkraise.Imaging.Documents;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Panels;

public sealed class AdjustmentScrubBinderTests
{
    private static BrightnessContrastParameters Value(double brightness) => new(brightness, 0);

    [Fact]
    public async Task ReleaseWithoutAnEdit_NeitherBeginsNorCommits()
    {
        var port = new FakeScrubPort();
        var binder = new AdjustmentScrubBinder(port);

        await binder.ReleaseAsync(TestContext.Current.CancellationToken);

        // A click with no drag: CommitAsync would throw "no interactive value to commit".
        Assert.Equal(0, port.BeginCount);
        Assert.Equal(0, port.CommitCount);
    }

    [Fact]
    public async Task ThreeEdits_BeginOnce_CommitOnce()
    {
        var port = new FakeScrubPort();
        var binder = new AdjustmentScrubBinder(port);
        var ct = TestContext.Current.CancellationToken;
        var layer = new LayerId(7);

        Assert.True(await binder.EditAsync(layer, Value(10), ct));
        Assert.True(await binder.EditAsync(layer, Value(20), ct));
        Assert.True(await binder.EditAsync(layer, Value(30), ct));
        await binder.ReleaseAsync(ct);

        Assert.Equal(1, port.BeginCount);
        Assert.Equal(3, port.UpdateCount);
        Assert.Equal(1, port.CommitCount);
        Assert.Equal(0, port.CancelCount);
        Assert.Equal(1, port.DisposeCount);
        Assert.False(port.SessionActive);
        Assert.False(binder.IsActive);
    }

    [Fact]
    public async Task ASecondLayerWhileAScrubIsLive_IsRefused()
    {
        var port = new FakeScrubPort();
        var binder = new AdjustmentScrubBinder(port);
        var ct = TestContext.Current.CancellationToken;

        Assert.True(await binder.EditAsync(new LayerId(1), Value(10), ct));
        // A per-control binder would call BeginAsync again here and the engine would throw at the user.
        Assert.False(await binder.EditAsync(new LayerId(2), Value(10), ct));

        Assert.Equal(1, port.BeginCount);
        Assert.Equal(1, port.UpdateCount); // the refused edit sends nothing
        Assert.Equal(new LayerId(1), port.LastLayer);
    }

    [Fact]
    public async Task Cancel_RollsBackAndLeavesTheDocumentReusable()
    {
        var port = new FakeScrubPort();
        var binder = new AdjustmentScrubBinder(port);
        var ct = TestContext.Current.CancellationToken;

        await binder.EditAsync(new LayerId(1), Value(10), ct);
        await binder.CancelAsync(); // Escape

        Assert.Equal(1, port.CancelCount);
        Assert.Equal(0, port.CommitCount);
        Assert.False(port.SessionActive);
        Assert.True(await binder.EditAsync(new LayerId(2), Value(10), ct));
        Assert.Equal(2, port.BeginCount);
    }

    [Fact]
    public async Task ASessionThatNeverTookAValue_RollsBackOnReleaseInsteadOfCommitting()
    {
        var port = new FakeScrubPort { FailUpdates = true };
        var binder = new AdjustmentScrubBinder(port);
        var ct = TestContext.Current.CancellationToken;

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            binder.EditAsync(new LayerId(1), Value(10), ct)
        );
        Assert.Equal(1, port.BeginCount);

        // Committing here would throw "no interactive value to commit" and strand the baseline pin.
        await binder.ReleaseAsync(ct);

        Assert.Equal(0, port.CommitCount);
        Assert.Equal(1, port.DisposeCount);
        Assert.Equal(1, port.CancelCount); // dispose-without-close rolled back
        Assert.False(port.SessionActive);
    }
}
