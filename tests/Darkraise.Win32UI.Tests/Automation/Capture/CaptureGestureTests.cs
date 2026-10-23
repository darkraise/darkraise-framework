using Darkraise.Win32UI.Automation.Capture;
using Darkraise.Win32UI.Automation.Types;

namespace Darkraise.Win32UI.Tests.Automation.Capture;

public class CaptureGestureTests
{
    readonly CaptureGestureFixture _fixture = new();

    sealed class Probe(CaptureContext context) : CaptureGesture<string>(context)
    {
        public List<AutoPoint> Presses { get; } = [];

        public bool Disposed { get; private set; }

        public override CaptureScene Scene => CaptureScene.Empty;

        public override void LeftDown(AutoPoint point) => Presses.Add(point);

        public override void LeftUp(AutoPoint point) => Complete(point.X == 1 ? "first" : "second");

        public override void Key(int virtualKey, bool shift) => Fail(new InvalidOperationException("key"));

        protected override void Dispose(bool disposing)
        {
            Disposed = true;
            base.Dispose(disposing);
        }
    }

    [Fact]
    public void TheFirstCompletion_Wins_AndALaterFailIsIgnored()
    {
        using var probe = new Probe(_fixture.Context);
        Assert.False(probe.IsDone);
        probe.LeftUp(new AutoPoint(1, 0));
        probe.Key(0, false);
        probe.LeftUp(new AutoPoint(2, 0));
        Assert.True(probe.IsDone);
        Assert.Equal("first", probe.Result);
        Assert.Null(probe.Fault);
    }

    [Fact]
    public void AFailFirst_KeepsTheFault_AndNoResult()
    {
        using var probe = new Probe(_fixture.Context);
        probe.Key(0, false);
        probe.LeftUp(new AutoPoint(1, 0));
        Assert.True(probe.IsDone);
        Assert.Null(probe.Result);
        Assert.Equal("key", Assert.IsType<InvalidOperationException>(probe.Fault).Message);
    }

    [Fact]
    public void ADoubleClick_IsAPress_UnlessTheGestureSaysOtherwise()
    {
        using var probe = new Probe(_fixture.Context);
        probe.DoubleClick(new AutoPoint(3, 4));
        Assert.Equal([new AutoPoint(3, 4)], probe.Presses);
    }

    [Fact]
    public void Dispose_ReachesTheOverride()
    {
        var probe = new Probe(_fixture.Context);
        probe.Dispose();
        Assert.True(probe.Disposed);
    }

    [Fact]
    public void TheContext_ReadsSnapshotPixelsAtScreenPoints_ThroughTheNegativeOrigin()
    {
        Assert.Equal(_fixture.Snapshot[0, 0], _fixture.Context.PixelAt(new AutoPoint(-50, -20)));
        Assert.Equal(_fixture.Snapshot[99, 79], _fixture.Context.PixelAt(new AutoPoint(49, 59)));
        Assert.Equal(_fixture.Snapshot[50, 20], _fixture.Context.PixelAt(new AutoPoint(0, 0)));
    }

    [Fact]
    public void TheKeyboardLine_IsAddedOnlyWithoutTheKeyboard()
    {
        Assert.Equal(["a"], _fixture.Context.WithKeyboardLine(["a"]));
        _fixture.Context.KeyboardAvailable = false;
        Assert.Equal(["a", CaptureContext.KeyboardUnavailable], _fixture.Context.WithKeyboardLine(["a"]));
        Assert.Equal("Keyboard unavailable — double-click to confirm, right-click to cancel", CaptureContext.KeyboardUnavailable);
    }

    [Fact]
    public void TheFixture_AnswersWindowBelowAndDescribe_AndPostsIntoItsQueue()
    {
        Assert.Equal(
            new WindowUnder(CaptureGestureFixture.HandleA, CaptureGestureFixture.WindowA),
            _fixture.Context.WindowBelow(new AutoPoint(-20, 0))
        );
        Assert.Null(_fixture.Context.WindowBelow(new AutoPoint(10, 10)));
        Assert.Equal(CaptureGestureFixture.FactsA, _fixture.Context.Describe(CaptureGestureFixture.HandleA));
        var ran = false;
        _fixture.Context.Post(() => ran = true);
        Assert.Equal(1, _fixture.Pending);
        _fixture.Drain();
        Assert.True(ran);
        Assert.Equal(0, _fixture.Pending);
    }
}
