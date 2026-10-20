using Darkraise.Win32UI.Automation.Capture;
using Darkraise.Win32UI.Automation.Types;
using Darkraise.Win32UI.Automation.Windows;

namespace Darkraise.Win32UI.Tests.Automation.Capture;

public class HoverGestureTests
{
    static readonly AutoPoint InA = new(-20, 0);
    static readonly AutoPoint Outside = new(20, 30);

    readonly CaptureGestureFixture _fixture = new();

    static readonly string[] CardA =
    [
        "class: FakeClass",
        "name: " + new string('n', 40) + "…",
        "program: fake",
        "rect: -40, -10, 40 × 30",
    ];

    [Fact]
    public void TheWindowGesture_HighlightsTheWindowBelow_AndItsCardShowsClassNameProgramAndRect()
    {
        using var gesture = new WindowGesture(_fixture.Context);
        Assert.Null(gesture.Scene.Highlight);
        Assert.Empty(gesture.Scene.Card);
        gesture.Move(InA);
        Assert.Equal(CaptureGestureFixture.WindowA, gesture.Scene.Highlight);
        Assert.Equal(CardA, gesture.Scene.Card);
        Assert.Null(gesture.Scene.Selection);
        Assert.False(gesture.Scene.Magnifier);
        gesture.Move(Outside);
        Assert.Null(gesture.Scene.Highlight);
        Assert.Empty(gesture.Scene.Card);
    }

    [Fact]
    public void TheWindowGesture_PicksOnTheLeftRelease_WithTheFullName()
    {
        using var gesture = new WindowGesture(_fixture.Context);
        gesture.LeftDown(InA);
        Assert.False(gesture.IsDone);
        gesture.LeftUp(InA);
        Assert.True(gesture.IsDone);
        Assert.Equal(
            new PickedWindow(
                new WindowHandle(CaptureGestureFixture.HandleA),
                CaptureGestureFixture.FactsA.Name,
                "FakeClass",
                "fake",
                CaptureGestureFixture.WindowA
            ),
            gesture.Result
        );
    }

    [Fact]
    public void TheWindowGesture_ReleasedOverNoWindow_PicksNothing()
    {
        using var gesture = new WindowGesture(_fixture.Context);
        gesture.LeftDown(Outside);
        gesture.LeftUp(Outside);
        Assert.False(gesture.IsDone);
        Assert.Null(gesture.Result);
    }

    [Fact]
    public void TheWindowGesture_WithoutTheKeyboard_SaysSoEvenOverNoWindow()
    {
        _fixture.Context.KeyboardAvailable = false;
        using var gesture = new WindowGesture(_fixture.Context);
        Assert.Equal([CaptureContext.KeyboardUnavailable], gesture.Scene.Card);
        gesture.Move(InA);
        Assert.Equal([.. CardA, CaptureContext.KeyboardUnavailable], gesture.Scene.Card);
    }

    [Fact]
    public void ThePointGesture_ShowsTheMagnifierAndThePointsColor()
    {
        using var gesture = new PointGesture(_fixture.Context);
        Assert.True(gesture.Scene.Magnifier);
        Assert.Empty(gesture.Scene.Card);
        gesture.Move(new AutoPoint(-3, 4));
        var argb = _fixture.Snapshot[47, 24];
        Assert.Equal([$"(-3, 4) #{argb & 0xFFFFFF:X6}"], gesture.Scene.Card);
        Assert.Null(gesture.Scene.Highlight);
        Assert.Null(gesture.Scene.Selection);
    }

    [Fact]
    public void ThePointGesture_PicksOnTheLeftRelease_WithTheSnapshotPixelAndTheWindowBelow()
    {
        using var gesture = new PointGesture(_fixture.Context);
        gesture.LeftDown(InA);
        gesture.LeftUp(InA);
        Assert.Equal(
            new PickedPoint(InA, _fixture.Snapshot[30, 20], new WindowHandle(CaptureGestureFixture.HandleA)),
            gesture.Result
        );
    }

    [Fact]
    public void ThePointGesture_PicksAnOpaqueColor_WhateverTheSnapshotsAlpha()
    {
        _fixture.Snapshot.Pixels[20 * 100 + 30] = 0x80123456;
        using var gesture = new PointGesture(_fixture.Context);
        gesture.LeftUp(InA);
        Assert.Equal(0xFF123456u, gesture.Result?.Argb);
    }

    [Fact]
    public void ThePointGesture_OverTheBareDesktop_PicksANullWindow()
    {
        using var gesture = new PointGesture(_fixture.Context);
        gesture.LeftUp(Outside);
        Assert.Equal(new PickedPoint(Outside, _fixture.Snapshot[70, 50], WindowHandle.Null), gesture.Result);
    }
}
