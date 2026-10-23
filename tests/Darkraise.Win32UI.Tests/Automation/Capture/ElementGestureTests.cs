using Darkraise.Win32UI.Automation.Capture;
using Darkraise.Win32UI.Automation.Types;
using Darkraise.Win32UI.Automation.Windows;

namespace Darkraise.Win32UI.Tests.Automation.Capture;

public sealed class ElementGestureTests : IDisposable
{
    const string SavePath = @"window ""Save""/push button ""Save""";
    static readonly AutoPoint InA = new(-20, 0);
    static readonly AutoPoint Outside = new(20, 30);

    readonly CaptureGestureFixture _fixture = new();

    // Not disposed: a hung lookup may still be returning from its wait when the test ends.
    readonly ManualResetEventSlim _hang = new();
    readonly List<ElementGesture> _gestures = [];
    int _lookups;

    public void Dispose()
    {
        _hang.Set();
        foreach (var gesture in _gestures)
            gesture.Dispose();
    }

    static CancellationToken Token => TestContext.Current.CancellationToken;

    static PickedElement Element(nint window, AutoPoint point) =>
        new(
            new WindowHandle(window),
            "push button",
            new string('e', 45),
            SavePath,
            AutoRect.FromXYWH(point.X - 2, point.Y - 2, 5, 5)
        );

    ElementGesture Create(
        Func<nint, AutoPoint, CancellationToken, PickedElement?>? lookup = null,
        TimeSpan? budget = null,
        TimeSpan? pickTimeout = null
    )
    {
        lookup ??= (window, point, _) => Element(window, point);
        var gesture = new ElementGesture(
            _fixture.Context,
            (window, point, token) =>
            {
                Interlocked.Increment(ref _lookups);
                return lookup(window, point, token);
            },
            budget,
            pickTimeout
        );
        _gestures.Add(gesture);
        return gesture;
    }

    PickedElement? Hang()
    {
        _hang.Wait(CancellationToken.None);
        return null;
    }

    [Fact]
    public async Task Hover_HighlightsTheElement_AndTheCardShowsRoleNameAndPath()
    {
        var gesture = Create();
        gesture.Move(InA);
        await _fixture.DrainUntil(() => gesture.Scene.Highlight is not null);
        Assert.Equal(Element(CaptureGestureFixture.HandleA, InA).Rect, gesture.Scene.Highlight);
        Assert.Equal(["role: push button", "name: " + new string('e', 40) + "…", "path: " + SavePath], gesture.Scene.Card);
        Assert.False(gesture.Scene.Magnifier);
        gesture.Move(Outside);
        Assert.Null(gesture.Scene.Highlight);
        Assert.Empty(gesture.Scene.Card);
    }

    [Fact]
    public async Task ALookupAnsweringAfterTheCursorLeftTheWindow_ShowsNothing()
    {
        var gesture = Create(
            (window, point, _) =>
            {
                _hang.Wait(CancellationToken.None);
                return Element(window, point);
            }
        );
        gesture.Move(InA);
        await _fixture.DrainUntil(() => Volatile.Read(ref _lookups) == 1);
        gesture.Move(Outside);
        _hang.Set();
        await Task.Delay(200, Token);
        _fixture.Drain();
        Assert.Null(gesture.Scene.Highlight);
        Assert.Empty(gesture.Scene.Card);
    }

    [Fact]
    public async Task OverNoWindow_NothingIsLookedUp()
    {
        var gesture = Create();
        gesture.Move(Outside);
        gesture.LeftUp(Outside);
        await Task.Delay(100, Token);
        _fixture.Drain();
        Assert.Equal(0, Volatile.Read(ref _lookups));
        Assert.False(gesture.IsDone);
    }

    [Fact]
    public async Task ALeftReleaseOverAnElement_PicksIt()
    {
        var gesture = Create();
        gesture.LeftDown(InA);
        gesture.LeftUp(InA);
        await _fixture.DrainUntil(() => gesture.IsDone);
        Assert.Equal(Element(CaptureGestureFixture.HandleA, InA), gesture.Result);
    }

    [Fact]
    public async Task AReleaseWhereNoElementIsFound_LeavesTheGestureOpen_ForAnotherPick()
    {
        var gesture = Create((_, _, _) => null);
        gesture.LeftUp(InA);
        await _fixture.DrainUntil(() => Volatile.Read(ref _lookups) == 1);
        await Task.Delay(100, Token);
        _fixture.Drain();
        Assert.False(gesture.IsDone);
        gesture.LeftUp(InA);
        await _fixture.DrainUntil(() => Volatile.Read(ref _lookups) == 2);
        Assert.False(gesture.IsDone);
    }

    [Fact]
    public async Task ALookupPastTheBudget_ShowsNotResponding()
    {
        var gesture = Create((_, _, _) => Hang(), budget: TimeSpan.FromMilliseconds(50));
        gesture.Move(InA);
        await _fixture.DrainUntil(() => gesture.Scene.Card.Count > 0);
        Assert.Equal([ElementGesture.NotRespondingText], gesture.Scene.Card);
        Assert.Equal("Not responding", ElementGesture.NotRespondingText);
        Assert.Null(gesture.Scene.Highlight);
    }

    [Fact]
    public async Task APickPastTheTimeout_FaultsWithATimeoutNamingTheWindow()
    {
        var gesture = Create((_, _, _) => Hang(), pickTimeout: TimeSpan.FromMilliseconds(200));
        gesture.LeftUp(InA);
        await _fixture.DrainUntil(() => gesture.IsDone);
        var timeout = Assert.IsType<TimeoutException>(gesture.Fault);
        Assert.Equal($"'{new string('n', 40)}…' (FakeClass) did not respond within 0.2 s.", timeout.Message);
        Assert.Null(gesture.Result);
    }

    [Fact]
    public async Task APickWhoseLookupThrows_FaultsWithTheError()
    {
        var gesture = Create((_, _, _) => throw new InvalidOperationException("broken"));
        gesture.LeftUp(InA);
        await _fixture.DrainUntil(() => gesture.IsDone);
        Assert.Equal("broken", Assert.IsType<InvalidOperationException>(gesture.Fault).Message);
    }

    [Fact]
    public async Task WithoutTheKeyboard_TheCardSaysSo()
    {
        _fixture.Context.KeyboardAvailable = false;
        var gesture = Create();
        Assert.Equal([CaptureContext.KeyboardUnavailable], gesture.Scene.Card);
        gesture.Move(InA);
        await _fixture.DrainUntil(() => gesture.Scene.Highlight is not null);
        Assert.Equal(CaptureContext.KeyboardUnavailable, gesture.Scene.Card[^1]);
    }
}
