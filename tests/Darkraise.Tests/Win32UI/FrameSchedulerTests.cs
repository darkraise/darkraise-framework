namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

/// <summary>
/// <see cref="FrameScheduler"/> continuous-tick contract. <see cref="FrameScheduler.Tick"/> drops any
/// registered continuous control whose <c>OwnerWindow</c> is null (treating it as orphaned by a
/// remove/dispose) before ticking it. Non-tree tickables — such as <see cref="Tooltip"/>'s hover-delay
/// shim — must therefore set <c>OwnerWindow</c> before registering, or they never receive a tick.
/// </summary>
[Collection("ThemeManager")]
public class FrameSchedulerTests
{
    public FrameSchedulerTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private sealed class TickProbe : Control, IFrameTickable
    {
        public int Ticks;

        void IFrameTickable.OnFrameTick(float deltaMs) => Ticks++;
    }

    [Fact]
    public void Tick_TicksContinuousControlWithOwnerWindow()
    {
        var window = new Window { Width = 100, Height = 100 };
        var scheduler = new FrameScheduler(window);
        var probe = new TickProbe { OwnerWindow = window };

        scheduler.RegisterContinuous(probe);
        scheduler.Tick();

        Assert.Equal(1, probe.Ticks);
    }

    [Fact]
    public void Tick_DropsContinuousControlWithoutOwnerWindow_BeforeTicking()
    {
        var window = new Window { Width = 100, Height = 100 };
        var scheduler = new FrameScheduler(window);
        var probe = new TickProbe(); // OwnerWindow is null — this is the state that silently broke tooltips

        scheduler.RegisterContinuous(probe);
        scheduler.Tick();

        Assert.Equal(0, probe.Ticks);
    }
}
