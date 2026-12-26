using Darkraise.Win32UI.Automation;
using Darkraise.Win32UI.Automation.Input;
using Darkraise.Win32UI.Automation.Types;
using Darkraise.Win32UI.Automation.Windows;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Tests.Automation.Windows;

namespace Darkraise.Win32UI.Tests.Automation.Input;

[Collection("InputSink")]
public sealed class WindowInputMouseTests : IDisposable
{
    const nint Top = 0x100;
    const nint C = 0x200;
    const nint G = 0x300;
    const nint D = 0x400;
    const nint H = 0x500;
    const int OriginX = 500;
    const int OriginY = 400;

    readonly RecordingWindowInputSink _sink = new();
    readonly WindowHandle _window = new(Top);

    public WindowInputMouseTests()
    {
        _sink.Add(Top, 0, Screen(0, 0, 200, 100));
        // D and H overlap G and come first among C's children, so a descent that took them would stop there.
        _sink.Add(D, C, Screen(58, 28, 70, 40), enabled: false);
        _sink.Add(H, C, Screen(58, 28, 70, 40), visible: false);
        _sink.Add(C, Top, Screen(50, 20, 150, 80));
        _sink.Add(G, C, Screen(55, 25, 95, 55));
    }

    public void Dispose() => _sink.Dispose();

    public static TheoryData<MouseButton, uint, uint, int> Buttons =>
        new()
        {
            { MouseButton.Left, NativeConstants.WM_LBUTTONDOWN, NativeConstants.WM_LBUTTONUP, 0x0001 },
            { MouseButton.Right, NativeConstants.WM_RBUTTONDOWN, NativeConstants.WM_RBUTTONUP, 0x0002 },
            { MouseButton.Middle, NativeConstants.WM_MBUTTONDOWN, NativeConstants.WM_MBUTTONUP, 0x0010 },
        };

    [Theory]
    [MemberData(nameof(Buttons))]
    public void Click_PostsMoveDownUpToTheDeepestChild(MouseButton button, uint down, uint up, int keyFlag)
    {
        var receiver = WindowInput.Click(_window, new AutoPoint(60, 30), button);

        Assert.Equal(new WindowHandle(G), receiver);
        var posts = _sink.Posts.ToList();
        Assert.Equal([NativeConstants.WM_MOUSEMOVE, down, up], posts.Select(p => p.Message));
        Assert.All(posts, p => Assert.Equal(G, p.Hwnd));
        Assert.All(posts, p => Assert.Equal(Pack(5, 5), p.LParam));
        Assert.Equal(keyFlag, (int)posts[1].WParam & keyFlag);
        Assert.Equal(0, (int)posts[2].WParam & keyFlag);

        _sink.Calls.Clear();
        WindowInput.Click(_window, new AutoPoint(120, 70), button);

        Assert.All(_sink.Posts, p => Assert.Equal((C, Pack(70, 50)), (p.Hwnd, p.LParam)));
        Assert.Equal(3, _sink.Posts.Count());
    }

    [Fact]
    public void Click_HoldsAtLeastFortyMilliseconds()
    {
        AutomationSettings.Mouse.ClickHoldTime = 2;
        WindowInput.Click(_window, new AutoPoint(60, 30));
        Assert.Equal([Math.Max(2, 40)], HoldWaits());

        _sink.Calls.Clear();
        AutomationSettings.Mouse.ClickHoldTime = 75;
        WindowInput.Click(_window, new AutoPoint(60, 30));
        Assert.Equal([75], HoldWaits());

        IEnumerable<int> HoldWaits()
        {
            var down = _sink.Calls.FindIndex(c => c.Message == NativeConstants.WM_LBUTTONDOWN);
            var up = _sink.Calls.FindIndex(c => c.Message == NativeConstants.WM_LBUTTONUP);
            return _sink.Calls.Skip(down + 1).Take(up - down - 1).Where(c => c.Member == "Wait").Select(c => c.Ms);
        }
    }

    [Fact]
    public void Click_CancelledDuringTheHoldStillPostsTheUp()
    {
        using var cancel = new CancellationTokenSource();
        _sink.CancelAfter(1, cancel);

        Assert.ThrowsAny<OperationCanceledException>(() =>
            WindowInput.Click(_window, new AutoPoint(60, 30), cancellationToken: cancel.Token)
        );

        var last = _sink.Posts.Last();
        Assert.Equal((G, NativeConstants.WM_LBUTTONUP), (last.Hwnd, last.Message));
    }

