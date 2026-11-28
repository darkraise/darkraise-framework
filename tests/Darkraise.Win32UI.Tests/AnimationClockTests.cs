namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class AnimationClockCollectionDefinition
{
    public const string Name = "AnimationClock";
}

/// <summary>
/// ERR-56: a capture harness pins the frame clock so two captures of one state are identical. While pinned, a
/// frame-timer tick moves no animation, and time moves only through <see cref="AnimationClock.Advance"/>, in whole
/// frames. The clock is process-wide, so these tests run alone and unpin in a finally: a pinned clock under the
/// parallel suites would freeze every other test's scheduler.
/// </summary>
[Collection(AnimationClockCollectionDefinition.Name)]
public sealed class AnimationClockTests
{
    public AnimationClockTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private sealed class DeltaProbe : Control, IFrameTickable
    {
        public int Ticks;
        public float Elapsed;

        void IFrameTickable.OnFrameTick(float deltaMs)
        {
            Ticks++;
            Elapsed += deltaMs;
        }
    }

    private static (Window Window, FrameScheduler Scheduler, DeltaProbe Probe) Wire()
    {
        var window = new Window { Width = 100, Height = 100 };
        var scheduler = new FrameScheduler(window);
        window.SetFrameSchedulerForTest(scheduler);
        var probe = new DeltaProbe { OwnerWindow = window };
        scheduler.RegisterContinuous(probe);
        return (window, scheduler, probe);
    }

    [Fact]
    public void APinnedClock_TimerTicksMoveNothing_NotEvenTheColdStartFrame()
    {
        var (_, scheduler, probe) = Wire();
        AnimationClock.Pin();
        try
        {
            // The first tick after a cold start would pass one whole 8 ms frame on an unpinned clock.
            scheduler.Tick();
            scheduler.Tick();
            scheduler.Tick();

            Assert.Equal(0, probe.Ticks);
            Assert.Equal(0f, probe.Elapsed);
        }
        finally
        {
            AnimationClock.UnpinForTest();
        }
    }

    [Fact]
    public void Advance_StepsEveryAnimationInWholeFrames()
    {
        var (window, _, probe) = Wire();
        AnimationClock.Pin();
        try
        {
            AnimationClock.Advance(window, TimeSpan.FromMilliseconds(100));

            // A partial frame counts as a whole one.
            int frames = (int)Math.Ceiling(100.0 / FrameScheduler.FrameIntervalMs);
            Assert.NotEqual(0, 100 % FrameScheduler.FrameIntervalMs);
            Assert.Equal(frames, probe.Ticks);
            Assert.Equal(frames * FrameScheduler.FrameIntervalMs, probe.Elapsed);
        }
        finally
        {
            AnimationClock.UnpinForTest();
        }
    }

    [Fact]
    public void AnUnpinnedClock_StillMovesOnATimerTick()
    {
        var (_, scheduler, probe) = Wire();

        scheduler.Tick();

        Assert.Equal(1, probe.Ticks);
        Assert.Equal(FrameScheduler.FrameIntervalMs, probe.Elapsed); // the cold-start frame
    }

    [Fact]
    public void Advance_RefusesANegativeDuration()
    {
        var (window, _, _) = Wire();

        Assert.Throws<ArgumentOutOfRangeException>(() => AnimationClock.Advance(window, TimeSpan.FromMilliseconds(-1)));
    }
}
