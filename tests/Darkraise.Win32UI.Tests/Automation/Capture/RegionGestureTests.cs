using Darkraise.Win32UI.Automation.Capture;
using Darkraise.Win32UI.Automation.Screen;
using Darkraise.Win32UI.Automation.Types;
using Darkraise.Win32UI.Automation.Windows;
using Darkraise.Win32UI.Tests.Automation.Support;

namespace Darkraise.Win32UI.Tests.Automation.Capture;

public sealed class RegionGestureTests : IDisposable
{
    readonly CaptureGestureFixture _fixture = new();
    readonly List<RegionGesture> _gestures = [];

    public void Dispose()
    {
        foreach (var gesture in _gestures)
            gesture.Dispose();
    }

    static CancellationToken Token => TestContext.Current.CancellationToken;

    RegionGesture Create(double? minScore = null)
    {
        var options = minScore is null ? null : new RegionPickerOptions { MatchMinScore = minScore };
        var gesture = new RegionGesture(_fixture.Context, options, TimeSpan.Zero);
        _gestures.Add(gesture);
        return gesture;
    }

    static void Drag(RegionGesture gesture, AutoPoint from, AutoPoint to)
    {
        gesture.LeftDown(from);
        gesture.Move(to);
        gesture.LeftUp(to);
    }

    static void Click(RegionGesture gesture, AutoPoint point)
    {
        gesture.LeftDown(point);
        gesture.LeftUp(point);
    }

    [Fact]
    public void BeforeASelection_TheCardShowsTheCursor_AndTheMagnifier()
    {
        var gesture = Create();
        gesture.Move(new AutoPoint(-3, 4));
        Assert.Equal(["(-3, 4)"], gesture.Scene.Card);
        Assert.True(gesture.Scene.Magnifier);
        Assert.Null(gesture.Scene.Selection);
        Assert.Null(gesture.Scene.Highlight);
    }

    [Fact]
    public void APressAndReleaseOnOnePixel_SelectsOneByOne()
    {
        var gesture = Create();
        Click(gesture, new AutoPoint(-5, -5));
        Assert.Equal(AutoRect.FromXYWH(-5, -5, 1, 1), gesture.Scene.Selection);
        Assert.Equal(["rect: -5, -5, 1 × 1"], gesture.Scene.Card);
        Assert.False(gesture.IsDone);
    }

    [Fact]
    public void ADrag_SelectsBothCornerPixels_AndIsShownWhileItMoves()
    {
        var gesture = Create();
        gesture.LeftDown(new AutoPoint(5, 10));
        gesture.Move(new AutoPoint(-10, -5));
        Assert.Equal(new AutoRect(-10, -5, 6, 11), gesture.Scene.Selection);
        gesture.LeftUp(new AutoPoint(-10, -5));
        gesture.Move(new AutoPoint(30, 30));
        Assert.Equal(new AutoRect(-10, -5, 6, 11), gesture.Scene.Selection);
        Assert.False(gesture.IsDone);
    }

    [Fact]
    public void AClickWithoutMovementInsideTheSelection_KeepsIt_AndAClickOutsideReplacesIt()
    {
        var gesture = Create();
        Drag(gesture, new AutoPoint(0, 0), new AutoPoint(9, 9));
        Click(gesture, new AutoPoint(5, 5));
        Assert.Equal(AutoRect.FromXYWH(0, 0, 10, 10), gesture.Scene.Selection);
        Click(gesture, new AutoPoint(20, 20));
        Assert.Equal(AutoRect.FromXYWH(20, 20, 1, 1), gesture.Scene.Selection);
    }

    [Fact]
    public void ArrowsNudge_AndShiftArrowsResize_InsideTheScreen()
    {
        var gesture = Create();
        Drag(gesture, new AutoPoint(40, 50), new AutoPoint(49, 59));
        Assert.Equal(AutoRect.FromXYWH(40, 50, 10, 10), gesture.Scene.Selection);
        gesture.Key(CaptureNative.VK_RIGHT, false);
        Assert.Equal(AutoRect.FromXYWH(40, 50, 10, 10), gesture.Scene.Selection);
        gesture.Key(CaptureNative.VK_LEFT, false);
        Assert.Equal(AutoRect.FromXYWH(39, 50, 10, 10), gesture.Scene.Selection);
        gesture.Key(CaptureNative.VK_DOWN, true);
        Assert.Equal(AutoRect.FromXYWH(39, 50, 10, 10), gesture.Scene.Selection);
        gesture.Key(CaptureNative.VK_UP, true);
        Assert.Equal(AutoRect.FromXYWH(39, 50, 10, 9), gesture.Scene.Selection);
        gesture.Key(CaptureNative.VK_LEFT, true);
        Assert.Equal(AutoRect.FromXYWH(39, 50, 9, 9), gesture.Scene.Selection);
        gesture.Key(CaptureNative.VK_UP, false);
        Assert.Equal(AutoRect.FromXYWH(39, 49, 9, 9), gesture.Scene.Selection);
    }

