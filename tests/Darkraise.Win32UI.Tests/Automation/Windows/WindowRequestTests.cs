using System.Diagnostics;
using Darkraise.Win32UI.Automation.Types;
using Darkraise.Win32UI.Automation.Windows;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Tests.Automation.Support;

namespace Darkraise.Win32UI.Tests.Automation.Windows;

/// <summary>
/// The window actions that take a token. Moving works on a hidden window, so those tests use a real one whose thread
/// sleeps. The other actions would show or activate it, which a test may not: there the calls that do are scripted, or the
/// window is on a desktop that nobody sees.
/// </summary>
[Collection(AutomationWindowsCollectionDefinition.Name)]
public sealed class WindowRequestTests : IDisposable
{
    static readonly TimeSpan Promptly = TimeSpan.FromSeconds(2);

    readonly PumpedTestWindow _window = new("DrWindowRequestTest-" + Guid.NewGuid().ToString("N"));
    readonly WindowRequest _native = WindowRequest.Current;

    public void Dispose()
    {
        WindowRequest.Current = _native;
        _window.Dispose();
    }

    static CancellationToken Token => TestContext.Current.CancellationToken;

    WindowHandle Window => new(_window.Handle);

    [Fact]
    public void Moving_ALiveWindow_IsDoneOnceItIsThere()
    {
        Assert.Equal(WindowActionResult.Done, Window.MoveResize(150, 160, 260, 170, Token));
        Assert.Equal(new AutoRect(150, 160, 410, 330), Window.Rect);
    }

    [Fact]
    public void Moving_ABusyWindow_WaitsForIt()
    {
        _window.Sleep();
        using var waking = new Timer(_ => _window.Wake(), null, 500, Timeout.Infinite);

        Assert.Equal(WindowActionResult.Done, Window.MoveResize(150, 160, 260, 170, Token));
        Assert.Equal(new AutoRect(150, 160, 410, 330), Window.Rect);
    }

    [Fact]
    public void ACancelledToken_EndsTheWait_WhileTheWindowStillSleeps()
    {
        _window.Sleep();
        using var cancel = new TimedCancellation(200);
        var clock = Stopwatch.StartNew();

        Assert.ThrowsAny<OperationCanceledException>(() => Window.MoveResize(150, 160, 260, 170, cancel.Token));

        Assert.True(clock.Elapsed < Promptly, $"the wait took {clock.Elapsed}");
        Assert.True(_window.IsAsleep);
    }

    [Fact]
    public void ACancelledToken_PostsNothing()
    {
        var before = Window.Rect;

        Assert.ThrowsAny<OperationCanceledException>(() =>
            Window.MoveResize(150, 160, 260, 170, new CancellationToken(canceled: true))
        );

        // A second move is handled after whatever the first had posted.
        Assert.True(Window.Resize(before.Width, before.Height));
        Assert.Equal(before, Window.Rect);
    }

    // Windows takes about 5 s to call a window hung.
    [Fact]
    public void AWindowThatHangs_EndsTheWait_AndIsAskedNothingMore()
    {
        _window.Sleep();

        Assert.Equal(WindowActionResult.NotResponding, Window.MoveResize(150, 160, 260, 170, Token));

        var clock = Stopwatch.StartNew();
        Assert.Equal(WindowActionResult.NotResponding, Window.MoveResize(1, 2, 300, 400, Token));
        Assert.True(clock.Elapsed < Promptly, $"the second answer took {clock.Elapsed}");
        Assert.True(_window.IsAsleep);

        // Recovered, the window carries out what it was asked before it was known to hang, and only that.
        var asked = new AutoRect(150, 160, 410, 330);
        _window.Wake();
        Assert.True(SpinWait.SpinUntil(() => Window.Rect == asked, Promptly), $"the window is at {Window.Rect}");
        Thread.Sleep(100);
        Assert.Equal(asked, Window.Rect);
    }

    [Fact]
    public void Moving_AWindowThatKeepsItsSize_IsNotReached()
    {
        // Windows gives a window with a sizing border a smallest size.
        Window.SetStyle(NativeConstants.WS_THICKFRAME);

        Assert.Equal(WindowActionResult.NotReached, Window.MoveResize(150, 160, 5, 5, Token));

        var rect = Window.Rect;
        Assert.Equal((150, 160), (rect.Left, rect.Top));
        Assert.True(rect.Width > 5, $"the window is {rect.Width} wide");
    }

