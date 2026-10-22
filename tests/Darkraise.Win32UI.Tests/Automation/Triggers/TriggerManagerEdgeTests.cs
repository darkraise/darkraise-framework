using Darkraise.Win32UI.Automation.Triggers;
using Darkraise.Win32UI.Automation.Types;
using Darkraise.Win32UI.Core;

namespace Darkraise.Win32UI.Tests.Automation.Triggers;

[Collection("TriggerManagerThread")]
public class TriggerManagerEdgeTests
{
    static readonly AutoRect Screen = new(0, 0, 1920, 1080);

    static readonly Dictionary<string, AutoRect[]> Layouts = new()
    {
        ["one"] = [Screen],
        ["sideBySide"] = [Screen, new AutoRect(1920, 0, 3840, 1080)],
        ["uneven"] = [Screen, new AutoRect(1920, 0, 3840, 1200)],
        ["stacked"] = [Screen, new AutoRect(0, -1080, 1920, 0)],
        ["leftOfPrimary"] = [Screen, new AutoRect(-1920, 0, 0, 1080)],
    };

    readonly FakeClock _clock = new();

    TriggerManager NewManager()
    {
        var manager = new TriggerManager(
            new TriggerOptions(),
            new TriggerEnvironment { Milliseconds = () => _clock.Now, Monitors = () => [Screen] }
        );
        manager.RefreshMonitors();
        return manager;
    }

    static MouseHookData MoveTo(int x, int y) => new(new AutoPoint(x, y), (uint)NativeConstants.WM_MOUSEMOVE, 0, 0);

    static MouseTrigger EdgeTrigger(ScreenEdge edge, Action action, int dwellMilliseconds)
    {
        var trigger = MouseTrigger.OnEdge(edge, action);
        trigger.Dwell = TimeSpan.FromMilliseconds(dwellMilliseconds);
        return trigger;
    }

    [Theory]
    [InlineData("one", 0, 500, ScreenEdge.Left)]
    [InlineData("one", 1919, 500, ScreenEdge.Right)]
    [InlineData("one", 500, 0, ScreenEdge.Top)]
    [InlineData("one", 500, 1079, ScreenEdge.Bottom)]
    [InlineData("one", 0, 0, ScreenEdge.TopLeft)]
    [InlineData("one", 1919, 0, ScreenEdge.TopRight)]
    [InlineData("one", 0, 1079, ScreenEdge.BottomLeft)]
    [InlineData("one", 1919, 1079, ScreenEdge.BottomRight)]
    [InlineData("one", 500, 500, null)]
    [InlineData("one", -40, 500, ScreenEdge.Left)]
    [InlineData("one", 500, -3, ScreenEdge.Top)]
    [InlineData("sideBySide", 1919, 500, null)]
    [InlineData("sideBySide", 1920, 500, null)]
    [InlineData("sideBySide", 3839, 500, ScreenEdge.Right)]
    [InlineData("sideBySide", 1919, 0, ScreenEdge.Top)]
    [InlineData("sideBySide", 1920, 0, ScreenEdge.Top)]
    [InlineData("sideBySide", 3839, 1079, ScreenEdge.BottomRight)]
    [InlineData("uneven", 1919, 1079, ScreenEdge.Bottom)]
    [InlineData("uneven", 1920, 1079, null)]
    [InlineData("uneven", 1920, 1100, ScreenEdge.Left)]
    [InlineData("uneven", 1920, 1199, ScreenEdge.BottomLeft)]
    [InlineData("stacked", 500, -1080, ScreenEdge.Top)]
    [InlineData("stacked", 0, -1080, ScreenEdge.TopLeft)]
    [InlineData("stacked", 500, -1, null)]
    [InlineData("stacked", 500, 0, null)]
    [InlineData("stacked", 1919, -1, ScreenEdge.Right)]
    [InlineData("stacked", 500, -2000, ScreenEdge.Top)]
    [InlineData("stacked", 500, 1079, ScreenEdge.Bottom)]
    [InlineData("leftOfPrimary", -1920, 500, ScreenEdge.Left)]
    [InlineData("leftOfPrimary", -1920, 1079, ScreenEdge.BottomLeft)]
    [InlineData("leftOfPrimary", -1, 500, null)]
    [InlineData("leftOfPrimary", 0, 500, null)]
    [InlineData("leftOfPrimary", -1, 0, ScreenEdge.Top)]
    [InlineData("leftOfPrimary", -2500, 500, ScreenEdge.Left)]
    [InlineData("leftOfPrimary", 1919, 500, ScreenEdge.Right)]
    public void ZoneAt_FindsTheEdgeOrCornerOfTheMonitorUnderThePoint(string layout, int x, int y, ScreenEdge? expected)
    {
        Assert.Equal(expected, TriggerManager.ZoneAt(new AutoPoint(x, y), Layouts[layout]));
    }

