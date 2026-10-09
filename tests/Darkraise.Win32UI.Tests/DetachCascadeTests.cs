namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Detach is the re-parenting seam (NavigationHost page swaps, TabControl tab swaps, Popover content
/// hand-off): it removes a subtree from the visual tree WITHOUT disposing it, because the caller keeps
/// ownership and may re-attach later. It must therefore be symmetric with the attach path
/// (ContainerControl.Add + PropagateVisualMode) in both directions — release window-scoped state on the
/// way out, restore it on the way back in.
/// </summary>
[Collection("ThemeManager")]
public class DetachCascadeTests
{
    public DetachCascadeTests() => ThemeManager.Initialize();

    private static Window WireWindow()
    {
        var window = new Window { Width = 400, Height = 400 };
        window.SetFrameSchedulerForTest(new FrameScheduler(window));
        return window;
    }

    /// <summary>A page root holding a nested running timer, attached to <paramref name="host"/>.</summary>
    private static (Panel Page, CountdownTimer Timer) BuildRunningPage(ContainerControl host)
    {
        var page = new Panel();
        var timer = new CountdownTimer();
        page.Add(timer);
        host.Add(page);

        timer.ArrangeOverride(new Rectangle(0, 0, 120, 40));
        timer.Start();
        return (page, timer);
    }

    [Fact]
    public void Detach_ReleasesNestedTickable_FromTheFrameScheduler()
    {
        var window = WireWindow();
        var scheduler = window.FrameScheduler!;
        var host = new Panel { IsVisualNode = true, OwnerWindow = window };
        var (page, _) = BuildRunningPage(host);

        Assert.Equal(1, scheduler.ContinuousRegistrationCountForTest);

        // Navigate away: NavigationHost.ShowActive detaches the outgoing page root and caches it.
        host.Detach(page);
        scheduler.Tick();

        Assert.Equal(0, scheduler.ContinuousRegistrationCountForTest);
    }

    [Fact]
    public void Detach_ClearsOwnerWindow_OnNestedDescendants()
    {
        var window = WireWindow();
        var host = new Panel { IsVisualNode = true, OwnerWindow = window };
        var (page, timer) = BuildRunningPage(host);

        host.Detach(page);

        Assert.Null(page.OwnerWindow);
        Assert.Null(timer.OwnerWindow);
    }

    [Fact]
    public void Reattach_RestoresNestedTickable_AndItResumesTicking()
    {
        var window = WireWindow();
        var scheduler = window.FrameScheduler!;
        var host = new Panel { IsVisualNode = true, OwnerWindow = window };
        var (page, timer) = BuildRunningPage(host);

        host.Detach(page);
        scheduler.Tick();

        // Navigate back: the cached page root is re-added and must come fully back to life.
        host.Add(page);
        timer.ArrangeOverride(new Rectangle(0, 0, 120, 40));

        Assert.Same(window, timer.OwnerWindow);
        Assert.True(timer.IsVisualNode);
        Assert.Equal(1, scheduler.ContinuousRegistrationCountForTest);
    }

    /// <summary>
    /// The direct-child path already clears OwnerWindow today, so the scheduler's orphan guard drops the
    /// registration — but the control caches the scheduler it registered with, and that cache is what its
    /// re-register guard tests. Detaching must clear it, or a re-attached control never ticks again.
    /// </summary>
    [Fact]
    public void DirectChildTickable_Detached_ThenReattached_ResumesTicking()
    {
        var window = WireWindow();
        var scheduler = window.FrameScheduler!;
        var host = new Panel { IsVisualNode = true, OwnerWindow = window };
        var timer = new CountdownTimer();
        host.Add(timer);
        timer.ArrangeOverride(new Rectangle(0, 0, 120, 40));
        timer.Start();

        host.Detach(timer);
        scheduler.Tick();
        Assert.Equal(0, scheduler.ContinuousRegistrationCountForTest);

        host.Add(timer);
        timer.ArrangeOverride(new Rectangle(0, 0, 120, 40));

        Assert.True(timer.IsRunning);
        Assert.Equal(1, scheduler.ContinuousRegistrationCountForTest);
    }

    [Fact]
    public void Detach_ThenReattach_ToADifferentWindow_RepointsNestedTickable()
    {
        var first = WireWindow();
        var second = WireWindow();
        var host = new Panel { IsVisualNode = true, OwnerWindow = first };
        var (page, timer) = BuildRunningPage(host);

        host.Detach(page);
        first.FrameScheduler!.Tick();

        var newHost = new Panel { IsVisualNode = true, OwnerWindow = second };
        newHost.Add(page);
        timer.ArrangeOverride(new Rectangle(0, 0, 120, 40));

        Assert.Same(second, timer.OwnerWindow);
        Assert.Equal(0, first.FrameScheduler!.ContinuousRegistrationCountForTest);
        Assert.Equal(1, second.FrameScheduler!.ContinuousRegistrationCountForTest);
    }
}