    // Windows never calls such a window hung, so nothing but the action itself would end the wait.
    [Theory]
    [InlineData(100)]
    [InlineData(200)]
    [InlineData(1100)]
    public void Moving_ASlowWindowThatKeepsItsSize_IsNotReached(int pause)
    {
        Window.SetStyle(NativeConstants.WS_THICKFRAME);
        _window.SlowDown(pause);
        using var giveUp = new TimedCancellation(20_000);

        Assert.Equal(WindowActionResult.NotReached, Window.MoveResize(150, 160, 5, 5, giveUp.Token));
    }

    [Fact]
    public void Moving_ASlowWindow_WaitsForIt()
    {
        _window.SlowDown(1100);

        Assert.Equal(WindowActionResult.Done, Window.MoveResize(150, 160, 260, 170, Token));
        Assert.Equal(new AutoRect(150, 160, 410, 330), Window.Rect);
    }

    [Theory]
    [InlineData(100, 100, 300, 200, false, true)]
    [InlineData(101, 100, 300, 200, false, false)]
    [InlineData(101, 99, 301, 198, true, true)] // Windows rounds a scaled window's place to the window's own pixels.
    [InlineData(103, 100, 300, 200, true, false)]
    [InlineData(100, 100, 300, 203, true, false)]
    public void APlace_IsTakenExactly_ButForAScaledWindow(int x, int y, int width, int height, bool scaled, bool there) =>
        Assert.Equal(
            there,
            WindowRequest.IsAt(AutoRect.FromXYWH(x, y, width, height), AutoRect.FromXYWH(100, 100, 300, 200), scaled)
        );

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AWindowThatIsGone_RefusesEveryAction(bool closed)
    {
        var window = WindowHandle.Null;
        if (closed)
        {
            window = Window;
            _window.Close();
            Assert.True(window.WaitForClosed(5, Token));
        }

        Assert.All(StateActions, action => Assert.Equal(WindowActionResult.Refused, Do(action, window, Token)));
        Assert.Equal(WindowActionResult.Refused, window.MoveResize(10, 20, 300, 200, Token));
    }

    public static TheoryData<string> StateActions =>
        ["activate", "minimize", "minimize, no activate", "maximize", "restore", "restore, no activate"];

    // The window's own calls, on a desktop that nobody sees: the only proof that none of them waits for its thread.
    [Theory]
    [MemberData(nameof(StateActions))]
    public void ACancelledToken_EndsEveryAction_WhileTheWindowStillSleeps(string action)
    {
        using var desktop = new PrivateDesktop();
        // Activate waits for the window's thread only where it restores the window first.
        using var window = new PumpedTestWindow("DrWindowRequestTest", desktop: desktop, minimized: action == "activate");
        window.Sleep();
        using var cancel = new TimedCancellation(200);
        var clock = Stopwatch.StartNew();

        Assert.ThrowsAny<OperationCanceledException>(() => Do(action, new WindowHandle(window.Handle), cancel.Token));

        Assert.True(clock.Elapsed < Promptly, $"the wait took {clock.Elapsed}");
        Assert.True(window.IsAsleep);
    }

    const string Hidden = "hidden";
    const string Normal = "normal";
    const string Minimized = "minimized";
    const string Maximized = "maximized";

    /// <summary>Scripts what the window would look like if it were shown, and records what it is asked.</summary>
    sealed class Stage
    {
        readonly string _after;
        int _looks;

        public Stage(string before, string after)
        {
            (Shown, _after) = (before, after);
            WindowRequest.Current = new WindowRequest
            {
                ShowAsync = (_, command) =>
                {
                    Asked.Add(command);
                    return true;
                },
                IsVisible = _ => !Looks(Hidden),
                IsMinimized = _ => Looks(Minimized),
                IsMaximized = _ => Looks(Maximized),
                SetForeground = window =>
                {
                    Asked.Add("foreground");
                    Foreground = GivesForeground ? window : 0;
                    return !RefusesForeground;
                },
                Foreground = () => Foreground,
            };
        }

        public List<object> Asked { get; } = [];

        public string Shown { get; private set; }

        public bool GivesForeground { get; init; } = true;

        public bool RefusesForeground { get; init; }

        nint Foreground { get; set; }

        // The effect comes some looks after the request, as it does for a real window.
        bool Looks(string state)
        {
            if (Asked.Count > 0 && ++_looks == 6)
                Shown = _after;
            return Shown == state;
        }
    }