    [Fact]
    public void AnEdgeTrigger_FiresOnceItsDwellHasPassed_OncePerVisit()
    {
        using var manager = NewManager();
        manager.AddMouse(EdgeTrigger(ScreenEdge.Top, () => { }, 300));

        Assert.False(manager.OnMouseEvent(MoveTo(500, 0)));
        _clock.Now = 299;
        manager.CheckDwell();
        Assert.Equal(0, manager.DrainActionsForTest());

        _clock.Now = 300;
        manager.CheckDwell();
        Assert.Equal(1, manager.DrainActionsForTest());

        _clock.Now = 2000;
        manager.OnMouseEvent(MoveTo(600, 0));
        manager.CheckDwell();
        Assert.Equal(0, manager.DrainActionsForTest());

        manager.OnMouseEvent(MoveTo(600, 500));
        manager.OnMouseEvent(MoveTo(600, 0));
        _clock.Now = 2299;
        manager.CheckDwell();
        Assert.Equal(0, manager.DrainActionsForTest());
        _clock.Now = 2300;
        manager.CheckDwell();
        Assert.Equal(1, manager.DrainActionsForTest());
    }

    [Fact]
    public void AnEdgeTriggerWithoutDwell_FiresOnArrival_OncePerVisit_AndNeverSwallowsTheMove()
    {
        using var manager = NewManager();
        manager.AddMouse(EdgeTrigger(ScreenEdge.Top, () => { }, 0));

        Assert.False(manager.OnMouseEvent(MoveTo(500, 0)));
        Assert.False(manager.OnMouseEvent(MoveTo(501, 0)));
        Assert.Equal(1, manager.DrainActionsForTest());

        manager.OnMouseEvent(MoveTo(501, 300));
        manager.OnMouseEvent(MoveTo(501, 0));
        Assert.Equal(1, manager.DrainActionsForTest());
    }

    [Fact]
    public void ACorner_FiresOnlyTheCornerTrigger()
    {
        using var manager = NewManager();
        var top = 0;
        var topLeft = 0;
        manager.AddMouse(EdgeTrigger(ScreenEdge.Top, () => top++, 0));
        manager.AddMouse(EdgeTrigger(ScreenEdge.TopLeft, () => topLeft++, 0));

        manager.OnMouseEvent(MoveTo(0, 0));
        manager.DrainActionsForTest();

        Assert.Equal(0, top);
        Assert.Equal(1, topLeft);
    }

    [Fact]
    public void WhileDisabled_APendingDwellIsForgotten()
    {
        using var manager = NewManager();
        manager.AddMouse(EdgeTrigger(ScreenEdge.Top, () => { }, 300));
        manager.OnMouseEvent(MoveTo(500, 0));

        manager.Disabled = true;
        _clock.Now = 400;
        manager.CheckDwell();
        manager.Disabled = false;
        manager.CheckDwell();

        Assert.Equal(0, manager.DrainActionsForTest());
    }

    [Fact]
    public void APauseAndResumeBeforeTheDwellEnds_ForgetsTheVisit()
    {
        using var manager = NewManager();
        manager.AddMouse(EdgeTrigger(ScreenEdge.Top, () => { }, 300));
        manager.OnMouseEvent(MoveTo(500, 0));

        manager.Disabled = true;
        manager.Disabled = false;
        _clock.Now = 400;
        manager.CheckDwell();

        Assert.Equal(0, manager.DrainActionsForTest());
    }

    [Fact]
    public void ACursorBackAtTheEdgeAfterAPause_StartsANewVisit()
    {
        using var manager = NewManager();
        manager.AddMouse(EdgeTrigger(ScreenEdge.Top, () => { }, 300));
        manager.OnMouseEvent(MoveTo(500, 0));

        manager.Disabled = true;
        manager.Disabled = false;
        _clock.Now = 250;
        manager.OnMouseEvent(MoveTo(600, 0));
        _clock.Now = 400;
        manager.CheckDwell();
        Assert.Equal(0, manager.DrainActionsForTest());

        _clock.Now = 550;
        manager.CheckDwell();
        Assert.Equal(1, manager.DrainActionsForTest());
    }

    [Fact]
    public void ADwell_FiresWhenTheWaitTimesOut_WithNoFurtherEvent()
    {
        var hooks = new FakeHooks();
        using var fired = new ManualResetEventSlim();
        using var manager = new TriggerManager(
            new TriggerOptions { UseThreadPool = false },
            new TriggerEnvironment
            {
                KeyboardHook = hooks.Keyboard,
                MouseHook = hooks.Mouse,
                WinEventHook = hooks.WinEvent,
                Monitors = () => [Screen],
            }
        );
        manager.RunAsync();
        manager.AddMouse(EdgeTrigger(ScreenEdge.Top, fired.Set, 200));

        manager.EnqueueForTest(() => manager.OnMouseEvent(MoveTo(500, 0)));

        Assert.True(fired.Wait(TimeSpan.FromSeconds(5)), "the dwell never fired");
    }
}
