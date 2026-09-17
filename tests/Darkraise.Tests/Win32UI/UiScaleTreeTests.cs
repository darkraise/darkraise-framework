namespace Darkraise.Tests.Win32UI;

using System.Collections.Generic;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;

/// <summary>
/// The scale-change notification: every control in a window's tree hears it, and a control's own
/// bounds conversion follows the window's APPLIED zoom — a window that is deferring a change must
/// not place its children at a factor it has not adopted.
/// </summary>
[Collection("UiZoom")]
public class UiScaleTreeTests
{
    private sealed class ScaleProbe : Panel
    {
        internal int Notifications { get; private set; }
        internal float ScaleWhenNotified { get; private set; }

        protected internal override void OnUiScaleChanged()
        {
            base.OnUiScaleChanged();
            Notifications++;
            ScaleWhenNotified = OwnerWindow?.DpiScale ?? 0f;
        }
    }

    // ContainerControl.Insert propagates OwnerWindow only when the tree is already visual-node or the
    // container has an OwnerWindow of its own (ContainerControl.cs:60-64), and a handle-less Window
    // has neither — it takes its own OwnerWindow in Show(). So a test attaches the probes itself.
    private static void Attach(Window window, params Control[] controls)
    {
        foreach (var control in controls)
            control.OwnerWindow = window;
    }

    [Fact]
    public void RefreshScaleTree_ReachesEveryDescendant()
    {
        var window = new Window();
        var outer = new ScaleProbe();
        var inner = new ScaleProbe();
        var leaf = new ScaleProbe();
        window.Add(outer);
        outer.Add(inner);
        inner.Add(leaf);
        Attach(window, outer, inner, leaf);
        window.SetScalesForTest(monitorScale: 1f, zoom: 1.44f);

        ContainerControl.RefreshScaleTree(window);

        Assert.Equal(1, outer.Notifications);
        Assert.Equal(1, inner.Notifications);
        Assert.Equal(1, leaf.Notifications);
        Assert.Equal(1.44f, leaf.ScaleWhenNotified);
    }

    [Fact]
    public void RefreshScaleTree_SurvivesAHandlerThatMutatesTheTree()
    {
        var window = new Window();
        var parent = new MutatingProbe();
        window.Add(parent);
        var leaf = new ScaleProbe();
        parent.Add(leaf);
        Attach(window, parent, leaf);

        ContainerControl.RefreshScaleTree(window); // must not throw

        Assert.True(parent.Ran);
    }

    [Fact]
    public void BoundsScale_FollowsTheOwnerWindowsAppliedZoom()
    {
        using var scope = new UiZoomScope(1.44f); // the REQUESTED factor
        var window = new Window();
        var child = new Panel();
        window.Add(child);
        Attach(window, child);
        window.SetScalesForTest(monitorScale: 1f, zoom: 1f); // the window is still deferring

        Assert.Equal(1f, child.BoundsScaleForTest);
    }

    [Fact]
    public void BoundsScale_WithoutAnOwnerWindow_FallsBackToTheRequestedFactor()
    {
        using var scope = new UiZoomScope(1.44f);
        var orphan = new Panel();

        Assert.Equal(1.44f, orphan.BoundsScaleForTest);
    }

    [Fact]
    public void BoundsScale_ATopLevelPopupKeepsItsOwnScale()
    {
        // A popover takes its target's OwnerWindow (Popover.cs:511-512) while owning a top-level
        // window that can sit on another monitor, so it must NOT convert at that window's scale.
        using var scope = new UiZoomScope(1.44f);
        var window = new Window();
        var popover = new Popover();
        popover.OwnerWindow = window;
        window.SetScalesForTest(monitorScale: 1f, zoom: 1f);

        Assert.Equal(1.44f, popover.BoundsScaleForTest);
    }

    private sealed class MutatingProbe : Panel
    {
        internal bool Ran { get; private set; }

        protected internal override void OnUiScaleChanged()
        {
            base.OnUiScaleChanged();
            Ran = true;
            var snapshot = new List<Control>(Children);
            foreach (var child in snapshot)
                Remove(child);
        }
    }
}
