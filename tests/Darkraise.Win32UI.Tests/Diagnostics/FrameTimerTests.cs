using Darkraise.Win32UI.Diagnostics;

namespace Darkraise.Win32UI.Tests.Diagnostics;

[Collection("ThemeManager")]
public class FrameTimerTests
{
    private static FrameTimer NewTimer(FakeClock clock) => new() { Clock = clock.Read };

    [Fact]
    public void OffTimer_PaintReadsNoTimestamp()
    {
        var clock = new FakeClock { Step = 7 };
        var timer = NewTimer(clock);

        timer.BeginPaint();
        timer.EndPaint();
        timer.EndPresent();

        Assert.Equal(0, clock.Reads);
    }

    private static FrameTimings DriveFrame(FrameTimer timer, FakeClock clock, long begin, long end, long presented)
    {
        clock.Now = begin;
        timer.BeginPaint();
        clock.Now = end;
        timer.EndPaint();
        clock.Now = presented;
        timer.EndPresent();
        return timer.CompleteFrame(false);
    }

    [Fact]
    public void Frame_ReportsTheClockDifferences()
    {
        var clock = new FakeClock();
        var timer = NewTimer(clock);
        try
        {
            timer.TurnOn();

            var first = DriveFrame(timer, clock, 100, 350, 400);

            Assert.Equal(
                new FrameTimings(
                    1,
                    TimeSpan.Zero,
                    0,
                    TimeSpan.Zero,
                    FakeClock.Elapsed(100, 350),
                    FakeClock.Elapsed(350, 400),
                    false
                ),
                first
            );
            Assert.Equal(3, clock.Reads);
            Assert.Equal(2, DriveFrame(timer, clock, 100, 350, 400).FrameNumber);
        }
        finally
        {
            timer.TurnOff();
        }
    }

    [Fact]
    public void OffTimer_ReadsNoTimestamp()
    {
        var clock = new FakeClock();
        var timer = NewTimer(clock);
        try
        {
            using (FrameTimer.EnterLayout(timer)) { }
            using (FrameTimer.EnterLayout((FrameTimer?)null)) { }

            Assert.Equal(0, clock.Reads);
        }
        finally
        {
            timer.TurnOff();
        }
    }

    [Fact]
    public void NestedScope_CountsOnce()
    {
        var clock = new FakeClock();
        var timer = NewTimer(clock);
        try
        {
            timer.TurnOn();

            clock.Now = 0;
            using (FrameTimer.EnterLayout(timer))
            {
                clock.Now = 10;
                using (FrameTimer.EnterLayout(timer))
                {
                    clock.Now = 30;
                }
                clock.Now = 100;
            }

            Assert.Equal(2, clock.Reads);
            var frame = timer.CompleteFrame(false);
            Assert.Equal(1, frame.LayoutPasses);
            Assert.Equal(FakeClock.Elapsed(0, 100), frame.Layout);
        }
        finally
        {
            timer.TurnOff();
        }
    }

    [Fact]
    public void NestedScopeOfAnotherTimer_IsPartOfTheOuterPass()
    {
        var clock = new FakeClock();
        var first = NewTimer(clock);
        var second = NewTimer(clock);
        try
        {
            first.TurnOn();
            second.TurnOn();

            clock.Now = 0;
            using (FrameTimer.EnterLayout(first))
            {
                clock.Now = 10;
                using (FrameTimer.EnterLayout(second))
                {
                    clock.Now = 30;
                }
                clock.Now = 100;
            }

            Assert.Equal(1, first.CompleteFrame(false).LayoutPasses);
            var inner = second.CompleteFrame(false);
            Assert.Equal(0, inner.LayoutPasses);
            Assert.Equal(TimeSpan.Zero, inner.Layout);
        }
        finally
        {
            first.TurnOff();
            second.TurnOff();
        }
    }

    [Fact]
    public void ThreePasses_Accumulate_ThenClear()
    {
        var clock = new FakeClock();
        var timer = NewTimer(clock);
        try
        {
            timer.TurnOn();

            foreach (var milliseconds in new long[] { 10, 20, 30 })
            {
                using (FrameTimer.EnterLayout(timer))
                {
                    clock.Advance(milliseconds);
                }
            }

            var frame = timer.CompleteFrame(false);
            Assert.Equal(3, frame.LayoutPasses);
            Assert.Equal(FakeClock.Elapsed(0, 10) + FakeClock.Elapsed(0, 20) + FakeClock.Elapsed(0, 30), frame.Layout);

            var next = timer.CompleteFrame(false);
            Assert.Equal(TimeSpan.Zero, next.Layout);
            Assert.Equal(0, next.LayoutPasses);
        }
        finally
        {
            timer.TurnOff();
        }
    }

    [Fact]
    public void IsPartial_IsCarried()
    {
        var clock = new FakeClock();
        var timer = NewTimer(clock);
        try
        {
            timer.TurnOn();

            Assert.True(timer.CompleteFrame(true).IsPartial);
            Assert.False(timer.CompleteFrame(false).IsPartial);
        }
        finally
        {
            timer.TurnOff();
        }
    }

    [Fact]
    public void TurnOn_DropsWhatCameBefore()
    {
        var clock = new FakeClock();
        var timer = NewTimer(clock);
        try
        {
            using (FrameTimer.EnterLayout(timer))
            {
                clock.Advance(5);
            }
            using (FrameTimer.EnterLayout(timer))
            {
                clock.Advance(5);
                timer.TurnOn();
                clock.Advance(5);
            }
            using (FrameTimer.EnterLayout(timer))
            {
                clock.Advance(10);
            }

            var frame = timer.CompleteFrame(false);
            Assert.Equal(1, frame.LayoutPasses);
            Assert.Equal(FakeClock.Elapsed(0, 10), frame.Layout);
        }
        finally
        {
            timer.TurnOff();
        }
    }

    [Fact]
    public void SubscribedWindows_FollowsOnAndOff()
    {
        var timer = NewTimer(new FakeClock());
        try
        {
            var before = FrameTimer.SubscribedWindows;

            timer.TurnOn();
            timer.TurnOn();
            Assert.Equal(before + 1, FrameTimer.SubscribedWindows);

            timer.TurnOff();
            timer.TurnOff();
            Assert.Equal(before, FrameTimer.SubscribedWindows);

            timer.Retire();
            timer.TurnOn();
            Assert.Equal(before, FrameTimer.SubscribedWindows);
            Assert.False(timer.IsOn);
        }
        finally
        {
            timer.TurnOff();
        }
    }
}