    [Fact]
    public void AClickThatClosesOnlyItsControl_IsDone()
    {
        _sink.OnWait = () => _sink.Destroyed.Add(G);

        Assert.Equal(new WindowHandle(G), WindowInput.Click(_window, new AutoPoint(60, 30)));
    }

    [Theory]
    [InlineData(false, WindowInputFailure.ControlGone)]
    [InlineData(true, WindowInputFailure.Destroyed)]
    public void AClickOrDragThatGoesOnAfterItsControlHasClosed_SaysWhatIsGone(bool window, WindowInputFailure reason)
    {
        _sink.OnWait = () => _sink.Destroyed.UnionWith(window ? [G, C, Top] : [G]);
        var click = Assert.Throws<WindowInputException>(() => WindowInput.Click(_window, new AutoPoint(60, 30), clicks: 2));
        _sink.Destroyed.Clear();
        var drag = Assert.Throws<WindowInputException>(() =>
            WindowInput.Drag(_window, new AutoPoint(60, 30), new AutoPoint(70, 40))
        );

        Assert.Equal((reason, reason), (click.Reason, drag.Reason));
    }

    [Fact]
    public void Click_DownRefused_PostsNoUp()
    {
        _sink.PostResults[1] = NativeMethods.ERROR_ACCESS_DENIED;

        Assert.Throws<WindowInputException>(() => WindowInput.Click(_window, new AutoPoint(60, 30)));

        Assert.DoesNotContain(_sink.Posts, p => p.Message == NativeConstants.WM_LBUTTONUP);
    }

