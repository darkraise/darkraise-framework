using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Diagnostics;

namespace Darkraise.Win32UI.Tests.Diagnostics;

[Collection("ThemeManager")]
public class WindowFrameTimedTests
{
    private static Window NewWindow(FakeClock clock)
    {
        var window = new Window();
        window.FrameTimer.Clock = clock.Read;
        return window;
    }

    [Fact]
    public void Frame_RaisesTheEventOnce_WithConsecutiveNumbers()
    {
        var clock = new FakeClock { Now = 1000, Step = 7 };
        var window = NewWindow(clock);
        var frames = new List<FrameTimings>();
        Action<FrameTimings> handler = frames.Add;
        window.FrameTimed += handler;
        try
        {
            window.TimeFrameForTest(false);
            window.TimeFrameForTest(false);

            Assert.Equal(2, frames.Count);
            Assert.Equal(
                new FrameTimings(
                    1,
                    TimeSpan.Zero,
                    0,
                    TimeSpan.Zero,
                    FakeClock.Elapsed(1000, 1007),
                    FakeClock.Elapsed(1007, 1014),
                    false
                ),
                frames[0]
            );
            Assert.Equal(2, frames[1].FrameNumber);
            Assert.Equal(FakeClock.Elapsed(1021, 1028), frames[1].Paint);
            Assert.Equal(FakeClock.Elapsed(1028, 1035), frames[1].Present);
        }
        finally
        {
            window.FrameTimed -= handler;
        }
    }

    [Fact]
    public void NoSubscriber_ReadsNothingAndRaisesNothing()
    {
        var clock = new FakeClock { Step = 7 };
        var window = NewWindow(clock);
        var calls = 0;
        Action<FrameTimings> handler = _ => calls++;
        try
        {
            window.TimeFrameForTest(false);
            Assert.Equal(0, clock.Reads);

            window.FrameTimed += handler;
            window.FrameTimed -= handler;
            window.TimeFrameForTest(false);

            Assert.Equal(0, clock.Reads);
            Assert.Equal(0, calls);
            Assert.False(window.FrameTimer.IsOn);
        }
        finally
        {
            window.FrameTimed -= handler;
        }
    }

    [Fact]
    public void IsPartial_FollowsTheFrame()
    {
        var window = NewWindow(new FakeClock());
        var frames = new List<FrameTimings>();
        Action<FrameTimings> handler = frames.Add;
        window.FrameTimed += handler;
        try
        {
            window.TimeFrameForTest(true);
            window.TimeFrameForTest(false);

            Assert.Equal([true, false], frames.Select(frame => frame.IsPartial));
        }
        finally
        {
            window.FrameTimed -= handler;
        }
    }

    [Fact]
    public void Subscribers_AreCountedPerWindow()
    {
        var window = NewWindow(new FakeClock());
        Action<FrameTimings> first = _ => { };
        Action<FrameTimings> second = _ => { };
        try
        {
            var before = FrameTimer.SubscribedWindows;

            window.FrameTimed += first;
            window.FrameTimed += second;
            Assert.Equal(before + 1, FrameTimer.SubscribedWindows);

            window.FrameTimed -= first;
            Assert.Equal(before + 1, FrameTimer.SubscribedWindows);

            window.FrameTimed -= second;
            Assert.Equal(before, FrameTimer.SubscribedWindows);
        }
        finally
        {
            window.FrameTimed -= first;
            window.FrameTimed -= second;
        }
    }

    [Fact]
    public void TornDownWindow_LeavesTheCount()
    {
        var window = NewWindow(new FakeClock());
        Action<FrameTimings> first = _ => { };
        Action<FrameTimings> second = _ => { };
        try
        {
            var before = FrameTimer.SubscribedWindows;
            window.FrameTimed += first;
            Assert.Equal(before + 1, FrameTimer.SubscribedWindows);

            window.UnsubscribeFromAmbientChanges();
            Assert.Equal(before, FrameTimer.SubscribedWindows);

            window.FrameTimed -= first;
            Assert.Equal(before, FrameTimer.SubscribedWindows);

            window.FrameTimed += second;
            Assert.Equal(before, FrameTimer.SubscribedWindows);
        }
        finally
        {
            window.FrameTimed -= first;
            window.FrameTimed -= second;
        }
    }

    [Fact]
    public void ShowingAgainAfterAClose_TurnsTheTimerBackOn_OnlyForASubscribedWindow()
    {
        var subscribed = new Window();
        var bare = new Window();
        Action<FrameTimings> handler = _ => { };
        subscribed.FrameTimed += handler;
        try
        {
            subscribed.UnsubscribeFromAmbientChanges();
            bare.UnsubscribeFromAmbientChanges();
            Assert.False(subscribed.FrameTimer.IsOn);

            subscribed.SubscribeToAmbientChangesForTest();
            bare.SubscribeToAmbientChangesForTest();

            Assert.True(subscribed.FrameTimer.IsOn);
            Assert.False(bare.FrameTimer.IsOn);
            bare.FrameTimed += handler;
            Assert.True(bare.FrameTimer.IsOn);
        }
        finally
        {
            subscribed.FrameTimed -= handler;
            bare.FrameTimed -= handler;
            subscribed.UnsubscribeFromAmbientChanges();
            bare.UnsubscribeFromAmbientChanges();
        }

        Assert.False(subscribed.FrameTimer.IsOn);
        Assert.False(bare.FrameTimer.IsOn);
    }
}
