using System.Reflection;
using Darkraise.Imaging.Editor.Mvvm;
using Darkraise.Imaging.Editor.Panels;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Panels;

public sealed class ColorSquareControlTests
{
    [Fact]
    public void TheSquaresTopLeftIsWhiteAndItsBottomLeftIsBlack()
    {
        var square = new ColorSquareControl { Width = 200, Height = 200 };

        var topLeft = square.ValueAt(0, 0);
        var bottomLeft = square.ValueAt(0, 199);

        Assert.Equal(0.0, topLeft.S, precision: 2);
        Assert.Equal(1.0, topLeft.V, precision: 2);
        Assert.Equal(0.0, bottomLeft.V, precision: 2);
    }

    [Fact]
    public void TheSquaresTopRightIsTheFullySaturatedHue()
    {
        var square = new ColorSquareControl { Width = 200, Height = 200 };

        var topRight = square.ValueAt(199, 0);

        Assert.Equal(1.0, topRight.S, precision: 2);
        Assert.Equal(1.0, topRight.V, precision: 2);
    }

    [Fact]
    public void APointOutsideTheSquareIsClampedRatherThanExtrapolated()
    {
        var square = new ColorSquareControl { Width = 200, Height = 200 };

        var far = square.ValueAt(500, -80);

        Assert.Equal(1.0, far.S, precision: 2);
        Assert.Equal(1.0, far.V, precision: 2);
    }

    [Fact]
    public void TheHueStripSpansTheFullCircle()
    {
        var strip = new HueStripControl { Width = 20, Height = 360 };

        Assert.Equal(0.0, strip.HueAt(0), precision: 1);
        Assert.InRange(strip.HueAt(359), 358.0, 360.0);
    }

    [Fact]
    public void DraggingTheSquareWritesBackToTheModel()
    {
        var state = new ColorState();
        state.SetFromHsv(120, 1.0, 1.0);
        var square = new ColorSquareControl
        {
            Width = 200,
            Height = 200,
            State = state,
        };

        square.PickForTest(199, 199);

        Assert.Equal(120, state.H, precision: 1);
        Assert.Equal(0.0, state.V, precision: 2);
    }

    [Fact]
    public void DraggingTheSquareScalesSaturationToAPercent()
    {
        // ColorState.S is a PERCENTAGE (0..100); ValueAt returns a 0..1 fraction. Picking at x=40 of a
        // 200-wide square gives S = 40/199 ~= 0.2010 unscaled, 20.10 scaled — far enough from the
        // unscaled value that a dropped "* 100" (which every other test here is too coarse to catch,
        // since V lands on 0 either way and S was never asserted) fails this test unmistakably.
        var state = new ColorState();
        state.SetFromHsv(120, 1.0, 1.0);
        var square = new ColorSquareControl
        {
            Width = 200,
            Height = 200,
            State = state,
        };

        square.PickForTest(40, 199);

        Assert.Equal(20.1, state.S, precision: 1);
    }

    [Fact]
    public void DraggingTheStripWritesOnlyHueToTheModel()
    {
        // S=40, V=70 are deliberately distinct from each other and from H, so a transposed argument in
        // HueStripControl.Pick (e.g. passing HueAt(y) into the wrong SetFromHsv slot) fails visibly
        // instead of coincidentally matching. Height=361 makes HueAt(180) land on exactly 180 (denominator
        // Height-1=360), so the assertion needs no rounding tolerance beyond floating-point noise.
        var state = new ColorState();
        state.SetFromHsv(30, 40, 70);
        var strip = new HueStripControl
        {
            Width = 20,
            Height = 361,
            State = state,
        };

        strip.PickForTest(180);

        Assert.Equal(180.0, state.H, precision: 1);
        Assert.Equal(40.0, state.S, precision: 1);
        Assert.Equal(70.0, state.V, precision: 1);
    }

    [Fact]
    public void ReassigningStateReleasesTheOldSubscription()
    {
        // Both controls subscribe to State.PropertyChanged so a hue change made in the strip repaints
        // the square. Reassigning State without unsubscribing from the OLD one would leak a handler
        // every time a panel is rebuilt with a fresh ColorState — this pins the release side of that
        // lifecycle via the invocation list, since Invalidate() itself has no observable effect without
        // a live window to repaint.
        var first = new ColorState();
        var second = new ColorState();
        var square = new ColorSquareControl { State = first };

        Assert.Equal(1, SubscriberCount(first));

        square.State = second;

        Assert.Equal(0, SubscriberCount(first));
        Assert.Equal(1, SubscriberCount(second));
    }

    private static int SubscriberCount(ColorState state)
    {
        var field = typeof(ObservableObject).GetField(
            nameof(ObservableObject.PropertyChanged),
            BindingFlags.NonPublic | BindingFlags.Instance
        );
        var handler = (MulticastDelegate?)field!.GetValue(state);
        return handler?.GetInvocationList().Length ?? 0;
    }
}