    [Theory]
    [InlineData("click", 2)]
    [InlineData("drag", 22)]
    public void ButtonUpThatFails_Throws(string gesture, int upPost)
    {
        _sink.PostResults[upPost] = NativeMethods.ERROR_NOT_ENOUGH_QUOTA;

        var error = Assert.Throws<WindowInputException>(() =>
            gesture == "click"
                ? WindowInput.Click(_window, new AutoPoint(60, 30))
                : WindowInput.Drag(_window, new AutoPoint(60, 30), new AutoPoint(70, 40))
        );

        Assert.Equal(WindowInputFailure.NotResponding, error.Reason);
        Assert.Equal(NativeConstants.WM_LBUTTONUP, _sink.Posts.Last().Message);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DoubleClick_FollowsTheClassStyle(bool doubleClicks)
    {
        using var sink = new RecordingWindowInputSink();
        sink.Add(Top, 0, Screen(0, 0, 200, 100), doubleClicks ? NativeConstants.CS_DBLCLKS : 0);

        WindowInput.Click(_window, new AutoPoint(60, 30), clicks: 2);

        uint[] expected = doubleClicks
            ?
            [
                NativeConstants.WM_MOUSEMOVE,
                NativeConstants.WM_LBUTTONDOWN,
                NativeConstants.WM_LBUTTONUP,
                NativeConstants.WM_LBUTTONDBLCLK,
                NativeConstants.WM_LBUTTONUP,
            ]
            :
            [
                NativeConstants.WM_MOUSEMOVE,
                NativeConstants.WM_LBUTTONDOWN,
                NativeConstants.WM_LBUTTONUP,
                NativeConstants.WM_LBUTTONDOWN,
                NativeConstants.WM_LBUTTONUP,
            ];
        Assert.Equal(expected, sink.Posts.Select(p => p.Message));
        Assert.All(sink.Posts, p => Assert.Equal(Top, p.Hwnd));
    }

    [Fact]
    public void Drag_SendsEverythingToTheChildAtTheStart()
    {
        var receiver = WindowInput.Drag(_window, new AutoPoint(60, 30), new AutoPoint(190, 90));

        Assert.Equal(new WindowHandle(G), receiver);
        Assert.All(_sink.Posts, p => Assert.Equal(G, p.Hwnd));
        var calls = _sink.Calls;
        Assert.Equal((NativeConstants.WM_MOUSEMOVE, Pack(5, 5)), (calls[0].Message, calls[0].LParam));
        Assert.Equal((NativeConstants.WM_LBUTTONDOWN, Pack(5, 5)), (calls[1].Message, calls[1].LParam));
        for (var k = 1; k <= 20; k++)
        {
            var move = calls[2 * k];
            var x = 5 + (int)Math.Round(130 * k / 20.0, MidpointRounding.AwayFromZero);
            var y = 5 + (int)Math.Round(60 * k / 20.0, MidpointRounding.AwayFromZero);
            Assert.Equal((NativeConstants.WM_MOUSEMOVE, Pack(x, y)), (move.Message, move.LParam));
            Assert.Equal(0x0001, (int)move.WParam & 0x0001);
            Assert.Equal(("Wait", 15), (calls[2 * k + 1].Member, calls[2 * k + 1].Ms));
        }
        Assert.Equal(Pack(135, 65), calls[40].LParam);
        Assert.Equal((NativeConstants.WM_LBUTTONUP, Pack(135, 65)), (calls[42].Message, calls[42].LParam));
        Assert.Equal(43, calls.Count);
        Assert.Equal(300, calls.Where(c => c.Member == "Wait").Sum(c => c.Ms));
    }

    [Fact]
    public void Drag_CancelledPartWayStillPostsTheUp()
    {
        using var cancel = new CancellationTokenSource();
        _sink.CancelAfter(3, cancel);

        Assert.ThrowsAny<OperationCanceledException>(() =>
            WindowInput.Drag(_window, new AutoPoint(60, 30), new AutoPoint(190, 90), cancellationToken: cancel.Token)
        );

        Assert.Equal(NativeConstants.WM_LBUTTONUP, _sink.Calls.Last().Message);
        Assert.Equal(2, _sink.Posts.Count(p => p.Message == NativeConstants.WM_MOUSEMOVE));
    }

    [Fact]
    public void Wheel_PostsOneMessageInScreenCoordinates()
    {
        var receiver = WindowInput.Wheel(_window, new AutoPoint(60, 30), 3);

        Assert.Equal(new WindowHandle(G), receiver);
        var wheel = Assert.Single(_sink.Calls);
        Assert.Equal((G, NativeConstants.WM_MOUSEWHEEL), (wheel.Hwnd, wheel.Message));
        Assert.Equal(360, (short)((long)wheel.WParam >> 16));
        Assert.Equal(Pack(560, 430), wheel.LParam);
    }

    public static TheoryData<string, WindowInputFailure> Refusals =>
        new()
        {
            { "destroyed", WindowInputFailure.Destroyed },
            { "minimized", WindowInputFailure.Minimized },
            { "hung", WindowInputFailure.NotResponding },
            { "scaled", WindowInputFailure.Scaled },
            { "outside", WindowInputFailure.OutsideClientArea },
        };

    [Theory]
    [MemberData(nameof(Refusals))]
    public void Refusals_ThrowBeforePosting(string state, WindowInputFailure reason)
    {
        var inside = new AutoPoint(60, 30);
        var point = inside;
        switch (state)
        {
            case "destroyed":
                _sink.Destroyed.Add(Top);
                break;
            case "minimized":
                _sink.Minimized.Add(Top);
                break;
            case "hung":
                _sink.Hung.Add(Top);
                break;
            case "scaled":
                _sink.Scaled.Add(Top);
                break;
            default:
                point = new AutoPoint(200, 50);
                break;
        }

        AssertRefused(reason, () => WindowInput.Click(_window, point));
        AssertRefused(reason, () => WindowInput.Drag(_window, point, inside));
        AssertRefused(reason, () => WindowInput.Drag(_window, inside, point));
        AssertRefused(reason, () => WindowInput.Wheel(_window, point, 1));
        Assert.Empty(_sink.Calls);
    }

    [Fact]
    public void Refusals_AccessDeniedSaysElevated()
    {
        _sink.PostResults[0] = NativeMethods.ERROR_ACCESS_DENIED;

        var refused = Assert.Throws<WindowInputException>(() => WindowInput.Click(_window, new AutoPoint(60, 30)));

        Assert.Equal(WindowInputFailure.AccessDenied, refused.Reason);
        Assert.Contains("elevated", refused.Message);
    }

    [Theory]
    [InlineData(96, 96, false)]
    [InlineData(144, 144, false)]
    [InlineData(96, 144, true)]
    [InlineData(144, 96, true)]
    public void IsDpiScaled_ComparesWindowAndMonitorDpi(int windowDpi, int monitorDpi, bool scaled) =>
        Assert.Equal(scaled, WindowHandle.IsScaledDpi(windowDpi, monitorDpi));

    [Fact]
    public void IsDpiScaled_IsFalseForThisProcessesWindow()
    {
        using var window = new PumpedTestWindow(nameof(IsDpiScaled_IsFalseForThisProcessesWindow));

        Assert.False(new WindowHandle(window.Handle).IsDpiScaled);
    }

    [Fact]
    public void Drag_PostsAMoveAtTheStart_BeforeTheButtonDown()
    {
        WindowInput.Drag(_window, new AutoPoint(10, 10), new AutoPoint(50, 10));

        var posts = _sink.Posts.Take(2).Select(p => (p.Message, p.LParam));
        Assert.Equal([(NativeConstants.WM_MOUSEMOVE, Pack(10, 10)), (NativeConstants.WM_LBUTTONDOWN, Pack(10, 10))], posts);
    }

    [Fact]
    public void Wheel_ZeroNotches_RunsTheChecks_PostsNothing()
    {
        _sink.Minimized.Add(Top);
        AssertRefused(WindowInputFailure.Minimized, () => WindowInput.Wheel(_window, new AutoPoint(5, 5), 0));
        _sink.Minimized.Clear();
        AssertRefused(WindowInputFailure.OutsideClientArea, () => WindowInput.Wheel(_window, new AutoPoint(200, 50), 0));

        WindowInput.Wheel(_window, new AutoPoint(5, 5), 0);

        Assert.Empty(_sink.Posts);
    }

    [Theory]
    [InlineData(274, true)]
    [InlineData(-274, true)]
    [InlineData(273, false)]
    [InlineData(-273, false)]
    public void Wheel_Above273Notches_Throws(int notches, bool throws)
    {
        Action turn = () => WindowInput.Wheel(_window, new AutoPoint(60, 30), notches);

        if (throws)
        {
            Assert.Throws<ArgumentOutOfRangeException>(turn);
            Assert.Empty(_sink.Calls);
        }
        else
            turn();
    }

    [Theory]
    [InlineData("window")]
    [InlineData("child")]
    public void PointInput_ToAMirroredWindow_IsRefused(string mirrored)
    {
        const uint WS_EX_LAYOUTRTL = 0x00400000;
        using var plain = new PumpedTestWindow(nameof(PointInput_ToAMirroredWindow_IsRefused) + " plain");
        using var real =
            mirrored == "window"
                ? new PumpedTestWindow(nameof(PointInput_ToAMirroredWindow_IsRefused), exStyle: WS_EX_LAYOUTRTL)
                : new PumpedTestWindow(nameof(PointInput_ToAMirroredWindow_IsRefused), childExStyle: WS_EX_LAYOUTRTL);
        var sink = new RecordingWindowInputSink();
        try
        {
            sink.Add(real.Handle, 0, Screen(0, 0, 100, 100));
            if (real.ChildHandle != 0)
                sink.Add(real.ChildHandle, real.Handle, Screen(0, 0, 100, 100));
            var window = new WindowHandle(real.Handle);
            var point = new AutoPoint(20, 20);

            AssertRefused(WindowInputFailure.RightToLeft, () => WindowInput.Click(window, point));
            AssertRefused(WindowInputFailure.RightToLeft, () => WindowInput.Drag(window, point, new AutoPoint(40, 40)));
            AssertRefused(WindowInputFailure.RightToLeft, () => WindowInput.Wheel(window, point, 1));
            Assert.Empty(sink.Posts);

            WindowInput.SendText(window, "a");
            Assert.NotEmpty(sink.Posts);
        }
        finally
        {
            sink.Dispose();
        }
        var mirroredHandle = mirrored == "window" ? real.Handle : real.ChildHandle;
        Assert.True(new WindowHandle(mirroredHandle).IsLaidOutRightToLeft);
        Assert.False(new WindowHandle(plain.Handle).IsLaidOutRightToLeft);
        if (mirrored == "child")
            Assert.False(new WindowHandle(real.Handle).IsLaidOutRightToLeft);
    }

    static void AssertRefused(WindowInputFailure reason, Action action) =>
        Assert.Equal(reason, Assert.Throws<WindowInputException>(action).Reason);

    static AutoRect Screen(int left, int top, int right, int bottom) =>
        new(OriginX + left, OriginY + top, OriginX + right, OriginY + bottom);

    static nint Pack(int x, int y) => (nint)(((y & 0xFFFF) << 16) | (x & 0xFFFF));
}