    static WindowActionResult Do(string action, WindowHandle window, CancellationToken token) =>
        action switch
        {
            "activate" => window.Activate(token),
            "minimize" => window.Minimize(token),
            "minimize, no activate" => window.MinimizeNoActivate(token),
            "maximize" => window.Maximize(token),
            "restore" => window.Restore(token),
            _ => window.RestoreNoActivate(token),
        };

    [Theory]
    [InlineData("minimize", NativeConstants.SW_MINIMIZE, Normal, Minimized)]
    [InlineData("minimize, no activate", NativeConstants.SW_SHOWMINNOACTIVE, Maximized, Minimized)]
    [InlineData("maximize", NativeConstants.SW_SHOWMAXIMIZED, Normal, Maximized)]
    [InlineData("restore", NativeConstants.SW_RESTORE, Minimized, Normal)]
    [InlineData("restore", NativeConstants.SW_RESTORE, Minimized, Maximized)] // It was maximized before.
    [InlineData("restore", NativeConstants.SW_RESTORE, Maximized, Normal)]
    [InlineData("restore", NativeConstants.SW_RESTORE, Hidden, Normal)]
    [InlineData("restore, no activate", NativeConstants.SW_SHOWNOACTIVATE, Minimized, Normal)]
    public void AStateAction_AsksForItsState_AndIsDoneOnceTheWindowShowsIt(
        string action,
        int command,
        string before,
        string after
    )
    {
        var stage = new Stage(before, after);

        Assert.Equal(WindowActionResult.Done, Do(action, Window, Token));
        Assert.Equal([command], stage.Asked);
        Assert.Equal(after, stage.Shown);
    }

    // Windows calls a window maximized before the window has taken its new size.
    [Fact]
    public void AWindowStillAtWorkOnTheChange_IsWaitedFor()
    {
        _ = new Stage(Normal, Maximized);
        _window.Sleep();
        using var waking = new Timer(_ => _window.Wake(), null, 1500, Timeout.Infinite);

        Assert.Equal(WindowActionResult.Done, Window.Maximize(Token));
        Assert.False(_window.IsAsleep);
    }

    // The window answers, is busy for longer than the wait gives a window that answers, and then shows the state.
    [Fact]
    public void APause_IsNotHeldAgainstTheWindow()
    {
        var maximized = false;
        WindowRequest.Current = new WindowRequest
        {
            ShowAsync = (_, _) => true,
            IsVisible = _ => true,
            IsMinimized = _ => false,
            IsMaximized = _ => maximized,
        };
        var work = new Thread(() =>
        {
            Thread.Sleep(100);
            _window.Sleep();
            Thread.Sleep(1500);
            _window.Wake();
            Thread.Sleep(100);
            Volatile.Write(ref maximized, true);
        });
        work.Start();

        var result = Window.Maximize(Token);
        work.Join();

        Assert.Equal(WindowActionResult.Done, result);
    }

    [Fact]
    public void AStateTheWindowNeverShows_IsNotReached()
    {
        _ = new Stage(Maximized, Maximized);
        var clock = Stopwatch.StartNew();

        Assert.Equal(WindowActionResult.NotReached, Window.Restore(Token));
        Assert.True(clock.Elapsed > TimeSpan.FromMilliseconds(900), $"it gave up after {clock.Elapsed}");
    }

    [Fact]
    public void Activating_RestoresAMinimizedWindow_ThenBringsItToTheFront()
    {
        var stage = new Stage(Minimized, Normal);

        Assert.Equal(WindowActionResult.Done, Window.Activate(Token));
        Assert.Equal([NativeConstants.SW_RESTORE, "foreground"], stage.Asked);
        Assert.Equal(Normal, stage.Shown);
    }

    [Fact]
    public void Activating_AWindowThatStaysMinimized_LeavesTheForegroundAlone()
    {
        var stage = new Stage(Minimized, Minimized);

        Assert.Equal(WindowActionResult.NotReached, Window.Activate(Token));
        Assert.Equal([NativeConstants.SW_RESTORE], stage.Asked);
    }

    [Theory]
    [InlineData(false)] // Windows says yes and leaves the foreground where it is.
    [InlineData(true)]
    public void Activating_SaysWhenWindowsKeepsTheForeground(bool refuses)
    {
        var stage = new Stage(Normal, Normal) { GivesForeground = false, RefusesForeground = refuses };

        Assert.Equal(WindowActionResult.NotReached, Window.Activate(Token));
        Assert.Equal(["foreground"], stage.Asked);
    }
}