    [Fact]
    public void Enter_ConfirmsWithThePixelsCroppedFromTheSnapshot()
    {
        var gesture = Create();
        Drag(gesture, new AutoPoint(-50, -20), new AutoPoint(-41, -13));
        gesture.Key(CaptureNative.VK_RETURN, false);
        Assert.True(gesture.IsDone);
        var picked = Assert.IsType<PickedRegion>(gesture.Result);
        Assert.Equal(AutoRect.FromXYWH(-50, -20, 10, 8), picked.Rect);
        Assert.Equal((10, 8), (picked.Image.Width, picked.Image.Height));
        Assert.Equal(_fixture.Snapshot.SubImage(0, 0, 10, 8).Pixels, picked.Image.Pixels);
    }

    // The fixture's window spans (-40, -10) to (0, 20); the rest of its screen is bare desktop.
    [Theory]
    [InlineData(-30, 0, -21, 9, true)]
    [InlineData(-10, 0, 5, 9, true)] // sticks out, its middle inside
    [InlineData(-10, 0, 15, 9, false)] // starts inside, its middle outside
    [InlineData(10, 30, 19, 39, false)]
    public void AConfirmedRegion_NamesTheWindowUnderItsMiddle(int left, int top, int right, int bottom, bool window)
    {
        var gesture = Create();
        Drag(gesture, new AutoPoint(left, top), new AutoPoint(right, bottom));
        gesture.Key(CaptureNative.VK_RETURN, false);
        var picked = Assert.IsType<PickedRegion>(gesture.Result);
        Assert.Equal(window ? new WindowHandle(CaptureGestureFixture.HandleA) : WindowHandle.Null, picked.Window);
    }

    [Fact]
    public void ARegionMadeWithoutAWindow_HasNone() => Assert.True(new PickedRegion(default, ImageData.Empty).Window.IsNull);

    [Fact]
    public void EnterWithoutASelection_DoesNothing()
    {
        var gesture = Create();
        gesture.Key(CaptureNative.VK_RETURN, false);
        Assert.False(gesture.IsDone);
    }

    [Fact]
    public void ADoubleClickInsideTheSelection_ConfirmsOnItsRelease()
    {
        var gesture = Create();
        Drag(gesture, new AutoPoint(0, 0), new AutoPoint(9, 9));
        Click(gesture, new AutoPoint(5, 5));
        gesture.DoubleClick(new AutoPoint(5, 5));
        Assert.False(gesture.IsDone);
        gesture.LeftUp(new AutoPoint(5, 5));
        Assert.True(gesture.IsDone);
        Assert.Equal(AutoRect.FromXYWH(0, 0, 10, 10), gesture.Result?.Rect);
    }

    [Fact]
    public void ADoubleClickOutsideTheSelection_StartsANewOne()
    {
        var gesture = Create();
        Drag(gesture, new AutoPoint(0, 0), new AutoPoint(9, 9));
        gesture.DoubleClick(new AutoPoint(20, 20));
        gesture.LeftUp(new AutoPoint(20, 20));
        Assert.False(gesture.IsDone);
        Assert.Equal(AutoRect.FromXYWH(20, 20, 1, 1), gesture.Scene.Selection);
    }

    [Fact]
    public async Task TheLiveMatchLine_CountsTheSelectionInTheSnapshot_AndIsClearedWhenTheSelectionChanges()
    {
        TestImages.Plant(_fixture.Snapshot, _fixture.Snapshot.SubImage(10, 10, 8, 8), 70, 50);
        var gesture = Create(0.95);
        Drag(gesture, new AutoPoint(-40, -10), new AutoPoint(-33, -3));
        await _fixture.DrainUntil(() => gesture.Scene.Card.Count == 2);
        Assert.Equal(["rect: -40, -10, 8 × 8", "2 matches, best 1.00"], gesture.Scene.Card);
        gesture.Key(CaptureNative.VK_RIGHT, false);
        Assert.Equal(["rect: -39, -10, 8 × 8"], gesture.Scene.Card);
        await _fixture.DrainUntil(() => gesture.Scene.Card.Count == 2);
        // The planted copy shares seven of the eight shifted columns, so it still scores about 0.96.
        Assert.Equal(["rect: -39, -10, 8 × 8", "2 matches, best 1.00"], gesture.Scene.Card);
    }

    [Fact]
    public async Task ASelectionSmallerThanTwoByTwo_OrNoMinScore_ShowsNoMatchLine()
    {
        var matching = Create(0.95);
        Click(matching, new AutoPoint(0, 0));
        var plain = Create();
        Drag(plain, new AutoPoint(-40, -10), new AutoPoint(-33, -3));
        await Task.Delay(200, Token);
        _fixture.Drain();
        Assert.Equal(["rect: 0, 0, 1 × 1"], matching.Scene.Card);
        Assert.Equal(["rect: -40, -10, 8 × 8"], plain.Scene.Card);
        Assert.Equal(0, _fixture.Pending);
    }

    [Fact]
    public void WithoutTheKeyboard_TheCardSaysSo()
    {
        _fixture.Context.KeyboardAvailable = false;
        var gesture = Create();
        Click(gesture, new AutoPoint(0, 0));
        Assert.Equal(["rect: 0, 0, 1 × 1", CaptureContext.KeyboardUnavailable], gesture.Scene.Card);
    }
}
