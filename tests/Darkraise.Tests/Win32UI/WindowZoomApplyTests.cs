namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;

/// <summary>
/// What applying a zoom change does to a window: the tree hears it, the hover is re-evaluated, and
/// the window is reachable from the live registry that the coordinator walks — dialogs included,
/// which the shutdown registry deliberately excludes.
/// </summary>
[Collection("UiZoom")] // the live-window registry is a plain static List: one class at a time
public class WindowZoomApplyTests
{
    // A WindowDialog reads theme tokens in its constructor, so this suite cannot rely on whichever
    // other suite happened to run first having initialized them.
    public WindowZoomApplyTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private sealed class ScaleProbe : Panel
    {
        internal int Notifications { get; private set; }

        protected internal override void OnUiScaleChanged()
        {
            base.OnUiScaleChanged();
            Notifications++;
        }
    }

    [Fact]
    public void Applying_WalksTheTree()
    {
        var window = new Window();
        var probe = new ScaleProbe();
        window.Add(probe);
        probe.OwnerWindow = window; // a handle-less Window does not propagate it (ContainerControl.cs:60-64)
        window.SetScalesForTest(monitorScale: 1f, zoom: 1f);

        window.RequestZoom(1.44f);

        Assert.Equal(1, probe.Notifications);
    }

    [Fact]
    public void Applying_ReHitTestsTheHover()
    {
        var window = new Window { Width = 200, Height = 200 };
        var child = new Panel
        {
            X = 0,
            Y = 0,
            Width = 200,
            Height = 200,
            IsVisualNode = true, // a handle-less Window leaves its children in HWND mode, which the hit test skips
        };
        window.Add(child);
        child.OwnerWindow = window;
        var router = new InputRouter(window) { CursorWindowPositionForTests = (10, 10) };
        window.SetInputRouterForTest(router);
        window.SetScalesForTest(monitorScale: 1f, zoom: 1f);

        window.RequestZoom(1.44f);

        // The pointer has not moved, but what is under it has been re-evaluated.
        Assert.Same(child, router.HoveredControl);
    }

    [Fact]
    public void ANoOpChange_WalksNothing()
    {
        var window = new Window();
        var probe = new ScaleProbe();
        window.Add(probe);
        probe.OwnerWindow = window;
        window.SetScalesForTest(monitorScale: 1f, zoom: 1.44f);

        window.RequestZoom(1.44f);

        Assert.Equal(0, probe.Notifications);
    }

    [Fact]
    public void LiveRegistry_HoldsEveryRegisteredWindowIncludingDialogs()
    {
        var window = new Window();
        var dialog = new WindowDialog();
        try
        {
            window.RegisterLive();
            dialog.RegisterLive();

            // A dialog is the case that matters: the shutdown registry deliberately drops it.
            Assert.Contains(window, Window.LiveWindows);
            Assert.Contains(dialog, Window.LiveWindows);
        }
        finally
        {
            window.UnregisterLive();
            dialog.UnregisterLive();
        }
    }

    [Fact]
    public void LiveRegistry_RegisteringTwiceAddsOneEntry()
    {
        var window = new Window();
        try
        {
            window.RegisterLive();
            window.RegisterLive();

            int count = 0;
            foreach (var w in Window.LiveWindows)
                if (ReferenceEquals(w, window))
                    count++;
            Assert.Equal(1, count);
        }
        finally
        {
            window.UnregisterLive();
        }
    }
}
