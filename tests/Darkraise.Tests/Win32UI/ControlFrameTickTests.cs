namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

/// <summary>
/// FX-06: the public continuous frame tick surface. <see cref="Control.StartFrameTicks"/> registers
/// (immediately, or deferred until <c>OwnerWindow</c> attach) so a control outside this assembly can
/// implement <see cref="IFrameTickable"/> and ride the same per-window clock as the built-in controls;
/// <see cref="Control.StopFrameTicks"/> and detach both release the registration — no leak.
/// </summary>
[Collection("ThemeManager")]
public class ControlFrameTickTests
{
    public ControlFrameTickTests() => ThemeManager.Initialize();

    private sealed class TickProbe : Control, IFrameTickable
    {
        public int Ticks;

        void IFrameTickable.OnFrameTick(float deltaMs) => Ticks++;

        public void RequestTicks() => StartFrameTicks();

        public void StopTicks() => StopFrameTicks();
    }

    [Fact]
    public void IFrameTickable_IsPublic()
    {
        Assert.True(typeof(IFrameTickable).IsPublic);
    }

    [Fact]
    public void StartFrameTicks_RegistersAndReceivesTicks()
    {
        var window = new Window { Width = 100, Height = 100 };
        var scheduler = window.EnsureFrameScheduler();
        var probe = new TickProbe { OwnerWindow = window };

        probe.RequestTicks();
        scheduler.Tick();

        Assert.Equal(1, probe.Ticks);
    }

    [Fact]
    public void StopFrameTicks_StopsFurtherTicks()
    {
        var window = new Window { Width = 100, Height = 100 };
        var scheduler = window.EnsureFrameScheduler();
        var probe = new TickProbe { OwnerWindow = window };

        probe.RequestTicks();
        scheduler.Tick();
        probe.StopTicks();
        scheduler.Tick();

        Assert.Equal(1, probe.Ticks); // second tick did not increment
    }

    [Fact]
    public void Detach_AutoUnregisters_NoLeak()
    {
        var window = new Window { Width = 100, Height = 100 };
        var scheduler = window.EnsureFrameScheduler();
        var probe = new TickProbe { OwnerWindow = window };

        probe.RequestTicks();
        scheduler.Tick();
        Assert.Equal(1, probe.Ticks);

        probe.OwnerWindow = null; // simulate detach from the visual tree
        scheduler.Tick(); // scheduler drops null-owner continuous controls

        Assert.Equal(1, probe.Ticks); // no further ticks after detach
    }

    [Fact]
    public void StartFrameTicks_DefersRegistrationUntilOwnerWindowAttach()
    {
        var window = new Window { Width = 100, Height = 100 };
        var scheduler = window.EnsureFrameScheduler();
        var probe = new TickProbe(); // no OwnerWindow yet

        probe.RequestTicks(); // requested before attach — must defer, not throw or no-op forever
        scheduler.Tick();
        Assert.Equal(0, probe.Ticks); // not attached yet, so no tick delivered

        probe.OwnerWindow = window; // attach — deferred request must register now
        scheduler.Tick();

        Assert.Equal(1, probe.Ticks);
    }
}
