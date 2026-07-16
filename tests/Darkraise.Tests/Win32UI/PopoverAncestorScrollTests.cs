namespace Darkraise.Tests.Win32UI;

using System;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// An open popover tracks the ScrollViewers above its trigger so it can follow (or dismiss with) a scrolling
/// anchor. That subscription is torn down on close, so every open path has to re-establish it — a reopen that
/// only restores part of the open state is the roadmap's stale-state-across-close→reopen class.
/// </summary>
[Collection("ThemeManager")]
public class PopoverAncestorScrollTests
{
    public PopoverAncestorScrollTests() => ThemeManager.Initialize();

    /// <summary>A button nested inside a ScrollViewer, plus a popover anchored to it (never HWND-shown).</summary>
    private static (Popover Popover, ScrollViewer Viewer) Anchored()
    {
        var trigger = new Button { Text = "Open", Width = 80 };
        var viewer = new ScrollViewer { Width = 200, Height = 150 };
        viewer.Add(trigger);
        viewer.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(viewer);
        viewer.ArrangeOverride(new Rectangle(0, 0, 200, 150));

        var popover = new Popover
        {
            Target = trigger,
            Content = new Label { Text = "Body" },
            HwndFreeOpenForTest = true,
        };
        return (popover, viewer);
    }

    [Fact]
    public void Open_SubscribesToTheAncestorScrollViewer()
    {
        var (popover, _) = Anchored();
        popover.IsOpen = true;
        Assert.Equal(1, popover.AncestorScrollSubscriptionsForTest);
        Assert.Equal(IntPtr.Zero, popover.Handle); // the seam held: no thread-affine popup HWND
    }

    [Fact]
    public void Close_DropsTheSubscription()
    {
        var (popover, _) = Anchored();
        popover.IsOpen = true;
        popover.IsOpen = false;
        Assert.Equal(0, popover.AncestorScrollSubscriptionsForTest);
    }

    [Fact]
    public void Reopen_ResubscribesToTheAncestorScrollViewer()
    {
        var (popover, _) = Anchored();
        popover.IsOpen = true;
        popover.IsOpen = false;
        popover.IsOpen = true;

        Assert.Equal(1, popover.AncestorScrollSubscriptionsForTest);
        Assert.Equal(IntPtr.Zero, popover.Handle);
    }

    [Fact]
    public void Reopen_DoesNotDoubleSubscribe()
    {
        var (popover, _) = Anchored();
        popover.IsOpen = true;
        popover.IsOpen = false;
        popover.IsOpen = true;
        popover.IsOpen = false;
        popover.IsOpen = true;

        Assert.Equal(1, popover.AncestorScrollSubscriptionsForTest);
    }

    [Fact]
    public void TriggerOutsideAnyScrollViewer_SubscribesToNothing()
    {
        var popover = new Popover
        {
            Target = new Button { Text = "Open" },
            Content = new Label { Text = "Body" },
            HwndFreeOpenForTest = true,
        };
        popover.IsOpen = true;
        Assert.Equal(0, popover.AncestorScrollSubscriptionsForTest);
    }
}
